namespace AIPoweredLiveGaming
{

using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class LetterHistoryUI : MonoBehaviour
{
    [Header("Appearance")]
    [SerializeField, Min(12f)] private float maxChipWidth = 52f;
    [SerializeField, Min(16f)] private float chipHeight = 46f;
    [SerializeField, Min(0f)] private float spacing = 7f;
    [SerializeField, Min(0f)] private float horizontalPadding = 8f;

    [Header("Typography")]
    [SerializeField] private TMP_FontAsset fontAsset;
    [SerializeField, Min(8f)] private float fontSize = 34f;
    [SerializeField] private bool bold = true;
    [SerializeField] private bool useOutline = true;
    [SerializeField]
    private Color outlineColor =
        new Color32(35, 35, 35, 255);
    [SerializeField, Range(0f, 1f)] private float outlineWidth = 0.15f;

    [Header("Rounded Corners")]
    [SerializeField, Range(2f, 28f)] private float cornerRadius = 13f;

    [Header("Colors")]
    [SerializeField]
    private Color correctColor =
        new Color32(54, 201, 0, 255);
    [SerializeField]
    private Color wrongColor =
        new Color32(242, 28, 37, 255);
    [SerializeField] private Color textColor = Color.white;

    [Header("Gradient")]
    [SerializeField] private bool useGradient = true;
    [SerializeField, Range(0f, 0.6f)] private float gradientStrength = 0.22f;
    [SerializeField, Range(0f, 0.5f)] private float edgeDarkening = 0.18f;

    [Header("Shadow")]
    [SerializeField] private bool useShadow = true;
    [SerializeField]
    private Color shadowColor =
        new Color(0f, 0f, 0f, 0.65f);
    [SerializeField] private Vector2 shadowDistance = new Vector2(1.5f, -2f);

    private readonly List<RectTransform> chips = new List<RectTransform>();
    private readonly HashSet<char> registeredLetters = new HashSet<char>();

    private RectTransform container;
    private Sprite correctSprite;
    private Sprite wrongSprite;
    private float lastWidth = -1f;

    private void Awake()
    {
        container = GetComponent<RectTransform>();

        Image ownImage = GetComponent<Image>();
        if (ownImage != null)
            ownImage.enabled = false;

        GridLayoutGroup oldGrid = GetComponent<GridLayoutGroup>();
        if (oldGrid != null)
            oldGrid.enabled = false;

        for (int i = transform.childCount - 1; i >= 0; i--)
            Destroy(transform.GetChild(i).gameObject);

        correctSprite = CreateChipSprite(correctColor, "Correct");
        wrongSprite = CreateChipSprite(wrongColor, "Wrong");
    }

    private void LateUpdate()
    {
        if (container == null)
            return;

        float width = container.rect.width;

        if (!Mathf.Approximately(width, lastWidth))
        {
            lastWidth = width;
            UpdateLayout();
        }
    }

    public void RegisterGuess(char letter, bool isCorrect)
    {
        letter = char.ToUpperInvariant(letter);

        if (!char.IsLetter(letter) || !registeredLetters.Add(letter))
            return;

        CreateChip(letter, isCorrect);
        UpdateLayout();
    }

    public void ClearHistory()
    {
        for (int i = chips.Count - 1; i >= 0; i--)
        {
            if (chips[i] != null)
                Destroy(chips[i].gameObject);
        }

        chips.Clear();
        registeredLetters.Clear();
    }

    private void CreateChip(char letter, bool isCorrect)
    {
        GameObject chip = new GameObject(
            "Letter_" + letter,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image));

        chip.transform.SetParent(transform, false);

        RectTransform chipRect = chip.GetComponent<RectTransform>();

        Image background = chip.GetComponent<Image>();
        background.sprite = isCorrect ? correctSprite : wrongSprite;
        background.type = Image.Type.Sliced;
        background.color = Color.white;
        background.raycastTarget = false;

        GameObject textObject = new GameObject(
            "LetterText",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(TextMeshProUGUI));

        textObject.transform.SetParent(chip.transform, false);

        RectTransform textRect = textObject.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(2f, 1f);
        textRect.offsetMax = new Vector2(-2f, -1f);

        TextMeshProUGUI label =
            textObject.GetComponent<TextMeshProUGUI>();

        label.text = letter.ToString();
        label.color = textColor;
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = fontSize;
        label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        label.enableAutoSizing = true;
        label.fontSizeMin = Mathf.Max(10f, fontSize * 0.65f);
        label.fontSizeMax = fontSize;
        label.raycastTarget = false;
        label.margin = Vector4.zero;

        if (fontAsset != null)
            label.font = fontAsset;
        else if (TMP_Settings.defaultFontAsset != null)
            label.font = TMP_Settings.defaultFontAsset;

        if (useOutline)
        {
            label.outlineColor = outlineColor;
            label.outlineWidth = outlineWidth;
        }
        else
        {
            label.outlineWidth = 0f;
        }

        if (useShadow)
        {
            Shadow shadow = chip.AddComponent<Shadow>();
            shadow.effectColor = shadowColor;
            shadow.effectDistance = shadowDistance;
            shadow.useGraphicAlpha = true;
        }

        chips.Add(chipRect);
    }

