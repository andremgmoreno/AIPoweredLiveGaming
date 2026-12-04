namespace AIPoweredLiveGaming
{
using System.Collections;
using UnityEngine;

/// <summary>
/// Connects confirmed WordGame events to the ESP-HI Tandus movement API.
///
/// Important ordering:
/// - RobotSpeechEngine applies a letter/word guess only after Toy has finished speaking.
/// - WordGame raises its result events synchronously when the guess is applied.
/// - Ordinary letter/word reactions wait one frame so a terminal win/loss can
///   take precedence over the ordinary reaction.
///
/// Visor expressions are temporary: every game event returns to Winking.
/// Speech expressions remain stable until the actual playback completion callback.
/// Tandus does not move during speech.
/// This component does not generate speech or modify the LLM/TTS engines.
/// </summary>
[DisallowMultipleComponent]
public sealed class TandusGameCoordinator : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private WordGame wordGame;
    [SerializeField] private TandusMovementController movement;
    [SerializeField] private TandusVisorController visor;

    private RobotTTSManager ttsManager;
    private bool giftPlaybackSubscribed;

    [Header("Choreography")]
    [SerializeField] private bool enableChoreography = true;
    [SerializeField] private bool logEvents = true;

    [Header("Visor Expression Durations")]
    [SerializeField, Min(0.2f)] private float roundStartExpressionSeconds = 2.2f;
    [SerializeField, Min(0.2f)] private float letterExpressionSeconds = 1.6f;
    [SerializeField, Min(0.2f)] private float wordGuessExpressionSeconds = 1.8f;
    [SerializeField, Min(0.2f)] private float roundResultExpressionSeconds = 2.8f;

    [Header("Wrong letter / recovery")]
    [Tooltip("How long Tandus stays down before preset 11 makes it stand up.")]
    [SerializeField, Min(0.5f)]
    private float layDownHoldSeconds = 2.0f;

    // Confirmed physical preset mapping for this game:
    // Preset 1 = lie down; preset 11 = stand up.
    // These are constants so old Inspector values cannot accidentally override them.
    private const TandusMovementController.TandusAction LayDownAction =
        TandusMovementController.TandusAction.Preset01_Unidentified;

    private const TandusMovementController.TandusAction StandUpAction =
        TandusMovementController.TandusAction.Preset11_Unidentified;

    // Game choreography:
    // Correct letter: Stretch (preset 9).
    // Wrong letter: preset 1 (lie down), hold, then preset 11 (stand up).
    // Wrong word: Bow. Gift narration starts: preset 6 (Left/Right).
    // Any victory: Handshake. Defeat: preset 1 + preset 11.

    private bool subscribed;
    private bool roundStarted;
    private bool roundEnded;
    private bool wonByFullWordGuess;
    private int roundToken;

    private void Awake()
    {
        ResolveReferences();
    }

    private void OnEnable()
    {
        ResolveReferences();
        SubscribeToWordGame();
        SubscribeToGiftPlayback();

        if (wordGame != null && wordGame.State == HangmanGameState.Playing && !roundStarted)
            HandleGameStarted(wordGame.CurrentWord, wordGame.Category);
    }

    private void Start()
    {
        ResolveReferences();
        SubscribeToWordGame();
        SubscribeToGiftPlayback();

        // HangmanUI may have started the first round in its Start() before
        // this component subscribed. Catch that already-active round once.
        if (wordGame != null && wordGame.State == HangmanGameState.Playing && !roundStarted)
            HandleGameStarted(wordGame.CurrentWord, wordGame.Category);
        else if (!roundStarted)
            SetIdleFace();

        if (wordGame == null)
            Debug.LogError("[TANDUS GAME] WordGame reference not found.", this);

        if (movement == null)
            Debug.LogError("[TANDUS GAME] TandusMovementController reference not found.", this);

        if (logEvents)
            Debug.Log("[TANDUS GAME] Coordinator ready. Local LLM/TTS remain unchanged.", this);
    }

    private void ResolveReferences()
    {
        if (wordGame == null)
            wordGame = WordGame.Instance != null ? WordGame.Instance : FindObjectOfType<WordGame>();

        if (movement == null)
            movement = FindObjectOfType<TandusMovementController>();

        if (visor == null)
            visor = FindObjectOfType<TandusVisorController>();

        if (ttsManager == null)
            ttsManager = RobotTTSManager.Instance != null
                ? RobotTTSManager.Instance
                : FindObjectOfType<RobotTTSManager>();
    }


    /// <summary>
    /// Starts a stable speaking expression without moving Tandus's body.
    /// Robot2SpeechEngine selects the face from the spoken event context.
    /// </summary>
    public void PrepareForSpeech(TandusVisorController.TandusEmotion speechEmotion)
    {
        if (visor != null)
            visor.BeginSpeaking(speechEmotion);
    }

    /// <summary>Called by Robot2SpeechEngine when the real audio playback ends.</summary>
    public void FinishSpeech()
    {
        if (visor != null)
            visor.EndSpeaking();
    }

    /// <summary>Backwards-compatible default for existing callers.</summary>
    public void PrepareForSpeech()
    {
        PrepareForSpeech(TandusVisorController.TandusEmotion.Confused);
    }

    /// <summary>
    /// Preset 6 is tied to the real start of Toy's gift thank-you audio,
    /// not to the incoming gift event. This prevents movement from starting
    /// while the gift is still waiting in the speech queue.
    /// </summary>
    private void SubscribeToGiftPlayback()
    {
        if (giftPlaybackSubscribed)
            return;

        if (ttsManager == null)
            ResolveReferences();

        if (ttsManager == null)
            return;

        ttsManager.PlaybackStarted -= HandleRobotPlaybackStarted;
        ttsManager.PlaybackStarted += HandleRobotPlaybackStarted;
        giftPlaybackSubscribed = true;
    }

    private void UnsubscribeFromGiftPlayback()
    {
        if (!giftPlaybackSubscribed || ttsManager == null)
            return;

        ttsManager.PlaybackStarted -= HandleRobotPlaybackStarted;
        giftPlaybackSubscribed = false;
    }

    private void HandleRobotPlaybackStarted(RobotSpeechJob job)
    {
        if (!enableChoreography || movement == null || job == null)
            return;

        // Only Toy's real Gift narration should trigger this movement.
        if (job.Robot != RobotVoiceManager.Robot.Toy ||
            job.EventType != RobotEventType.Gift)
        {
            return;
        }

        string username = job.SourceEvent != null
            ? job.SourceEvent.username
            : "viewer";
        string giftName = job.SourceEvent != null
            ? job.SourceEvent.text
            : "gift";

        Log(
            $"Toy started narrating gift from {username} ({giftName}) " +
            "-> preset 6 (Left/Right)"
        );
        Play(TandusMovementController.TandusAction.LeftRight);
    }

    private void SubscribeToWordGame()
    {
        if (subscribed || wordGame == null)
            return;

        wordGame.OnGameStarted += HandleGameStarted;
        wordGame.OnCorrectLetter += HandleCorrectLetter;
        wordGame.OnWrongLetter += HandleWrongLetter;
        wordGame.OnWrongWordGuess += HandleWrongWordGuess;
        wordGame.OnCorrectWordGuess += HandleCorrectWordGuess;
        wordGame.OnGameWon += HandleGameWon;
        wordGame.OnGameLost += HandleGameLost;

        subscribed = true;
    }

    private void UnsubscribeFromWordGame()
    {
        if (!subscribed || wordGame == null)
            return;

        wordGame.OnGameStarted -= HandleGameStarted;
        wordGame.OnCorrectLetter -= HandleCorrectLetter;
        wordGame.OnWrongLetter -= HandleWrongLetter;
        wordGame.OnWrongWordGuess -= HandleWrongWordGuess;
        wordGame.OnCorrectWordGuess -= HandleCorrectWordGuess;
        wordGame.OnGameWon -= HandleGameWon;
        wordGame.OnGameLost -= HandleGameLost;

        subscribed = false;
    }

    private void HandleGameStarted(string word, string category)
    {
        roundToken++;
        roundStarted = true;
        roundEnded = false;
        wonByFullWordGuess = false;

        // Dispatch the visor expression immediately, before any other action.
        ShowExpression(TandusVisorController.TandusEmotion.Shocked, roundStartExpressionSeconds);

        // No movement at the start of a round.
        Log($"New round | category={category} | Tandus stays still");
    }

    private void HandleCorrectLetter(char letter)
    {
        ShowExpression(TandusVisorController.TandusEmotion.Happy, letterExpressionSeconds);
        MarkActivity();
        int token = roundToken;
        StartCoroutine(PlayLetterReactionAfterResolution(
            token,
            TandusMovementController.TandusAction.Stretch,
            $"Correct letter {letter}"));
    }

    private void HandleWrongLetter(char letter)
    {
        ShowExpression(TandusVisorController.TandusEmotion.Confused, letterExpressionSeconds);
        MarkActivity();
        int token = roundToken;
        StartCoroutine(PlayWrongLetterReactionAfterResolution(
            token,
            letter));
    }

    private IEnumerator PlayWrongLetterReactionAfterResolution(int token, char letter)
    {
        yield return null;

        if (!enableChoreography || movement == null || wordGame == null)
            yield break;

        // A final miss is handled by HandleGameLost, avoiding duplicate sequences.
        if (token != roundToken || roundEnded || wordGame.State != HangmanGameState.Playing)
            yield break;

        Log($"Wrong letter {letter} -> lie down, then stand up");
        yield return LayDownAndStandUp();
    }

    private IEnumerator PlayLetterReactionAfterResolution(
        int token,
        TandusMovementController.TandusAction action,
        string reason)
    {
        // WordGame raises OnCorrect/OnWrongLetter immediately before it may
        // raise OnGameWon/OnGameLost for the same final attempt.
        yield return null;

        if (!enableChoreography || movement == null || wordGame == null)
            yield break;

        if (token != roundToken || roundEnded || wordGame.State != HangmanGameState.Playing)
            yield break;

        Log($"{reason} -> {action} (light)");
        Play(action);
    }

    private void HandleWrongWordGuess(string guessedWord)
    {
        MarkActivity();
        ShowExpression(TandusVisorController.TandusEmotion.Angry, wordGuessExpressionSeconds);
        int token = roundToken;
        StartCoroutine(PlayWrongWordReactionAfterResolution(token, guessedWord));
    }

    private IEnumerator PlayWrongWordReactionAfterResolution(int token, string guessedWord)
    {
        // A wrong guess can also end the round. Let OnGameLost own that reaction.
        yield return null;

        if (!enableChoreography || movement == null || wordGame == null)
            yield break;

        if (token != roundToken || roundEnded || wordGame.State != HangmanGameState.Playing)
            yield break;

        Log($"Wrong word guess '{guessedWord}' -> Bow (medium)");
        Play(TandusMovementController.TandusAction.Bow);
    }

    private void HandleCorrectWordGuess(string guessedWord)
    {
        wonByFullWordGuess = true;
        MarkActivity();
    }

    private void HandleGameWon()
    {
        if (roundEnded)
            return;

        roundEnded = true;
        MarkActivity();

        // Send the win expression before movement choreography starts.
        ShowExpression(TandusVisorController.TandusEmotion.Happy, roundResultExpressionSeconds);

        if (!enableChoreography || movement == null)
            return;

        // Any victory uses Handshake, regardless of how the word was guessed.
        string victoryMethod = wonByFullWordGuess ? "full-word guess" : "letters";
        Log($"Victory by {victoryMethod} -> Handshake");
        Play(TandusMovementController.TandusAction.Handshake);
        wonByFullWordGuess = false;
    }

    private void HandleGameLost()
    {
        if (roundEnded)
            return;

        roundEnded = true;

        // Send the defeat expression before the recovery movement begins.
        ShowExpression(TandusVisorController.TandusEmotion.Angry, roundResultExpressionSeconds);

        if (!enableChoreography || movement == null)
            return;

        Log("Defeat -> preset 1 (lie down), then preset 11 (stand up)");
        StartCoroutine(LayDownAndStandUp());
    }

    private IEnumerator LayDownAndStandUp()
    {
        if (movement == null)
            yield break;

        Log("Preset 1 -> Lie Down");
        movement.PlayAction(LayDownAction);

        // The movement controller serializes preset requests. This pause keeps
        // Tandus down for a readable moment before preset 11 is added to its queue.
        yield return new WaitForSecondsRealtime(Mathf.Max(0.5f, layDownHoldSeconds));

        if (movement == null)
            yield break;

        Log("Preset 11 -> Stand Up");
        movement.PlayAction(StandUpAction);
    }

    private void MarkActivity()
    {
        // Kept as a named hook for event handlers; no idle animation is scheduled.
    }

    private void Play(TandusMovementController.TandusAction action)
    {
        if (movement != null)
            movement.PlayAction(action);
    }

    private void ShowExpression(
        TandusVisorController.TandusEmotion emotion,
        float durationSeconds)
    {
        if (visor != null)
            visor.ShowTemporaryEmotion(emotion, durationSeconds);
    }

    private void SetIdleFace()
    {
        if (visor != null)
            visor.SetIdle();
    }

    private void Log(string message)
    {
        if (logEvents)
            Debug.Log("[TANDUS GAME] " + message, this);
    }

    [ContextMenu("Test Choreography/Correct Letter - Stretch")]
    private void TestCorrectLetter() => Play(TandusMovementController.TandusAction.Stretch);

    [ContextMenu("Test Choreography/Wrong Letter - Preset 1 + Preset 11")]
    private void TestWrongLetter() => StartCoroutine(LayDownAndStandUp());

    [ContextMenu("Test Choreography/Wrong Word - Bow")]
    private void TestWrongWord() => Play(TandusMovementController.TandusAction.Bow);

    [ContextMenu("Test Choreography/Gift Narration - Preset 6 (Left/Right)")]
    private void TestGiftNarration() => Play(TandusMovementController.TandusAction.LeftRight);

    [ContextMenu("Test Choreography/Victory - Handshake")]
    private void TestVictory() => Play(TandusMovementController.TandusAction.Handshake);

    [ContextMenu("Test Choreography/Defeat - Preset 1 + Preset 11")]
    private void TestDefeat() => StartCoroutine(LayDownAndStandUp());

    [ContextMenu("Test Choreography/Preset 1 - Lie Down")]
    private void TestLayDown() => Play(LayDownAction);

    [ContextMenu("Test Choreography/Preset 11 - Stand Up")]
    private void TestStandUp() => Play(StandUpAction);

    private void OnDisable()
    {
        UnsubscribeFromWordGame();
        UnsubscribeFromGiftPlayback();
        FinishSpeech();
    }

    private void OnDestroy()
    {
        UnsubscribeFromWordGame();
        UnsubscribeFromGiftPlayback();
    }
}

}
