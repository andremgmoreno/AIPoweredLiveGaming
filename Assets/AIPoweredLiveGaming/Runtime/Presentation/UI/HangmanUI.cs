namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class HangmanUI : MonoBehaviour
{
    [SerializeField] private WordDatabase wordDatabase;

    [Header("Game")]
    [SerializeField] private WordGame wordGame;
    [SerializeField] private int maxWrongAttempts = 12;
    [SerializeField] private float nextRoundDelay = 5f;

    [Header("UI")]
    [SerializeField] private TMP_Text categoryText;
    [SerializeField] private TMP_Text wordDisplay;
    [SerializeField] private TMP_Text roundResultText;
    [SerializeField] private LetterHistoryUI letterHistoryUI;

    [Header("Letter Contributor Avatars")]
    [SerializeField] private bool showLetterContributorAvatars = true;
    [Tooltip("Diameter in Canvas UI units. Set to 112 to match the viewer avatar size used in the Live Garden.")]
    [SerializeField, Min(8f)] private float letterAvatarDiameterCactusScale = 112f;
    [Tooltip("Extra vertical spacing between the top of the revealed letter and the avatar.")]
    [SerializeField, Min(0f)] private float letterAvatarGapAboveLetter = 24f;
    [SerializeField, Min(0f)] private float letterAvatarBorder = 2f;

    private bool roundEnding;
    private Coroutine nextRoundCoroutine;

    // The next word is selected immediately when the current round ends.
    // This lets RobotSpeechEngine start generating the intro during the
    // entire inter-round delay instead of waiting for StartGame().
    private WordEntry preparedNextRound;
    private bool hasPreparedNextRound;
    private RobotSpeechEngine robotSpeechEngine;
    private Robot2SpeechEngine robot2SpeechEngine;
    private RobotEventProcessor eventProcessor;

    private readonly List<GameObject> letterAvatarMarkers = new();
    private readonly Dictionary<string, Texture2D> avatarTextureCache =
        new Dictionary<string, Texture2D>(StringComparer.Ordinal);
    private readonly Dictionary<string, List<RawImage>> pendingAvatarImages =
        new Dictionary<string, List<RawImage>>(StringComparer.Ordinal);

    private Sprite circularMaskSprite;
    private Texture2D circularMaskTexture;

    private void Awake()
    {
        if (wordGame == null)
            wordGame = GetComponent<WordGame>();

        if (wordDatabase == null)
            wordDatabase = GetComponent<WordDatabase>();

        if (letterHistoryUI == null)
            letterHistoryUI = GetComponentInChildren<LetterHistoryUI>(true);

        robotSpeechEngine = FindObjectOfType<RobotSpeechEngine>();
        robot2SpeechEngine = FindObjectOfType<Robot2SpeechEngine>();
        eventProcessor = RobotEventProcessor.Instance;

        if (eventProcessor == null)
            eventProcessor = FindObjectOfType<RobotEventProcessor>();
    }

    private void OnEnable()
    {
        if (wordGame == null)
            return;

        wordGame.OnGameStarted += HandleGameStarted;
        wordGame.OnCorrectLetter += HandleCorrectLetter;
        wordGame.OnWrongLetter += HandleWrongLetter;
        wordGame.OnGameWon += HandleGameWon;
        wordGame.OnGameLost += HandleGameLost;
    }

    private void OnDisable()
    {
        if (wordGame == null)
            return;

        wordGame.OnGameStarted -= HandleGameStarted;
        wordGame.OnCorrectLetter -= HandleCorrectLetter;
        wordGame.OnWrongLetter -= HandleWrongLetter;
        wordGame.OnGameWon -= HandleGameWon;
        wordGame.OnGameLost -= HandleGameLost;

        if (nextRoundCoroutine != null)
        {
            StopCoroutine(nextRoundCoroutine);
            nextRoundCoroutine = null;
        }
    }

    private void Start()
    {
        HideRoundResult();
        StartNextRound();
    }

    private void StartNextRound()
    {
        if (wordDatabase == null)
        {
            Debug.LogError("HangmanUI: WordDatabase năo está configurado.");
            return;
        }

        WordEntry entry;

        if (hasPreparedNextRound && preparedNextRound != null)
        {
            entry = preparedNextRound;

            preparedNextRound = null;
            hasPreparedNextRound = false;

            Debug.Log(
                $"HANGMAN: USANDO PALAVRA PREPARADA -> " +
                $"{entry.category} | {entry.word} | ID: {entry.id}"
            );
        }
        else
        {
            entry = wordDatabase.GetRandomWord();
        }

        if (entry == null)
        {
            Debug.LogError(
                "HangmanUI: WordDatabase năo retornou uma palavra."
            );
            return;
        }

        roundEnding = false;

        ClearLetterContributorAvatars();

        if (eventProcessor == null)
            eventProcessor = RobotEventProcessor.Instance;
        if (eventProcessor == null)
            eventProcessor = FindObjectOfType<RobotEventProcessor>();

        // Clear only the previous round's first-sender records. Do not clear
        // the speech queues here; their existing lifecycle stays unchanged.
        eventProcessor?.ClearLetterAttributions();

        HideRoundResult();
        letterHistoryUI?.ClearHistory();

        wordGame.StartGame(
            entry.word,
            entry.category,
            maxWrongAttempts
        );

        Debug.Log(
            $"HANGMAN: Nova rodada | {entry.category} | {entry.word} | ID: {entry.id}"
        );
    }

    private void PrepareNextRound()
    {
        if (wordDatabase == null)
        {
            Debug.LogError(
                "HangmanUI: WordDatabase năo está configurado para preparar a próxima rodada."
            );
            return;
        }

        WordEntry entry = wordDatabase.GetRandomWord();

        if (entry == null)
        {
            Debug.LogError(
                "HangmanUI: WordDatabase năo retornou uma palavra para a próxima rodada."
            );
            return;
        }

        preparedNextRound = entry;
        hasPreparedNextRound = true;

        if (robotSpeechEngine == null)
            robotSpeechEngine = FindObjectOfType<RobotSpeechEngine>();

        robotSpeechEngine?.PrepareNextRoundStartAnnouncement(entry.category);

        Debug.Log(
            $"HANGMAN: PRÓXIMA RODADA PREPARADA -> " +
            $"{entry.category} | {entry.word} | ID: {entry.id} | " +
            $"delay={nextRoundDelay:0.00}s"
        );
    }

    private void HandleGameStarted(string word, string category)
    {
        categoryText.text = category;
        UpdateWordDisplay();
        HideRoundResult();
    }

    private void HandleCorrectLetter(char letter)
    {
        UpdateWordDisplay();
        letterHistoryUI?.RegisterGuess(letter, true);
        ShowFirstSubmitterAvatarForLetter(letter);
    }

    private void ShowFirstSubmitterAvatarForLetter(char letter)
    {
        if (!showLetterContributorAvatars ||
            wordDisplay == null ||
            wordGame == null)
            return;

        if (eventProcessor == null)
            eventProcessor = RobotEventProcessor.Instance;
        if (eventProcessor == null)
            eventProcessor = FindObjectOfType<RobotEventProcessor>();

        if (eventProcessor == null ||
            !eventProcessor.TryGetFirstLetterAttribution(
                letter,
                out string firstUsername,
                out string avatarUrl))
            return;

        if (string.IsNullOrWhiteSpace(avatarUrl))
        {
            Debug.LogWarning(
                "HANGMAN AVATAR | No profile image URL was available for first submitter @" +
                firstUsername + " | letter=" + letter
            );
            return;
        }

        // The displayed word contains one extra space after each source
        // character, and three spaces for a source-space. Keep this index
        // mapping aligned with WordGame.GetDisplayWord().
        wordDisplay.ForceMeshUpdate();

        TMP_TextInfo textInfo = wordDisplay.textInfo;
        if (textInfo == null || textInfo.characterInfo == null)
            return;

        char baseLetter = NormalizeBaseLetter(letter);
        int displayCharacterIndex = 0;
        int createdCount = 0;

        foreach (char sourceCharacter in wordGame.CurrentWord)
        {
            if (char.IsLetter(sourceCharacter) &&
                NormalizeBaseLetter(sourceCharacter) == baseLetter &&
                wordGame.IsLetterRevealed(sourceCharacter))
            {
                if (displayCharacterIndex < textInfo.characterCount)
                {
                    TMP_CharacterInfo characterInfo =
                        textInfo.characterInfo[displayCharacterIndex];

                    if (characterInfo.isVisible)
                    {
                        CreateAvatarMarkerAboveCharacter(
                            characterInfo,
                            avatarUrl,
                            baseLetter,
                            createdCount
                        );
                        createdCount++;
                    }
                }
            }

            displayCharacterIndex += sourceCharacter == ' ' ? 3 : 2;
        }

        if (createdCount > 0)
        {
            Debug.Log(
                "HANGMAN AVATAR | Showing first submitter @" + firstUsername +
                " above " + createdCount + " occurrence(s) of letter " + baseLetter
            );
        }
    }

    private void CreateAvatarMarkerAboveCharacter(
        TMP_CharacterInfo characterInfo,
        string avatarUrl,
        char letter,
        int occurrenceIndex)
    {
        float centerX =
            (characterInfo.topLeft.x + characterInfo.topRight.x) * 0.5f;
        float topY = Mathf.Max(
            characterInfo.topLeft.y,
            characterInfo.topRight.y
        );

        GameObject marker = new GameObject(
            "LetterAvatar_" + letter + "_" + occurrenceIndex,
            typeof(RectTransform),
            typeof(Image),
            typeof(Mask)
        );

        RectTransform markerRect = marker.GetComponent<RectTransform>();
        markerRect.SetParent(wordDisplay.transform, false);
        markerRect.anchorMin = new Vector2(0.5f, 0.5f);
        markerRect.anchorMax = new Vector2(0.5f, 0.5f);
        markerRect.pivot = new Vector2(0.5f, 0.5f);
        markerRect.sizeDelta = new Vector2(
            letterAvatarDiameterCactusScale,
            letterAvatarDiameterCactusScale
        );

        // TMP_CharacterInfo vertices are already expressed in WordDisplay's
        // local space. Use localPosition (not anchoredPosition): anchoredPosition
        // is relative to the child's anchor reference and shifts the avatar when
        // WordDisplay has a non-central pivot or custom anchors.
        markerRect.localPosition = new Vector3(
            centerX,
            topY + letterAvatarGapAboveLetter + letterAvatarDiameterCactusScale * 0.5f,
            0f
        );
        markerRect.localScale = Vector3.one;

        Image maskImage = marker.GetComponent<Image>();
        maskImage.sprite = GetCircularMaskSprite();
        maskImage.type = Image.Type.Simple;
        // The gold outer disk remains visible as a thin ring around the photo,
        // matching the circular placeholders in the Hangman layout.
        maskImage.color = new Color32(255, 205, 35, 255);
        maskImage.raycastTarget = false;

        Mask mask = marker.GetComponent<Mask>();
        mask.showMaskGraphic = true;

        GameObject avatarObject = new GameObject(
            "ProfileImage",
            typeof(RectTransform),
            typeof(RawImage)
        );

        RectTransform avatarRect = avatarObject.GetComponent<RectTransform>();
        avatarRect.SetParent(markerRect, false);
        avatarRect.anchorMin = Vector2.zero;
        avatarRect.anchorMax = Vector2.one;
        float inset = Mathf.Clamp(
            letterAvatarBorder,
            0f,
            Mathf.Max(0f, letterAvatarDiameterCactusScale * 0.45f)
        );
        avatarRect.offsetMin = new Vector2(inset, inset);
        avatarRect.offsetMax = new Vector2(-inset, -inset);
        avatarRect.localScale = Vector3.one;

        RawImage rawImage = avatarObject.GetComponent<RawImage>();
        rawImage.color = Color.white;
        rawImage.raycastTarget = false;

        marker.transform.SetAsLastSibling();
        letterAvatarMarkers.Add(marker);

        QueueAvatarTexture(avatarUrl, rawImage);
    }

    private Sprite GetCircularMaskSprite()
    {
        if (circularMaskSprite != null)
            return circularMaskSprite;

        const int textureSize = 128;
        circularMaskTexture = new Texture2D(
            textureSize,
            textureSize,
            TextureFormat.RGBA32,
            false
        );
        circularMaskTexture.name = "Hangman_Avatar_CircleMask";
        circularMaskTexture.wrapMode = TextureWrapMode.Clamp;
        circularMaskTexture.filterMode = FilterMode.Bilinear;

        Vector2 center = new Vector2(
            (textureSize - 1) * 0.5f,
            (textureSize - 1) * 0.5f
        );
        float radius = textureSize * 0.5f - 1f;

        for (int y = 0; y < textureSize; y++)
        {
            for (int x = 0; x < textureSize; x++)
            {
                float distance = Vector2.Distance(
                    new Vector2(x, y),
                    center
                );
                float alpha = Mathf.Clamp01(radius + 0.5f - distance);
                circularMaskTexture.SetPixel(
                    x,
                    y,
                    new Color(1f, 1f, 1f, alpha)
                );
            }
        }

        circularMaskTexture.Apply(false, false);

        circularMaskSprite = Sprite.Create(
            circularMaskTexture,
            new Rect(0f, 0f, textureSize, textureSize),
            new Vector2(0.5f, 0.5f),
            textureSize
        );
        circularMaskSprite.name = "Hangman_Avatar_CircleMask_Sprite";

        return circularMaskSprite;
    }

    private void QueueAvatarTexture(string avatarUrl, RawImage target)
    {
        if (string.IsNullOrWhiteSpace(avatarUrl) || target == null)
            return;

        if (avatarTextureCache.TryGetValue(avatarUrl, out Texture2D cached) &&
            cached != null)
        {
            target.texture = cached;
            return;
        }

        if (!pendingAvatarImages.TryGetValue(
                avatarUrl,
                out List<RawImage> waitingImages))
        {
            waitingImages = new List<RawImage>();
            pendingAvatarImages.Add(avatarUrl, waitingImages);
        }

        waitingImages.Add(target);

        // Download one copy per URL, even when the same person has repeated
        // occurrences of the letter in the word.
        if (waitingImages.Count == 1)
            StartCoroutine(DownloadAvatarTexture(avatarUrl));
    }

    private IEnumerator DownloadAvatarTexture(string avatarUrl)
    {
        Texture2D texture = null;
        const int maxAttempts = 3;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using (UnityWebRequest request = UnityWebRequest.Get(avatarUrl))
            {
                TikTokAvatarDownloadUtility.Configure(request, 12);
                yield return request.SendWebRequest();

                string decodeError = null;
                if (request.result == UnityWebRequest.Result.Success)
                    texture = TikTokAvatarDownloadUtility.DecodeTexture(
                        request.downloadHandler != null ? request.downloadHandler.data : null,
                        out decodeError);

                if (texture == null)
                {
                    Debug.LogWarning(
                        "HANGMAN AVATAR | Download attempt " + attempt + "/" +
                        maxAttempts + " failed | HTTP=" + request.responseCode +
                        " | error=" + request.error +
                        " | decodeError=" + (decodeError ?? "n/a") +
                        " | " + TikTokAvatarDownloadUtility.DescribeResponse(request)
                    );
                }
            }

            if (texture != null)
                break;

            if (attempt < maxAttempts)
                yield return new WaitForSecondsRealtime(0.4f * attempt);
        }

        if (texture == null)
        {
            Debug.LogWarning(
                "HANGMAN AVATAR | Giving up after " + maxAttempts +
                " attempts. download or WebP/image decoding failed."
            );
            pendingAvatarImages.Remove(avatarUrl);
            yield break;
        }

        texture.name = "Hangman_TikTokAvatar";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        avatarTextureCache[avatarUrl] = texture;

        if (pendingAvatarImages.TryGetValue(
                avatarUrl,
                out List<RawImage> waitingImages))
        {
            foreach (RawImage image in waitingImages)
            {
                if (image != null)
                    image.texture = texture;
            }
        }

        pendingAvatarImages.Remove(avatarUrl);
    }

    private void ClearLetterContributorAvatars()
    {
        for (int i = letterAvatarMarkers.Count - 1; i >= 0; i--)
        {
            if (letterAvatarMarkers[i] != null)
                Destroy(letterAvatarMarkers[i]);
        }

        letterAvatarMarkers.Clear();
    }

    private static char NormalizeBaseLetter(char value)
    {
        string normalized = value
            .ToString()
            .Normalize(System.Text.NormalizationForm.FormD);

        foreach (char character in normalized)
        {
            System.Globalization.UnicodeCategory category =
                System.Globalization.CharUnicodeInfo.GetUnicodeCategory(character);

            if (category != System.Globalization.UnicodeCategory.NonSpacingMark)
                return char.ToUpperInvariant(character);
        }

        return char.ToUpperInvariant(value);
    }

    private void OnDestroy()
    {
        ClearLetterContributorAvatars();

        foreach (Texture2D texture in avatarTextureCache.Values)
        {
            if (texture != null)
                Destroy(texture);
        }
        avatarTextureCache.Clear();
        pendingAvatarImages.Clear();

        if (circularMaskSprite != null)
            Destroy(circularMaskSprite);
        if (circularMaskTexture != null)
            Destroy(circularMaskTexture);
    }

    private void HandleWrongLetter(char letter)
    {
        UpdateWordDisplay();
        letterHistoryUI?.RegisterGuess(letter, false);
    }

    private void HandleGameWon()
    {
        if (roundEnding)
            return;

        roundEnding = true;

        wordDisplay.text = wordGame.GetDisplayWord(true);

        ShowRoundResult(
            $"ACERTOU!"
        );

        Debug.Log(
            $"HANGMAN: WIN | Palavra: {wordGame.CurrentWord}"
        );

        // Select the next word NOW, not after the delay. This gives
        // Chatterbox the full inter-round window to generate Toy's intro.
        PrepareNextRound();
        ScheduleNextRound();
    }

    private void HandleGameLost()
    {
        if (roundEnding)
            return;

        roundEnding = true;

        wordDisplay.text = wordGame.GetDisplayWord(true);

        ShowRoundResult(
            $"PERDEU!"
        );

        Debug.Log(
            $"HANGMAN: LOSE | Palavra: {wordGame.CurrentWord}"
        );

        // Select the next word NOW, not after the delay. This gives
        // Chatterbox the full inter-round window to generate Toy's intro.
        PrepareNextRound();
        ScheduleNextRound();
    }

    private void ShowRoundResult(string message)
    {
        if (roundResultText == null)
            return;

        roundResultText.text = message;
        roundResultText.gameObject.SetActive(true);
    }

    private void HideRoundResult()
    {
        if (roundResultText == null)
            return;

        roundResultText.text = string.Empty;
        roundResultText.gameObject.SetActive(false);
    }

    private void ScheduleNextRound()
    {
        if (nextRoundCoroutine != null)
            StopCoroutine(nextRoundCoroutine);

        nextRoundCoroutine = StartCoroutine(
            NextRoundAfterDelay()
        );
    }

    private System.Collections.IEnumerator NextRoundAfterDelay()
    {
        // Keep the result and revealed word on screen for the existing minimum
        // inter-round delay. The next round is additionally gated by Tandus'
        // complete post-game sequence and the full Hall of Fame close animation.
        yield return new WaitForSeconds(nextRoundDelay);

        if (robot2SpeechEngine == null)
            robot2SpeechEngine = FindObjectOfType<Robot2SpeechEngine>();

        if (robot2SpeechEngine != null)
        {
            while (!robot2SpeechEngine.IsPostGameSequenceComplete)
                yield return null;
        }

        nextRoundCoroutine = null;
        StartNextRound();
    }

    private void UpdateWordDisplay()
    {
        if (wordGame == null ||
            string.IsNullOrEmpty(wordGame.CurrentWord))
            return;

        wordDisplay.text = wordGame.GetDisplayWord();
    }

}

}
