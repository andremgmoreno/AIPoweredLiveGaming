namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Downloads TikTok profile pictures, keeps a memory + disk cache while the
/// viewer's plant is alive, and removes both caches when that plant expires.
/// Downloads are throttled so a burst of hundreds of viewers does not create
/// hundreds of simultaneous HTTP requests.
/// </summary>
public sealed class GardenAvatarLoader : MonoBehaviour
{
    [Header("Download")]
    [SerializeField, Min(1)] private int requestTimeoutSeconds = 10;
    [SerializeField, Min(1)] private int maxConcurrentDownloads = 4;

    private sealed class CachedAvatar
    {
        public Texture2D Texture;
        public Sprite Sprite;
    }

    private sealed class PendingAvatarRequest
    {
        public string UserId;
        public string ImageUrl;
        public int Generation;
        public bool IsDownloading;
        public Coroutine Coroutine;
        public readonly List<Action<Sprite>> Callbacks = new List<Action<Sprite>>();
    }

    private readonly Dictionary<string, CachedAvatar> avatarCache =
        new Dictionary<string, CachedAvatar>(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, PendingAvatarRequest> pendingRequests =
        new Dictionary<string, PendingAvatarRequest>(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, int> generations =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    private readonly Queue<PendingAvatarRequest> downloadQueue =
        new Queue<PendingAvatarRequest>();

    private int activeDownloads;

    private string AvatarDirectory =>
        Path.Combine(Application.persistentDataPath, "LiveGarden", "Avatars_HighResolution_v2");

    /// <summary>
    /// Loads a cached avatar if available. Otherwise it downloads the URL.
    /// imageUrl may be null: an existing disk cache is still attempted.
    /// Multiple requests for the same viewer share one download.
    /// </summary>
    public void LoadAvatar(string userId, string imageUrl, Action<Sprite> onLoaded)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            onLoaded?.Invoke(null);
            return;
        }

        string key = NormalizeUserId(userId);

        if (avatarCache.TryGetValue(key, out CachedAvatar cached) &&
            cached != null && cached.Sprite != null)
        {
            onLoaded?.Invoke(cached.Sprite);
            return;
        }

        if (pendingRequests.TryGetValue(key, out PendingAvatarRequest pending))
        {
            if (onLoaded != null)
                pending.Callbacks.Add(onLoaded);

            // A URL may become available while a cache-only request is queued.
            if (string.IsNullOrWhiteSpace(pending.ImageUrl) && !string.IsNullOrWhiteSpace(imageUrl))
                pending.ImageUrl = imageUrl;

            return;
        }

        if (TryLoadFromDisk(key, out CachedAvatar diskAvatar))
        {
            avatarCache[key] = diskAvatar;
            Debug.Log(
                "GardenAvatarLoader: Avatar loaded from high-resolution disk cache for @" + key +
                " | resolution=" + diskAvatar.Texture.width + "x" + diskAvatar.Texture.height,
                this
            );
            onLoaded?.Invoke(diskAvatar.Sprite);
            return;
        }

        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            onLoaded?.Invoke(null);
            return;
        }

        int generation = GetGeneration(key);
        PendingAvatarRequest request = new PendingAvatarRequest
        {
            UserId = key,
            ImageUrl = imageUrl,
            Generation = generation
        };

        if (onLoaded != null)
            request.Callbacks.Add(onLoaded);

