namespace AIPoweredLiveGaming
{
using System;
using UnityEngine;
using UnityEngine.Networking;
using System.Text;

/// <summary>
/// Applies browser-like request headers and conservative redirect/timeout
/// settings to TikTok CDN avatar downloads. This cannot bypass a CDN-side
/// 530 response, but avoids requests that fail only because of sparse headers.
/// </summary>
public static class TikTokAvatarDownloadUtility
{
    public static void Configure(UnityWebRequest request, int timeoutSeconds)
    {
        if (request == null)
            return;

        request.timeout = Mathf.Clamp(timeoutSeconds, 3, 30);
        request.redirectLimit = 8;
        request.SetRequestHeader(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36"
        );
        // Unity's DownloadHandlerTexture does not reliably decode AVIF/WebP.
        // Ask TikTok's CDN for a conventional raster format instead.
        request.SetRequestHeader(
            "Accept",
            "image/jpeg,image/png,image/*;q=0.8,*/*;q=0.5"
        );
        request.SetRequestHeader("Referer", "https://www.tiktok.com/");
    }

    /// <summary>
    /// Returns safe diagnostics for a failed avatar response without logging
    /// the potentially signed/private image URL or the image contents.
    /// </summary>
    public static string DescribeResponse(UnityWebRequest request)
    {
        if (request == null)
            return "request=null";

        string contentType = request.GetResponseHeader("Content-Type");
        if (string.IsNullOrEmpty(contentType))
            contentType = "(missing)";

        byte[] data = null;
        try
        {
            if (request.downloadHandler != null)
                data = request.downloadHandler.data;
        }
        catch
        {
            // Some handlers do not expose data after a processing failure.
        }

        int length = data != null ? data.Length : 0;
        StringBuilder signature = new StringBuilder();

        if (data != null)
        {
            int count = Mathf.Min(16, data.Length);
            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                    signature.Append(' ');
                signature.Append(data[i].ToString("X2"));
            }
        }

        return "contentType=" + contentType +
               " | downloadedBytes=" + request.downloadedBytes +
               " | dataLength=" + length +
               " | firstBytes=" + (signature.Length > 0 ? signature.ToString() : "(unavailable)");
    }

    /// <summary>
    /// Decodes TikTok avatar bytes. TikTok frequently returns WebP even when
    /// the request advertises JPEG/PNG, so WebP must be decoded explicitly.
    /// PNG/JPEG responses continue to use Unity's built-in decoder.
    /// </summary>
    public static Texture2D DecodeTexture(byte[] imageBytes, out string error)
    {
        error = null;

        if (imageBytes == null || imageBytes.Length < 12)
        {
            error = "Image response is empty or too small";
            return null;
        }

        try
        {
            bool isWebP =
                imageBytes[0] == (byte)'R' &&
                imageBytes[1] == (byte)'I' &&
                imageBytes[2] == (byte)'F' &&
                imageBytes[3] == (byte)'F' &&
                imageBytes[8] == (byte)'W' &&
                imageBytes[9] == (byte)'E' &&
                imageBytes[10] == (byte)'B' &&
                imageBytes[11] == (byte)'P';

            Texture2D texture;
            if (isWebP)
            {
                WebP.Error decodeError;
                texture = WebP.Texture2DExt.CreateTexture2DFromWebP(
                    imageBytes, false, false, out decodeError, null, false);

                if (decodeError != WebP.Error.Success || texture == null)
                {
                    if (texture != null)
                        UnityEngine.Object.Destroy(texture);

                    error = "WebP decoder returned " + decodeError;
                    return null;
                }
            }
            else
            {
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(texture, imageBytes, false))
                {
                    UnityEngine.Object.Destroy(texture);
                    error = "Unity could not decode the image (not WebP, PNG or JPEG)";
                    return null;
                }
            }

            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            return texture;
        }
        catch (Exception exception)
        {
            error = exception.GetType().Name + ": " + exception.Message;
            return null;
        }
    }

}

}