    private void UpdateLayout()
    {
        if (container == null || chips.Count == 0)
            return;

        float availableWidth = Mathf.Max(
            1f,
            container.rect.width - horizontalPadding * 2f);

        float totalSpacing = spacing * (chips.Count - 1);

        float chipWidth = Mathf.Min(
            maxChipWidth,
            (availableWidth - totalSpacing) / chips.Count);

        chipWidth = Mathf.Max(12f, chipWidth);

        float totalWidth = chips.Count * chipWidth + totalSpacing;
        float startX = -totalWidth * 0.5f + chipWidth * 0.5f;

        for (int i = 0; i < chips.Count; i++)
        {
            RectTransform chip = chips[i];
            if (chip == null)
                continue;

            chip.anchorMin = new Vector2(0.5f, 0.5f);
            chip.anchorMax = new Vector2(0.5f, 0.5f);
            chip.pivot = new Vector2(0.5f, 0.5f);

            chip.sizeDelta = new Vector2(chipWidth, chipHeight);

            chip.anchoredPosition = new Vector2(
                startX + i * (chipWidth + spacing),
                0f);
        }
    }

    private Sprite CreateChipSprite(Color baseColor, string spriteName)
    {
        const int size = 128;

        Texture2D texture = new Texture2D(
            size, size, TextureFormat.RGBA32, false);

        texture.name = "LetterHistory_" + spriteName;
        texture.filterMode = FilterMode.Bilinear;
        texture.wrapMode = TextureWrapMode.Clamp;

        float radius = Mathf.Clamp(cornerRadius, 2f, size * 0.4f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = x + 0.5f;
                float py = y + 0.5f;

                float qx = Mathf.Abs(px - size * 0.5f)
                    - (size * 0.5f - radius);

                float qy = Mathf.Abs(py - size * 0.5f)
                    - (size * 0.5f - radius);

                float distance =
                    Mathf.Sqrt(
                        Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) +
                        Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f))
                    + Mathf.Min(Mathf.Max(qx, qy), 0f)
                    - radius;

                float alpha = 1f - Mathf.SmoothStep(-1.2f, 0.5f, distance);

                float vertical = py / size;

                float gradient = useGradient
                    ? Mathf.Lerp(
                        gradientStrength,
                        -gradientStrength,
                        vertical)
                    : 0f;

                float edge = Mathf.Clamp01(
                    1f - Mathf.Max(
                        Mathf.Abs(px - size * 0.5f),
                        Mathf.Abs(py - size * 0.5f))
                    / (size * 0.5f));

                float shade = 1f - edgeDarkening * (1f - edge);

                Color pixel = baseColor * (1f + gradient) * shade;
                pixel.a = baseColor.a * alpha;

                texture.SetPixel(x, y, pixel);
            }
        }

        texture.Apply(false, false);

        return Sprite.Create(
            texture,
            new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(32f, 32f, 32f, 32f));
    }

    private void OnDestroy()
    {
        DestroySprite(correctSprite);
        DestroySprite(wrongSprite);
    }

    private void DestroySprite(Sprite sprite)
    {
        if (sprite == null)
            return;

        Texture2D texture = sprite.texture;
        Destroy(sprite);

        if (texture != null)
            Destroy(texture);
    }
}

}
