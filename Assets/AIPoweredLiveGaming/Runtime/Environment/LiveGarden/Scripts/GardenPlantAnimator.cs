namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class GardenPlantAnimator : MonoBehaviour
{
    [Header("Prefab reference")]
    [SerializeField] private Image plantImage;

    [Header("Playback")]
    [SerializeField, Min(0.02f)] private float birthSecondsPerFrame = 0.12f;
    [SerializeField, Min(0.02f)] private float idleSecondsPerFrame = 0.18f;
    [SerializeField, Min(0.02f)] private float deathSecondsPerFrame = 0.14f;

    private GardenPlantAnimationSet currentSet;
    private Coroutine playbackRoutine;
    private Vector2 visualSize = new Vector2(96f, 96f);

    private RectTransform plantImageRect;
    private Vector2 plantImageRestPosition;

    private RectTransform avatarMaskRect;
    private Image avatarMaskImage;
    private Mask avatarMask;
    private Image avatarImage;

    private static Sprite circleMaskSprite;

    private enum AnimationPhase
    {
        None,
        Birth,
        Idle,
        Death
    }

    private AnimationPhase currentPhase;
    private int currentFrameIndex = -1;

    private void Awake()
    {
        RemoveLegacyStaticSoilLayer();
        ResolvePlantImage();
    }

    private void ResolvePlantImage()
    {
        if (plantImage == null)
            plantImage = GetComponentInChildren<Image>(true);

        if (plantImage != null)
        {
            plantImage.preserveAspect = true;
            plantImage.raycastTarget = false;
            plantImageRect = plantImage.rectTransform;
            plantImageRestPosition = plantImageRect.anchoredPosition;
        }
        else
        {
            Debug.LogError("GardenPlantAnimator: Plant Image is missing on the prefab.", this);
        }
    }

    private void RemoveLegacyStaticSoilLayer()
    {
        // Compatibility cleanup for instances created with the previous split-soil implementation.
        Transform legacySoil = transform.Find("StaticSoilBase");
        if (legacySoil != null)
            Destroy(legacySoil.gameObject);
    }

    public void Initialize(
        GardenPlantAnimationSet animationSet,
        Vector2 size,
        Sprite avatarSprite)
    {
        visualSize = size;
        SetAnimationSet(animationSet);
        SetAvatarSprite(avatarSprite);
        PlayBirth();
    }

    public void SetAnimationSet(GardenPlantAnimationSet animationSet)
    {
        currentSet = animationSet;

        // Scale the complete plant hierarchy, including the profile avatar.
        // The root pivot is at the bottom centre, so the plant grows upward.
        float displayScale = currentSet != null
            ? Mathf.Clamp(currentSet.displayScale, 1f, 2f)
            : 1f;
        transform.localScale = Vector3.one * displayScale;

        ResetPlantImageOffset();
        ConfigureAvatarMask();
    }

    public void SetAvatarSprite(Sprite sprite)
    {
        if (sprite == null)
            return;

        if (plantImage == null)
            ResolvePlantImage();

        if (plantImage == null)
            return;

        EnsureAvatarOverlay();
        if (avatarImage == null)
            return;

        ConfigureAvatarMask();
        avatarImage.sprite = sprite;
        avatarImage.enabled = true;
        avatarImage.preserveAspect = true;
        avatarImage.color = Color.white;

        // The image may finish downloading between animation frames.
        // Reapply the current frame's measured position and angle immediately.
        ApplyAvatarFrameTransform(currentPhase, currentFrameIndex);
    }

    public void PlayBirth()
    {
        currentPhase = AnimationPhase.Birth;
        currentFrameIndex = -1;
        ResetPlantImageOffset();
        ApplyAvatarFrameTransform(AnimationPhase.Birth, -1);

        if (currentSet == null)
        {
            PlayIdleLoop();
            return;
        }

        StartFrameAnimation(
            currentSet.birthFrames,
            false,
            birthSecondsPerFrame,
            PlayIdleLoop,
            AnimationPhase.Birth
        );
    }

    public void PlayIdleLoop()
    {
        currentPhase = AnimationPhase.Idle;
        currentFrameIndex = -1;

        if (currentSet == null)
        {
            ResetPlantImageOffset();
            return;
        }

        if (currentSet.idleFrames == null || currentSet.idleFrames.Length == 0)
        {
            ResetPlantImageOffset();
            return;
        }

        StartFrameAnimation(
            currentSet.idleFrames,
            true,
            idleSecondsPerFrame,
            null,
            AnimationPhase.Idle,
            currentSet.idleFrameOffsetsNormalized
        );
    }

    public void PlayDeath(Action onCompleted)
    {
        currentPhase = AnimationPhase.Death;
        currentFrameIndex = -1;
        ResetPlantImageOffset();

        if (currentSet == null || currentSet.deathFrames == null || currentSet.deathFrames.Length == 0)
        {
            onCompleted?.Invoke();
            return;
        }

        StartFrameAnimation(
            currentSet.deathFrames,
            false,
            deathSecondsPerFrame,
            onCompleted,
            AnimationPhase.Death
        );
    }

    public void CancelCurrentAnimationAndResumeIdle()
    {
        StopCurrentAnimation();
        PlayIdleLoop();
    }

    private void SetAvatarOverlayVisible(bool visible)
    {
        if (avatarMaskRect != null)
            avatarMaskRect.gameObject.SetActive(visible && avatarImage != null && avatarImage.sprite != null);
    }

    private void StartFrameAnimation(
        Sprite[] frames,
        bool loop,
        float secondsPerFrame,
        Action onCompleted,
        AnimationPhase phase,
        Vector2[] frameOffsetsNormalized = null)
    {
        StopCurrentAnimation();

        if (plantImage == null)
            ResolvePlantImage();

        if (plantImage == null)
        {
            onCompleted?.Invoke();
            return;
        }

        if (frames == null || frames.Length == 0)
        {
            onCompleted?.Invoke();
            return;
        }

        playbackRoutine = StartCoroutine(
            AnimateFrames(
                frames,
                loop,
                secondsPerFrame,
                onCompleted,
                phase,
                frameOffsetsNormalized
            )
        );
    }

    private IEnumerator AnimateFrames(
        Sprite[] frames,
        bool loop,
        float secondsPerFrame,
        Action onCompleted,
        AnimationPhase phase,
        Vector2[] frameOffsetsNormalized)
    {
        do
        {
            for (int i = 0; i < frames.Length; i++)
            {
                currentPhase = phase;
                currentFrameIndex = i;

                if (frames[i] != null)
                    plantImage.sprite = frames[i];

                ApplyFrameOffset(offsetsNormalized: frameOffsetsNormalized, frameIndex: i);

                yield return new WaitForSecondsRealtime(
                    Mathf.Max(0.02f, secondsPerFrame)
                );
            }
        }
        while (loop);

        playbackRoutine = null;
        onCompleted?.Invoke();
    }

    /// <summary>
    /// Moves the complete sprite as one connected image. The Editor importer
    /// measures the soil mound in each idle frame and calculates the offset
    /// needed to keep that mound planted at the same world position.
    /// The stem, leaves, flower and avatar therefore move together with the soil.
    /// </summary>
    private void ApplyFrameOffset(Vector2[] offsetsNormalized, int frameIndex)
    {
        if (plantImageRect == null)
        {
            if (plantImage == null)
                ResolvePlantImage();

            if (plantImage == null)
                return;
        }

        Vector2 offset = Vector2.zero;
        if (offsetsNormalized != null &&
            frameIndex >= 0 &&
            frameIndex < offsetsNormalized.Length)
        {
            offset = offsetsNormalized[frameIndex];
        }

        Vector2 pixelOffset = new Vector2(
            offset.x * visualSize.x,
            offset.y * visualSize.y
        );

        plantImageRect.anchoredPosition = plantImageRestPosition + pixelOffset;

        // The flower artwork is a sequence of pre-rendered poses, not a
        // rotated Transform. Track the avatar holder independently in each
        // pose so the profile photo follows the moving centre and tilt.
        ApplyAvatarFrameTransform(currentPhase, frameIndex);
    }

    private void ResetPlantImageOffset()
    {
        if (plantImageRect == null)
        {
            if (plantImage == null)
                ResolvePlantImage();
            else
                plantImageRect = plantImage.rectTransform;
        }

        if (plantImageRect != null)
            plantImageRect.anchoredPosition = plantImageRestPosition;
    }

    private void StopCurrentAnimation()
    {
        if (playbackRoutine == null)
            return;

        StopCoroutine(playbackRoutine);
        playbackRoutine = null;
    }

    private void ConfigureAvatarMask()
    {
        if (currentSet == null || avatarMaskRect == null && avatarImage == null)
            return;

        EnsureAvatarOverlay();
        if (avatarMaskRect == null)
            return;

        ApplyAvatarMaskGeometry(
            currentSet.avatarCenterNormalized,
            0f,
            currentSet.avatarDiameterNormalized
        );
    }

    private void ApplyAvatarFrameTransform(AnimationPhase phase, int frameIndex)
    {
        if (currentSet == null || avatarMaskRect == null)
            return;

        GardenAvatarFrameTransform[] frameTransforms = GetAvatarFrameTransforms(phase);

        // Backward compatibility: old ScriptableObject assets do not contain
        // per-frame measurements until the atlas setup menu is run again.
        if (!currentSet.hasPerFrameAvatarTransforms ||
            frameTransforms == null ||
            frameIndex < 0 ||
            frameIndex >= frameTransforms.Length)
        {
            ApplyAvatarMaskGeometry(
                currentSet.avatarCenterNormalized,
                0f,
                currentSet.avatarDiameterNormalized
            );

            SetAvatarOverlayVisible(phase != AnimationPhase.Birth);
            return;
        }

        GardenAvatarFrameTransform frame = frameTransforms[frameIndex];

        ApplyAvatarMaskGeometry(
            frame.centerNormalized,
            frame.rotationDegrees,
            frame.diameterNormalized > 0f
                ? frame.diameterNormalized
                : currentSet.avatarDiameterNormalized
        );

        SetAvatarOverlayVisible(frame.visible);
    }

    private GardenAvatarFrameTransform[] GetAvatarFrameTransforms(AnimationPhase phase)
    {
        if (currentSet == null)
            return null;

        switch (phase)
        {
            case AnimationPhase.Birth:
                return currentSet.birthAvatarFrames;

            case AnimationPhase.Idle:
                return currentSet.idleAvatarFrames;

            case AnimationPhase.Death:
                return currentSet.deathAvatarFrames;

            default:
                return null;
        }
    }

    private void ApplyAvatarMaskGeometry(
        Vector2 centerNormalized,
        float rotationDegrees,
        float diameterNormalized)
    {
        if (avatarMaskRect == null)
            return;

        centerNormalized.x = Mathf.Clamp01(centerNormalized.x);
        centerNormalized.y = Mathf.Clamp01(centerNormalized.y);

        avatarMaskRect.anchorMin = centerNormalized;
        avatarMaskRect.anchorMax = centerNormalized;
        avatarMaskRect.pivot = new Vector2(0.5f, 0.5f);
        avatarMaskRect.anchoredPosition = Vector2.zero;
        avatarMaskRect.localRotation = Quaternion.Euler(0f, 0f, rotationDegrees);

        float diameter = Mathf.Clamp(diameterNormalized, 0.08f, 0.4f);
        avatarMaskRect.sizeDelta = visualSize * diameter;
    }

    private void EnsureAvatarOverlay()
    {
        if (avatarImage != null || plantImage == null)
            return;

        GameObject maskObject = new GameObject(
            "ProfileAvatarMask",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(Mask)
        );

        maskObject.transform.SetParent(plantImage.rectTransform, false);

        avatarMaskRect = maskObject.GetComponent<RectTransform>();
        avatarMaskImage = maskObject.GetComponent<Image>();
        avatarMask = maskObject.GetComponent<Mask>();

        avatarMaskRect.localScale = Vector3.one;
        avatarMaskRect.localRotation = Quaternion.identity;
        avatarMaskImage.sprite = GetCircleMaskSprite();
        avatarMaskImage.type = Image.Type.Simple;
        avatarMaskImage.color = Color.white;
        avatarMaskImage.raycastTarget = false;
        avatarMask.showMaskGraphic = false;

        GameObject avatarObject = new GameObject(
            "ProfileAvatar",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );

        avatarObject.transform.SetParent(maskObject.transform, false);

        RectTransform avatarRect = avatarObject.GetComponent<RectTransform>();
        avatarRect.anchorMin = Vector2.zero;
        avatarRect.anchorMax = Vector2.one;
        avatarRect.offsetMin = Vector2.zero;
        avatarRect.offsetMax = Vector2.zero;
        avatarRect.localScale = Vector3.one;

        avatarImage = avatarObject.GetComponent<Image>();
        avatarImage.preserveAspect = true;
        avatarImage.raycastTarget = false;
        avatarImage.enabled = false;
    }

    private static Sprite GetCircleMaskSprite()
    {
        if (circleMaskSprite != null)
            return circleMaskSprite;

        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = "LiveGarden_RuntimeCircleMask";
        texture.hideFlags = HideFlags.HideAndDontSave;

        Color32[] pixels = new Color32[size * size];
        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.47f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), center);
                float alpha = Mathf.Clamp01(radius + 0.75f - distance);
                byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);

        circleMaskSprite = Sprite.Create(
            texture,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            size
        );
        circleMaskSprite.name = "LiveGarden_RuntimeCircleMask";
        circleMaskSprite.hideFlags = HideFlags.HideAndDontSave;

        return circleMaskSprite;
    }
}

}
