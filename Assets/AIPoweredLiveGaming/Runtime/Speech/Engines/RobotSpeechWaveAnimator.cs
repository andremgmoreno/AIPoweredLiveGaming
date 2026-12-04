namespace AIPoweredLiveGaming
{
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Animates the Tandus and Toy speech-wave UI effects while their real
/// AudioSources are playing.
///
/// The source PNGs stay as single, unsliced atlas textures. At runtime this
/// component creates temporary Sprite objects from three horizontal Rects
/// (left, middle, right) in each atlas. No Sprite Editor slicing is required.
///
/// Scene setup: one Image for Tandus and two Images for Toy. The Toy left
/// Image is mirrored horizontally. This component is visual-only and does
/// not modify speech, robot movement, or the Live Garden.
/// </summary>
[DisallowMultipleComponent]
public sealed class RobotSpeechWaveAnimator : MonoBehaviour
{
    // 1 wave -> 2 waves -> 3 waves -> 2 waves -> repeat.
    private static readonly int[] PulseSequence = { 0, 1, 2, 1 };

    [Header("Audio source status")]
    [Tooltip("Optional. If empty, RobotVoiceManager is found automatically.")]
    [SerializeField] private RobotVoiceManager voiceManager;

    [Header("Tandus - one upward blue Image")]
    [SerializeField] private Image tandusWaveImage;
    [Tooltip("Drag the complete Tandus_SpeechWaves_Spritesheet PNG here. Keep it as one texture; do not slice it in Sprite Editor.")]
    [SerializeField] private Texture2D tandusAtlas;

    [Header("Toy - two mirrored orange Images")]
    [Tooltip("Place this Image to the LEFT of Toy. The component mirrors it horizontally.")]
    [SerializeField] private Image toyLeftWaveImage;
    [Tooltip("Place this Image to the RIGHT of Toy. It keeps the original orientation.")]
    [SerializeField] private Image toyRightWaveImage;
    [Tooltip("Drag the complete Toy_SpeechWaves_RightOnly_Spritesheet PNG here. Keep it as one texture; do not slice it in Sprite Editor.")]
    [SerializeField] private Texture2D toyAtlas;

    [Header("Atlas frame layout")]
    [Tooltip("Both supplied PNGs contain three equally sized frames arranged horizontally.")]
    [SerializeField, Min(1)] private int atlasColumns = 3;
    [Tooltip("The supplied atlases contain one row. Leave this at 0.")]
    [SerializeField, Min(0)] private int atlasRowFromBottom = 0;
    [Tooltip("Pixels per unit used only for the temporary runtime Sprites. UI Image size remains controlled by its RectTransform.")]
    [SerializeField, Min(1f)] private float runtimeSpritePixelsPerUnit = 100f;

    [Header("Animation")]
    [Tooltip("Seconds between visual states. Sequence: 1 -> 2 -> 3 -> 2.")]
    [SerializeField, Min(0.03f)] private float frameDuration = 0.14f;

    private readonly Sprite[] tandusFrames = new Sprite[3];
    private readonly Sprite[] toyFrames = new Sprite[3];

    private bool tandusWasSpeaking;
    private int tandusSequenceStep;
    private float tandusFrameTimer;

    private bool toyWasSpeaking;
    private int toySequenceStep;
    private float toyFrameTimer;

    private float nextVoiceManagerLookupTime;
    private bool setupWarningsLogged;
    private bool atlasesReady;

    private void Awake()
    {
        ResolveVoiceManager();
        ConfigureImage(tandusWaveImage);
        ConfigureImage(toyLeftWaveImage);
        ConfigureImage(toyRightWaveImage);
        ApplyToyMirroring();

        atlasesReady =
            CreateFramesFromAtlas(tandusAtlas, "Tandus", tandusFrames) &&
            CreateFramesFromAtlas(toyAtlas, "Toy", toyFrames);

        HideAndResetAll();
        ValidateSetup();
    }

    private void OnEnable()
    {
        HideAndResetAll();
    }

    private void OnDisable()
    {
        HideAndResetAll();
    }

    private void OnValidate()
    {
        if (frameDuration < 0.03f)
            frameDuration = 0.03f;

        if (atlasColumns < 1)
            atlasColumns = 1;

        if (atlasRowFromBottom < 0)
            atlasRowFromBottom = 0;

        if (runtimeSpritePixelsPerUnit < 1f)
            runtimeSpritePixelsPerUnit = 1f;

        // Only flips the existing left-side Toy Image. No objects are created.
        ApplyToyMirroring();
    }

    private void Update()
    {
        if (voiceManager == null && Time.unscaledTime >= nextVoiceManagerLookupTime)
        {
            ResolveVoiceManager();
            nextVoiceManagerLookupTime = Time.unscaledTime + 1f;
        }

        if (!atlasesReady)
        {
            SetAllImagesVisible(false);
            return;
        }

        bool tandusSpeaking = voiceManager != null && voiceManager.IsTandusSpeaking;
        bool toySpeaking = voiceManager != null && voiceManager.IsToySpeaking;
        float deltaTime = Time.unscaledDeltaTime;

        UpdateTandus(tandusSpeaking, deltaTime);
        UpdateToy(toySpeaking, deltaTime);
    }

    private bool CreateFramesFromAtlas(Texture2D atlas, string label, Sprite[] destination)
    {
        if (atlas == null)
        {
            Debug.LogWarning($"RobotSpeechWaveAnimator: {label} atlas PNG is not assigned.", this);
            return false;
        }

        if (!atlas.isReadable)
        {
            Debug.LogError(
                $"RobotSpeechWaveAnimator: {label} atlas '{atlas.name}' is not readable. " +
                "In the PNG Import Settings, enable Read/Write and click Apply.",
                atlas
            );
            return false;
        }

        if (atlasColumns != 3)
        {
            Debug.LogError(
                $"RobotSpeechWaveAnimator: {label} atlas expects exactly 3 horizontal frames; " +
                $"Atlas Columns is currently {atlasColumns}.",
                this
            );
            return false;
        }

        if (atlas.width % atlasColumns != 0)
        {
            Debug.LogError(
                $"RobotSpeechWaveAnimator: {label} atlas width {atlas.width} is not divisible by {atlasColumns}. " +
                "Check that Max Size preserves the original 2172x724 dimensions.",
                atlas
            );
            return false;
        }

        int frameWidth = atlas.width / atlasColumns;
        int frameHeight = atlas.height;

        if (frameWidth != frameHeight)
        {
            Debug.LogError(
                $"RobotSpeechWaveAnimator: {label} atlas has unexpected frame dimensions " +
                $"{frameWidth}x{frameHeight}. Expected three square frames in one horizontal row " +
                "(the supplied PNG is 2172x724, with cells of 724x724).",
                atlas
            );
            return false;
        }

        if (atlasRowFromBottom != 0)
        {
            Debug.LogError(
                "RobotSpeechWaveAnimator: the supplied voice-wave atlas has only one row. " +
                "Set Atlas Row From Bottom to 0.",
                this
            );
            return false;
        }

        for (int i = 0; i < destination.Length; i++)
        {
            Rect frameRect = new Rect(
                i * frameWidth,
                0,
                frameWidth,
                frameHeight
            );

            destination[i] = Sprite.Create(
                atlas,
                frameRect,
                new Vector2(0.5f, 0.5f),
                runtimeSpritePixelsPerUnit,
                0,
                SpriteMeshType.FullRect
            );

            if (destination[i] == null)
            {
                Debug.LogError($"RobotSpeechWaveAnimator: could not create {label} frame {i + 1} from atlas coordinates.", this);
                DestroyRuntimeFrames(destination);
                return false;
            }

            destination[i].name = $"{label}_SpeechWave_RuntimeFrame_{i + 1}";
        }

        Debug.Log(
            $"RobotSpeechWaveAnimator: {label} atlas ready ({atlas.width}x{atlas.height}); " +
            $"frames cropped by position into {frameWidth}x{frameHeight} regions.",
            this
        );

        return true;
    }

    private void UpdateTandus(bool speaking, float deltaTime)
    {
        if (tandusWaveImage == null || !HasThreeFrames(tandusFrames))
        {
            if (tandusWaveImage != null)
                tandusWaveImage.enabled = false;
            tandusWasSpeaking = false;
            return;
        }

        if (!speaking)
        {
            tandusWasSpeaking = false;
            tandusSequenceStep = 0;
            tandusFrameTimer = 0f;
            tandusWaveImage.sprite = tandusFrames[0];
            tandusWaveImage.enabled = false;
            return;
        }

        if (!tandusWasSpeaking)
        {
            tandusWasSpeaking = true;
            tandusSequenceStep = 0;
            tandusFrameTimer = 0f;
            tandusWaveImage.sprite = tandusFrames[0];
            tandusWaveImage.enabled = true;
            return;
        }

        tandusFrameTimer += deltaTime;
        while (tandusFrameTimer >= frameDuration)
        {
            tandusFrameTimer -= frameDuration;
            tandusSequenceStep = (tandusSequenceStep + 1) % PulseSequence.Length;
            tandusWaveImage.sprite = tandusFrames[PulseSequence[tandusSequenceStep]];
        }
    }

    private void UpdateToy(bool speaking, float deltaTime)
    {
        if (toyLeftWaveImage == null || toyRightWaveImage == null || !HasThreeFrames(toyFrames))
        {
            SetToyImagesVisible(false);
            toyWasSpeaking = false;
            return;
        }

        if (!speaking)
        {
            toyWasSpeaking = false;
            toySequenceStep = 0;
            toyFrameTimer = 0f;
            SetToyFrame(0);
            SetToyImagesVisible(false);
            return;
        }

        if (!toyWasSpeaking)
        {
            toyWasSpeaking = true;
            toySequenceStep = 0;
            toyFrameTimer = 0f;
            SetToyFrame(0);
            SetToyImagesVisible(true);
            return;
        }

        toyFrameTimer += deltaTime;
        while (toyFrameTimer >= frameDuration)
        {
            toyFrameTimer -= frameDuration;
            toySequenceStep = (toySequenceStep + 1) % PulseSequence.Length;
            SetToyFrame(PulseSequence[toySequenceStep]);
        }
    }

    private void SetToyFrame(int frameIndex)
    {
        if (toyFrames == null || frameIndex < 0 || frameIndex >= toyFrames.Length)
            return;

        Sprite frame = toyFrames[frameIndex];
        if (toyLeftWaveImage != null)
            toyLeftWaveImage.sprite = frame;
        if (toyRightWaveImage != null)
            toyRightWaveImage.sprite = frame;
    }

    private void SetToyImagesVisible(bool visible)
    {
        if (toyLeftWaveImage != null)
            toyLeftWaveImage.enabled = visible;
        if (toyRightWaveImage != null)
            toyRightWaveImage.enabled = visible;
    }

    private void SetAllImagesVisible(bool visible)
    {
        if (tandusWaveImage != null)
            tandusWaveImage.enabled = visible;
        SetToyImagesVisible(visible);
    }

    private void HideAndResetAll()
    {
        tandusWasSpeaking = false;
        tandusSequenceStep = 0;
        tandusFrameTimer = 0f;
        toyWasSpeaking = false;
        toySequenceStep = 0;
        toyFrameTimer = 0f;

        if (tandusWaveImage != null)
        {
            if (HasThreeFrames(tandusFrames))
                tandusWaveImage.sprite = tandusFrames[0];
            tandusWaveImage.enabled = false;
        }

        if (HasThreeFrames(toyFrames))
            SetToyFrame(0);

        SetToyImagesVisible(false);
    }

    private void ResolveVoiceManager()
    {
        if (voiceManager != null)
            return;

        voiceManager = RobotVoiceManager.Instance;
        if (voiceManager == null)
            voiceManager = FindObjectOfType<RobotVoiceManager>();
    }

    private void ApplyToyMirroring()
    {
        SetHorizontalFlip(toyLeftWaveImage, true);
        SetHorizontalFlip(toyRightWaveImage, false);
    }

    private static void SetHorizontalFlip(Image image, bool flip)
    {
        if (image == null)
            return;

        RectTransform rect = image.rectTransform;
        Vector3 scale = rect.localScale;
        float magnitude = Mathf.Abs(scale.x);
        if (magnitude < 0.0001f)
            magnitude = 1f;

        scale.x = flip ? -magnitude : magnitude;
        rect.localScale = scale;
    }

    private static void ConfigureImage(Image image)
    {
        if (image == null)
            return;

        image.preserveAspect = true;
        image.raycastTarget = false;
        image.enabled = false;
    }

    private static bool HasThreeFrames(Sprite[] frames)
    {
        return frames != null && frames.Length == 3 &&
               frames[0] != null && frames[1] != null && frames[2] != null;
    }

    private static void DestroyRuntimeFrames(Sprite[] frames)
    {
        if (frames == null)
            return;

        for (int i = 0; i < frames.Length; i++)
        {
            if (frames[i] == null)
                continue;

            Destroy(frames[i]);
            frames[i] = null;
        }
    }

    private void ValidateSetup()
    {
        if (setupWarningsLogged)
            return;

        if (voiceManager == null)
            Debug.LogWarning("RobotSpeechWaveAnimator: RobotVoiceManager not found. Assign it in the Inspector.", this);
        if (tandusWaveImage == null)
            Debug.LogWarning("RobotSpeechWaveAnimator: assign Tandus Wave Image.", this);
        if (tandusAtlas == null)
            Debug.LogWarning("RobotSpeechWaveAnimator: assign the complete Tandus atlas PNG.", this);
        if (toyLeftWaveImage == null)
            Debug.LogWarning("RobotSpeechWaveAnimator: assign Toy Left Wave Image.", this);
        if (toyRightWaveImage == null)
            Debug.LogWarning("RobotSpeechWaveAnimator: assign Toy Right Wave Image.", this);
        if (toyAtlas == null)
            Debug.LogWarning("RobotSpeechWaveAnimator: assign the complete Toy atlas PNG.", this);

        setupWarningsLogged = true;
    }

    private void OnDestroy()
    {
        // These Sprite objects were created at runtime from the atlas textures;
        // destroying them does not modify or delete the imported PNG assets.
        DestroyRuntimeFrames(tandusFrames);
        DestroyRuntimeFrames(toyFrames);
    }
}

}
