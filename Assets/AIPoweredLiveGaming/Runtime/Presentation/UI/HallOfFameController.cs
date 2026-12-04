namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>
/// Coordinates the two Hall of Fame rankings and the temporary panel swap.
/// Does not pause Time.timeScale and does not modify the Live Garden.
/// </summary>
[DisallowMultipleComponent]
public sealed class HallOfFameController : MonoBehaviour
{
    public static HallOfFameController Instance { get; private set; }


    private enum BoardKind
    {
        Players,
        Presenters
    }

    private sealed class RoundPlayerScore
    {
        public string Username;
        public string AvatarUrl;
        public int CorrectLetters;
        public int LastPointSequence;
    }

    private sealed class RankingEntry
    {
        public string Username;
        public string AvatarUrl;
        public long Value;
        public AvatarCard Card;
    }

    [Serializable]
    private sealed class PresenterAvatarAdjustment
    {
        [Tooltip("Size of this portrait inside its gold frame. Increase to make the photo larger.")]
        [Range(0.65f, 1.10f)] public float fill = 0.88f;

        [Tooltip("Moves the whole portrait horizontally inside its frame. Negative = left, positive = right.")]
        [Range(-0.50f, 0.50f)] public float offsetX = 0f;

        [Tooltip("Moves the whole portrait vertically inside its frame. Negative = down, positive = up.")]
        [Range(-0.50f, 0.50f)] public float offsetY = 0f;

        [Tooltip("Inner margin around the photo. Set to 0 to use the full circular area.")]
        [Range(0f, 6f)] public float border = 1.5f;

        [Tooltip("Zooms into the photo without stretching it. 1 = fit; larger values = closer crop.")]
        [Range(1f, 3f)] public float zoom = 1.04f;

        [Tooltip("Moves the crop horizontally. -1 = left side of the photo, +1 = right side.")]
        [Range(-1f, 1f)] public float horizontalFocus = 0f;

        [Tooltip("Moves the crop vertically. -1 = bottom of the photo, +1 = top of the photo.")]
        [Range(-1f, 1f)] public float verticalFocus = 0f;
    }

    private sealed class AvatarCard
    {
        public RectTransform Root;
        public RectTransform Target;
        public CanvasGroup CanvasGroup;
        public RawImage AvatarImage;
        public PresenterAvatarAdjustment PresenterAdjustment;
        public bool IsNew;
    }

    private sealed class PendingAvatarImage
    {
        public RawImage Image;
        public PresenterAvatarAdjustment PresenterAdjustment;
    }

    private sealed class PendingPresentation
    {
        public int Sequence;
        public BoardKind Board;
        public float HoldSeconds;
        public string Source;

        public PendingPresentation(int sequence, BoardKind board, float holdSeconds, string source)
        {
            Sequence = sequence;
            Board = board;
            HoldSeconds = holdSeconds;
            Source = source ?? string.Empty;
        }
    }

    [Header("Scene panels")]
    [Tooltip("The gameplay panel that moves upward to reveal the Hall of Fame. Keep Toy and Tandus outside this moving object if they must stay visible.")]
    [SerializeField] private RectTransform gamePanelToSlide;
    [Tooltip("The castle image root. It should occupy the same screen area as the game panel and start disabled.")]
    [SerializeField] private GameObject hallOfFameRoot;
    [Tooltip("A full-size RectTransform above the castle artwork. Runtime circular avatars are created under this layer.")]
    [SerializeField] private RectTransform avatarLayer;

    [Header("Player avatar targets (left to right)")]
    [SerializeField] private RectTransform[] playerAvatarTargets = new RectTransform[3];

    [Header("Presenter avatar targets (left to right)")]
    [SerializeField] private RectTransform[] presenterAvatarTargets = new RectTransform[3];

    [Header("Super gift threshold")]
    [SerializeField, Min(1)] private int superGiftThresholdCoins = 50;

    [Header("Panel animation")]
    [SerializeField, Min(0.05f)] private float panelSlideDuration = 0.65f;
    [SerializeField, Min(0f)] private float panelSlideExtraDistance = 40f;
    [SerializeField, Min(0f)] private float panelHoldSeconds = 2.25f;
    [SerializeField, Min(0f)] private float minimumPanelHoldSeconds = 3.5f;
    [SerializeField, Min(0.05f)] private float castleEntranceDuration = 1.35f;
    [SerializeField, Min(0.05f)] private float castleExitDuration = 1.05f;
    [SerializeField, Range(0.1f, 0.9f)] private float castleStartScale = 0.42f;
    [SerializeField, Min(0f)] private float superGiftExtraHoldSeconds = 1.5f;
    [SerializeField] private bool useSmoothStep = true;

    [Header("Avatar alignment")]
    [Tooltip("Fraction used by TOP JOGADORES. TOP APRESENTADORES have independent settings below.")]
    [SerializeField, Range(0.65f, 1f)] private float avatarTargetFill = 0.88f;

    [Header("TOP APRESENTADORES - ajustes individuais")]
    [Header("Foto 1 - esquerda")]
    [Tooltip("Ajusta somente a primeira foto da linha TOP APRESENTADORES.")]
    [SerializeField] private PresenterAvatarAdjustment presenterAvatarLeft = new PresenterAvatarAdjustment();
    [Header("Foto 2 - centro")]
    [Tooltip("Ajusta somente a segunda foto da linha TOP APRESENTADORES.")]
    [SerializeField] private PresenterAvatarAdjustment presenterAvatarCenter = new PresenterAvatarAdjustment();
    [Header("Foto 3 - direita")]
    [Tooltip("Ajusta somente a terceira foto da linha TOP APRESENTADORES.")]
    [SerializeField] private PresenterAvatarAdjustment presenterAvatarRight = new PresenterAvatarAdjustment();

    // Legacy values from the previous single-adjustment Inspector. Kept hidden
    // so existing scenes retain their values and are migrated once to all three
    // presenter slots when this script is reloaded.
    [SerializeField, HideInInspector] private float presenterAvatarFill = 0.88f;
    [SerializeField, HideInInspector] private float presenterAvatarBorder = 1.5f;
    [SerializeField, HideInInspector] private float presenterAvatarZoom = 1.04f;
    [SerializeField, HideInInspector] private float presenterAvatarHorizontalFocus = 0f;
    [SerializeField, HideInInspector] private float presenterAvatarVerticalFocus = 0f;
    [SerializeField, HideInInspector] private bool presenterAdjustmentsMigrated;

    [Header("Avatar animation and appearance")]
    [SerializeField, Min(0.05f)] private float avatarMoveDuration = 0.65f;
    [SerializeField, Min(0f)] private float avatarEntranceOffset = 180f;
    [SerializeField, Min(0f)] private float avatarBorder = 3f;
    [SerializeField, Min(8f)] private float fallbackAvatarDiameter = 72f;
    [SerializeField, Range(1.01f, 1.35f)] private float newAvatarPulseScale = 1.18f;
    [SerializeField, Range(1, 8)] private int newAvatarPulseCycles = 4;
    [SerializeField, Min(0.05f)] private float newAvatarPulseHalfCycle = 0.4f;

    [Header("Gameplay events")]
    [SerializeField] private WordGame wordGame;
    [SerializeField] private RobotEventProcessor eventProcessor;

