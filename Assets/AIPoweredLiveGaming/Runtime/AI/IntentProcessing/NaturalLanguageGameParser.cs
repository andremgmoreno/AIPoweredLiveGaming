namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// End-to-end live-chat intent router.
/// Deterministic rules handle clear messages immediately. Only ambiguous
/// messages enter the bounded, single-worker Ollama fallback queue.
/// </summary>
public sealed class NaturalLanguageGameParser : MonoBehaviour
{
    [Header("Pipeline")]
    [SerializeField] private bool enableLlmFallback = true;
    [SerializeField, Range(4, 64)] private int maxPendingAmbiguousMessages = 20;
    [SerializeField, Range(1f, 15f)] private float duplicateWindowSeconds = 4f;
    [SerializeField, Range(5f, 120f)] private float maxLlmQueueAgeSeconds = 25f;
    [SerializeField, Range(5f, 120f)] private float llmFailureCooldownSeconds = 20f;
    [SerializeField] private bool logRouting = true;

    private RobotEventProcessor eventProcessor;
    private WordGame wordGame;
    private IGameIntentService llmClient;
    private GameIntentQueue pendingQueue;

    private readonly HashSet<string> submittedWordGuesses =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private int currentRoundId;
    private bool subscribed;

    private int totalMessages;
    private int duplicateMessages;
    private int deterministicChatMessages;
    private int deterministicGameActions;
    private int llmCalls;
    private int llmGameActions;
    private int llmChatFallbacks;
    private int llmFailures;
    private int llmQueueOverflows;
    private int expiredLlmMessages;
    private int consecutiveLlmFailures;
    private float llmCooldownUntil;

    public int CurrentRoundId => currentRoundId;
    public int PendingLlmMessages => pendingQueue != null ? pendingQueue.Count : 0;
    public bool IsLlmBusy => llmClient != null && llmClient.IsBusy;

    private void Awake()
    {
        pendingQueue = new GameIntentQueue(
            maxPendingAmbiguousMessages,
            duplicateWindowSeconds);

        ResolveReferences();

        if (llmClient == null)
        {
            GameIntentLLMClient defaultClient = GetComponent<GameIntentLLMClient>();
            if (defaultClient == null)
                defaultClient = gameObject.AddComponent<GameIntentLLMClient>();
            llmClient = defaultClient;
        }
    }

    private void Start()
    {
        ResolveReferences();
        SubscribeToWordGame();

        // HangmanUI can start the first round in its own Start(). If this
        // parser subscribes after that event, adopt the already-active round.
        if (wordGame != null && wordGame.State == HangmanGameState.Playing && currentRoundId == 0)
            currentRoundId = 1;

        Debug.Log(
            "NATURAL LANGUAGE GAME PARSER READY | hybrid=true | " +
            "languages=pt,en,es | llm=" + enableLlmFallback +
            " | model=" + (llmClient != null ? llmClient.Model : "missing"),
            this);
    }

    private void Update()
    {
        if (eventProcessor == null || wordGame == null || llmClient == null)
            ResolveReferences();

        PumpLlmQueue();
    }

    private void OnDestroy()
    {
        UnsubscribeFromWordGame();
        if (llmClient != null)
            llmClient.AbortActive();
    }

