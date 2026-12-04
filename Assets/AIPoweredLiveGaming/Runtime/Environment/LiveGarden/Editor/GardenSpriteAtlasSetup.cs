namespace AIPoweredLiveGaming
{
#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;
using UnityEngine.UI;

public static class GardenSpriteAtlasSetup
{
    private const int Columns = 5;
    private const int Rows = 3;
    private const int FrameSize = 256;
    private static readonly string[] AnimationNames = { "Birth", "Idle", "Death" };

    [MenuItem("AI-Powered Live Gaming/Live Garden/Prepare Sprites, Animation Sets and Prefab")]
    public static void PrepareEverything()
    {
        GardenPlantAnimationSet rose = PreparePlant(
            "Rosa_Atlas_5x3_256px.png",
            "Rosa",
            GardenPlantType.Rose,
            new Vector2(0.5f, 0.65f),
            0.19f,
            1.00f
        );

        GardenPlantAnimationSet sunflower = PreparePlant(
            "Girassol_Atlas_5x3_256px.png",
            "Girassol",
            GardenPlantType.Sunflower,
            new Vector2(0.5f, 0.60f),
            0.18f,
            1.45f
        );

        GardenPlantAnimationSet cactus = PreparePlant(
            "Cacto_Atlas_5x3_256px.png",
            "Cacto",
            GardenPlantType.Cactus,
            new Vector2(0.5f, 0.54f),
            0.20f,
            1.80f
        );

        if (rose == null || sunflower == null || cactus == null)
        {
            Debug.LogError("Live Garden setup stopped. Check that all three PNG atlases are inside the Unity project.");
            return;
        }

        GardenPlant prefab = CreateOrLoadPlantPrefab();
        AssignToOpenSceneManagers(rose, sunflower, cactus, prefab);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log(
            "Live Garden ready: all three original atlases were sliced into complete plant frames, " +
            "idle-frame offsets were calculated to keep each soil mound planted, animation-set assets were created, " +
            "and the GardenPlant prefab is ready. Assign the green-area RectTransform to LiveGardenManager."
        );
    }

    private static GardenPlantAnimationSet PreparePlant(
        string atlasFileName,
        string prefix,
        GardenPlantType type,
        Vector2 avatarCenter,
        float avatarDiameter,
        float displayScale)
    {
        string atlasPath = FindAssetPath(atlasFileName);
        if (string.IsNullOrEmpty(atlasPath))
        {
            Debug.LogError("Live Garden atlas not found: " + atlasFileName);
            return null;
        }

        TextureImporter importer = AssetImporter.GetAtPath(atlasPath) as TextureImporter;
        if (importer == null)
        {
            Debug.LogError("Could not configure TextureImporter for " + atlasPath);
            return null;
        }

        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Multiple;
        importer.alphaIsTransparency = true;
        importer.spritePixelsPerUnit = FrameSize;
        importer.filterMode = FilterMode.Bilinear;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.maxTextureSize = 2048;
        importer.mipmapEnabled = false;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.npotScale = TextureImporterNPOTScale.None;

        // Current Unity versions removed TextureImporter.spritesheet access.
        // Use the Sprite Editor Data Provider API supported by Unity 2021.2+.
        SpriteDataProviderFactories factories = new SpriteDataProviderFactories();
        factories.Init();
        ISpriteEditorDataProvider dataProvider =
            factories.GetSpriteEditorDataProviderFromObject(importer);

        if (dataProvider == null)
        {
            Debug.LogError("Sprite Editor Data Provider is unavailable for " + atlasPath + ". Check the 2D Sprite package.");
            return null;
        }

        dataProvider.InitSpriteEditorDataProvider();

        List<SpriteRect> spriteRects = new List<SpriteRect>(Columns * Rows);
        List<SpriteNameFileIdPair> newNameIds = new List<SpriteNameFileIdPair>(Columns * Rows);

        for (int row = 0; row < Rows; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                string spriteName = prefix + "_" + AnimationNames[row] + "_" + (column + 1).ToString("00");
                SpriteRect item = new SpriteRect
                {
                    name = spriteName,
                    spriteID = GUID.Generate(),
                    rect = new Rect(
                        column * FrameSize,
                        (Rows - 1 - row) * FrameSize,
                        FrameSize,
                        FrameSize
                    ),
                    alignment = SpriteAlignment.Custom,
                    pivot = new Vector2(0.5f, 0f)
                };

                spriteRects.Add(item);
                newNameIds.Add(new SpriteNameFileIdPair(item.name, item.spriteID));
            }
        }

        dataProvider.SetSpriteRects(spriteRects.ToArray());

        ISpriteNameFileIdDataProvider nameFileIdProvider =
            dataProvider.GetDataProvider<ISpriteNameFileIdDataProvider>();

        if (nameFileIdProvider == null)
        {
            Debug.LogError("Sprite name/ID provider is unavailable for " + atlasPath + ".");
            return null;
        }

        List<SpriteNameFileIdPair> nameFileIdPairs = nameFileIdProvider
            .GetNameFileIdPairs()
            .Where(pair => !pair.name.StartsWith(prefix + "_", System.StringComparison.Ordinal))
            .ToList();
        nameFileIdPairs.AddRange(newNameIds);
        nameFileIdProvider.SetNameFileIdPairs(nameFileIdPairs);

        dataProvider.Apply();
        EditorUtility.SetDirty(importer);
        importer.SaveAndReimport();

        Dictionary<string, Sprite> sprites = AssetDatabase
            .LoadAllAssetsAtPath(atlasPath)
            .OfType<Sprite>()
            .ToDictionary(sprite => sprite.name, sprite => sprite);

        GardenPlantAnimationSet set = CreateOrLoadAnimationSet(prefix);
        set.plantType = type;
        set.displayScale = Mathf.Clamp(displayScale, 1f, 2f);
        set.avatarCenterNormalized = avatarCenter;
        set.avatarDiameterNormalized = avatarDiameter;
        set.birthFrames = LoadRow(sprites, prefix, "Birth");
        set.deathFrames = LoadRow(sprites, prefix, "Death");

        // Measure the profile holder separately in every frame. The center and
        // tilt of the wooden/round holder move slightly as the plant sways;
        // a single fixed avatar anchor cannot follow those changes accurately.
        if (!CalculateAvatarFrameTransforms(
                atlasPath,
                prefix,
                avatarCenter,
                avatarDiameter,
                out GardenAvatarFrameTransform[] birthAvatarFrames,
                out GardenAvatarFrameTransform[] idleAvatarFrames,
                out GardenAvatarFrameTransform[] deathAvatarFrames))
        {
            Debug.LogError("Could not calculate per-frame avatar transforms for " + prefix + ".");
            return null;
        }

        // The cactus artwork has a wider gray inner bezel around the profile photo.
        // Expand only its photo aperture by 12.5% so the gray rim becomes thinner.
        // Per-frame center, rotation, visibility and sway alignment stay untouched.
        if (type == GardenPlantType.Cactus)
        {
            ExpandCactusAvatarFrames(birthAvatarFrames);
            ExpandCactusAvatarFrames(idleAvatarFrames);
            ExpandCactusAvatarFrames(deathAvatarFrames);
        }

        set.birthAvatarFrames = birthAvatarFrames;
        set.idleAvatarFrames = idleAvatarFrames;
        set.deathAvatarFrames = deathAvatarFrames;
        set.hasPerFrameAvatarTransforms = true;

        // The first valid idle frame is the compatibility/reference position
        // used by older assets and by editor previews.
        for (int i = 0; i < idleAvatarFrames.Length; i++)
        {
            if (idleAvatarFrames[i].visible)
            {
                set.avatarCenterNormalized = idleAvatarFrames[i].centerNormalized;
                set.avatarDiameterNormalized = idleAvatarFrames[i].diameterNormalized;
                break;
            }
        }

        // Keep every animation frame as one complete sprite (plant + soil).
        // Only the Image position is compensated during idle so the soil's
        // anchor stays planted while the artwork naturally sways above it.
        set.idleFrames = LoadRow(sprites, prefix, "Idle");
        set.idleFrameOffsetsNormalized = CalculateIdleFrameOffsetsNormalized(
            atlasPath,
            prefix
        );

        if (set.idleFrameOffsetsNormalized == null ||
            set.idleFrameOffsetsNormalized.Length != Columns)
        {
            Debug.LogError("Could not calculate planted-base offsets for " + prefix + ".");
            return null;
        }

        if (!HasAllFrames(set))
        {
            Debug.LogError("One or more sliced frames are missing for " + prefix + ". Re-run the setup after checking the atlas dimensions.");
            return null;
        }

        EditorUtility.SetDirty(set);
        return set;
    }

    private static Sprite[] LoadRow(Dictionary<string, Sprite> sprites, string prefix, string rowName)
    {
        Sprite[] result = new Sprite[Columns];
        for (int i = 0; i < Columns; i++)
        {
            string key = prefix + "_" + rowName + "_" + (i + 1).ToString("00");
            sprites.TryGetValue(key, out result[i]);
        }
        return result;
    }

    private static bool HasAllFrames(GardenPlantAnimationSet set)
    {
        return set.birthFrames != null && set.birthFrames.Length == 5 && set.birthFrames.All(x => x != null) &&
               set.idleFrames != null && set.idleFrames.Length == 5 && set.idleFrames.All(x => x != null) &&
               set.deathFrames != null && set.deathFrames.Length == 5 && set.deathFrames.All(x => x != null) &&
               set.idleFrameOffsetsNormalized != null && set.idleFrameOffsetsNormalized.Length == 5 &&
               set.hasPerFrameAvatarTransforms &&
               set.birthAvatarFrames != null && set.birthAvatarFrames.Length == 5 &&
               set.idleAvatarFrames != null && set.idleAvatarFrames.Length == 5 &&
               set.deathAvatarFrames != null && set.deathAvatarFrames.Length == 5;
    }

    private static void ExpandCactusAvatarFrames(GardenAvatarFrameTransform[] frames)
    {
        if (frames == null)
            return;

        const float cactusPhotoScale = 1.125f; // 12.5% larger than the measured opening.

        for (int i = 0; i < frames.Length; i++)
        {
            GardenAvatarFrameTransform frame = frames[i];

            if (!frame.visible)
                continue;

            frame.diameterNormalized = Mathf.Clamp(
                frame.diameterNormalized * cactusPhotoScale,
                0.08f,
                0.4f
            );

            frames[i] = frame;
        }
    }

    /// <summary>
    /// Measures the brown soil mound in the bottom strip of each original idle
    /// frame. The full sprite remains intact; the resulting normalized offsets
    /// are used at runtime to keep the mound centred and grounded as the plant sways.
    /// Texture2D pixel coordinates are bottom-left based, so the soil strip is y=0..55.
    /// </summary>
    private static Vector2[] CalculateIdleFrameOffsetsNormalized(
        string atlasPath,
        string prefix)
    {
        string absolutePath = System.IO.Path.GetFullPath(atlasPath);
        if (!System.IO.File.Exists(absolutePath))
        {
            Debug.LogError("Atlas file does not exist on disk: " + absolutePath);
            return null;
        }

        Texture2D source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!source.LoadImage(System.IO.File.ReadAllBytes(absolutePath), false))
            {
                Debug.LogError("Could not read atlas PNG: " + atlasPath);
                return null;
            }

            int atlasWidth = Columns * FrameSize;
            int atlasHeight = Rows * FrameSize;
            if (source.width != atlasWidth || source.height != atlasHeight)
            {
                Debug.LogError(
                    $"Unexpected atlas size for {prefix}: {source.width}x{source.height}. " +
                    $"Expected {atlasWidth}x{atlasHeight}."
                );
                return null;
            }

            Color32[] pixels = source.GetPixels32();
            const int idleAtlasY = FrameSize;
            const int soilSearchHeight = 56;

            float[] soilCenterX = new float[Columns];
            float[] soilBottomY = new float[Columns];
            bool[] validAnchor = new bool[Columns];
            float xSumForReference = 0f;
            float ySumForReference = 0f;
            int validCount = 0;

            for (int column = 0; column < Columns; column++)
            {
                double sumX = 0.0;
                int count = 0;
                int minimumY = int.MaxValue;

                for (int y = 0; y < soilSearchHeight; y++)
                {
                    int atlasY = idleAtlasY + y;
                    int rowStart = atlasY * atlasWidth + column * FrameSize;

                    for (int x = 0; x < FrameSize; x++)
                    {
                        Color32 pixel = pixels[rowStart + x];
                        if (!IsSoilPixel(pixel))
                            continue;

                        sumX += x;
                        count++;
                        if (y < minimumY)
                            minimumY = y;
                    }
                }

                if (count < 30 || minimumY == int.MaxValue)
                {
                    Debug.LogWarning(
                        $"Live Garden: soil anchor could not be detected in {prefix} idle frame {column + 1}. " +
                        "That frame will use zero offset."
                    );
                    soilCenterX[column] = FrameSize * 0.5f;
                    soilBottomY[column] = 0f;
                    continue;
                }

                soilCenterX[column] = (float)(sumX / count);
                soilBottomY[column] = minimumY;
                validAnchor[column] = true;
                xSumForReference += soilCenterX[column];
                ySumForReference += soilBottomY[column];
                validCount++;
            }

            if (validCount == 0)
            {
                Debug.LogWarning("Live Garden: no soil anchors detected for " + prefix + ". Idle frames will use zero offset.");
                return new Vector2[Columns];
            }

            // The soil mound is centred under the plant root (x=128). Its baseline
            // is the average lowest soil pixel across the five idle frames.
            float referenceX = FrameSize * 0.5f;
            float referenceY = ySumForReference / validCount;

            Vector2[] offsets = new Vector2[Columns];
            for (int i = 0; i < Columns; i++)
            {
                if (!validAnchor[i])
                {
                    offsets[i] = Vector2.zero;
                    continue;
                }

                offsets[i] = new Vector2(
                    (referenceX - soilCenterX[i]) / FrameSize,
                    (referenceY - soilBottomY[i]) / FrameSize
                );
            }

            Debug.Log(
                $"Live Garden: calculated complete-sprite sway alignment for {prefix}. " +
                "Soil, stem, leaves and flower remain one connected sprite."
            );
            return offsets;
        }
        finally
        {
            Object.DestroyImmediate(source);
        }
    }


    /// <summary>
    /// Detects the gray circular profile holder and the tilt of its person
    /// placeholder in each atlas frame. The overlay image uses these measured
    /// transforms, so it follows the sway instead of staying at one fixed point.
    /// </summary>
    private static bool CalculateAvatarFrameTransforms(
        string atlasPath,
        string prefix,
        Vector2 fallbackCenter,
        float fallbackDiameter,
        out GardenAvatarFrameTransform[] birthFrames,
        out GardenAvatarFrameTransform[] idleFrames,
        out GardenAvatarFrameTransform[] deathFrames)
    {
        birthFrames = null;
        idleFrames = null;
        deathFrames = null;

        string absolutePath = System.IO.Path.GetFullPath(atlasPath);
        if (!System.IO.File.Exists(absolutePath))
        {
            Debug.LogError("Avatar tracking: atlas file does not exist: " + absolutePath);
            return false;
        }

        Texture2D source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!source.LoadImage(System.IO.File.ReadAllBytes(absolutePath), false))
            {
                Debug.LogError("Avatar tracking: could not read atlas PNG: " + atlasPath);
                return false;
            }

            int atlasWidth = Columns * FrameSize;
            int atlasHeight = Rows * FrameSize;
            if (source.width != atlasWidth || source.height != atlasHeight)
            {
                Debug.LogError(
                    $"Avatar tracking: unexpected atlas size for {prefix}: " +
                    $"{source.width}x{source.height}; expected {atlasWidth}x{atlasHeight}."
                );
                return false;
            }

            Color32[] pixels = source.GetPixels32();

            birthFrames = CalculateAvatarFrameRow(
                pixels, atlasWidth, 0, prefix, "Birth", fallbackCenter, fallbackDiameter
            );
            idleFrames = CalculateAvatarFrameRow(
                pixels, atlasWidth, 1, prefix, "Idle", fallbackCenter, fallbackDiameter
            );
            deathFrames = CalculateAvatarFrameRow(
                pixels, atlasWidth, 2, prefix, "Death", fallbackCenter, fallbackDiameter
            );

            int birthVisible = CountVisibleAvatarFrames(birthFrames);
            int idleVisible = CountVisibleAvatarFrames(idleFrames);
            int deathVisible = CountVisibleAvatarFrames(deathFrames);

            Debug.Log(
                $"Live Garden: avatar tracking measured for {prefix} | " +
                $"Birth={birthVisible}/{Columns} | Idle={idleVisible}/{Columns} | " +
                $"Death={deathVisible}/{Columns}. Per-frame centers, tilt and size are stored."
            );

            return birthFrames != null && idleFrames != null && deathFrames != null;
        }
        finally
        {
            Object.DestroyImmediate(source);
        }
    }

    private static GardenAvatarFrameTransform[] CalculateAvatarFrameRow(
        Color32[] atlasPixels,
        int atlasWidth,
        int animationRow,
        string prefix,
        string phaseName,
        Vector2 fallbackCenter,
        float fallbackDiameter)
    {
        GardenAvatarFrameTransform[] result =
            new GardenAvatarFrameTransform[Columns];

        // Sprite Editor coordinates use bottom-left origin. Birth is the top
        // row in the PNG, Idle is the middle row, Death is the bottom row.
        int frameBaseY = (Rows - 1 - animationRow) * FrameSize;

        for (int column = 0; column < Columns; column++)
        {
            float avatarDiameterFitFactor =
                string.Equals(prefix, "Cacto", System.StringComparison.OrdinalIgnoreCase)
                    ? 1.08f  // Preserve the current cactus avatar size.
                    : 0.98f; // Slightly enlarge rose and sunflower avatars only.

            if (TryDetectAvatarFrame(
                atlasPixels,
                atlasWidth,
                frameBaseY,
                column,
                avatarDiameterFitFactor,
                out GardenAvatarFrameTransform transform))
            {
                result[column] = transform;
            }
            else
            {
                // Some birth/death frames intentionally have no profile holder.
                // In those frames the photo must disappear instead of floating
                // over the sprout or the empty soil.
                result[column] = new GardenAvatarFrameTransform(
                    fallbackCenter,
                    0f,
                    fallbackDiameter,
                    false
                );

                Debug.Log(
                    $"Live Garden: no profile holder in {prefix} {phaseName} frame {column + 1}; avatar hidden for this frame."
                );
            }
        }

        return result;
    }

    private static int CountVisibleAvatarFrames(GardenAvatarFrameTransform[] frames)
    {
        if (frames == null)
            return 0;

        int count = 0;
        for (int i = 0; i < frames.Length; i++)
        {
            if (frames[i].visible)
                count++;
        }

        return count;
    }

    private struct AvatarPixelComponent
    {
        public int area;
        public int minX;
        public int minY;
        public int maxX;
        public int maxY;

        public int Width => maxX - minX + 1;
        public int Height => maxY - minY + 1;
        public float CenterX => (minX + maxX + 1) * 0.5f;
        public float CenterY => (minY + maxY + 1) * 0.5f;
    }

    private static bool TryDetectAvatarFrame(
        Color32[] atlasPixels,
        int atlasWidth,
        int frameBaseY,
        int column,
        float avatarDiameterFitFactor,
        out GardenAvatarFrameTransform transform)
    {
        transform = default(GardenAvatarFrameTransform);

        const int searchMinX = 30;
        const int searchMaxX = 225;
        const int searchMinY = 25;
        const int searchMaxY = 190;

        bool[] visited = new bool[FrameSize * FrameSize];
        int[] queue = new int[FrameSize * FrameSize];

        bool foundDisk = false;
        AvatarPixelComponent bestDisk = default(AvatarPixelComponent);

        // Find the connected neutral-gray disk inside the avatar holder.
        for (int y = searchMinY; y <= searchMaxY; y++)
        {
            for (int x = searchMinX; x <= searchMaxX; x++)
            {
                int localIndex = y * FrameSize + x;
                if (visited[localIndex])
                    continue;

                Color32 pixel = GetFramePixel(
                    atlasPixels, atlasWidth, frameBaseY, column, x, y
                );

                if (!IsAvatarDiskPixel(pixel))
                {
                    visited[localIndex] = true;
                    continue;
                }

                AvatarPixelComponent component = FloodFillAvatarComponent(
                    atlasPixels,
                    atlasWidth,
                    frameBaseY,
                    column,
                    x,
                    y,
                    searchMinX,
                    searchMaxX,
                    searchMinY,
                    searchMaxY,
                    IsAvatarDiskPixel,
                    visited,
                    queue
                );

                if (component.area < 900 || component.area > 5000)
                    continue;

                if (component.Width < 45 || component.Width > 85 ||
                    component.Height < 45 || component.Height > 85)
                    continue;

                if (component.CenterX < 65f || component.CenterX > 195f ||
                    component.CenterY < 40f || component.CenterY > 175f)
                    continue;

                if (!foundDisk || component.area > bestDisk.area)
                {
                    bestDisk = component;
                    foundDisk = true;
                }
            }
        }

        if (!foundDisk)
            return false;

        float avatarAngle = CalculateAvatarTilt(
            atlasPixels,
            atlasWidth,
            frameBaseY,
            column,
            bestDisk
        );

        float avatarCenterX = bestDisk.CenterX;
        float avatarCenterY = bestDisk.CenterY;

        Vector2 centerNormalized = new Vector2(
            Mathf.Clamp01(avatarCenterX / FrameSize),
            Mathf.Clamp01(1f - avatarCenterY / FrameSize)
        );

        // Fit the photo inside the dark inner holder, leaving a small border
        // visible. This also lets the photo shrink naturally in birth frames.
        float diameterNormalized =
            Mathf.Min(bestDisk.Width, bestDisk.Height) * avatarDiameterFitFactor / FrameSize;
        diameterNormalized = Mathf.Clamp(diameterNormalized, 0.08f, 0.4f);

        transform = new GardenAvatarFrameTransform(
            centerNormalized,
            avatarAngle,
            diameterNormalized,
            true
        );

        return true;
    }

    private delegate bool AvatarPixelTest(Color32 pixel);

    private static AvatarPixelComponent FloodFillAvatarComponent(
        Color32[] atlasPixels,
        int atlasWidth,
        int frameBaseY,
        int column,
        int startX,
        int startY,
        int minX,
        int maxX,
        int minY,
        int maxY,
        AvatarPixelTest pixelTest,
        bool[] visited,
        int[] queue)
    {
        int head = 0;
        int tail = 0;
        int startIndex = startY * FrameSize + startX;

        visited[startIndex] = true;
        queue[tail++] = startIndex;

        AvatarPixelComponent component = new AvatarPixelComponent
        {
            area = 0,
            minX = startX,
            maxX = startX,
            minY = startY,
            maxY = startY
        };

        while (head < tail)
        {
            int index = queue[head++];
            int x = index % FrameSize;
            int y = index / FrameSize;

            component.area++;
            if (x < component.minX) component.minX = x;
            if (x > component.maxX) component.maxX = x;
            if (y < component.minY) component.minY = y;
            if (y > component.maxY) component.maxY = y;

            for (int dy = -1; dy <= 1; dy++)
            {
                int nextY = y + dy;
                if (nextY < minY || nextY > maxY)
                    continue;

                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0)
                        continue;

                    int nextX = x + dx;
                    if (nextX < minX || nextX > maxX)
                        continue;

                    int nextIndex = nextY * FrameSize + nextX;
                    if (visited[nextIndex])
                        continue;

                    visited[nextIndex] = true;

                    Color32 pixel = GetFramePixel(
                        atlasPixels,
                        atlasWidth,
                        frameBaseY,
                        column,
                        nextX,
                        nextY
                    );

                    if (!pixelTest(pixel))
                        continue;

                    queue[tail++] = nextIndex;
                }
            }
        }

        return component;
    }

    private static float CalculateAvatarTilt(
        Color32[] atlasPixels,
        int atlasWidth,
        int frameBaseY,
        int column,
        AvatarPixelComponent disk)
    {
        int minX = Mathf.Max(0, Mathf.FloorToInt(disk.CenterX - 38f));
        int maxX = Mathf.Min(FrameSize - 1, Mathf.CeilToInt(disk.CenterX + 38f));
        int minY = Mathf.Max(0, Mathf.FloorToInt(disk.CenterY - 38f));
        int maxY = Mathf.Min(FrameSize - 1, Mathf.CeilToInt(disk.CenterY + 38f));

        bool[] visited = new bool[FrameSize * FrameSize];
        int[] queue = new int[FrameSize * FrameSize];

        bool foundHead = false;
        bool foundBody = false;
        AvatarPixelComponent head = default(AvatarPixelComponent);
        AvatarPixelComponent body = default(AvatarPixelComponent);

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                int localIndex = y * FrameSize + x;
                if (visited[localIndex])
                    continue;

                Color32 pixel = GetFramePixel(
                    atlasPixels, atlasWidth, frameBaseY, column, x, y
                );

                if (!IsAvatarWhitePixel(pixel))
                {
                    visited[localIndex] = true;
                    continue;
                }

                AvatarPixelComponent component = FloodFillAvatarComponent(
                    atlasPixels,
                    atlasWidth,
                    frameBaseY,
                    column,
                    x,
                    y,
                    minX,
                    maxX,
                    minY,
                    maxY,
                    IsAvatarWhitePixel,
                    visited,
                    queue
                );

                if (component.area > 250 &&
                    component.Width >= 30 && component.Width <= 60 &&
                    component.Height >= 12 && component.Height <= 30)
                {
                    if (!foundBody || component.area > body.area)
                    {
                        body = component;
                        foundBody = true;
                    }
                }

                if (component.area > 100 &&
                    component.Width >= 15 && component.Width <= 30 &&
                    component.Height >= 15 && component.Height <= 30)
                {
                    if (!foundHead || component.area > head.area)
                    {
                        head = component;
                        foundHead = true;
                    }
                }
            }
        }

        if (!foundHead || !foundBody)
            return 0f;

        // The silhouette's head-to-shoulder axis gives the small tilt encoded
        // in each rendered sway pose. Convert it to Unity's local Z rotation.
        float dx = body.CenterX - head.CenterX;
        float dy = body.CenterY - head.CenterY;

        float angle = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
        if (Mathf.Abs(angle) < 3f)
            angle = 0f;

        return Mathf.Clamp(angle, -25f, 25f);
    }

    private static Color32 GetFramePixel(
        Color32[] atlasPixels,
        int atlasWidth,
        int frameBaseY,
        int column,
        int x,
        int yTopDown)
    {
        int yBottomUp = FrameSize - 1 - yTopDown;
        int atlasX = column * FrameSize + x;
        int atlasY = frameBaseY + yBottomUp;
        return atlasPixels[atlasY * atlasWidth + atlasX];
    }

    private static bool IsAvatarDiskPixel(Color32 pixel)
    {
        if (pixel.a < 80)
            return false;

        int maximum = Mathf.Max(pixel.r, Mathf.Max(pixel.g, pixel.b));
        int minimum = Mathf.Min(pixel.r, Mathf.Min(pixel.g, pixel.b));
        int difference = maximum - minimum;

        // Equivalent to a low-saturation gray in the expected dark range.
        return maximum > 35 &&
               maximum < 175 &&
               difference * 255 <= maximum * 95;
    }

    private static bool IsAvatarWhitePixel(Color32 pixel)
    {
        if (pixel.a < 120)
            return false;

        int maximum = Mathf.Max(pixel.r, Mathf.Max(pixel.g, pixel.b));
        int minimum = Mathf.Min(pixel.r, Mathf.Min(pixel.g, pixel.b));
        int difference = maximum - minimum;

        return maximum > 195 &&
               difference * 255 <= maximum * 60;
    }

    private static bool IsSoilPixel(Color32 pixel)
    {
        if (pixel.a < 64)
            return false;

        // Warm brown/orange soil colours. The search is restricted to the
        // bottom 56 pixels, keeping stems, leaves and petals out of the anchor.
        return pixel.r > 55 &&
               pixel.r < 235 &&
               pixel.g < 185 &&
               pixel.r > pixel.g * 1.12f &&
               pixel.g > pixel.b * 1.08f;
    }

    private static GardenPlantAnimationSet CreateOrLoadAnimationSet(string prefix)
    {
        EnsureFolder("Assets/AIPoweredLiveGaming/Runtime/Environment/LiveGarden/Generated");
        string path = "Assets/AIPoweredLiveGaming/Runtime/Environment/LiveGarden/Generated/" + prefix + "_AnimationSet.asset";
        GardenPlantAnimationSet set = AssetDatabase.LoadAssetAtPath<GardenPlantAnimationSet>(path);

        if (set == null)
        {
            set = ScriptableObject.CreateInstance<GardenPlantAnimationSet>();
            AssetDatabase.CreateAsset(set, path);
        }

        return set;
    }

    private static GardenPlant CreateOrLoadPlantPrefab()
    {
        EnsureFolder("Assets/AIPoweredLiveGaming/Runtime/Environment/LiveGarden/Generated");
        const string prefabPath = "Assets/AIPoweredLiveGaming/Runtime/Environment/LiveGarden/Generated/GardenPlant.prefab";

        GardenPlant existing = AssetDatabase.LoadAssetAtPath<GardenPlant>(prefabPath);
        if (existing != null)
            return existing;

        GameObject root = new GameObject("GardenPlant", typeof(RectTransform));
        RectTransform rootRect = root.GetComponent<RectTransform>();
        rootRect.anchorMin = new Vector2(0.5f, 0.5f);
        rootRect.anchorMax = new Vector2(0.5f, 0.5f);
        rootRect.pivot = new Vector2(0.5f, 0f);
        rootRect.sizeDelta = new Vector2(96f, 96f);

        GameObject imageObject = new GameObject(
            "PlantImage",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );
        imageObject.transform.SetParent(root.transform, false);

        RectTransform imageRect = imageObject.GetComponent<RectTransform>();
        imageRect.anchorMin = Vector2.zero;
        imageRect.anchorMax = Vector2.one;
        imageRect.pivot = new Vector2(0.5f, 0.5f);
        imageRect.offsetMin = Vector2.zero;
        imageRect.offsetMax = Vector2.zero;

        Image image = imageObject.GetComponent<Image>();
        image.preserveAspect = true;
        image.raycastTarget = false;
        image.color = Color.white;

        GardenPlantAnimator animator = root.AddComponent<GardenPlantAnimator>();
        SerializedObject animatorObject = new SerializedObject(animator);
        animatorObject.FindProperty("plantImage").objectReferenceValue = image;
        animatorObject.ApplyModifiedPropertiesWithoutUndo();

        GardenPlant plant = root.AddComponent<GardenPlant>();
        SerializedObject plantObject = new SerializedObject(plant);
        plantObject.FindProperty("animator").objectReferenceValue = animator;
        plantObject.ApplyModifiedPropertiesWithoutUndo();

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);

        return saved != null ? saved.GetComponent<GardenPlant>() : null;
    }

    private static void AssignToOpenSceneManagers(
        GardenPlantAnimationSet rose,
        GardenPlantAnimationSet sunflower,
        GardenPlantAnimationSet cactus,
        GardenPlant prefab)
    {
        LiveGardenManager[] managers = Resources.FindObjectsOfTypeAll<LiveGardenManager>();
        int assigned = 0;

        foreach (LiveGardenManager manager in managers)
        {
            if (manager == null || !manager.gameObject.scene.IsValid())
                continue;

            SerializedObject serialized = new SerializedObject(manager);
            serialized.FindProperty("roseSet").objectReferenceValue = rose;
            serialized.FindProperty("sunflowerSet").objectReferenceValue = sunflower;
            serialized.FindProperty("cactusSet").objectReferenceValue = cactus;
            serialized.FindProperty("plantPrefab").objectReferenceValue = prefab;
            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(manager);
            assigned++;
        }

        if (assigned > 0)
            Debug.Log("Live Garden: assigned animation sets and prefab to " + assigned + " scene manager(s). Garden Area still needs to be assigned.");
    }

    private static string FindAssetPath(string fileName)
    {
        string[] guids = AssetDatabase.FindAssets(
            System.IO.Path.GetFileNameWithoutExtension(fileName) + " t:Texture2D"
        );

        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (System.IO.Path.GetFileName(path).Equals(fileName, System.StringComparison.OrdinalIgnoreCase))
                return path;
        }

        return null;
    }

    private static void EnsureFolder(string folderPath)
    {
        string[] parts = folderPath.Split('/');
        string current = parts[0];

        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[i]);
            current = next;
        }
    }
}
#endif

}