    private readonly Dictionary<string, RoundPlayerScore> roundScores =
        new Dictionary<string, RoundPlayerScore>(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, long> lifetimePlayerWins =
        new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, long> lifetimePresenterCoins =
        new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

    private readonly List<RankingEntry> visiblePlayers = new List<RankingEntry>(3);
    private readonly List<RankingEntry> visiblePresenters = new List<RankingEntry>(3);
    private readonly Queue<PendingPresentation> presentationQueue =
        new Queue<PendingPresentation>();

    // Deduplicates only the same finalized gift event. Metadata itself lives
    // on RobotEvent and travels with Toy's RobotSpeechJob.SourceEvent.
    private readonly HashSet<string> processedGiftEventIds =
        new HashSet<string>(StringComparer.Ordinal);

    private readonly Dictionary<string, Texture2D> avatarTextureCache =
        new Dictionary<string, Texture2D>(StringComparer.Ordinal);

    private readonly Dictionary<string, List<PendingAvatarImage>> pendingAvatarImages =
        new Dictionary<string, List<PendingAvatarImage>>(StringComparer.Ordinal);

    private Sprite circleMaskSprite;
    private Texture2D circleMaskTexture;

    private Vector2 gamePanelHomePosition;
    private Vector2 gamePanelShownPosition;
    private Vector3 hallOfFameHomeScale = Vector3.one;
    private Vector3 hallOfFameHomePosition;
    private Coroutine presentationCoroutine;
    private bool presentationRunnerActive;
    private bool presenterAdjustmentsDirty;
    private float presentationRetryNotBefore;
    private int nextPresentationSequence = 1;
    private int roundPointSequence;
    private bool referencesValid;

    // A Tandus callout can request its presentation only once. Keep this for
    // the lifetime of the scene so duplicate playback callbacks cannot create
    // duplicate Hall of Fame panels for the same gift.
    private readonly HashSet<int> acceptedSuperGiftCalloutIds = new HashSet<int>();
    private readonly HashSet<int> acceptedRoundWinnerCalloutIds = new HashSet<int>();

    public bool IsPresenting => presentationCoroutine != null;
    public bool IsPresentationBusy =>
        presentationCoroutine != null ||
        presentationRunnerActive ||
        presentationQueue.Count > 0;
    public int SuperGiftThresholdCoins => superGiftThresholdCoins;

    // Keeps the chat winner available to Tandus even after HandleGameWon
    // clears the per-round score collection.
    private string lastRoundWinnerUsername;
    private string pendingWordGuessWinnerUsername;
    private string pendingWordGuessWinnerAvatarUrl;

    public string GetCurrentRoundWinnerUsername()
    {
        // A correct full-word guess is an explicit solve and takes precedence
        // over points accumulated by earlier individual letter submissions.
        if (!string.IsNullOrWhiteSpace(pendingWordGuessWinnerUsername))
            return pendingWordGuessWinnerUsername;

        RoundPlayerScore currentWinner = FindRoundWinner();
        if (currentWinner != null)
            return currentWinner.Username;

        return lastRoundWinnerUsername;
    }

    private void OnValidate()
    {
        EnsurePresenterAdjustments();

        // Apply visual changes from the normal Unity Update loop. OnValidate can
        // be called by Unity outside the main thread, so it must not touch UI objects.
        presenterAdjustmentsDirty = true;
    }

    private void EnsurePresenterAdjustments()
    {
        if (presenterAvatarLeft == null)
            presenterAvatarLeft = new PresenterAvatarAdjustment();
        if (presenterAvatarCenter == null)
            presenterAvatarCenter = new PresenterAvatarAdjustment();
        if (presenterAvatarRight == null)
            presenterAvatarRight = new PresenterAvatarAdjustment();

        if (presenterAdjustmentsMigrated)
            return;

        // Preserve the values configured in the previous Inspector version.
        CopyLegacyPresenterAdjustment(presenterAvatarLeft);
        CopyLegacyPresenterAdjustment(presenterAvatarCenter);
        CopyLegacyPresenterAdjustment(presenterAvatarRight);
        presenterAdjustmentsMigrated = true;
    }

    private void CopyLegacyPresenterAdjustment(PresenterAvatarAdjustment adjustment)
    {
        if (adjustment == null)
            return;

        adjustment.fill = Mathf.Clamp(presenterAvatarFill, 0.65f, 1.10f);
        adjustment.border = Mathf.Clamp(presenterAvatarBorder, 0f, 6f);
        adjustment.zoom = Mathf.Clamp(presenterAvatarZoom, 1f, 3f);
        adjustment.horizontalFocus = Mathf.Clamp(presenterAvatarHorizontalFocus, -1f, 1f);
        adjustment.verticalFocus = Mathf.Clamp(presenterAvatarVerticalFocus, -1f, 1f);
    }

    private PresenterAvatarAdjustment GetPresenterAdjustment(int index)
    {
        switch (index)
        {
            case 0: return presenterAvatarLeft;
            case 1: return presenterAvatarCenter;
            case 2: return presenterAvatarRight;
            default: return null;
        }
    }

    private void RefreshPresenterAvatarAdjustments()
    {
        if (visiblePresenters == null || presenterAvatarTargets == null)
            return;

        int count = Mathf.Min(visiblePresenters.Count, presenterAvatarTargets.Length);
        for (int i = 0; i < count; i++)
        {
            RankingEntry entry = visiblePresenters[i];
            if (entry == null || entry.Card == null ||
                entry.Card.Root == null || entry.Card.AvatarImage == null ||
                presenterAvatarTargets[i] == null)
                continue;

            PresenterAvatarAdjustment adjustment = GetPresenterAdjustment(i);
            entry.Card.PresenterAdjustment = adjustment;
            ConfigureAvatarCard(entry.Card, presenterAvatarTargets[i], adjustment);
        }
    }

    private void Awake()
    {
        EnsurePresenterAdjustments();

        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        ResolveGameplayReferences();
        ValidateSceneReferences();

        if (gamePanelToSlide != null)
        {
            gamePanelHomePosition = gamePanelToSlide.anchoredPosition;
            float travel = Mathf.Max(0f, gamePanelToSlide.rect.height) + panelSlideExtraDistance;
            gamePanelShownPosition = gamePanelHomePosition + Vector2.up * travel;
        }

        if (hallOfFameRoot != null)
        {
            hallOfFameHomePosition = hallOfFameRoot.transform.localPosition;
            hallOfFameHomeScale = hallOfFameRoot.transform.localScale;
            hallOfFameRoot.transform.localPosition = hallOfFameHomePosition;
            hallOfFameRoot.transform.localScale = hallOfFameHomeScale;
            hallOfFameRoot.SetActive(false);
        }
    }

    private void OnEnable()
    {
        ResolveGameplayReferences();
        SubscribeToWordGame();
        presentationRetryNotBefore = 0f;

        // A presentation may have been interrupted because this component or
        // its GameObject was disabled. The current request remains at the head
        // of the queue and is resumed when the controller becomes active again.
        StartPresentationQueueIfNeeded();
    }

    private void Update()
    {
        if (presenterAdjustmentsDirty)
        {
            presenterAdjustmentsDirty = false;
            RefreshPresenterAvatarAdjustments();
        }

        // QueuePresentation deliberately does not start a coroutine inline.
        // This scheduler starts it from Unity's normal frame loop instead of
        // from inside Robot2TTSManager's audio-start callback.
        if (presentationQueue.Count > 0 &&
            !presentationRunnerActive &&
            Time.realtimeSinceStartup >= presentationRetryNotBefore)
        {
            StartPresentationQueueIfNeeded();
        }
    }

    private void OnDisable()
    {
        UnsubscribeFromWordGame();

        if (presentationCoroutine != null)
        {
            StopCoroutine(presentationCoroutine);
            presentationCoroutine = null;
        }

        presentationRunnerActive = false;
        RestoreHallOfFameVisuals();

        // Do NOT clear presentationQueue here. Its head is still the current
        // unfinished presentation, so it can safely resume on the next enable.
        Debug.Log(
            "HALL OF FAME | CONTROLLER DISABLED | pending presentations preserved=" +
            presentationQueue.Count,
            this
        );
    }

    private void OnDestroy()
    {
        UnsubscribeFromWordGame();

        foreach (Texture2D texture in avatarTextureCache.Values)
        {
            if (texture != null)
                Destroy(texture);
        }
        avatarTextureCache.Clear();
        pendingAvatarImages.Clear();

        if (circleMaskSprite != null)
            Destroy(circleMaskSprite);
        if (circleMaskTexture != null)
            Destroy(circleMaskTexture);

        if (Instance == this)
            Instance = null;
    }

    private void ResolveGameplayReferences()
    {
        if (wordGame == null)
            wordGame = WordGame.Instance;
        if (wordGame == null)
            wordGame = FindObjectOfType<WordGame>();

        if (eventProcessor == null)
            eventProcessor = RobotEventProcessor.Instance;
        if (eventProcessor == null)
            eventProcessor = FindObjectOfType<RobotEventProcessor>();
    }

    private void ValidateSceneReferences()
    {
        referencesValid = true;

        if (gamePanelToSlide == null)
        {
            Debug.LogError("HallOfFameController: assign Game Panel To Slide.", this);
            referencesValid = false;
        }

        if (hallOfFameRoot == null)
        {
            Debug.LogError("HallOfFameController: assign Hall Of Fame Root.", this);
            referencesValid = false;
        }

        if (avatarLayer == null)
        {
            Debug.LogError("HallOfFameController: assign Avatar Layer.", this);
            referencesValid = false;
        }

        ValidateTargets(playerAvatarTargets, "Player Avatar Targets");
        ValidateTargets(presenterAvatarTargets, "Presenter Avatar Targets");
    }

    private void ValidateTargets(RectTransform[] targets, string label)
    {
        if (targets == null || targets.Length < 3)
        {
            Debug.LogError("HallOfFameController: " + label + " must contain 3 RectTransforms.", this);
            referencesValid = false;
            return;
        }

        for (int i = 0; i < 3; i++)
        {
            if (targets[i] == null)
            {
                Debug.LogError("HallOfFameController: assign " + label + " element " + (i + 1) + ".", this);
                referencesValid = false;
            }
        }
    }

    private void SubscribeToWordGame()
    {
        if (wordGame == null)
            return;

        wordGame.OnGameStarted -= HandleGameStarted;
        wordGame.OnCorrectLetter -= HandleCorrectLetter;
        wordGame.OnGameWon -= HandleGameWon;
        wordGame.OnGameLost -= HandleGameLost;

        wordGame.OnGameStarted += HandleGameStarted;
        wordGame.OnCorrectLetter += HandleCorrectLetter;
        wordGame.OnGameWon += HandleGameWon;
        wordGame.OnGameLost += HandleGameLost;
    }

    private void UnsubscribeFromWordGame()
    {
        if (wordGame == null)
            return;

        wordGame.OnGameStarted -= HandleGameStarted;
        wordGame.OnCorrectLetter -= HandleCorrectLetter;
        wordGame.OnGameWon -= HandleGameWon;
        wordGame.OnGameLost -= HandleGameLost;
    }

    private void HandleGameStarted(string word, string category)
    {
        roundScores.Clear();
        roundPointSequence = 0;
        lastRoundWinnerUsername = null;
        pendingWordGuessWinnerUsername = null;
        pendingWordGuessWinnerAvatarUrl = null;

        if (eventProcessor == null)
            ResolveGameplayReferences();

        eventProcessor?.ClearLetterAttributions();
    }

    private void HandleCorrectLetter(char letter)
    {
        if (eventProcessor == null)
            ResolveGameplayReferences();

        if (eventProcessor == null)
            return;

        // Initialize the outputs explicitly instead of declaring them inside
        // a short-circuit expression. This remains definite-assignment-safe
        // across the C# language versions supported by Unity projects.
        string firstUsername = string.Empty;
        string avatarUrl = string.Empty;

        bool hasAttribution = eventProcessor.TryGetFirstLetterAttribution(
            letter,
            out firstUsername,
            out avatarUrl
        );

        if (!hasAttribution || string.IsNullOrWhiteSpace(firstUsername))
            return;

        string key = NormalizeUserId(firstUsername);
        if (string.IsNullOrEmpty(key))
            return;

        if (!roundScores.TryGetValue(key, out RoundPlayerScore score))
        {
            score = new RoundPlayerScore
            {
                Username = firstUsername.Trim(),
                AvatarUrl = avatarUrl ?? string.Empty,
                CorrectLetters = 0,
                LastPointSequence = 0
            };
            roundScores.Add(key, score);
        }

        score.CorrectLetters++;
        score.LastPointSequence = ++roundPointSequence;

        if (!string.IsNullOrWhiteSpace(avatarUrl))
            score.AvatarUrl = avatarUrl;

        Debug.Log(
            "HALL OF FAME | ROUND LETTER CREDIT | @" + score.Username +
            " | letter=" + char.ToUpperInvariant(letter) +
            " | correctLetters=" + score.CorrectLetters,
            this
        );
    }

    /// <summary>
    /// Stores the sender of a correct full-word chat guess before WordGame
    /// raises OnGameWon. This lets the normal round-win handler register the
    /// exact solver rather than attributing the win to earlier letter senders.
    /// </summary>
    public void SetPendingWordGuessWinner(string username)
    {
        SetPendingWordGuessWinner(username, string.Empty);
    }

    public void SetPendingWordGuessWinner(string username, string avatarUrl)
    {
        pendingWordGuessWinnerUsername = string.IsNullOrWhiteSpace(username)
            ? null
            : username.Trim();
        pendingWordGuessWinnerAvatarUrl = avatarUrl ?? string.Empty;

        Debug.Log(
            "HALL OF FAME | WORD GUESS WINNER STAGED -> " +
            (string.IsNullOrWhiteSpace(pendingWordGuessWinnerUsername)
                ? "none"
                : "@" + pendingWordGuessWinnerUsername) +
            " | avatar=" + !string.IsNullOrWhiteSpace(pendingWordGuessWinnerAvatarUrl),
            this
        );
    }

    private void HandleGameWon()
    {
        RoundPlayerScore winner = null;

        if (!string.IsNullOrWhiteSpace(pendingWordGuessWinnerUsername))
        {
            winner = new RoundPlayerScore
            {
                Username = pendingWordGuessWinnerUsername,
                AvatarUrl = pendingWordGuessWinnerAvatarUrl ?? string.Empty,
                CorrectLetters = 0,
                LastPointSequence = ++roundPointSequence
            };
        }
        else
        {
            winner = FindRoundWinner();
        }

        pendingWordGuessWinnerUsername = null;
        pendingWordGuessWinnerAvatarUrl = null;

        if (winner == null)
        {
            Debug.Log("HALL OF FAME | No chat-attributed correct letters or full-word guess in this round; no player winner was added.", this);
            lastRoundWinnerUsername = null;
            roundScores.Clear();

            Robot2SpeechEngine noWinnerTandus = Robot2SpeechEngine.Instance;
            if (noWinnerTandus == null)
                noWinnerTandus = FindObjectOfType<Robot2SpeechEngine>();
            noWinnerTandus?.SetPendingRoundWinner(null);
            return;
        }

        lastRoundWinnerUsername = winner.Username;
        RegisterPlayerWin(winner.Username, winner.AvatarUrl, winner.CorrectLetters);
        roundScores.Clear();

        // Tandus may have received WordGame.OnGameWon before or after this
        // component. Store the winner independently so its chained champion
        // callout always receives the same chat attribution.
        Robot2SpeechEngine tandus = Robot2SpeechEngine.Instance;
        if (tandus == null)
            tandus = FindObjectOfType<Robot2SpeechEngine>();
        tandus?.SetPendingRoundWinner(lastRoundWinnerUsername);
    }

    private void HandleGameLost()
    {
        roundScores.Clear();
        lastRoundWinnerUsername = null;
        pendingWordGuessWinnerUsername = null;
        pendingWordGuessWinnerAvatarUrl = null;

        Robot2SpeechEngine tandus = Robot2SpeechEngine.Instance;
        if (tandus == null)
            tandus = FindObjectOfType<Robot2SpeechEngine>();
        tandus?.SetPendingRoundWinner(null);
    }

    private RoundPlayerScore FindRoundWinner()
    {
        RoundPlayerScore winner = null;

        foreach (RoundPlayerScore candidate in roundScores.Values)
        {
            if (candidate == null || candidate.CorrectLetters <= 0)
                continue;

            if (winner == null ||
                candidate.CorrectLetters > winner.CorrectLetters ||
                (candidate.CorrectLetters == winner.CorrectLetters &&
                 candidate.LastPointSequence < winner.LastPointSequence))
            {
                winner = candidate;
            }
        }

        return winner;
    }

    /// <summary>
    /// Called after Toy finishes the thank-you for this exact gift event.
    /// All metadata travels on the same RobotEvent instance; no secondary
    /// queue or username/gift-name matching is involved.
    /// </summary>
    public void NotifyToyGiftThankYouCompleted(RobotEvent completedGift)
    {
        if (completedGift == null || completedGift.type != RobotEventType.Gift)
        {
            Debug.LogError(
                "HALL OF FAME | TOY COMPLETION REJECTED | missing or invalid gift event.",
                this
            );
            return;
        }

        string giftEventId = completedGift.giftEventId ?? string.Empty;
        string username = completedGift.username ?? string.Empty;
        string giftName = completedGift.text ?? string.Empty;
        int totalCoins = Mathf.Max(0, completedGift.giftTotalCoins);
        string avatarUrl = completedGift.giftAvatarUrl ?? string.Empty;

        if (string.IsNullOrWhiteSpace(giftEventId) ||
            string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(giftName))
        {
            Debug.LogError(
                "HALL OF FAME | TOY COMPLETION REJECTED | invalid event metadata | " +
                "id=" + giftEventId + " | user=" + username +
                " | gift=" + giftName,
                this
            );
            return;
        }

        Debug.Log(
            "HALL OF FAME | TOY GIFT COMPLETED | id=" + giftEventId +
            " | @" + username + " | gift=" + giftName +
            " | coins=" + totalCoins +
            " | threshold=" + superGiftThresholdCoins,
            this
        );

        if (totalCoins <= 0 || totalCoins < superGiftThresholdCoins)
        {
            Debug.Log(
                "HALL OF FAME | NORMAL GIFT - no presentation | id=" +
                giftEventId + " | coins=" + totalCoins,
                this
            );
            return;
        }

        // Only qualifying gifts need to remain in the deduplication set.
        // Ordinary gifts are never retained, avoiding unbounded growth in a long live.
        if (!processedGiftEventIds.Add(giftEventId))
        {
            Debug.LogWarning(
                "HALL OF FAME | DUPLICATE GIFT EVENT IGNORED | id=" +
                giftEventId + " | @" + username + " | gift=" + giftName,
                this
            );
            return;
        }

        if (!RecordSuperGift(username, avatarUrl, totalCoins))
        {
            Debug.LogError(
                "HALL OF FAME | SUPER GIFT RECORD FAILED | id=" + giftEventId +
                " | @" + username + " | coins=" + totalCoins,
                this
            );
            return;
        }

        Robot2SpeechEngine tandus = Robot2SpeechEngine.Instance;
        if (tandus == null)
            tandus = FindObjectOfType<Robot2SpeechEngine>();

        if (tandus == null)
        {
            Debug.LogError(
                "HALL OF FAME | TANDUS ENGINE NOT FOUND | id=" + giftEventId +
                " | @" + username + " | ranking updated, callout not queued.",
                this
            );
            return;
        }

        // Robot2SpeechEngine identifies this callout from its own job metadata.
        // The unique giftEventId is already deduplicated above in this controller,
        // so the current three-argument queue API is sufficient here.
        bool calloutQueued = tandus.EnqueueSuperGiftCallout(
            username,
            avatarUrl,
            totalCoins
        );

        if (!calloutQueued)
        {
            Debug.LogError(
                "HALL OF FAME | TANDUS CALLOUT QUEUE FAILED | id=" +
                giftEventId + " | @" + username,
                this
            );
            return;
        }

        Debug.Log(
            "HALL OF FAME | TANDUS CALLOUT ACCEPTED | id=" + giftEventId +
            " | @" + username + " | coins=" + totalCoins,
            this
        );
    }

    /// <summary>
    /// Backwards-compatible direct test entry point for the presenter board.
    /// </summary>
    public void RegisterSuperGift(string username, string avatarUrl, int totalCoins)
    {
        if (!RecordSuperGift(username, avatarUrl, totalCoins))
            return;

        QueuePresentation(BoardKind.Presenters);
    }

    private bool RecordSuperGift(string username, string avatarUrl, int totalCoins)
    {
        if (totalCoins < superGiftThresholdCoins || totalCoins <= 0)
            return false;

        string key = NormalizeUserId(username);
        if (string.IsNullOrEmpty(key))
            return false;

        lifetimePresenterCoins.TryGetValue(key, out long lifetimeTotal);
        lifetimeTotal = SafeAdd(lifetimeTotal, totalCoins);
        lifetimePresenterCoins[key] = lifetimeTotal;

        RankingEntry entry = FindEntry(visiblePresenters, key);
        if (entry == null)
        {
            entry = new RankingEntry
            {
                Username = username.Trim(),
                AvatarUrl = avatarUrl ?? string.Empty,
                Value = lifetimeTotal
            };
        }
        else
        {
            visiblePresenters.Remove(entry);
            entry.Value = lifetimeTotal;
            if (!string.IsNullOrWhiteSpace(avatarUrl))
                entry.AvatarUrl = avatarUrl;
        }

        visiblePresenters.Insert(0, entry);
        TrimBoard(visiblePresenters);

        Debug.Log(
            "HALL OF FAME | SUPER GIFT RECORDED | @" + username +
            " | giftCoins=" + totalCoins +
            " | presenterTotal=" + lifetimeTotal +
            " | threshold=" + superGiftThresholdCoins,
            this
        );

        return true;
    }

    /// <summary>
    /// Called by Robot2TTSManager only after Tandus' special audio has
    /// actually started. The castle movement therefore stays synchronized
    /// with the special thank-you, not with gift arrival or Toy's line.
    /// </summary>
    // Backwards-compatible entry point for manual tests.
    public void PresentSuperGiftDuringSpeech(float speechDurationSeconds)
    {
        float holdSeconds = CalculateSuperGiftHoldSeconds(speechDurationSeconds);
        QueuePresentation(BoardKind.Presenters, holdSeconds, "ManualSuperGiftTest");
    }

    /// <summary>
    /// Enqueues exactly one presenter-board presentation for a Tandus super-
    /// gift callout. The job ID is used as an idempotency key because audio
    /// callbacks may be repeated by a restarted or retried playback routine.
    /// </summary>
    public bool PresentSuperGiftDuringSpeech(
        int calloutJobId,
        string username,
        float speechDurationSeconds)
    {
        if (calloutJobId <= 0)
        {
            Debug.LogError(
                "HALL OF FAME | INVALID SUPER GIFT CALLOUT ID | id=" + calloutJobId,
                this
            );
            return false;
        }

        if (acceptedSuperGiftCalloutIds.Contains(calloutJobId))
        {
            Debug.LogWarning(
                $"HALL OF FAME | DUPLICATE PRESENTATION REQUEST IGNORED | " +
                $"calloutId={calloutJobId} user=@{username}",
                this
            );
            return true;
        }

        float holdSeconds = CalculateSuperGiftHoldSeconds(speechDurationSeconds);
        bool queued = QueuePresentation(
            BoardKind.Presenters,
            holdSeconds,
            $"SuperGiftCallout#{calloutJobId} @{username}"
        );

        if (queued)
            acceptedSuperGiftCalloutIds.Add(calloutJobId);

        Debug.Log(
            $"HALL OF FAME | SUPER GIFT PRESENTATION REQUEST | " +
            $"calloutId={calloutJobId} user=@{username} queued={queued}",
            this
        );

        return queued;
    }

    /// <summary>
    /// Opens the Players board only when Tandus actually starts announcing the
    /// round champion. Recording the win and showing the board are deliberately
    /// separate operations: the game remains visible through Toy's and Tandus'
    /// result narration.
    /// </summary>
    public bool PresentRoundWinnerDuringSpeech(
        int calloutJobId,
        string username,
        float speechDurationSeconds)
    {
        if (calloutJobId <= 0 || string.IsNullOrWhiteSpace(username))
        {
            Debug.LogWarning(
                $"HALL OF FAME | ROUND WINNER PRESENTATION REJECTED | " +
                $"calloutId={calloutJobId} username='{username}'",
                this
            );
            return false;
        }

        string cleanUsername = username.Trim().TrimStart('@');

        if (acceptedRoundWinnerCalloutIds.Contains(calloutJobId))
        {
            Debug.LogWarning(
                $"HALL OF FAME | DUPLICATE ROUND WINNER REQUEST IGNORED | " +
                $"calloutId={calloutJobId} user=@{cleanUsername}",
                this
            );
            return true;
        }

        float holdSeconds = CalculateSuperGiftHoldSeconds(speechDurationSeconds);
        bool queued = QueuePresentation(
            BoardKind.Players,
            holdSeconds,
            $"RoundWinner#{calloutJobId} @{cleanUsername}"
        );

        if (queued)
            acceptedRoundWinnerCalloutIds.Add(calloutJobId);

        Debug.Log(
            $"HALL OF FAME | ROUND WINNER PRESENTATION REQUEST | " +
            $"calloutId={calloutJobId} user=@{cleanUsername} queued={queued}",
            this
        );

        return queued;
    }

    private float CalculateSuperGiftHoldSeconds(float speechDurationSeconds)
    {
        float openingDuration = Mathf.Max(
            Mathf.Max(panelSlideDuration, castleEntranceDuration),
            avatarMoveDuration
        );

        // Keep the board visible for the whole Tandus line, then add a little
        // breathing room so the audience can actually see the new presenter.
        return Mathf.Max(0.35f, speechDurationSeconds - openingDuration)
             + superGiftExtraHoldSeconds;
    }

    private void RegisterPlayerWin(string username, string avatarUrl, int correctLetters)
    {
        string key = NormalizeUserId(username);
        if (string.IsNullOrEmpty(key))
            return;

        lifetimePlayerWins.TryGetValue(key, out long totalWins);
        totalWins = SafeAdd(totalWins, 1);
        lifetimePlayerWins[key] = totalWins;

        RankingEntry entry = FindEntry(visiblePlayers, key);
        if (entry != null)
        {
            // Returning visible winner: keep their current position and update
            // the win counter instead of creating a duplicate portrait.
            entry.Value = totalWins;
            if (!string.IsNullOrWhiteSpace(avatarUrl))
                entry.AvatarUrl = avatarUrl;
        }
        else
        {
            entry = new RankingEntry
            {
                Username = username.Trim(),
                AvatarUrl = avatarUrl ?? string.Empty,
                Value = totalWins
            };
            visiblePlayers.Insert(0, entry);
            TrimBoard(visiblePlayers);
        }

        Debug.Log(
            "HALL OF FAME | ROUND WINNER | @" + username +
            " | correctLetters=" + correctLetters +
            " | totalWins=" + totalWins,
            this
        );

        // Do not open the Hall here. Tandus requests the Players board only
        // when its dedicated champion-announcement audio actually starts.
    }

    private static RankingEntry FindEntry(List<RankingEntry> entries, string userKey)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (string.Equals(
                    NormalizeUserId(entries[i].Username),
                    userKey,
                    StringComparison.OrdinalIgnoreCase))
                return entries[i];
        }