    private void ResolveReferences()
    {
        if (eventProcessor == null)
            eventProcessor = RobotEventProcessor.Instance != null
                ? RobotEventProcessor.Instance
                : FindObjectOfType<RobotEventProcessor>();

        if (wordGame == null)
            wordGame = WordGame.Instance != null
                ? WordGame.Instance
                : FindObjectOfType<WordGame>();

        if (llmClient == null)
        {
            MonoBehaviour[] components = GetComponents<MonoBehaviour>();
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] is IGameIntentService service)
                {
                    llmClient = service;
                    break;
                }
            }
        }
    }

    private void SubscribeToWordGame()
    {
        if (subscribed || wordGame == null)
            return;

        wordGame.OnGameStarted += HandleGameStarted;
        wordGame.OnGameReset += HandleGameReset;
        wordGame.OnGameWon += HandleGameEnded;
        wordGame.OnGameLost += HandleGameEnded;
        subscribed = true;
    }

    private void UnsubscribeFromWordGame()
    {
        if (!subscribed || wordGame == null)
            return;

        wordGame.OnGameStarted -= HandleGameStarted;
        wordGame.OnGameReset -= HandleGameReset;
        wordGame.OnGameWon -= HandleGameEnded;
        wordGame.OnGameLost -= HandleGameEnded;
        subscribed = false;
    }

    private void HandleGameReset()
    {
        ClearRoundWork("game-reset");
    }

    private void HandleGameStarted(string word, string category)
    {
        currentRoundId++;
        ClearRoundWork("new-round");

        if (logRouting)
            Debug.Log("GAME INTENT ROUND -> " + currentRoundId + " | category=" + category, this);
    }

    private void HandleGameEnded()
    {
        ClearRoundWork("round-ended");
    }

    private void ClearRoundWork(string reason)
    {
        pendingQueue?.Clear();
        submittedWordGuesses.Clear();

        if (llmClient != null)
            llmClient.AbortActive();

        if (logRouting)
            Debug.Log("GAME INTENT QUEUE CLEARED -> " + reason, this);
    }

    /// <summary>
    /// Generic ingestion API. TikTok calls this from TikTokBridge; any other
    /// live-chat adapter can call the same method with its own source/avatar.
    /// This method must be invoked on Unity's main thread.
    /// </summary>
    public void SubmitChatMessage(
        string username,
        string message,
        string avatarUrl = "",
        string source = "External")
    {
        ResolveReferences();

        if (eventProcessor == null || string.IsNullOrWhiteSpace(message))
            return;

        string cleanUsername = string.IsNullOrWhiteSpace(username)
            ? "alguém"
            : username.Trim();
        string cleanMessage = message.Trim();
        float now = Time.realtimeSinceStartup;

        if (!pendingQueue.TryMarkSeen(cleanUsername, cleanMessage, now))
        {
            duplicateMessages++;
            if (logRouting)
                Debug.Log("GAME INTENT DUPLICATE DROPPED | round=" + currentRoundId, this);
            return;
        }

        totalMessages++;

        // There is no legal game action between rounds. Preserve the message
        // as social chat and avoid spending an LLM call on an inactive game.
        if (wordGame == null || wordGame.State != HangmanGameState.Playing)
        {
            RouteComment(cleanUsername, cleanMessage, avatarUrl);
            return;
        }

        if (currentRoundId == 0)
            currentRoundId = 1;

        PendingGameChatMessage pending = new PendingGameChatMessage
        {
            Username = cleanUsername,
            Text = cleanMessage,
            AvatarUrl = avatarUrl ?? string.Empty,
            Source = string.IsNullOrWhiteSpace(source) ? "External" : source.Trim(),
            RoundId = currentRoundId,
            ReceivedAt = now
        };

        GameIntentResult classification = GameIntentClassifier.Classify(
            cleanMessage,
            wordGame.CurrentWord);
        if (classification == null)
        {
            RouteComment(cleanUsername, cleanMessage, avatarUrl);
            return;
        }

        if (classification.IsSecretWordMatch && logRouting)
        {
            Debug.Log(
                "GAME INTENT SECRET WORD MATCH | intent=WORD_GUESS | round=" + pending.RoundId,
                this);
        }

        switch (classification.Intent)
        {
            case GameIntentRuleEngine.Intent.LetterGuess:
            case GameIntentRuleEngine.Intent.WordGuess:
                DispatchGameIntent(
                    pending,
                    classification.Intent,
                    classification.Value,
                    classification.Confidence,
                    false);
                return;

            case GameIntentRuleEngine.Intent.Chat:
                deterministicChatMessages++;
                RouteComment(cleanUsername, cleanMessage, avatarUrl);
                LogRoute("CHAT", pending, classification.MatchedRule, classification.Confidence);
                return;

            case GameIntentRuleEngine.Intent.Uncertain:
            default:
                if (Time.realtimeSinceStartup < llmCooldownUntil)
                {
                    RouteComment(cleanUsername, cleanMessage, avatarUrl);
                    return;
                }

                if (!enableLlmFallback || llmClient == null)
                {
                    RouteComment(cleanUsername, cleanMessage, avatarUrl);
                    return;
                }

                if (!pendingQueue.TryEnqueue(pending))
                {
                    llmQueueOverflows++;
                    Debug.LogWarning(
                        "GAME INTENT LLM QUEUE FULL -> routed as comment | round=" + currentRoundId,
                        this);
                    RouteComment(cleanUsername, cleanMessage, avatarUrl);
                    return;
                }

                if (logRouting)
                    Debug.Log(
                        "GAME INTENT -> LLM QUEUED | round=" + currentRoundId +
                        " | pending=" + pendingQueue.Count,
                        this);
                return;
        }
    }


    private void PumpLlmQueue()
    {
        if (!enableLlmFallback || llmClient == null || llmClient.IsBusy ||
            pendingQueue == null || wordGame == null ||
            wordGame.State != HangmanGameState.Playing)
        {
            return;
        }

        if (Time.realtimeSinceStartup < llmCooldownUntil)
        {
            DrainPendingToComments("llm-cooldown");
            return;
        }

        PendingGameChatMessage message = null;
        while (pendingQueue.TryDequeue(out PendingGameChatMessage candidate))
        {
            if (candidate.RoundId != currentRoundId)
                continue;

            float age = Time.realtimeSinceStartup - candidate.ReceivedAt;
            if (age > maxLlmQueueAgeSeconds)
            {
                expiredLlmMessages++;
                RouteComment(candidate);
                if (logRouting)
                    Debug.Log("GAME INTENT -> EXPIRED QUEUE MESSAGE ROUTED AS COMMENT | age=" +
                              age.ToString("0.0") + "s | round=" + candidate.RoundId, this);
                continue;
            }

            message = candidate;
            break;
        }

        if (message == null)
            return;

        GameIntentContext context = BuildContext(message);
        bool started = llmClient.Classify(
            message,
            context,
            HandleLlmSuccess,
            HandleLlmFailure);

        if (!started)
        {
            RouteComment(message);
        }
        else
        {
            llmCalls++;
        }
    }

    private GameIntentContext BuildContext(PendingGameChatMessage message)
    {
        List<char> used = new List<char>();
        if (wordGame != null)
        {
            foreach (char letter in wordGame.CorrectLetters)
                used.Add(char.ToUpperInvariant(letter));
            foreach (char letter in wordGame.WrongLetters)
            {
                char upper = char.ToUpperInvariant(letter);
                if (!used.Contains(upper))
                    used.Add(upper);
            }
        }
        used.Sort();

        return new GameIntentContext
        {
            gameActive = wordGame != null && wordGame.State == HangmanGameState.Playing,
            category = wordGame != null ? wordGame.Category : string.Empty,
            maskedWord = wordGame != null ? wordGame.GetDisplayWord() : string.Empty,
            usedLetters = new string(used.ToArray()),
            remainingAttempts = wordGame != null ? wordGame.RemainingAttempts : 0,
            roundId = message.RoundId,
            platform = message.Source ?? "External"
        };
    }

    private void HandleLlmSuccess(
        PendingGameChatMessage message,
        GameIntentLLMResult result)
    {
        if (message == null || result == null)
            return;

        consecutiveLlmFailures = 0;
        llmCooldownUntil = 0f;

        if (message.RoundId != currentRoundId || wordGame == null ||
            wordGame.State != HangmanGameState.Playing)
        {
            if (logRouting)
                Debug.Log("GAME INTENT LLM RESULT DISCARDED -> stale or ended round", this);
            return;
        }

        GameIntentRuleEngine.Intent intent;
        switch ((result.intent ?? string.Empty).Trim().ToUpperInvariant())
        {
            case "LETTER_GUESS":
                intent = GameIntentRuleEngine.Intent.LetterGuess;
                break;
            case "WORD_GUESS":
                intent = GameIntentRuleEngine.Intent.WordGuess;
                break;
            case "CHAT":
            case "UNCERTAIN":
            default:
                llmChatFallbacks++;
                RouteComment(message);
                LogRoute(result.intent ?? "UNCERTAIN", message, "ollama", result.confidence);
                return;
        }

        DispatchGameIntent(message, intent, result.value, result.confidence, true);
    }

    private void HandleLlmFailure(PendingGameChatMessage message, string error)
    {
        if (message == null)
            return;

        llmFailures++;
        consecutiveLlmFailures++;
        llmCooldownUntil = Time.realtimeSinceStartup + llmFailureCooldownSeconds;

        if (message.RoundId == currentRoundId && wordGame != null &&
            wordGame.State == HangmanGameState.Playing)
        {
            RouteComment(message);
        }

        Debug.LogWarning(
            "GAME INTENT FALLBACK -> comment | round=" + message.RoundId +
            " | cooldown=" + llmFailureCooldownSeconds.ToString("0") + "s | category=llm-failure",
            this);

        DrainPendingToComments("llm-failure-cooldown");
    }

    private void DrainPendingToComments(string reason)
    {
        if (pendingQueue == null)
            return;

        while (pendingQueue.TryDequeue(out PendingGameChatMessage pending))
        {
            if (pending.RoundId == currentRoundId && wordGame != null &&
                wordGame.State == HangmanGameState.Playing)
            {
                RouteComment(pending);
            }
        }

        if (logRouting)
            Debug.Log("GAME INTENT -> pending LLM messages drained as comments | reason=" + reason, this);
    }

    private void DispatchGameIntent(
        PendingGameChatMessage message,
        GameIntentRuleEngine.Intent intent,
        string value,
        float confidence,
        bool fromLlm)
    {
        if (message == null || eventProcessor == null)
            return;

        string normalizedValue;
        string reason;
        GameStateSnapshot gameState = CreateGameStateSnapshot();
        GameIntentValidationStatus status = GameIntentValidator.Validate(
            intent,
            value,
            confidence,
            fromLlm,
            gameState,
            message.RoundId,
            currentRoundId,
            out normalizedValue,
            out reason);

        if (status == GameIntentValidationStatus.AlreadyUsed)
        {
            LogRoute("DUPLICATE_GAME_ACTION", message, reason, confidence);
            return;
        }

        if (status != GameIntentValidationStatus.Accepted)
        {
            if (status != GameIntentValidationStatus.InactiveRound &&
                status != GameIntentValidationStatus.StaleRound)
            {
                RouteComment(message);
            }

            LogRoute("REJECTED_" + status.ToString().ToUpperInvariant(), message, reason, confidence);
            return;
        }

        if (intent == GameIntentRuleEngine.Intent.LetterGuess)
        {
            eventProcessor.AddLetter(
                message.Username,
                normalizedValue[0],
                message.AvatarUrl);

            if (fromLlm) llmGameActions++;
            else deterministicGameActions++;

            LogRoute("LETTER_GUESS", message,
                fromLlm ? "ollama" : "rules", confidence);
            return;
        }

        string wordKey = GameIntentValidator.NormalizeWordKey(normalizedValue);
        if (string.IsNullOrEmpty(wordKey) || submittedWordGuesses.Contains(wordKey))
        {
            LogRoute("DUPLICATE_WORD_GUESS", message, "duplicate", confidence);
            return;
        }

        submittedWordGuesses.Add(wordKey);
        eventProcessor.AddWordGuess(
            message.Username,
            normalizedValue,
            message.AvatarUrl);

        if (fromLlm) llmGameActions++;
        else deterministicGameActions++;

        LogRoute("WORD_GUESS", message,
            fromLlm ? "ollama" : "rules", confidence);
    }

    private GameStateSnapshot CreateGameStateSnapshot()
    {
        if (wordGame == null)
            return null;

        List<char> usedLetters = new List<char>(
            wordGame.CorrectLetters.Count + wordGame.WrongLetters.Count);
        foreach (char letter in wordGame.CorrectLetters)
            usedLetters.Add(letter);
        foreach (char letter in wordGame.WrongLetters)
            usedLetters.Add(letter);

        return new GameStateSnapshot(
            wordGame.State == HangmanGameState.Playing,
            usedLetters);
    }

    [ContextMenu("Log Intent Statistics")]
    private void LogIntentStatistics()
    {
        float llmRate = totalMessages > 0
            ? (float)llmCalls / totalMessages * 100f
            : 0f;
        float deterministicRate = totalMessages > 0
            ? (float)(deterministicChatMessages + deterministicGameActions) / totalMessages * 100f
            : 0f;

        Debug.Log(
            "GAME INTENT STATISTICS | total=" + totalMessages +
            " | rule-chat=" + deterministicChatMessages +
            " | rule-actions=" + deterministicGameActions +
            " | llm-calls=" + llmCalls + " (" + llmRate.ToString("0.0") + "%)" +
            " | llm-actions=" + llmGameActions +
            " | llm-chat/uncertain=" + llmChatFallbacks +
            " | llm-failures=" + llmFailures +
            " | consecutive-llm-failures=" + consecutiveLlmFailures +
            " | expired-llm-queue=" + expiredLlmMessages +
            " | llm-cooldown=" + (Time.realtimeSinceStartup < llmCooldownUntil) +
            " | duplicates=" + duplicateMessages +
            " | queue-overflows=" + llmQueueOverflows +
            " | deterministic-bypass=" + deterministicRate.ToString("0.0") + "%",
            this);
    }

    private void RouteComment(PendingGameChatMessage message)
    {
        if (message == null)
            return;

        RouteComment(message.Username, message.Text, message.AvatarUrl);
    }

    private void RouteComment(string username, string text, string avatarUrl)
    {
        if (eventProcessor == null || string.IsNullOrWhiteSpace(text))
            return;

        TandusCommentAvatarRegistry.RegisterResolved(username, text, avatarUrl);
        eventProcessor.AddComment(username, text);
    }

    private void LogRoute(string intent, PendingGameChatMessage message, string rule, float confidence)
    {
        if (!logRouting || message == null)
            return;

        Debug.Log(
            "GAME INTENT ROUTED -> " + intent +
            " | source=" + message.Source +
            " | confidence=" + confidence.ToString("0.00") +
            " | rule=" + (rule ?? "none") +
            " | round=" + message.RoundId,
            this);
    }
}

}
