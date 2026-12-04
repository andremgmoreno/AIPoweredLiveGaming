namespace AIPoweredLiveGaming
{
using UnityEngine;

/// <summary>
/// Adds low-key Tandus visor expressions only when the show is genuinely idle.
/// It does not move Tandus, enqueue speech, or change any game event behaviour.
/// Toy's existing speech-start hook already looks toward the audience; the
/// Robot2SpeechEngine idle-reply hook makes Toy look toward Tandus.
/// </summary>
[DisallowMultipleComponent]
public sealed class TandusIdleVisorAnimator : MonoBehaviour
{
    [Header("References (auto-found when empty)")]
    [SerializeField] private TandusVisorController visor;
    [SerializeField] private WordGame wordGame;
    [SerializeField] private RobotVoiceManager voiceManager;
    [SerializeField] private RobotSpeechEngine toySpeech;
    [SerializeField] private Robot2SpeechEngine tandusSpeech;

    [Header("Idle visor expressions")]
    [Tooltip("Existing XiaoZhi EmojiWidget emotions. These are used only during quiet idle periods.")]
    [SerializeField] private TandusVisorController.TandusEmotion[] idleExpressions =
    {
        TandusVisorController.TandusEmotion.Thinking,
        TandusVisorController.TandusEmotion.Relaxed,
        TandusVisorController.TandusEmotion.Loving,
        TandusVisorController.TandusEmotion.Funny,
        TandusVisorController.TandusEmotion.Cool,
        TandusVisorController.TandusEmotion.Winking
    };

    [SerializeField, Min(1f)] private float secondsBetweenExpressions = 5f;
    [SerializeField, Min(0f)] private float gameEventQuietPeriod = 2.5f;
    [SerializeField] private bool logStateChanges = true;

    private float nextExpressionAt;
    private float activityHoldUntil;
    private int expressionIndex = -1;
    private bool wasShowingIdleExpressions;
    private bool subscribed;

    private void Awake()
    {
        ResolveReferences();
    }

    private void OnEnable()
    {
        ResolveReferences();
        SubscribeToGameEvents();
        activityHoldUntil = Time.realtimeSinceStartup + 1f;
    }

    private void OnDisable()
    {
        UnsubscribeFromGameEvents();

        // Restore the normal face only if Tandus is not currently speaking.
        // Active game/speech expressions remain owned by their existing systems.
        if (wasShowingIdleExpressions &&
            visor != null &&
            !visor.IsSpeakingFaceActive &&
            (voiceManager == null || !voiceManager.IsTandusSpeaking))
        {
            visor.SetIdle();
        }

        wasShowingIdleExpressions = false;
    }

    private void Update()
    {
        ResolveReferences();

        if (!CanShowIdleExpressions())
        {
            StopIdleExpressionsIfNeeded();
            return;
        }

        if (!wasShowingIdleExpressions)
        {
            wasShowingIdleExpressions = true;
            nextExpressionAt = Time.realtimeSinceStartup;
            if (logStateChanges)
                Debug.Log("[TANDUS IDLE VISOR] Quiet idle detected; visor expressions enabled.", this);
        }

        if (idleExpressions == null || idleExpressions.Length == 0)
            return;

        if (Time.realtimeSinceStartup < nextExpressionAt)
            return;

        expressionIndex = (expressionIndex + 1) % idleExpressions.Length;
        visor.SetEmotion(idleExpressions[expressionIndex]);
        nextExpressionAt = Time.realtimeSinceStartup +
            Mathf.Max(1f, secondsBetweenExpressions);
    }

    private bool CanShowIdleExpressions()
    {
        if (visor == null)
            return false;

        if (Time.realtimeSinceStartup < activityHoldUntil)
            return false;

        if (voiceManager != null && voiceManager.IsAnyRobotSpeaking)
            return false;

        // Do not show idle icons while Toy has queued, generated, or active work.
        if (toySpeech != null &&
            (toySpeech.IsPlaying ||
             toySpeech.State != RobotSpeechEngine.EngineState.Idle ||
             toySpeech.HasPendingWork()))
        {
            return false;
        }

        // Tandus game reactions, social speech, and the existing idle dialogue
        // all retain full ownership of the visor while pending or active.
        if (tandusSpeech != null &&
            (tandusSpeech.IsSpeaking ||
             tandusSpeech.IsGameReactionInProgress ||
             tandusSpeech.HasPendingAmbientOrSocialSpeech ||
             tandusSpeech.IsRobot1IdleConversationActive ||
             !tandusSpeech.IsPostGameSequenceComplete))
        {
            return false;
        }

        if (visor.IsSpeakingFaceActive)
            return false;

        return true;
    }

    private void StopIdleExpressionsIfNeeded()
    {
        if (!wasShowingIdleExpressions)
            return;

        wasShowingIdleExpressions = false;

        // If this is a real game event or Tandus speech, its existing controller
        // will set the correct face. Only restore Winking for Toy-only activity.
        bool tandusOwnsFace =
            (tandusSpeech != null &&
             (tandusSpeech.IsSpeaking ||
              tandusSpeech.IsGameReactionInProgress ||
              tandusSpeech.HasPendingAmbientOrSocialSpeech)) ||
            (voiceManager != null && voiceManager.IsTandusSpeaking);

        bool gameEventInQuietPeriod =
            Time.realtimeSinceStartup < activityHoldUntil;

        if (!tandusOwnsFace && !gameEventInQuietPeriod &&
            visor != null && !visor.IsSpeakingFaceActive)
        {
            visor.SetIdle();
        }

        if (logStateChanges)
            Debug.Log("[TANDUS IDLE VISOR] Activity detected; idle expressions paused.", this);
    }

    private void ResolveReferences()
    {
        if (visor == null)
            visor = FindObjectOfType<TandusVisorController>();

        if (wordGame == null)
            wordGame = WordGame.Instance != null
                ? WordGame.Instance
                : FindObjectOfType<WordGame>();

        if (voiceManager == null)
            voiceManager = RobotVoiceManager.Instance != null
                ? RobotVoiceManager.Instance
                : FindObjectOfType<RobotVoiceManager>();

        if (toySpeech == null)
            toySpeech = RobotSpeechEngine.Instance != null
                ? RobotSpeechEngine.Instance
                : FindObjectOfType<RobotSpeechEngine>();

        if (tandusSpeech == null)
            tandusSpeech = Robot2SpeechEngine.Instance != null
                ? Robot2SpeechEngine.Instance
                : FindObjectOfType<Robot2SpeechEngine>();

        if (!subscribed)
            SubscribeToGameEvents();
    }

    private void SubscribeToGameEvents()
    {
        if (subscribed || wordGame == null)
            return;

        wordGame.OnGameStarted += HandleGameStarted;
        wordGame.OnGameReset += HandleGameReset;
        wordGame.OnCorrectLetter += HandleLetter;
        wordGame.OnWrongLetter += HandleLetter;
        wordGame.OnCorrectWordGuess += HandleWordGuess;
        wordGame.OnWrongWordGuess += HandleWordGuess;
        wordGame.OnGameWon += HandleGameEnded;
        wordGame.OnGameLost += HandleGameEnded;
        subscribed = true;
    }

    private void UnsubscribeFromGameEvents()
    {
        if (!subscribed || wordGame == null)
            return;

        wordGame.OnGameStarted -= HandleGameStarted;
        wordGame.OnGameReset -= HandleGameReset;
        wordGame.OnCorrectLetter -= HandleLetter;
        wordGame.OnWrongLetter -= HandleLetter;
        wordGame.OnCorrectWordGuess -= HandleWordGuess;
        wordGame.OnWrongWordGuess -= HandleWordGuess;
        wordGame.OnGameWon -= HandleGameEnded;
        wordGame.OnGameLost -= HandleGameEnded;
        subscribed = false;
    }

    private void HoldAfterGameEvent(string eventName)
    {
        activityHoldUntil = Mathf.Max(
            activityHoldUntil,
            Time.realtimeSinceStartup + Mathf.Max(0f, gameEventQuietPeriod));

        if (logStateChanges)
            Debug.Log($"[TANDUS IDLE VISOR] Idle cycle held after {eventName}.", this);
    }

    private void HandleGameStarted(string word, string category) =>
        HoldAfterGameEvent("round start");

    private void HandleGameReset() =>
        HoldAfterGameEvent("round reset");

    private void HandleLetter(char letter) =>
        HoldAfterGameEvent("letter result");

    private void HandleWordGuess(string guess) =>
        HoldAfterGameEvent("word guess");

    private void HandleGameEnded() =>
        HoldAfterGameEvent("round end");
}

}