        return null;
    }

    private static void TrimBoard(List<RankingEntry> entries)
    {
        while (entries.Count > 3)
        {
            RankingEntry removed = entries[entries.Count - 1];
            entries.RemoveAt(entries.Count - 1);
            if (removed != null && removed.Card != null && removed.Card.Root != null)
                UnityEngine.Object.Destroy(removed.Card.Root.gameObject);
        }
    }

    private bool QueuePresentation(
        BoardKind board,
        float holdSeconds = -1f,
        string source = "")
    {
        if (!referencesValid)
        {
            // Re-check in case scene objects were assigned/rebuilt while the
            // controller remained alive.
            ValidateSceneReferences();
        }

        if (!referencesValid)
        {
            Debug.LogError(
                "HALL OF FAME | PRESENTATION REJECTED | scene references are incomplete | source=" + source,
                this
            );
            return false;
        }

        PendingPresentation request = new PendingPresentation(
            nextPresentationSequence++,
            board,
            holdSeconds,
            source
        );
        presentationQueue.Enqueue(request);

        Debug.Log(
            $"HALL OF FAME | PRESENTATION QUEUED | seq={request.Sequence} " +
            $"board={board} pending={presentationQueue.Count} " +
            $"runnerActive={presentationRunnerActive} source={request.Source}",
            this
        );

        // Intentionally defer execution to Update/OnEnable. Starting a Unity
        // coroutine here would execute its first segment synchronously inside
        // the Tandus audio-start callback.
        return true;
    }

    private void StartPresentationQueueIfNeeded()
    {
        if (!isActiveAndEnabled ||
            presentationRunnerActive ||
            presentationCoroutine != null ||
            presentationQueue.Count == 0 ||
            Time.realtimeSinceStartup < presentationRetryNotBefore)
        {
            return;
        }

        presentationRunnerActive = true;
        presentationCoroutine = StartCoroutine(ProcessPresentationQueue());
    }

    private IEnumerator ProcessPresentationQueue()
    {
        try
        {
            while (presentationQueue.Count > 0)
            {
                // Peek instead of dequeue: if this component is disabled or
                // the coroutine is interrupted, the unfinished request stays
                // at the head and is resumed rather than silently discarded.
                PendingPresentation request = presentationQueue.Peek();

                // Always yield before touching the UI. This prevents the panel
                // activation and layout callbacks from running inline inside
                // Robot2TTSManager.PlaybackRoutine's audio-start callback.
                yield return null;

                Debug.Log(
                    $"HALL OF FAME | PRESENTATION START | seq={request.Sequence} " +
                    $"board={request.Board} pending={presentationQueue.Count - 1} " +
                    $"source={request.Source}",
                    this
                );

                Canvas.ForceUpdateCanvases();

                // Prepare both rankings before revealing the castle. A single
                // broken avatar card must not abort the entire presentation.
                List<AvatarCard> newCards = new List<AvatarCard>(6);
                newCards.AddRange(PrepareBoardSafely(BoardKind.Players));
                newCards.AddRange(PrepareBoardSafely(BoardKind.Presenters));

                if (hallOfFameRoot == null)
                {
                    Debug.LogError(
                        $"HALL OF FAME | PRESENTATION FAILED | seq={request.Sequence} root is NULL",
                        this
                    );
                    presentationRetryNotBefore = Time.realtimeSinceStartup + 2f;
                    yield break;
                }

                hallOfFameRoot.transform.localPosition = hallOfFameHomePosition;
                hallOfFameRoot.transform.localScale = Vector3.zero;
                hallOfFameRoot.SetActive(true);

                // Give OnEnable/layout callbacks one frame to settle before
                // checking hierarchy/canvas visibility and starting animation.
                yield return null;
                Canvas.ForceUpdateCanvases();
                LogPresentationVisibility(request, "AFTER_ACTIVATION");

                if (!hallOfFameRoot.activeInHierarchy)
                {
                    Debug.LogError(
                        $"HALL OF FAME | PRESENTATION BLOCKED | seq={request.Sequence} " +
                        "root.activeInHierarchy is FALSE. Check inactive parent objects.",
                        this
                    );
                    presentationRetryNotBefore = Time.realtimeSinceStartup + 2f;
                    yield break;
                }

                if (newCards.Count > 0)
                    StartCoroutine(PulseNewAvatarCards(newCards));

                Coroutine panelOpen = gamePanelToSlide != null
                    ? StartCoroutine(AnimateGamePanel(true))
                    : null;

                if (hallOfFameRoot != null)
                    yield return AnimateCastleScale(true);

                if (panelOpen != null)
                    yield return panelOpen;

                Canvas.ForceUpdateCanvases();
                LogPresentationVisibility(request, "OPEN_COMPLETE");

                Debug.Log(
                    $"HALL OF FAME | OPEN COMPLETE | seq={request.Sequence} board={request.Board}",
                    this
                );

                yield return new WaitForEndOfFrame();
                Canvas.ForceUpdateCanvases();
                RefreshAvatarCardPositions();

                float requestedHold = request.HoldSeconds >= 0f
                    ? request.HoldSeconds
                    : panelHoldSeconds;
                float holdDuration = Mathf.Max(requestedHold, minimumPanelHoldSeconds);

                float held = 0f;
                while (held < holdDuration)
                {
                    held += Time.unscaledDeltaTime;
                    yield return null;
                }

                Debug.Log(
                    $"HALL OF FAME | HOLD COMPLETE | seq={request.Sequence} board={request.Board}",
                    this
                );

                Coroutine panelClose = gamePanelToSlide != null
                    ? StartCoroutine(AnimateGamePanel(false))
                    : null;

                if (hallOfFameRoot != null)
                    yield return AnimateCastleScale(false);

                if (panelClose != null)
                    yield return panelClose;

                RestoreHallOfFameVisuals();

                // Remove the request only after its full open/hold/close cycle.
                if (presentationQueue.Count > 0 &&
                    ReferenceEquals(presentationQueue.Peek(), request))
                {
                    presentationQueue.Dequeue();
                }
                else
                {
                    Debug.LogError(
                        $"HALL OF FAME | QUEUE ORDER ERROR | seq={request.Sequence} " +
                        "head request changed before completion.",
                        this
                    );
                }

                Debug.Log(
                    $"HALL OF FAME | PRESENTATION COMPLETE | seq={request.Sequence} " +
                    $"board={request.Board} remaining={presentationQueue.Count}",
                    this
                );

                float gap = 0f;
                while (gap < 0.18f)
                {
                    gap += Time.unscaledDeltaTime;
                    yield return null;
                }
            }
        }
        finally
        {
            presentationCoroutine = null;
            presentationRunnerActive = false;

            if (isActiveAndEnabled)
                RestoreHallOfFameVisuals();

            // The Update loop starts the next queued request on a fresh frame.
            // Do not recursively start another coroutine from this finally block.
        }
    }

    private void LogPresentationVisibility(PendingPresentation request, string stage)
    {
        if (hallOfFameRoot == null)
            return;

        Canvas parentCanvas = hallOfFameRoot.transform.GetComponentInParent<Canvas>(true);
        Canvas[] childCanvases = hallOfFameRoot.GetComponentsInChildren<Canvas>(true);
        CanvasGroup[] groups = hallOfFameRoot.GetComponentsInChildren<CanvasGroup>(true);

        bool hasActiveCanvas = parentCanvas != null && parentCanvas.isActiveAndEnabled;
        int activeChildCanvasCount = 0;
        for (int i = 0; i < childCanvases.Length; i++)
        {
            if (childCanvases[i] != null && childCanvases[i].isActiveAndEnabled)
                activeChildCanvasCount++;
        }
        hasActiveCanvas |= activeChildCanvasCount > 0;

        float minimumCanvasGroupAlpha = 1f;
        bool hasNearlyTransparentGroup = false;
        for (int i = 0; i < groups.Length; i++)
        {
            CanvasGroup group = groups[i];
            if (group == null || !group.isActiveAndEnabled)
                continue;

            minimumCanvasGroupAlpha = Mathf.Min(minimumCanvasGroupAlpha, group.alpha);
            if (group.alpha <= 0.001f)
                hasNearlyTransparentGroup = true;
        }

        int sortingOrder = parentCanvas != null ? parentCanvas.sortingOrder : -1;
        string parentCanvasName = parentCanvas != null ? parentCanvas.name : "NONE";

        Debug.Log(
            $"HALL OF FAME | VISIBILITY CHECK | seq={request.Sequence} stage={stage} " +
            $"rootActiveSelf={hallOfFameRoot.activeSelf} " +
            $"rootActiveInHierarchy={hallOfFameRoot.activeInHierarchy} " +
            $"rootScale={hallOfFameRoot.transform.localScale} " +
            $"parentCanvas={parentCanvasName} canvasEnabled={hasActiveCanvas} " +
            $"sortingOrder={sortingOrder} activeChildCanvases={activeChildCanvasCount} " +
            $"canvasGroups={groups.Length} minCanvasGroupAlpha={minimumCanvasGroupAlpha:0.###}",
            this
        );

        if (!hasActiveCanvas)
        {
            Debug.LogWarning(
                $"HALL OF FAME | VISIBILITY WARNING | seq={request.Sequence} no active Canvas found on root or parents.",
                this
            );
        }

        if (hasNearlyTransparentGroup)
        {
            Debug.LogWarning(
                $"HALL OF FAME | VISIBILITY WARNING | seq={request.Sequence} " +
                "an active CanvasGroup has alpha near zero.",
                this
            );
        }
    }

    private List<AvatarCard> PrepareBoardSafely(BoardKind board)
    {
        try
        {
            return PrepareBoard(board);
        }
        catch (Exception ex)
        {
            Debug.LogError(
                $"HALL OF FAME | BOARD PREPARATION ERROR | board={board} | {ex}",
                this
            );

            return new List<AvatarCard>();
        }
    }

    private void RestoreHallOfFameVisuals()
    {
        if (gamePanelToSlide != null)
            gamePanelToSlide.anchoredPosition = gamePanelHomePosition;

        if (hallOfFameRoot != null)
        {
            hallOfFameRoot.transform.localPosition = hallOfFameHomePosition;
            hallOfFameRoot.transform.localScale = hallOfFameHomeScale;
            hallOfFameRoot.SetActive(false);
        }
    }

    private void RefreshAvatarCardPositions()
    {
        RefreshBoardAvatarPositions(BoardKind.Players, visiblePlayers, playerAvatarTargets);
        RefreshBoardAvatarPositions(BoardKind.Presenters, visiblePresenters, presenterAvatarTargets);
    }

    private void RefreshBoardAvatarPositions(
        BoardKind board,
        List<RankingEntry> entries,
        RectTransform[] targets)
    {
        if (entries == null || targets == null || avatarLayer == null)
            return;

        int count = Mathf.Min(entries.Count, Mathf.Min(3, targets.Length));
        for (int i = 0; i < count; i++)
        {
            RankingEntry entry = entries[i];
            RectTransform target = targets[i];

            if (entry == null || entry.Card == null ||
                entry.Card.Root == null || target == null)
                continue;

            // Convert the target's FINAL world-space center into Avatar Layer
            // local space. Presenter offsets are applied independently per slot.
            PresenterAvatarAdjustment adjustment = board == BoardKind.Presenters
                ? GetPresenterAdjustment(i)
                : null;
            entry.Card.Root.localPosition = GetTargetLocalPosition(target, adjustment);
            entry.Card.Root.localRotation = GetTargetLocalRotation(target);
        }
    }

    private List<AvatarCard> PrepareBoard(BoardKind board)
    {
        List<RankingEntry> entries = board == BoardKind.Players
            ? visiblePlayers
            : visiblePresenters;

        RectTransform[] targets = board == BoardKind.Players
            ? playerAvatarTargets
            : presenterAvatarTargets;

        List<AvatarCard> newCards = new List<AvatarCard>(3);
        for (int i = 0; i < entries.Count && i < 3; i++)
        {
            RankingEntry entry = entries[i];
            if (entry == null)
                continue;

            try
            {
                if (targets == null || i >= targets.Length || targets[i] == null)
                {
                    Debug.LogError(
                        $"HALL OF FAME | MISSING AVATAR TARGET | board={board} index={i}",
                        this
                    );
                    continue;
                }

                // Rebuild cards whose root or RawImage was destroyed externally.
                // A stale AvatarCard wrapper must never abort the next board.
                bool cardIsBroken =
                    entry.Card == null ||
                    entry.Card.Root == null ||
                    entry.Card.AvatarImage == null;

                PresenterAvatarAdjustment adjustment = board == BoardKind.Presenters
                    ? GetPresenterAdjustment(i)
                    : null;

                if (cardIsBroken)
                {
                    if (entry.Card != null && entry.Card.Root != null)
                        Destroy(entry.Card.Root.gameObject);

                    entry.Card = CreateAvatarCard(entry, targets[i], adjustment);
                }

                if (entry.Card == null ||
                    entry.Card.Root == null ||
                    entry.Card.AvatarImage == null)
                {
                    Debug.LogError(
                        $"HALL OF FAME | AVATAR CARD REBUILD FAILED | " +
                        $"board={board} index={i} user={entry.Username}",
                        this
                    );
                    continue;
                }

                // Older versions created username/stat labels under each portrait.
                // Remove any already-existing labels from reused runtime cards too.
                RemoveLegacyCardText(entry.Card);

                // Re-apply this slot's own settings. This also handles ranking
                // changes where an existing card moves from one presenter slot to another.
                ConfigureAvatarCard(entry.Card, targets[i], adjustment);

                // The card keeps its own adjustment reference so each portrait
                // receives its own crop even when multiple users share a cached URL.
                QueueAvatarTexture(
                    entry.AvatarUrl,
                    entry.Card.AvatarImage,
                    entry.Card.PresenterAdjustment
                );

                // New cards are placed before becoming visible.
                entry.Card.Root.localScale = Vector3.one;
                entry.Card.Root.localScale = Vector3.one;

                if (entry.Card.CanvasGroup != null)
                    entry.Card.CanvasGroup.alpha = 1f;

                if (entry.Card.IsNew)
                {
                    newCards.Add(entry.Card);
                    entry.Card.IsNew = false;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError(
                    $"HALL OF FAME | AVATAR ENTRY ERROR | board={board} " +
                    $"index={i} user={entry.Username} | {ex}",
                    this
                );
            }
        }

        Debug.Log(
            "HALL OF FAME | BOARD PREPARED | board=" + board +
            " | entries=" + entries.Count +
            " | newPulsingPhotos=" + newCards.Count,
            this
        );

        return newCards;
    }

    private IEnumerator PulseNewAvatarCards(List<AvatarCard> cards)
    {
        if (cards == null || cards.Count == 0)
            yield break;

        int cycles = Mathf.Max(1, newAvatarPulseCycles);
        float halfDuration = Mathf.Max(0.05f, newAvatarPulseHalfCycle);
        float peak = Mathf.Max(1.01f, newAvatarPulseScale);

        for (int cycle = 0; cycle < cycles; cycle++)
        {
            // Pulse up.
            float elapsed = 0f;
            while (elapsed < halfDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / halfDuration);
                float eased = t * t * (3f - 2f * t);
                SetCardScale(cards, Mathf.Lerp(1f, peak, eased));
                yield return null;
            }

            // Pulse back to the normal size.
            elapsed = 0f;
            while (elapsed < halfDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / halfDuration);
                float eased = t * t * (3f - 2f * t);
                SetCardScale(cards, Mathf.Lerp(peak, 1f, eased));
                yield return null;
            }
        }

        SetCardScale(cards, 1f);
    }

    private static void SetCardScale(List<AvatarCard> cards, float scale)
    {
        if (cards == null)
            return;

        for (int i = 0; i < cards.Count; i++)
        {
            if (cards[i] != null && cards[i].Root != null)
                cards[i].Root.localScale = Vector3.one * scale;
        }
    }

    private Vector3 GetCastleZeroScalePosition()
    {
        // Place the castle's collapsed pivot at the bottom edge of the gameplay
        // panel in its HOME position. The castle's 100% position is not changed.
        if (hallOfFameRoot == null || gamePanelToSlide == null)
            return hallOfFameHomePosition;

        Vector3[] panelCorners = new Vector3[4];
        gamePanelToSlide.GetWorldCorners(panelCorners);

        // Unity corner order: bottom-left, top-left, top-right, bottom-right.
        Vector3 panelBottomCenter = (panelCorners[0] + panelCorners[3]) * 0.5f;

        // The panel may already be moving when this is called. Convert its
        // current bottom edge to the world position it has at gamePanelHomePosition.
        Vector2 homeDelta = gamePanelHomePosition - gamePanelToSlide.anchoredPosition;
        Vector3 parentLocalDelta = new Vector3(homeDelta.x, homeDelta.y, 0f);

        Transform panelParent = gamePanelToSlide.parent;
        if (panelParent != null)
            panelBottomCenter += panelParent.TransformVector(parentLocalDelta);
        else
            panelBottomCenter += parentLocalDelta;

        // Convert the panel's world-space bottom edge into the castle parent's
        // local space. Only Y is used: castle X/Z remain exactly as authored.
        Transform castleParent = hallOfFameRoot.transform.parent;
        Vector3 panelBottomInCastleParent = castleParent != null
            ? castleParent.InverseTransformPoint(panelBottomCenter)
            : panelBottomCenter;

        Vector3 zeroScalePosition = hallOfFameHomePosition;
        zeroScalePosition.y = panelBottomInCastleParent.y;
        return zeroScalePosition;
    }

    private IEnumerator AnimateCastleScale(bool opening)
    {
        if (hallOfFameRoot == null)
            yield break;

        Transform castle = hallOfFameRoot.transform;
        Vector3 fullScale = hallOfFameHomeScale;
        Vector3 homePosition = hallOfFameHomePosition;
        Vector3 zeroScalePosition = GetCastleZeroScalePosition();

        float duration = opening
            ? Mathf.Max(0.05f, castleEntranceDuration)
            : Mathf.Max(0.05f, castleExitDuration);

        if (opening)
        {
            // Start at the gameplay panel's bottom edge (0%) and finish at the
            // original castle transform (100%). The 100% position is untouched.
            Vector3 startScale = Vector3.zero;
            Vector3 targetScale = fullScale;

            castle.localPosition = zeroScalePosition;
            castle.localScale = startScale;

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float eased = 1f - Mathf.Pow(1f - t, 3f);
                float overshoot = 0.045f * Mathf.Sin(Mathf.PI * t);

                castle.localScale = Vector3.LerpUnclamped(startScale, targetScale, eased)
                                  + fullScale * overshoot;
                castle.localPosition = Vector3.LerpUnclamped(
                    zeroScalePosition,
                    homePosition,
                    eased
                );

                yield return null;
            }

            castle.localPosition = homePosition;
            castle.localScale = targetScale;
            yield break;
        }

        // Zoom-out reverses the same path: 100% remains at the original scene
        // position, while 0% lands at the gameplay panel's bottom edge.
        Vector3 exitStartScale = castle.localScale;
        Vector3 exitStartPosition = homePosition;

        float elapsedOut = 0f;
        while (elapsedOut < duration)
        {
            elapsedOut += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsedOut / duration);
            float eased = t * t * (3f - 2f * t);

            castle.localScale = Vector3.LerpUnclamped(
                exitStartScale,
                Vector3.zero,
                eased
            );
            castle.localPosition = Vector3.LerpUnclamped(
                exitStartPosition,
                zeroScalePosition,
                eased
            );

            yield return null;
        }

        castle.localPosition = zeroScalePosition;
        castle.localScale = Vector3.zero;
    }

    private IEnumerator AnimateGamePanel(bool upward)
    {
        Vector2 start = gamePanelToSlide.anchoredPosition;
        Vector2 target = upward ? gamePanelShownPosition : gamePanelHomePosition;
        float elapsed = 0f;
        float duration = Mathf.Max(
            Mathf.Max(0.05f, panelSlideDuration),
            upward ? castleEntranceDuration : castleExitDuration
        );

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            if (useSmoothStep)
                t = t * t * (3f - 2f * t);

            gamePanelToSlide.anchoredPosition = Vector2.LerpUnclamped(start, target, t);
            yield return null;
        }

        gamePanelToSlide.anchoredPosition = target;
    }

    private AvatarCard CreateAvatarCard(
        RankingEntry entry,
        RectTransform target,
        PresenterAvatarAdjustment presenterAdjustment)
    {
        Vector2 avatarSize = GetAvatarSize(target, presenterAdjustment);
        Debug.Log(
            "HALL OF FAME | AVATAR TARGET GEOMETRY | target=" +
            (target != null ? target.name : "NULL") +
            " | targetRect=" + (target != null ? target.rect.size.ToString() : "n/a") +
            " | avatarLayerSize=" + avatarSize,
            this
        );

        GameObject rootObject = new GameObject(
            "HOF_Avatar_" + SafeObjectName(entry.Username),
            typeof(RectTransform),
            typeof(CanvasGroup)
        );

        RectTransform root = rootObject.GetComponent<RectTransform>();
        root.SetParent(avatarLayer, false);
        root.anchorMin = new Vector2(0.5f, 0.5f);
        root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0.5f, 0.5f);
        root.sizeDelta = avatarSize;
        root.localScale = Vector3.one;
        root.localPosition = GetTargetLocalPosition(target, presenterAdjustment);
        root.localRotation = GetTargetLocalRotation(target);

        CanvasGroup canvasGroup = rootObject.GetComponent<CanvasGroup>();
        canvasGroup.alpha = 1f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;

        GameObject maskObject = new GameObject(
            "CircularMask",
            typeof(RectTransform),
            typeof(Image),
            typeof(Mask)
        );
        RectTransform maskRect = maskObject.GetComponent<RectTransform>();
        maskRect.SetParent(root, false);
        maskRect.anchorMin = new Vector2(0.5f, 0.5f);
        maskRect.anchorMax = new Vector2(0.5f, 0.5f);
        maskRect.pivot = new Vector2(0.5f, 0.5f);
        maskRect.sizeDelta = avatarSize;
        maskRect.anchoredPosition = Vector2.zero;

        Image maskImage = maskObject.GetComponent<Image>();
        maskImage.sprite = GetCircleMaskSprite();
        maskImage.color = Color.white;
        maskImage.raycastTarget = false;

        Mask mask = maskObject.GetComponent<Mask>();
        mask.showMaskGraphic = false;

        GameObject imageObject = new GameObject(
            "ProfileImage",
            typeof(RectTransform),
            typeof(RawImage)
        );
        RectTransform imageRect = imageObject.GetComponent<RectTransform>();
        imageRect.SetParent(maskRect, false);
        imageRect.anchorMin = Vector2.zero;
        imageRect.anchorMax = Vector2.one;
        float imageBorder = presenterAdjustment != null
            ? Mathf.Max(0f, presenterAdjustment.border)
            : Mathf.Max(0f, avatarBorder);
        imageRect.offsetMin = new Vector2(imageBorder, imageBorder);
        imageRect.offsetMax = new Vector2(-imageBorder, -imageBorder);

        RawImage rawImage = imageObject.GetComponent<RawImage>();
        rawImage.color = Color.white;
        rawImage.raycastTarget = false;

        AvatarCard card = new AvatarCard
        {
            Root = root,
            Target = target,
            CanvasGroup = canvasGroup,
            AvatarImage = rawImage,
            PresenterAdjustment = presenterAdjustment,
            IsNew = true
        };

        return card;
    }

    private void ConfigureAvatarCard(
        AvatarCard card,
        RectTransform target,
        PresenterAvatarAdjustment presenterAdjustment)
    {
        if (card == null || card.Root == null || target == null)
            return;

        card.Target = target;
        card.PresenterAdjustment = presenterAdjustment;

        Vector2 avatarSize = GetAvatarSize(target, presenterAdjustment);
        card.Root.sizeDelta = avatarSize;
        card.Root.localPosition = GetTargetLocalPosition(target, presenterAdjustment);
        card.Root.localRotation = GetTargetLocalRotation(target);

        RectTransform maskRect = card.Root.Find("CircularMask") as RectTransform;
        if (maskRect != null)
            maskRect.sizeDelta = avatarSize;

        if (card.AvatarImage != null)
        {
            float imageBorder = presenterAdjustment != null
                ? Mathf.Max(0f, presenterAdjustment.border)
                : Mathf.Max(0f, avatarBorder);
            RectTransform imageRect = card.AvatarImage.rectTransform;
            imageRect.offsetMin = new Vector2(imageBorder, imageBorder);
            imageRect.offsetMax = new Vector2(-imageBorder, -imageBorder);

            if (presenterAdjustment != null && card.AvatarImage.texture is Texture2D texture)
                ApplyAvatarTexture(card.AvatarImage, texture, presenterAdjustment);
        }
    }

    private void RemoveLegacyCardText(AvatarCard card)
    {
        if (card == null || card.Root == null)
            return;

        TMP_Text[] oldLabels = card.Root.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < oldLabels.Length; i++)
        {
            if (oldLabels[i] == null)
                continue;

            // Hide immediately so an old username cannot flash for one frame.
            oldLabels[i].gameObject.SetActive(false);
            Destroy(oldLabels[i].gameObject);
        }
    }

    private Vector2 GetAvatarSize(
        RectTransform target,
        PresenterAvatarAdjustment presenterAdjustment)
    {
        if (target == null || avatarLayer == null)
        {
            float fallback = Mathf.Max(16f, fallbackAvatarDiameter);
            return new Vector2(fallback, fallback);
        }

        // Convert width AND height independently into Avatar Layer local units.
        // Do not collapse them to one scalar: Avatar Layer can have a different
        // X/Y scale from the castle artwork. Using one local diameter stretches
        // a circular portrait into an oval (the problem visible in the capture).
        Vector3 worldWidth = target.TransformVector(Vector3.right * target.rect.width);
        Vector3 worldHeight = target.TransformVector(Vector3.up * target.rect.height);
        Vector3 localWidth = avatarLayer.InverseTransformVector(worldWidth);
        Vector3 localHeight = avatarLayer.InverseTransformVector(worldHeight);

        float width = localWidth.magnitude;
        float height = localHeight.magnitude;
        if (width <= 1f || height <= 1f)
        {
            float fallback = Mathf.Max(16f, fallbackAvatarDiameter);
            return new Vector2(fallback, fallback);
        }

        // TOP JOGADORES keep their previous global sizing. Each presenter
        // portrait gets an independent fill value from the Inspector.
        float fill = presenterAdjustment != null
            ? Mathf.Clamp(presenterAdjustment.fill, 0.65f, 1.10f)
            : Mathf.Clamp(avatarTargetFill, 0.65f, 0.82f);
        return new Vector2(
            Mathf.Max(16f, width * fill),
            Mathf.Max(16f, height * fill)
        );
    }

    private Vector3 GetTargetLocalPosition(
        RectTransform target,
        PresenterAvatarAdjustment presenterAdjustment = null)
    {
        if (target == null || avatarLayer == null)
            return Vector3.zero;

        Vector3 worldCenter = target.TransformPoint(target.rect.center);
        if (presenterAdjustment != null)
        {
            // Offsets are normalized to the target circle, so their effect stays
            // proportional when the stream resolution or Canvas scale changes.
            Vector3 targetLocalOffset = new Vector3(
                target.rect.width * presenterAdjustment.offsetX,
                target.rect.height * presenterAdjustment.offsetY,
                0f
            );
            worldCenter += target.TransformVector(targetLocalOffset);
        }

        return avatarLayer.InverseTransformPoint(worldCenter);
    }

    private Quaternion GetTargetLocalRotation(RectTransform target)
    {
        if (target == null || avatarLayer == null)
            return Quaternion.identity;

        return Quaternion.Inverse(avatarLayer.rotation) * target.rotation;
    }

    private void QueueAvatarTexture(
        string avatarUrl,
        RawImage target,
        PresenterAvatarAdjustment presenterAdjustment)
    {
        if (string.IsNullOrWhiteSpace(avatarUrl) || target == null)
            return;

        if (avatarTextureCache.TryGetValue(avatarUrl, out Texture2D cached) && cached != null)
        {
            ApplyAvatarTexture(target, cached, presenterAdjustment);
            return;
        }

        if (!pendingAvatarImages.TryGetValue(
                avatarUrl,
                out List<PendingAvatarImage> waiting))
        {
            waiting = new List<PendingAvatarImage>();
            pendingAvatarImages.Add(avatarUrl, waiting);
        }

        bool alreadyWaiting = false;
        for (int i = 0; i < waiting.Count; i++)
        {
            if (waiting[i] != null && waiting[i].Image == target)
            {
                // A card can move to another ranking slot while its photo is
                // downloading. Keep the pending texture request aligned with
                // the slot's newest Inspector adjustment.
                waiting[i].PresenterAdjustment = presenterAdjustment;
                alreadyWaiting = true;
                break;
            }
        }

        if (!alreadyWaiting)
        {
            waiting.Add(new PendingAvatarImage
            {
                Image = target,
                PresenterAdjustment = presenterAdjustment
            });
        }

        if (waiting.Count == 1)
            StartCoroutine(DownloadAvatarTexture(avatarUrl));
    }

    private void ApplyAvatarTexture(
        RawImage target,
        Texture2D texture,
        PresenterAvatarAdjustment presenterAdjustment)
    {
        if (target == null || texture == null)
            return;

        target.texture = texture;

        if (presenterAdjustment == null)
        {
            // Preserve TOP JOGADORES rendering exactly as it was.
            target.uvRect = new Rect(0f, 0f, 1f, 1f);
            return;
        }

        // TikTok profile images can arrive in different aspect ratios. Crop to
        // COVER instead of stretching the entire photo into a square avatar.
        // This keeps faces and other subjects proportional inside the circle.
        RectTransform imageRect = target.rectTransform;
        float targetWidth = Mathf.Max(1f, imageRect.rect.width);
        float targetHeight = Mathf.Max(1f, imageRect.rect.height);
        float targetAspect = targetWidth / targetHeight;
        float textureAspect = (float)texture.width / Mathf.Max(1, texture.height);

        float uvWidth = 1f;
        float uvHeight = 1f;
        if (textureAspect > targetAspect)
            uvWidth = targetAspect / textureAspect;
        else if (textureAspect < targetAspect)
            uvHeight = textureAspect / targetAspect;

        float zoom = Mathf.Max(1f, presenterAdjustment.zoom);
        uvWidth = Mathf.Clamp01(uvWidth / zoom);
        uvHeight = Mathf.Clamp01(uvHeight / zoom);

        float availableX = 1f - uvWidth;
        float availableY = 1f - uvHeight;
        float x = availableX * 0.5f +
            availableX * 0.5f * Mathf.Clamp(presenterAdjustment.horizontalFocus, -1f, 1f);
        float y = availableY * 0.5f +
            availableY * 0.5f * Mathf.Clamp(presenterAdjustment.verticalFocus, -1f, 1f);

        target.uvRect = new Rect(x, y, uvWidth, uvHeight);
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
                {
                    texture = TikTokAvatarDownloadUtility.DecodeTexture(
                        request.downloadHandler != null
                            ? request.downloadHandler.data
                            : null,
                        out decodeError
                    );
                }

                if (texture == null)
                {
                    Debug.LogWarning(
                        "HALL OF FAME | Avatar attempt " + attempt + "/" +
                        maxAttempts + " failed | HTTP=" + request.responseCode +
                        " | error=" + request.error +
                        " | decodeError=" + (decodeError ?? "n/a") +
                        " | " + TikTokAvatarDownloadUtility.DescribeResponse(request),
                        this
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
                "HALL OF FAME | Avatar unavailable after " + maxAttempts +
                " attempts. Download or WebP/image decoding failed.",
                this
            );
            pendingAvatarImages.Remove(avatarUrl);
            yield break;
        }

        texture.name = "HallOfFame_Avatar";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        avatarTextureCache[avatarUrl] = texture;

        if (pendingAvatarImages.TryGetValue(
                avatarUrl,
                out List<PendingAvatarImage> waiting))
        {
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                PendingAvatarImage pending = waiting[i];
                if (pending != null && pending.Image != null)
                {
                    ApplyAvatarTexture(
                        pending.Image,
                        texture,
                        pending.PresenterAdjustment
                    );
                }
            }
        }

        pendingAvatarImages.Remove(avatarUrl);
    }

    private Sprite GetCircleMaskSprite()
    {
        if (circleMaskSprite != null)
            return circleMaskSprite;

        const int size = 128;
        circleMaskTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        circleMaskTexture.name = "HallOfFame_CircleMask";
        circleMaskTexture.wrapMode = TextureWrapMode.Clamp;
        circleMaskTexture.filterMode = FilterMode.Bilinear;

        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.5f - 1f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), center);
                float alpha = Mathf.Clamp01(radius + 0.5f - distance);
                circleMaskTexture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        circleMaskTexture.Apply(false, false);
        circleMaskSprite = Sprite.Create(
            circleMaskTexture,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            size
        );
        circleMaskSprite.name = "HallOfFame_CircleMask_Sprite";
        return circleMaskSprite;
    }

    private void RestorePanelsImmediately()
    {
        RestoreHallOfFameVisuals();
        presentationQueue.Clear();
        presentationRunnerActive = false;
        presentationCoroutine = null;
        presentationRetryNotBefore = 0f;
        acceptedSuperGiftCalloutIds.Clear();
    }

    private static long SafeAdd(long current, long amount)
    {
        if (amount > 0 && current > long.MaxValue - amount)
            return long.MaxValue;
        return current + amount;
    }

    private static string NormalizeUserId(string username)
    {
        return (username ?? string.Empty).Trim().TrimStart('@');
    }

    private static string SafeObjectName(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "Viewer";

        string result = value.Replace("/", "_").Replace("\\", "_").Replace(" ", "_");
        return result.Length > 28 ? result.Substring(0, 28) : result;
    }
}

}