        pendingRequests.Add(key, request);
        downloadQueue.Enqueue(request);
        PumpDownloadQueue();
    }

    /// <summary>
    /// Releases the viewer's avatar because their plant has expired.
    /// In-flight work is invalidated before deleting the file. If the same
    /// viewer gifts again, the next request receives a new generation and
    /// cannot be affected by the previous plant's cleanup.
    /// </summary>
    public void ReleaseAvatar(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return;

        string key = NormalizeUserId(userId);
        generations[key] = GetGeneration(key) + 1;

        if (pendingRequests.TryGetValue(key, out PendingAvatarRequest pending))
        {
            pendingRequests.Remove(key);

            if (pending.IsDownloading)
            {
                if (pending.Coroutine != null)
                    StopCoroutine(pending.Coroutine);

                pending.IsDownloading = false;
                pending.Coroutine = null;
                activeDownloads = Mathf.Max(0, activeDownloads - 1);
            }

            pending.Callbacks.Clear();
        }

        if (avatarCache.TryGetValue(key, out CachedAvatar cached))
        {
            avatarCache.Remove(key);
            DestroyCachedAvatar(cached);
        }

        DeleteAvatarFile(key);

        Debug.Log("GardenAvatarLoader: Avatar released and disk file deleted for @" + key, this);
        PumpDownloadQueue();
    }

    private void PumpDownloadQueue()
    {
        int limit = Mathf.Max(1, maxConcurrentDownloads);

        while (activeDownloads < limit && downloadQueue.Count > 0)
        {
            PendingAvatarRequest request = downloadQueue.Dequeue();
            if (request == null || !IsCurrentRequest(request))
                continue;

            request.IsDownloading = true;
            activeDownloads++;
            request.Coroutine = StartCoroutine(DownloadAvatar(request));
        }
    }

    private IEnumerator DownloadAvatar(PendingAvatarRequest pending)
    {
        CachedAvatar downloadedAvatar = null;
        string error = null;

        using (UnityWebRequest webRequest = UnityWebRequest.Get(pending.ImageUrl))
        {
            TikTokAvatarDownloadUtility.Configure(webRequest, requestTimeoutSeconds);
            yield return webRequest.SendWebRequest();

            if (!IsCurrentRequest(pending))
            {
                FinishStaleRequest(pending);
                yield break;
            }

            if (webRequest.result == UnityWebRequest.Result.Success)
            {
                string decodeError;
                Texture2D sourceTexture = TikTokAvatarDownloadUtility.DecodeTexture(
                    webRequest.downloadHandler != null ? webRequest.downloadHandler.data : null,
                    out decodeError);
                Texture2D texture = CreateSquareAvatarTexture(
                    sourceTexture,
                    "GardenAvatarTexture_" + pending.UserId
                );

                if (sourceTexture != null && texture != sourceTexture)
                    Destroy(sourceTexture);

                if (texture != null)
                {
                    // Portrait/landscape profile URLs are center-cropped to a
                    // square before creating the Sprite. This lets preserveAspect
                    // fill the circular plant centre without letterboxing.
                    Sprite sprite = Sprite.Create(
                        texture,
                        new Rect(0f, 0f, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f),
                        100f
                    );

                    if (sprite != null)
                    {
                        sprite.name = "GardenAvatar_" + pending.UserId;
                        downloadedAvatar = new CachedAvatar
                        {
                            Texture = texture,
                            Sprite = sprite
                        };

                        // Saving is synchronous and generation-checked. A stale
                        // request can never recreate a file after plant cleanup.
                        if (IsCurrentRequest(pending))
                            SaveAvatarToDisk(pending.UserId, texture);
                    }
                    else
                    {
                        Destroy(texture);
                        error = "Sprite creation failed";
                    }
                }
                else
                {
                    error = "Downloaded image could not be decoded: " +
                            (string.IsNullOrWhiteSpace(decodeError) ? "unknown decoder error" : decodeError);
                }
            }
            else
            {
                error = webRequest.error + " | " + TikTokAvatarDownloadUtility.DescribeResponse(webRequest);
            }
        }

        if (!IsCurrentRequest(pending))
        {
            DestroyCachedAvatar(downloadedAvatar);
            FinishStaleRequest(pending);
            yield break;
        }

        if (downloadedAvatar != null)
        {
            avatarCache[pending.UserId] = downloadedAvatar;
            Debug.Log(
                "GardenAvatarLoader: Avatar downloaded and saved for @" + pending.UserId +
                " | resolution=" + downloadedAvatar.Texture.width + "x" + downloadedAvatar.Texture.height,
                this
            );
        }
        else
        {
            Debug.LogWarning(
                "GardenAvatarLoader: Avatar download failed for @" + pending.UserId +
                " | " + (string.IsNullOrWhiteSpace(error) ? "Unknown error" : error),
                this
            );
        }

        CompleteRequest(pending, downloadedAvatar != null ? downloadedAvatar.Sprite : null);
    }

    private void CompleteRequest(PendingAvatarRequest request, Sprite sprite)
    {
        if (!IsCurrentRequest(request))
        {
            FinishStaleRequest(request);
            return;
        }

        pendingRequests.Remove(request.UserId);
        if (request.IsDownloading)
        {
            request.IsDownloading = false;
            activeDownloads = Mathf.Max(0, activeDownloads - 1);
        }

        request.Coroutine = null;

        // Copy callbacks before invoking them. A callback may synchronously
        // cause another gift or avatar request for the same user.
        Action<Sprite>[] callbacks = request.Callbacks.ToArray();
        request.Callbacks.Clear();

        for (int i = 0; i < callbacks.Length; i++)
        {
            try
            {
                callbacks[i]?.Invoke(sprite);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }

        PumpDownloadQueue();
    }

    private void FinishStaleRequest(PendingAvatarRequest request)
    {
        if (request == null)
            return;

        if (pendingRequests.TryGetValue(request.UserId, out PendingAvatarRequest current) &&
            ReferenceEquals(current, request))
        {
            pendingRequests.Remove(request.UserId);
        }

        if (request.IsDownloading)
        {
            request.IsDownloading = false;
            activeDownloads = Mathf.Max(0, activeDownloads - 1);
        }

        request.Coroutine = null;
        request.Callbacks.Clear();
        PumpDownloadQueue();
    }

    private bool IsCurrentRequest(PendingAvatarRequest request)
    {
        if (request == null)
            return false;

        return pendingRequests.TryGetValue(request.UserId, out PendingAvatarRequest current) &&
               ReferenceEquals(current, request) &&
               GetGeneration(request.UserId) == request.Generation;
    }

    private bool TryLoadFromDisk(string userId, out CachedAvatar avatar)
    {
        avatar = null;
        string path = GetAvatarFilePath(userId);

        if (!File.Exists(path))
            return false;

        Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        bool loaded = false;

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            loaded = bytes != null && bytes.Length > 0 && texture.LoadImage(bytes, false);
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "GardenAvatarLoader: Could not read cached avatar for @" + userId +
                " | " + exception.Message,
                this
            );
        }

        if (!loaded)
        {
            Destroy(texture);
            return false;
        }

        Texture2D sourceTexture = texture;
        texture = CreateSquareAvatarTexture(
            sourceTexture,
            "GardenAvatarTexture_" + userId
        );

        if (texture == null)
        {
            Destroy(sourceTexture);
            return false;
        }

        if (texture != sourceTexture)
        {
            Destroy(sourceTexture);

            // Migrate older rectangular cache files to the new square format.
            SaveAvatarToDisk(userId, texture);
        }

        Sprite sprite = Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f),
            100f
        );

        if (sprite == null)
        {
            Destroy(texture);
            return false;
        }

        sprite.name = "GardenAvatar_" + userId;
        avatar = new CachedAvatar { Texture = texture, Sprite = sprite };
        return true;
    }

    /// <summary>
    /// Center-crops a profile image to a square while preserving its pixels.
    /// Circular avatar masks need square source images: preserveAspect then
    /// fills the available circular area instead of shrinking portrait photos.
    /// </summary>
    private Texture2D CreateSquareAvatarTexture(Texture2D source, string textureName)
    {
        if (source == null)
            return null;

        int side = Mathf.Min(source.width, source.height);
        if (side <= 0)
            return null;

        if (source.width == side && source.height == side)
        {
            source.name = textureName;
            return source;
        }

        int cropX = (source.width - side) / 2;
        int cropY = (source.height - side) / 2;

        try
        {
            Color[] squarePixels = source.GetPixels(cropX, cropY, side, side);
            Texture2D square = new Texture2D(side, side, TextureFormat.RGBA32, false);
            square.name = textureName;
            square.filterMode = FilterMode.Bilinear;
            square.wrapMode = TextureWrapMode.Clamp;
            square.SetPixels(squarePixels);
            square.Apply(false, false);
            return square;
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "GardenAvatarLoader: Could not square-crop profile image | " +
                exception.Message,
                this
            );
            return null;
        }
    }

    private void SaveAvatarToDisk(string userId, Texture2D texture)
    {
        if (texture == null)
            return;

        string temporaryPath = null;

        try
        {
            byte[] pngBytes = texture.EncodeToPNG();
            if (pngBytes == null || pngBytes.Length == 0)
            {
                Debug.LogWarning("GardenAvatarLoader: Could not encode avatar PNG for @" + userId, this);
                return;
            }

            Directory.CreateDirectory(AvatarDirectory);

            string destinationPath = GetAvatarFilePath(userId);
            temporaryPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temporaryPath, pngBytes);

            // The temporary file is complete before the cache file is replaced.
            File.Copy(temporaryPath, destinationPath, true);
            File.Delete(temporaryPath);
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "GardenAvatarLoader: Could not save avatar for @" + userId +
                " | " + exception.Message,
                this
            );

            TryDeleteFile(temporaryPath);
        }
    }

    private void DeleteAvatarFile(string userId)
    {
        TryDeleteFile(GetAvatarFilePath(userId));
    }

    private void TryDeleteFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("GardenAvatarLoader: File cleanup failed | " + exception.Message, this);
        }
    }

    private string GetAvatarFilePath(string userId)
    {
        return Path.Combine(AvatarDirectory, GetSafeFileKey(userId) + ".png");
    }

    private string GetSafeFileKey(string userId)
    {
        byte[] input = Encoding.UTF8.GetBytes(NormalizeUserId(userId));
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(input);
            StringBuilder builder = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++)
                builder.Append(hash[i].ToString("x2"));
            return builder.ToString();
        }
    }

    private int GetGeneration(string userId)
    {
        return generations.TryGetValue(userId, out int value) ? value : 0;
    }

    private string NormalizeUserId(string userId)
    {
        return userId.Trim().TrimStart('@').ToLowerInvariant();
    }

    private void DestroyCachedAvatar(CachedAvatar avatar)
    {
        if (avatar == null)
            return;

        if (avatar.Sprite != null)
            Destroy(avatar.Sprite);

        if (avatar.Texture != null)
            Destroy(avatar.Texture);
    }

    private void OnDestroy()
    {
        StopAllCoroutines();
        pendingRequests.Clear();
        downloadQueue.Clear();
        activeDownloads = 0;

        foreach (CachedAvatar avatar in avatarCache.Values)
            DestroyCachedAvatar(avatar);

        avatarCache.Clear();
    }
}

}
