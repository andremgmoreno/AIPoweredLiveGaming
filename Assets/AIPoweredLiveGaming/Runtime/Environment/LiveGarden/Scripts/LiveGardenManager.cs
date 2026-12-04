namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class LiveGardenManager : MonoBehaviour
{
    [Header("Scene references")]
    [SerializeField] private RectTransform gardenArea;
    [SerializeField] private GardenPlant plantPrefab;
    [SerializeField] private GardenAvatarLoader avatarLoader;

    [Header("Plant animation sets")]
    [SerializeField] private GardenPlantAnimationSet roseSet;
    [SerializeField] private GardenPlantAnimationSet sunflowerSet;
    [SerializeField] private GardenPlantAnimationSet cactusSet;

    [Header("Garden layout")]
    [SerializeField] private Vector2 plantSize = new Vector2(96f, 96f);
    [SerializeField, Min(2)] private int maxColumns = 6;
    [SerializeField, Range(0.25f, 0.65f)] private float topBandHeightFraction = 0.45f;
    [SerializeField, Min(0f)] private float topPaddingPixels = 4f;
    [SerializeField, Range(0.5f, 0.95f)] private float minimumSeparationFactor = 0.74f;
    [SerializeField, Range(0f, 0.25f)] private float overlapJitterFactor = 0.10f;
    [SerializeField, Min(1)] private int placementLookAhead = 30;

    private readonly Dictionary<string, GardenPlant> plants =
        new Dictionary<string, GardenPlant>(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, string> avatarUrls =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    // Tracks the upper (back) row so the lower/front row can be rendered over it.
    private readonly HashSet<GardenPlant> upperRowPlants = new HashSet<GardenPlant>();

    private int placementCursor;

    public int ActivePlantCount => plants.Count;

    private void Awake()
    {
        if (gardenArea == null)
            gardenArea = GetComponent<RectTransform>();

        if (avatarLoader == null)
            avatarLoader = GetComponent<GardenAvatarLoader>();

        if (avatarLoader == null)
            avatarLoader = gameObject.AddComponent<GardenAvatarLoader>();
    }

    /// <summary>
    /// Adds total TikTok coins to one viewer's plant. Each coin adds one minute.
    /// Call this once for the final/finished gift event, not once per streak update.
    /// </summary>
    public bool AddGiftCoins(
        string userId,
        string displayName,
        int coinsPerGift,
        int giftCount,
        Sprite avatarSprite = null)
    {
        if (coinsPerGift <= 0 || giftCount <= 0)
            return false;

        long totalCoins = (long)coinsPerGift * giftCount;
        if (totalCoins > int.MaxValue)
            totalCoins = int.MaxValue;

        return AddCoins(userId, displayName, (int)totalCoins, avatarSprite);
    }

    /// <summary>
    /// Adds a total coin amount to a viewer. 1 coin = 60 seconds of plant life.
    /// </summary>
    public bool AddCoins(
        string userId,
        string displayName,
        int totalCoins,
        Sprite avatarSprite = null)
    {
        if (totalCoins <= 0)
            return false;

        if (string.IsNullOrWhiteSpace(userId))
        {
            Debug.LogWarning("LiveGardenManager: Gift ignored because the user ID is empty.", this);
            return false;
        }

        if (gardenArea == null || plantPrefab == null || !HasAllAnimationSets())
        {
            Debug.LogError(
                "LiveGardenManager: Assign Garden Area, Plant Prefab and all three animation sets in the Inspector.",
                this
            );
            return false;
        }

        string key = NormalizeUserId(userId);
        if (plants.TryGetValue(key, out GardenPlant existingPlant) && existingPlant != null)
        {
            existingPlant.AddCoins(totalCoins, avatarSprite);
            LoadPendingAvatar(key, existingPlant);

            Debug.Log(
                "LIVE GARDEN | +" + totalCoins + " coins | @" + key +
                " | remaining=" + Mathf.CeilToInt(existingPlant.RemainingSeconds / 60f) + " min | plant=" + existingPlant.CurrentType,
                existingPlant
            );
            return true;
        }

        GardenPlant newPlant = Instantiate(plantPrefab, gardenArea, false);
        if (newPlant == null)
            return false;

        bool isUpperRow;
        Vector2 spawnPosition = FindSpawnPosition(out isUpperRow);

        RectTransform plantRect = newPlant.RectTransform;
        plantRect.anchorMin = new Vector2(0.5f, 0.5f);
        plantRect.anchorMax = new Vector2(0.5f, 0.5f);
        plantRect.pivot = new Vector2(0.5f, 0f);
        plantRect.sizeDelta = plantSize;
        plantRect.localScale = Vector3.one;
        plantRect.localRotation = Quaternion.identity;
        plantRect.anchoredPosition = spawnPosition;

        GardenPlantAnimationSet[] sets = new GardenPlantAnimationSet[]
        {
            roseSet,
            sunflowerSet,
            cactusSet
        };

        bool initialized = newPlant.Initialize(
            key,
            string.IsNullOrWhiteSpace(displayName) ? userId : displayName,
            totalCoins,
            plantSize,
            sets,
            avatarSprite,
            OnPlantDeathAnimationCompleted
        );

        if (!initialized)
        {
            Destroy(newPlant.gameObject);
            return false;
        }

        plants[key] = newPlant;
        if (isUpperRow)
            upperRowPlants.Add(newPlant);

        // Lower/first row is drawn first. Upper/second row is drawn last,
        // so it remains visually on top even when the sprites overlap.
        SortPlantRenderOrder();

        LoadPendingAvatar(key, newPlant);

        Debug.Log(
            "LIVE GARDEN | NEW PLANT | @" + key + " | coins=" + totalCoins + " | plant=" + newPlant.CurrentType,
            newPlant
        );
        return true;
    }

    /// <summary>Supplies a profile Sprite obtained by another live-platform component.</summary>
    public void SetAvatarSprite(string userId, Sprite avatarSprite)
    {
        if (string.IsNullOrWhiteSpace(userId) || avatarSprite == null)
            return;

        string key = NormalizeUserId(userId);
        if (plants.TryGetValue(key, out GardenPlant plant) && plant != null)
            plant.SetAvatar(avatarSprite);
    }

    /// <summary>
    /// Downloads and caches a profile image. Call this when your TikTok bridge exposes the user's avatar URL.
    /// </summary>
    public void SetAvatarUrl(string userId, string avatarUrl)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(avatarUrl))
            return;

        string key = NormalizeUserId(userId);
        avatarUrls[key] = avatarUrl;

        if (avatarLoader == null)
        {
            Debug.LogWarning("LiveGardenManager: Avatar URL received, but GardenAvatarLoader is not assigned.", this);
            return;
        }

        if (plants.TryGetValue(key, out GardenPlant plant) && plant != null)
            LoadPendingAvatar(key, plant);
    }

    public bool TryGetPlant(string userId, out GardenPlant plant)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            plant = null;
            return false;
        }

        return plants.TryGetValue(NormalizeUserId(userId), out plant) && plant != null;
    }

    public void ClearGarden()
    {
        // Release image files and in-flight downloads as part of an explicit
        // garden reset. Copy keys first because cleanup changes the dictionaries.
        HashSet<string> usersToRelease = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in plants.Keys)
            usersToRelease.Add(key);
        foreach (string key in avatarUrls.Keys)
            usersToRelease.Add(key);

        foreach (GardenPlant plant in plants.Values)
        {
            if (plant != null)
                Destroy(plant.gameObject);
        }

        if (avatarLoader != null)
        {
            foreach (string key in usersToRelease)
                avatarLoader.ReleaseAvatar(key);
        }

        plants.Clear();
        avatarUrls.Clear();
        upperRowPlants.Clear();
        placementCursor = 0;
    }

    private void LoadPendingAvatar(string key, GardenPlant plant)
    {
        if (avatarLoader == null || plant == null)
            return;

        avatarUrls.TryGetValue(key, out string url);

        // A URL is optional here. The loader first checks its memory/disk cache,
        // so a returning viewer can still use a saved avatar if the SDK omits it
        // from this particular gift event.
        avatarLoader.LoadAvatar(key, url, sprite =>
        {
            if (sprite == null)
                return;

            // The exact plant reference check prevents an old asynchronous
            // download from painting a newly-created plant for the same viewer.
            if (plants.TryGetValue(key, out GardenPlant currentPlant) &&
                currentPlant != null && currentPlant == plant)
            {
                currentPlant.SetAvatar(sprite);
                Debug.Log(
                    "LIVE GARDEN | AVATAR APPLIED | @" + key +
                    " | sprite=" + sprite.name +
                    " | plantInstance=" + currentPlant.GetInstanceID(),
                    currentPlant
                );
            }
        });
    }

    private void OnPlantDeathAnimationCompleted(GardenPlant plant)
    {
        if (plant == null)
            return;

        string key = NormalizeUserId(plant.UserId);
        bool wasCurrentPlant =
            plants.TryGetValue(key, out GardenPlant currentPlant) &&
            currentPlant == plant;

        if (wasCurrentPlant)
        {
            plants.Remove(key);
            avatarUrls.Remove(key);

            // Only the plant that still owns this user key may release the
            // avatar. If a new plant has already replaced it, its photo must
            // remain untouched.
            if (avatarLoader != null)
                avatarLoader.ReleaseAvatar(key);
        }

        upperRowPlants.Remove(plant);

        Debug.Log("LIVE GARDEN | PLANT EXPIRED | @" + key, plant);
        Destroy(plant.gameObject);
    }

    private Vector2 FindSpawnPosition(out bool isUpperRow)
    {
        Rect area = gardenArea.rect;
        float halfWidth = plantSize.x * 0.5f;
        float left = area.xMin + halfWidth;
        float right = area.xMax - halfWidth;

        if (right < left)
        {
            isUpperRow = false;
            return Vector2.zero;
        }

        int columns = Mathf.Max(2, maxColumns);
        int slotsPerZigZag = columns * 2 - 1;
        float minimumDistance = plantSize.x * minimumSeparationFactor;

        Vector2 bestPosition = GetCandidatePosition(placementCursor, area, left, right, columns, slotsPerZigZag);
        float bestNearestDistance = -1f;
        int bestCandidateIndex = placementCursor;

        for (int attempt = 0; attempt < placementLookAhead; attempt++)
        {
            int candidateIndex = placementCursor + attempt;
            Vector2 candidate = GetCandidatePosition(
                candidateIndex,
                area,
                left,
                right,
                columns,
                slotsPerZigZag
            );

            float nearestDistance = GetNearestPlantDistance(candidate);
            if (nearestDistance > bestNearestDistance)
            {
                bestNearestDistance = nearestDistance;
                bestPosition = candidate;
                bestCandidateIndex = candidateIndex;
            }

            // Use the first free-enough slot. If none is free, the best candidate
            // still wins and plants are allowed to overlap when the garden is busy.
            if (nearestDistance >= minimumDistance)
            {
                bestPosition = candidate;
                bestCandidateIndex = candidateIndex;
                break;
            }
        }

        int selectedSlot = bestCandidateIndex % slotsPerZigZag;
        isUpperRow = (selectedSlot % 2) == 1;

        placementCursor = bestCandidateIndex + 1;
        return bestPosition;
    }

    private Vector2 GetCandidatePosition(
        int candidateIndex,
        Rect area,
        float left,
        float right,
        int columns,
        int slotsPerZigZag)
    {
        int cycle = candidateIndex / slotsPerZigZag;
        int slot = candidateIndex % slotsPerZigZag;
        bool secondRow = (slot % 2) == 1;
        int column = slot / 2;

        // The first row uses column centers; the second row is shifted half a column.
        float normalizedX = secondRow
            ? (column + 1f) / columns
            : (column + 0.5f) / columns;

        float x = Mathf.Lerp(left, right, normalizedX);

        if (cycle > 0)
        {
            float direction = (cycle % 2 == 0) ? -1f : 1f;
            float horizontalJitter = plantSize.x * overlapJitterFactor * direction;
            x += horizontalJitter * (1 + ((cycle - 1) / 2));
            x = Mathf.Clamp(x, left, right);
        }

        // Keep both rows inside the top band. The first row is the lower
        // row; the second row is physically higher on screen.
        float upperRowBaseY = area.yMax - topPaddingPixels - plantSize.y;
        float rowGap = Mathf.Clamp(
            area.height * topBandHeightFraction * 0.42f,
            plantSize.y * 0.52f,
            plantSize.y * 0.72f
        );
        float lowerRowBaseY = upperRowBaseY - rowGap;

        float y = secondRow ? upperRowBaseY : lowerRowBaseY;

        if (cycle > 0)
        {
            int verticalStep = (cycle % 3) - 1;
            y += verticalStep * plantSize.y * overlapJitterFactor * 0.35f;
        }

        return new Vector2(x, y);
    }


    private void SortPlantRenderOrder()
    {
        List<GardenPlant> lowerRow = new List<GardenPlant>();
        List<GardenPlant> upperRow = new List<GardenPlant>();

        foreach (GardenPlant plant in plants.Values)
        {
            if (plant == null)
                continue;

            if (upperRowPlants.Contains(plant))
                upperRow.Add(plant);
            else
                lowerRow.Add(plant);
        }

        // Keep a deterministic order inside each row. Unity UI draws later
        // siblings on top of earlier siblings.
        upperRow.Sort((a, b) => a.GetInstanceID().CompareTo(b.GetInstanceID()));
        lowerRow.Sort((a, b) => a.GetInstanceID().CompareTo(b.GetInstanceID()));

        // Draw the upper/back row first, then the lower/front row last.
        // This guarantees that flowers in the lower row have the higher
        // sibling order (visual z-order) when the two rows overlap.
        for (int i = 0; i < upperRow.Count; i++)
            upperRow[i].transform.SetAsLastSibling();

        for (int i = 0; i < lowerRow.Count; i++)
            lowerRow[i].transform.SetAsLastSibling();
    }

    private float GetNearestPlantDistance(Vector2 candidate)
    {
        if (plants.Count == 0)
            return float.MaxValue;

        float nearest = float.MaxValue;
        foreach (GardenPlant plant in plants.Values)
        {
            if (plant == null)
                continue;

            float distance = Vector2.Distance(candidate, plant.RectTransform.anchoredPosition);
            if (distance < nearest)
                nearest = distance;
        }

        return nearest;
    }

    private bool HasAllAnimationSets()
    {
        return roseSet != null && sunflowerSet != null && cactusSet != null;
    }

    private string NormalizeUserId(string userId)
    {
        return userId.Trim().TrimStart('@').ToLowerInvariant();
    }

    [ContextMenu("TEST / Add 1 coin (Rose)")]
    private void TestAddRose()
    {
        AddCoins("__garden_test_rose", "Rose Test", 1);
    }

    [ContextMenu("TEST / Add 11 coins (Sunflower)")]
    private void TestAddSunflower()
    {
        AddCoins("__garden_test_sunflower", "Sunflower Test", 11);
    }

    [ContextMenu("TEST / Add 101 coins (Cactus)")]
    private void TestAddCactus()
    {
        AddCoins("__garden_test_cactus", "Cactus Test", 101);
    }

    [ContextMenu("TEST / Evolution 1 -> 11 -> 101 coins")]
    private void TestEvolution()
    {
        const string testUser = "__garden_test_evolution";
        AddCoins(testUser, "Evolution Test", 1);
        AddCoins(testUser, "Evolution Test", 10);
        AddCoins(testUser, "Evolution Test", 90);
    }

    [ContextMenu("TEST / Add a second viewer (11 coins)")]
    private void TestSecondViewer()
    {
        AddCoins("__garden_test_user_2", "Garden Test 2", 11);
    }

    [ContextMenu("TEST / Clear Garden")]
    private void TestClearGarden()
    {
        ClearGarden();
    }
}

}
