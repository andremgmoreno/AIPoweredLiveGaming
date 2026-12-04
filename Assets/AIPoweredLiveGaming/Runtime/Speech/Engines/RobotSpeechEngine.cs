namespace AIPoweredLiveGaming
{
// AI-Powered Live Gaming ROBOT ENGINE V29 | EQUAL GAME LANES | RANDOM FAIR BATCHES
// CONTINUOUS GAME SPEECH PREFETCH | EQUAL FAIR LANES
// ONE LOGICAL SPEECH QUEUE / ONE GENERATOR / ONE PLAYBACK
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

public class RobotSpeechEngine : MonoBehaviour, ISpeechService
{
    public static RobotSpeechEngine Instance { get; private set; }

    public enum EngineState
    {
        Idle,
        Generating,
        Speaking,
        ProcessingAction
    }

    [Header("Single Speech Queue")]
    [Range(0.2f, 2f)] private float letterGroupWindow = 0.65f;
    [Range(0.2f, 3f)] private float commentBatchWindow = 0.8f;
    [Range(0.2f, 3f)] private float joinBatchWindow = 0.8f;
    [Range(1, 6)] private int maxCommentBatch = 3;
    [Range(1, 12)] private int maxJoinBatch = 6;
    [Range(1, 30)] private int heartsPerSpeech = 8;

    [Header("Fair Game Lanes")]
    [Tooltip("Each active game lane receives a random batch of 1-5 jobs before rotation.")]
    [Range(2f, 30f)] private float starvationSeconds = 8f;
    [Range(1, 3)] private int maxGenerationRetries = 3;
    [Range(1, 3)] private int readyBufferCapacity = 2;

    // Keep Chatterbox continuously busy with game speech while work exists.
    // This is a READY target, not a second generator.
    [Range(2, 8)] private int maxGamePrefetchReadyJobs = 6;

    [Header("Final Round Result Timing")]
    [SerializeField, Range(0f, 10f)] private float finalRoundResultDelay = 3.0f;

    [Header("Round Start Announcement")]
    [SerializeField] private bool announceRoundStart = true;
    [SerializeField, Range(100, 1500)] private int roundStartPriority = 1100;

    [Header("Low Value Queue Limits")]
    [Range(1, 50)] private int maxQueuedComments = 10;
    [Range(1, 50)] private int maxQueuedJoins = 10;
    [Range(1, 10)] private int maxQueuedHearts = 1;


    private int letterWeight = 100;
    private int wordGuessWeight = 90;
    private int giftWeight = 70;
    private int commentWeight = 40;
    private int joinWeight = 20;
    private int heartWeight = 10;

    private RobotEventProcessor eventProcessor;
    private IRobotSpeechOutput ttsManager;
    private GiftActionManager giftActionManager;
    private WordGame wordGame;
    private Robot2SpeechEngine job2;
    private RobotFinalPhraseCache finalPhraseCache;

    // Startup cache warmup owns the Chatterbox generator exclusively.
    // Incoming live events are still collected, but Robot 1 does not start
    // normal generation/playback until all missing final-result phrases are ready.
    private bool startupFinalPhraseWarmupActive;

    // THE ONLY SPEECH QUEUE.
    // Every speech job enters here exactly once.
    // There is no letter queue, ready queue, or separate playback queue.
    private readonly List<RobotSpeechJob> speechQueue = new();

    // One Chatterbox generation at a time.
    private RobotSpeechJob generatingJob;

    // One generated clip can wait for playback.
    // This is a STATE of the current queue job, not another queue.

    // One and only one job can own the AudioSource.
    private RobotSpeechJob activeJob;

    // Completion is consumed on the engine loop, never recursively.
    private RobotSpeechJob completedPlaybackJob;

    private int nextJobId = 1;
    private int nextLetterSequence = 1;
    private int currentRoundId;
    private int announcedGameResultRoundId = -1;

    // Final victory/defeat speech is already cached and READY, but must wait
    // a short moment after the game result/SFX before Toy starts speaking.
    private int finalRoundResultJobId = -1;
    private float finalRoundResultPlayNotBefore = -999f;

    private int consecutiveHighPriority;

    // Independent fair schedulers: generation and playback must not consume
    // each other's batch counters. Lane order rotates; each turn gets 1-5 jobs.
    // 0=Letter, 1=WordGuess, 2=Gift.
    private int generationLaneCursor = -1;
    private int generationLaneRemaining;
    private int playbackLaneCursor = -1;
    private int playbackLaneRemaining;

    private readonly List<RobotEvent> pendingComments = new();
    private readonly List<string> pendingJoinNames = new();

    private int heartsPending;
    private readonly List<string> pendingHeartNames = new();
    private float firstHeartAt = -1f;
    private float commentBatchStartedAt = -1f;
    private float joinBatchStartedAt = -1f;

    private float lastStatsTime;

    // Last real game command received by the engine. Idle conversation uses
    // this timestamp instead of trying to infer activity from speech playback.
    private float lastGameCommandAt = -999f;

    private int generatedCount;
    private int failedCount;
    private int discardedCount;

    private int roundStartPhraseIndex;

    // Pre-generated intro for the NEXT round. It is created as soon as
    // the previous round ends, during HangmanUI's inter-round delay.
    // The job must never play before the next round actually starts.
    private RobotSpeechJob preparedRoundStartJob;

    // Temporary static lines. Later this can be replaced by the local LLM
    // without changing the queue/orchestration logic.
    private readonly string[] roundStartPhrases =
    {
        "Vamos lá! Palavra nova na área, e a dica é {0}!",
        "Bora pra próxima! A dica dessa palavra é {0}!",
        "Tem palavra nova no jogo! A categoria é {0}!",
        "Prepara o palpite! A dica de hoje é {0}!",
        "Nova rodada, pessoal! E a pista é {0}!",
        "Valendo! Palavra nova e a dica é {0}!",
        "A forca já está pronta! A categoria dessa vez é {0}!",
        "Vamos descobrir essa juntos! A dica é {0}!",
        "Mais uma palavra entrou no desafio! A pista é {0}!",
        "Olha a nova palavra chegando! A categoria é {0}!",
        "Hora de testar o Chat! A dica da vez é {0}!",
        "Rodada nova começando! E o tema é {0}!"
    };

    private readonly Dictionary<int, int> generationRetries = new();

    public EngineState State { get; private set; } = EngineState.Idle;

    // Fired when a real game command reaches Robot 1 (letter, word guess, gift).
    // The idle conversation controller uses this to immediately abandon a
    // pending idle conversation without interrupting physical audio.
    public event Action GameCommandReceived;

    // Fired only after a Robot 1 idle line has physically finished playing.
    public event Action<string> Robot1IdleSpeechCompleted;

    public int PendingJobs => speechQueue.Count;
    public SpeechTarget Target => SpeechTarget.Toy;

    public bool TryEnqueue(SpeechRequest request)
    {
        if (request == null || request.Target != SpeechTarget.Toy ||
            string.IsNullOrWhiteSpace(request.Text))
            return false;

        RobotSpeechJob job = new RobotSpeechJob
        {
            Id = request.RequestId > 0 ? request.RequestId : nextJobId++,
            EventType = request.EventType,
            Robot = RobotVoiceManager.Robot.Toy,
            Text = request.Text,
            Priority = (int)request.Priority,
            EffectivePriority = (int)request.Priority,
            EnqueuedAt = Time.realtimeSinceStartup,
            RoundId = request.RoundId,
            RequiresGameAction = request.RequiresGameAction,
            IsRobot1Idle = request.IsRobot1Idle,
            IsRoundStartAnnouncement = request.IsRoundStartAnnouncement,
            State = RobotSpeechJob.JobState.Queued
        };

        Enqueue(job);
        return true;
    }

    public bool CancelPending(int requestId)
    {
        for (int i = 0; i < speechQueue.Count; i++)
        {
            RobotSpeechJob job = speechQueue[i];
            if (job != null && job.Id == requestId && job.State == RobotSpeechJob.JobState.Queued)
            {
                speechQueue.RemoveAt(i);
                return true;
            }
        }

        return false;
    }

    public float LastGameCommandAt => lastGameCommandAt;

    // Playback is mutually exclusive with Robot 2, but TTS generation is not.
    public bool IsPlaying => activeJob != null;

    // Tandus uses this gate so its final word/result line cannot overtake Toy's
    // cached victory/defeat phrase, including the configured Toy result delay.
    public bool IsFinalRoundResultPendingOrPlaying => finalRoundResultJobId >= 0;

    public bool IsStartupFinalPhraseWarmupActive =>
        startupFinalPhraseWarmupActive;

    // Compatibility alias used by Robot 2 / older cache coordination code.
    public bool IsStartupWarmupActive =>
        startupFinalPhraseWarmupActive;

    public bool IsPlaybackBlockedByRobot2 =>
        job2 != null && job2.BlocksRobot1Playback;

    // Robot 1 owns the GAME playback priority.
    // Robot 2 may generate social audio in parallel, but must yield its
    // social playback whenever Toy already has game audio ready (or is in
    // the middle of completing a game playback/action).
    public bool HasPlaybackPriorityOverRobot2Social =>
        activeJob != null ||
        completedPlaybackJob != null ||
        CountReadyJobs() > 0;

    public int ReadyJobs => CountReadyJobs();
    public int HeartsPending => heartsPending;
    public int ConsecutiveHighPriority => consecutiveHighPriority;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning(
                "ROBOT ENGINE DUPLICATE -> destroying extra RobotSpeechEngine."
            );
            Destroy(this);
            return;
        }

        Instance = this;
    }

    private void Start()
    {
        Debug.Log("ROBOT SPEECH ENGINE V29 | EQUAL GAME LANES | RANDOM BATCHES 1-5 | ONE GENERATOR | ONE PLAYBACK");
        ResolveReferences();
        SubscribeToWordGame();
        InitializeRoundTracking();

        if (FindObjectOfType<RobotIdleConversationScheduler>() == null)
        {
            gameObject.AddComponent<RobotIdleConversationScheduler>();
            Debug.Log(
                "ROBOT 1 IDLE SCHEDULER -> component auto-created on RobotSpeechEngine."
            );
        }

        StartCoroutine(EngineLoop());
    }

    private void ResolveReferences()
    {
        if (eventProcessor == null)
            eventProcessor = FindObjectOfType<RobotEventProcessor>();

        if (!SpeechOutputResolver.IsAvailable(ttsManager))
            ttsManager = SpeechOutputResolver.Find(false);

        if (giftActionManager == null)
            giftActionManager = FindObjectOfType<GiftActionManager>();

        if (wordGame == null)
            wordGame = FindObjectOfType<WordGame>();

        if (job2 == null)
            job2 = FindObjectOfType<Robot2SpeechEngine>();

        if (finalPhraseCache == null)
        {
            finalPhraseCache = FindObjectOfType<RobotFinalPhraseCache>();

            if (finalPhraseCache == null)
            {
                finalPhraseCache =
                    gameObject.AddComponent<RobotFinalPhraseCache>();

                Debug.Log(
                    "ROBOT FINAL PHRASE CACHE -> component auto-created on RobotSpeechEngine."
                );
            }
        }

    }

    private void SubscribeToWordGame()
    {
        if (wordGame == null)
            return;

        wordGame.OnGameStarted -= HandleGameStarted;
        wordGame.OnGameStarted += HandleGameStarted;
        wordGame.OnGameWon -= HandleGameWon;
        wordGame.OnGameWon += HandleGameWon;
        wordGame.OnGameLost -= HandleGameLost;
        wordGame.OnGameLost += HandleGameLost;
    }

    private void InitializeRoundTracking()
    {
        currentRoundId =
            wordGame != null &&
            wordGame.State == HangmanGameState.Playing
                ? 1
                : 0;

        lastGameCommandAt =
            currentRoundId > 0
                ? Time.realtimeSinceStartup
                : -999f;
    }

    private void HandleGameStarted(string word, string category)
    {
        // Toy movement is independent from speech generation/playback.
        ToyMovementCoordinator.Instance?.OnNewRound();

        int nextRoundId = Mathf.Max(1, currentRoundId + 1);

        // A future-round announcement may already be queued/generating/READY
        // from the previous round's delay. Promote it to this round instead
        // of generating another intro after OnGameStarted.
        RobotSpeechJob prepared = preparedRoundStartJob;
        bool usePrepared =
            prepared != null &&
            prepared.RoundId == nextRoundId &&
            prepared.IsRoundStartAnnouncement;

        currentRoundId = nextRoundId;
        lastGameCommandAt = Time.realtimeSinceStartup;
        announcedGameResultRoundId = -1;
        finalRoundResultJobId = -1;
        finalRoundResultPlayNotBefore = -999f;
        consecutiveHighPriority = 0;

        if (usePrepared)
        {
            prepared.RoundId = currentRoundId;

            Debug.Log(
                $"ROBOT ROUND START PREWARM PROMOTED -> [{prepared.Id}] " +
                $"round={currentRoundId} category={category}"
            );
        }

        ClearRoundSensitiveSpeech();

        Debug.Log(
            $"ROBOT ROUND -> {currentRoundId} | category={category}"
        );

        if (usePrepared)
        {
            // The job is now part of the current round. It may be READY
            // already or still generating, but it is never duplicated.
            preparedRoundStartJob = null;
        }
        else if (announceRoundStart)
        {
            // Round introductions now belong to Tandus. Keep the existing
            // round timing, but route the line through Tandus' Kokoro queue.
            Robot2SpeechEngine tandus = Robot2SpeechEngine.Instance;
            if (tandus == null)
                tandus = FindObjectOfType<Robot2SpeechEngine>();

            if (tandus != null)
                tandus.EnqueueRoundStartAnnouncement(category, currentRoundId);
            else
                Debug.LogWarning("ROUND START: Robot2SpeechEngine not found; Tandus announcement skipped.");
        }
    }

    /// <summary>
    /// Enqueues one LLM-generated Robot 1 idle line.
    /// The idle line is deliberately low priority: any real game speech
    /// always wins over it.
    /// </summary>
    public bool EnqueueRobot1IdleSpeech(string text)
    {
        if (string.IsNullOrWhiteSpace(text) ||
            wordGame == null ||
            wordGame.State != HangmanGameState.Playing ||
            startupFinalPhraseWarmupActive)
        {
            return false;
        }

        foreach (RobotSpeechJob existing in speechQueue)
        {
            if (existing != null &&
                existing.IsRobot1Idle &&
                existing.State != RobotSpeechJob.JobState.Completed &&
                existing.State != RobotSpeechJob.JobState.Failed)
            {
                return false;
            }
        }

        RobotSpeechJob job = CreateJob(
            RobotEventType.Comment,
            text.Trim(),
            '\0',
            null,
            null,
            false,
            5
        );

        job.IsRobot1Idle = true;
        job.IsRobot2IdleReply = false;

        Enqueue(job);

        Debug.Log(
            $"ROBOT 1 IDLE QUEUE -> [{job.Id}] type={job.EventType}"
        );

        return true;
    }

    public bool HasPendingGameSpeech
    {
        get
        {
            foreach (RobotSpeechJob job in speechQueue)
            {
                if (job == null)
                    continue;

                if (job.IsRobot1Idle)
                    continue;

                if (job.State != RobotSpeechJob.JobState.Queued &&
                    job.State != RobotSpeechJob.JobState.Generating &&
                    job.State != RobotSpeechJob.JobState.Ready &&
                    job.State != RobotSpeechJob.JobState.Playing)
                    continue;

                if (IsGameSpeech(job) || job.IsRoundStartAnnouncement)
                    return true;
            }

            return false;
        }
    }

    public void CancelPendingRobot1IdleSpeech()
    {
        for (int i = speechQueue.Count - 1; i >= 0; i--)
        {
            RobotSpeechJob job = speechQueue[i];

            if (job == null || !job.IsRobot1Idle)
                continue;

            // Never interrupt an idle line that is physically playing.
            // It will finish naturally, while the new game command gets
            // priority on the next playback selection.
            if (job.State == RobotSpeechJob.JobState.Playing)
                continue;

            if (job == generatingJob)
            {
                // Chatterbox cannot be safely cancelled here. Mark it stale;
                // OnSpeechReady will discard it instead of playing it.
                job.RoundId = -999;
                continue;
            }

            DiscardQueuedJob(job);
        }
    }

    /// <summary>
    /// Prepares the Toy's intro for the NEXT round before that round starts.
    /// HangmanUI calls this immediately when the current round ends, so the
    /// Chatterbox generation can run during the inter-round delay.
    /// The audio is not allowed to play until OnGameStarted for that round.
    /// </summary>
    public void PrepareNextRoundStartAnnouncement(string category)
    {
        // Round-start announcements are now generated by Tandus when the
        // next round actually starts. This prevents Toy from speaking them.
    }

    private void EnqueueRoundStartAnnouncement(string category)
    {
        string cleanCategory = string.IsNullOrWhiteSpace(category)
            ? "surpresa"
            : category.Trim();

        if (roundStartPhrases == null || roundStartPhrases.Length == 0)
            return;

        string template =
            roundStartPhrases[roundStartPhraseIndex++ % roundStartPhrases.Length];

        RobotSpeechJob job = CreateJob(
            RobotEventType.Comment,
            string.Format(template, cleanCategory),
            '\0',
            null,
            null,
            false,
            roundStartPriority
        );

        job.IsRoundStartAnnouncement = true;
        Enqueue(job);

        Debug.Log(
            $"ROBOT ROUND START SPEECH -> [{job.Id}] " +
            $"round={currentRoundId} category={cleanCategory}"
        );
    }

    private void ClearRoundSensitiveSpeech()
    {
        eventProcessor?.ClearRoundSensitiveEvents();

        for (int i = speechQueue.Count - 1; i >= 0; i--)
        {
            RobotSpeechJob job = speechQueue[i];

            if (!IsRoundSensitive(job))
                continue;

            // This job belongs to the NEXT round and is intentionally kept
            // alive while the current round is being flushed.
            if (job == preparedRoundStartJob)
                continue;

            if (job == activeJob || job == generatingJob)
            {
                job.RoundId = -1;
                continue;
            }

            DiscardQueuedJob(job);
        }

        Debug.Log(
            "ROBOT ROUND RESET -> stale queued letters/guesses/round-start speech removed."
        );
    }

    /// <summary>
    /// Clears pending round-sensitive work (letters, word guesses, and the
    /// current round-start announcement). A currently generating/playing
    /// round-sensitive job is not interrupted; it is marked stale so it cannot
    /// trigger or leak into the next round.
    /// A currently generating/playing round-sensitive job is not interrupted;
    /// it is marked stale so it cannot trigger gameplay for the new round.
    /// </summary>
    public void ClearRoundSensitiveSpeech(string reason = "external round transition")
    {
        eventProcessor?.ClearRoundSensitiveEvents();

        for (int i = speechQueue.Count - 1; i >= 0; i--)
        {
            RobotSpeechJob job = speechQueue[i];

            if (!IsRoundSensitive(job))
                continue;

            // This job belongs to the NEXT round and is intentionally kept
            // alive while the current round is being flushed.
            if (job == preparedRoundStartJob)
                continue;

            if (job == activeJob || job == generatingJob)
            {
                job.RoundId = -1;
                continue;
            }

            DiscardQueuedJob(job);
        }

        Debug.Log(
            $"ROBOT ROUND-SENSITIVE FLUSH -> {reason}"
        );
    }

    private bool IsRoundSensitive(RobotSpeechJob job)
    {
        if (job == null)
            return false;

        return job.EventType == RobotEventType.Letter ||
               job.EventType == RobotEventType.WordGuess ||
               job.IsRoundStartAnnouncement;
    }

    private void HandleGameWon()
    {
        ToyMovementCoordinator.Instance?.OnVictory();
        EnqueueFinalGameResult(true);
    }

    private void HandleGameLost()
    {
        ToyMovementCoordinator.Instance?.OnDefeat();
        EnqueueFinalGameResult(false);
    }

    private void EnqueueFinalGameResult(bool won)
    {
        if (wordGame == null ||
            string.IsNullOrWhiteSpace(wordGame.CurrentWord))
            return;

        if (announcedGameResultRoundId == currentRoundId)
        {
            Debug.Log(
                $"ROBOT FINAL GAME RESULT SKIPPED -> already announced round {currentRoundId}"
            );
            return;
        }

        announcedGameResultRoundId = currentRoundId;

        string word = wordGame.CurrentWord;

        // Remove any letters and word guesses that belong to the finished
        // round. The active/being-generated job is only marked stale so we
        // never cut physical audio in half.
        ClearRoundSensitiveSpeech(
            won
                ? "game won -> final result"
                : "game lost -> final result"
        );

        AudioClip cachedClip = null;
        string cachedText = null;

        if (finalPhraseCache != null)
        {
            bool found = won
                ? finalPhraseCache.TryGetVictory(
                    out cachedClip,
                    out cachedText)
                : finalPhraseCache.TryGetDefeat(
                    out cachedClip,
                    out cachedText);

            if (found && cachedClip != null)
            {
                Debug.Log(
                    $"ROBOT FINAL PHRASE CACHE HIT -> " +
                    $"{(won ? "WIN" : "LOSE")} -> cached"
                );
            }
        }

        // Final-result Toy speech MUST come only from the persistent cache.
        // There is intentionally no live Chatterbox fallback here.
        if (cachedClip != null)
        {
            RobotSpeechJob finalJob = CreateJob(
                RobotEventType.Comment,
                cachedText,
                '\0',
                null,
                null,
                false,
                1200
            );

            // Make a real PCM copy of the cached master.
            // Unity Instantiate(AudioClip) can produce an unloaded/zero-length
            // clip for some AudioClips loaded from WAV at runtime.
            // Copying the samples guarantees a playable clip while keeping
            // the cached master untouched.
            AudioClip playbackClip = CloneAudioClip(cachedClip,
                $"RobotFinalPhrasePlayback_{finalJob.Id}");

            if (playbackClip == null || playbackClip.length <= 0f)
            {
                Debug.LogError(
                    $"ROBOT FINAL PHRASE PLAYBACK CLONE FAILED -> " +
                    $"cachedLength=" +
                    (cachedClip != null ? cachedClip.length.ToString("0.00") : "null")
                );
            }
            else
            {
                finalJob.AudioClip = playbackClip;
                finalJob.State = RobotSpeechJob.JobState.Ready;
                Enqueue(finalJob);

                finalRoundResultJobId = finalJob.Id;
                finalRoundResultPlayNotBefore =
                    Time.realtimeSinceStartup + finalRoundResultDelay;

                Debug.Log(
                    $"ROBOT FINAL PHRASE DELAY -> " +
                    $"{finalRoundResultDelay:0.00}s before Toy speaks"
                );

                Debug.Log(
                    $"ROBOT FINAL PHRASE READY | " +
                    $"duration={playbackClip.length:0.00}s"
                );
            }
        }
        else
        {
            Debug.LogError(
                $"ROBOT FINAL PHRASE CACHE NOT READY -> " +
                $"{(won ? "WIN" : "LOSE")} | " +
                "Toy final speech will NOT trigger live TTS."
            );
        }

        // Tandus remains responsible for the round-specific message that
        // includes the actual word. Its Kokoro clip is generated quickly.
        string winnerUsername = null;
        if (won)
        {
            HallOfFameController hall = HallOfFameController.Instance;
            if (hall == null)
                hall = FindObjectOfType<HallOfFameController>();

            winnerUsername = hall != null
                ? hall.GetCurrentRoundWinnerUsername()
                : null;
        }

        job2?.EnqueueRoundResult(
            won,
            word,
            currentRoundId,
            winnerUsername
        );

        Debug.Log(
            $"ROBOT FINAL GAME RESULT -> " +
            $"round={currentRoundId} result={(won ? "CHAT" : "FORCA")} " +
            $"cache={(cachedClip != null ? "READY" : "FALLBACK_TTS")} " +
            "word=<redacted>"
        );
    }

    private AudioClip CloneAudioClip(AudioClip source, string clipName)
    {
        if (source == null)
            return null;

        try
        {
            int samples = source.samples;
            int channels = source.channels;
            int frequency = source.frequency;

            if (samples <= 0 || channels <= 0 || frequency <= 0)
                return null;

            float[] data = new float[samples * channels];

            if (!source.GetData(data, 0))
                return null;

            AudioClip clone = AudioClip.Create(
                clipName,
                samples,
                channels,
                frequency,
                false
            );

            if (clone == null)
                return null;

            clone.SetData(data, 0);
            return clone;
        }
        catch (Exception ex)
        {
            Debug.LogError(
                $"ROBOT FINAL PHRASE CLONE ERROR -> category={ex.GetType().Name}"
            );
            return null;
        }
    }

    private static string NormalizeWholeWordGuess(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        const char enyeMarker = '\uE000';
        string protectedValue = value.Replace('ñ', enyeMarker).Replace('Ñ', enyeMarker);
        string normalized = protectedValue.Normalize(NormalizationForm.FormD);
        StringBuilder result = new StringBuilder(normalized.Length);

        foreach (char character in normalized)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category == UnicodeCategory.NonSpacingMark)
                continue;

            if (char.IsLetterOrDigit(character) || character == enyeMarker)
                result.Append(character == enyeMarker ? 'Ñ' : char.ToUpperInvariant(character));
        }

        return result.ToString();
    }

    private void OnDestroy()
    {
        if (wordGame != null)
        {
            wordGame.OnGameStarted -= HandleGameStarted;
            wordGame.OnGameWon -= HandleGameWon;
            wordGame.OnGameLost -= HandleGameLost;
        }

        if (Instance == this)
            Instance = null;
    }

    /// <summary>
    /// Locks the Chatterbox generator for the complete startup cache warmup.
    /// The live event pipeline continues collecting events while the cache
    /// generates missing phrases one by one.
    /// </summary>
    public bool BeginStartupFinalPhraseWarmup()
    {
        if (startupFinalPhraseWarmupActive)
            return true;

        ResolveReferences();

        if (!SpeechOutputResolver.IsAvailable(ttsManager))
            return false;

        if (generatingJob != null ||
            activeJob != null ||
            completedPlaybackJob != null ||
            ttsManager.IsGenerating)
        {
            return false;
        }

        startupFinalPhraseWarmupActive = true;

        Debug.Log(
            "ROBOT FINAL PHRASE STARTUP WARMUP -> LOCKED"
        );

        return true;
    }

    /// <summary>
    /// Releases the startup cache lock after every missing phrase has been
    /// generated or loaded from disk.
    /// </summary>
    public void EndStartupFinalPhraseWarmup()
    {
        if (!startupFinalPhraseWarmupActive)
            return;

        startupFinalPhraseWarmupActive = false;

        Debug.Log(
            "ROBOT FINAL PHRASE STARTUP WARMUP -> RELEASED"
        );
    }

    private IEnumerator EngineLoop()
    {
        while (true)
        {
            bool startupWarmup = false;

            try
            {
                // Always collect live events, even during the startup phrase
                // warmup. Letters/gifts are buffered in the normal event flow.
                CollectIncomingEvents();

                // During startup warmup, Chatterbox belongs exclusively to the
                // persistent final-phrase cache. Do not generate or play normal
                // Robot 1 speech yet. Robot 2 remains independent.
                startupWarmup = startupFinalPhraseWarmupActive;

                if (!startupWarmup)
                {
                    // Social backlog is only flushed while there is a live
                    // letter backlog. When there are no letters, comments/joins/
                    // hearts are allowed to accumulate within their safety caps
                    // and are spoken normally.
                    if (HasPendingLetters())
                        TrimLowValueSpeechQueue();

                    if (completedPlaybackJob != null)
                        ProcessCompletedPlayback();

                    // Only playback is serialized between the two robots.
                    // Chatterbox generation may continue while Robot 2 speaks.
                    if (activeJob == null &&
                        (job2 == null ||
                         !job2.BlocksRobot1Playback))
                    {
                        RobotSpeechJob nextReady = SelectNextReadyJob();
                        if (nextReady != null)
                            StartPlayback(nextReady);
                    }

                    // Generation is independent from physical playback.
                    // Keep Chatterbox busy whenever there is queued game speech.
                    StartGenerationIfNeeded();
                }

                UpdateState();
                PrintStatsPeriodically();
            }
            catch (Exception ex)
            {
                Debug.LogError($"ROBOT ENGINE LOOP ERROR -> category={ex.GetType().Name}");
            }

            yield return null;
        }
    }

    private void CollectIncomingEvents()
    {
        if (eventProcessor == null)
            return;

        // Robot 1 / Chatterbox is the anchor/game channel.
        // Social chat is consumed independently by Robot 2 / Kokoro.
        CollectLettersDirectly();
        CollectWordGuesses();
        CollectGifts();
    }

    private void CollectLettersDirectly()
    {
        // IMPORTANT:
        // Letters are consumed directly from RobotEventProcessor and become
        // RobotSpeechJobs in the ONE logical speech queue.
        //
        // There is deliberately no separate letter lane, no peek window,
        // and no second queue between the EventProcessor and the engine.
        //
        // If several people send the same letter, Enqueue() merges them into
        // the existing queued letter job (maximum 3 names).

        int safety = 0;

        while (safety++ < 50 &&
               eventProcessor.TryGetNextLetter(
                   out char letter,
                   out List<string> names))
        {
            letter = char.ToUpperInvariant(letter);

            if (wordGame != null &&
                (wordGame.State != HangmanGameState.Playing ||
                 wordGame.IsLetterUsed(letter)))
            {
                Debug.Log(
                    $"LETTER EVENT DISCARDED AT ENGINE -> {letter} " +
                    $"(state={wordGame.State}, used={wordGame.IsLetterUsed(letter)})"
                );
                continue;
            }

            lastGameCommandAt = Time.realtimeSinceStartup;
            CancelPendingRobot1IdleSpeech();
            GameCommandReceived?.Invoke();

            RobotSpeechJob existing = FindQueuedLetter(letter);

            if (existing != null)
            {
                MergeNames(existing, names);
                existing.Text =
                    RobotSpeechPlanner.Letter(
                        letter,
                        existing.LetterNames
                    );

                Debug.Log(
                    $"LETTER MERGED INTO SPEECH QUEUE -> names={existing.LetterNames?.Count ?? 0}"
                );

                continue;
            }

            RobotSpeechJob job = CreateJob(
                RobotEventType.Letter,
                RobotSpeechPlanner.Letter(letter, names),
                letter,
                names,
                null,
                true,
                letterWeight
            );

            job.LetterSequence = nextLetterSequence++;

            Enqueue(job);

            Debug.Log(
                $"LETTER -> SPEECH QUEUE -> [{job.Id}] " +
                $"{letter} seq={job.LetterSequence} " +
                $"names={job.LetterNames?.Count ?? 0} " +
                $"queue={speechQueue.Count}"
            );
        }

        if (safety >= 50)
        {
            Debug.LogWarning(
                "LETTER INGEST SAFETY LIMIT REACHED -> " +
                "more than 50 letter events arrived in one frame."
            );
        }
    }

    private RobotSpeechJob FindQueuedLetter(char letter)
    {
        char wanted = char.ToUpperInvariant(letter);

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job.EventType == RobotEventType.Letter &&
                char.ToUpperInvariant(job.Letter) == wanted)
                return job;
        }

        return null;
    }

    private void MergeNames(
        RobotSpeechJob job,
        List<string> names)
    {
        if (job == null || names == null)
            return;

        if (job.LetterNames == null)
            job.LetterNames = new List<string>();

        foreach (string name in names)
        {
            if (job.LetterNames.Count >= 3)
                break;

            string clean = string.IsNullOrWhiteSpace(name)
                ? "alguém"
                : name.Trim();

            bool duplicate = false;

            foreach (string existing in job.LetterNames)
            {
                if (string.Equals(
                    existing,
                    clean,
                    System.StringComparison.OrdinalIgnoreCase))
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
                job.LetterNames.Add(clean);
        }
    }

    private void CollectWordGuesses()
    {
        // Word guesses are round-sensitive. Once a round has ended (WIN/LOSE)
        // there must be no new !chute job entering the Robot 1 speech queue.
        // The previous implementation kept consuming word guesses even when
        // WordGame was no longer Playing, which produced stale WordGuess jobs
        // that were only discarded later by StartGenerationIfNeeded().
        //
        // Drain any events that arrived after the round ended so they cannot
        // leak into the next round. A new round will start accepting guesses
        // again as soon as WordGame.State returns to Playing.
        if (wordGame == null ||
            wordGame.State != HangmanGameState.Playing)
        {
            int discarded = 0;

            while (eventProcessor.TryGetNextWordGuess(
                out RobotEvent stale))
            {
                discarded++;
            }

            if (discarded > 0)
            {
                Debug.Log(
                    $"WORD GUESS CHAT IGNORED -> {discarded} " +
                    $"(no active round, state={wordGame?.State})"
                );
            }

            return;
        }

        while (eventProcessor.TryGetNextWordGuess(
            out RobotEvent item))
        {
            lastGameCommandAt = Time.realtimeSinceStartup;
            CancelPendingRobot1IdleSpeech();
            GameCommandReceived?.Invoke();

            Enqueue(CreateJob(
                RobotEventType.WordGuess,
                RobotSpeechPlanner.WordGuess(item),
                '\0',
                null,
                item,
                true,
                wordGuessWeight
            ));
        }
    }

    private void CollectComments()
    {
        if (pendingComments.Count == 0)
        {
            if (!eventProcessor.TryGetNextComment(
                out RobotEvent first))
                return;

            pendingComments.Add(first);
            commentBatchStartedAt = Time.realtimeSinceStartup;
        }

        while (pendingComments.Count < maxCommentBatch &&
               eventProcessor.TryGetNextComment(
                   out RobotEvent next))
        {
            pendingComments.Add(next);
        }

        bool windowExpired =
            Time.realtimeSinceStartup -
            commentBatchStartedAt >= commentBatchWindow;

        if (!windowExpired &&
            pendingComments.Count < maxCommentBatch)
            return;

        List<RobotEvent> commentSnapshot =
            new List<RobotEvent>(pendingComments);

        Enqueue(CreateJob(
            RobotEventType.Comment,
            RobotSpeechPlanner.CommentBatch(commentSnapshot),
            '\0',
            null,
            commentSnapshot[0],
            false,
            commentWeight
        ));

        pendingComments.Clear();
        commentBatchStartedAt = -1f;
    }

    private void CollectGifts()
    {
        while (eventProcessor.TryGetNextGift(
            out RobotEvent gift))
        {
            lastGameCommandAt = Time.realtimeSinceStartup;
            CancelPendingRobot1IdleSpeech();
            GameCommandReceived?.Invoke();

            Enqueue(CreateJob(
                RobotEventType.Gift,
                RobotSpeechPlanner.Gift(gift),
                '\0',
                null,
                gift,
                false,
                giftWeight
            ));
        }
    }

    private void CollectReactions()
    {
        bool gotReaction = false;

        while (eventProcessor.TryGetNextReaction(
            out RobotEvent reaction))
        {
            gotReaction = true;

            if (reaction.type == RobotEventType.Join)
            {
                if (pendingJoinNames.Count < maxJoinBatch)
                    pendingJoinNames.Add(reaction.username);
                else
                {
                    // Low-value arrival/follow-style events do not need one
                    // speech line each. Drop this overflow instead of creating
                    // another TTS job. The next batch window can collect new
                    // names later.
                    Debug.Log(
                    "JOIN OVERFLOW DROPPED -> type=Join"
                    );
                }

                if (joinBatchStartedAt < 0f)
                    joinBatchStartedAt = Time.realtimeSinceStartup;
            }
            else if (reaction.type == RobotEventType.Heart)
            {
                heartsPending++;

                string heartName =
                    string.IsNullOrWhiteSpace(reaction.username)
                        ? "alguém"
                        : reaction.username.Trim();

                bool duplicateName = false;
                foreach (string existing in pendingHeartNames)
                {
                    if (string.Equals(
                        existing,
                        heartName,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        duplicateName = true;
                        break;
                    }
                }

                if (!duplicateName &&
                    pendingHeartNames.Count < 3)
                {
                    pendingHeartNames.Add(heartName);
                }

                if (firstHeartAt < 0f)
                    firstHeartAt = Time.realtimeSinceStartup;
            }
        }

        if (pendingJoinNames.Count > 0)
        {
            bool joinWindowExpired =
                Time.realtimeSinceStartup -
                joinBatchStartedAt >= joinBatchWindow;

            if (pendingJoinNames.Count >= maxJoinBatch ||
                joinWindowExpired)
            {
                Enqueue(CreateJob(
                    RobotEventType.Join,
                    RobotSpeechPlanner.Joins(pendingJoinNames),
                    '\0',
                    null,
                    null,
                    false,
                    joinWeight
                ));

                pendingJoinNames.Clear();
                joinBatchStartedAt = -1f;
            }
        }

        if (heartsPending > 0)
        {
            bool heartWindowExpired =
                Time.realtimeSinceStartup -
                firstHeartAt >= 1.0f;

            if (heartsPending >= heartsPerSpeech ||
                heartWindowExpired)
            {
                RobotSpeechJob heartJob = CreateJob(
                    RobotEventType.Heart,
                    RobotSpeechPlanner.Hearts(
                        heartsPending,
                        pendingHeartNames
                    ),
                    '\0',
                    null,
                    null,
                    false,
                    heartWeight
                );

                heartJob.HeartCount = heartsPending;
                heartJob.HeartNames =
                    new List<string>(pendingHeartNames);

                Enqueue(heartJob);

                heartsPending = 0;
                pendingHeartNames.Clear();
                firstHeartAt = -1f;
            }
        }
    }

    private RobotSpeechJob CreateJob(
        RobotEventType eventType,
        string text,
        char letter,
        List<string> names,
        RobotEvent source,
        bool requiresGameAction,
        int priority)
    {
        return new RobotSpeechJob
        {
            Id = nextJobId++,
            EventType = eventType,
            // Robot 1 / Toy / Alex is the anchor and owns the game
            // command speech: letters and word guesses included.
            // Robot 2 / Tandus is an independent commentator and receives
            // comments through MirrorCommentBatch().
            Robot = RobotVoiceManager.Robot.Toy,
            Text = text,
            Priority = priority,
            EnqueuedAt = Time.realtimeSinceStartup,
            EffectivePriority = priority,
            Letter = letter,
            LetterNames =
                names != null
                    ? new List<string>(names)
                    : null,
            LetterSequence = 0,
            RoundId = currentRoundId,
            SourceEvent = source,
            State = RobotSpeechJob.JobState.Queued,
            RequiresGameAction = requiresGameAction,
            HeartCount = 0,
            HeartNames = null
        };
    }

    private void Enqueue(RobotSpeechJob job)
    {
        if (job == null)
            return;

        // Hearts are intentionally coalesced when another heart job is
        // still waiting in the single speech queue. This prevents a stream
        // of individual "Valeu pelo coração!" lines.
        if (job.EventType == RobotEventType.Heart)
        {
            for (int i = 0; i < speechQueue.Count; i++)
            {
                RobotSpeechJob existing = speechQueue[i];

                if (existing.EventType != RobotEventType.Heart ||
                    existing.State != RobotSpeechJob.JobState.Queued)
                    continue;

                existing.HeartCount += Mathf.Max(1, job.HeartCount);

                if (existing.HeartNames == null)
                    existing.HeartNames = new List<string>();

                if (job.HeartNames != null)
                {
                    foreach (string name in job.HeartNames)
                    {
                        if (existing.HeartNames.Count >= 3)
                            break;

                        bool duplicate = false;

                        foreach (string oldName in existing.HeartNames)
                        {
                            if (string.Equals(
                                oldName,
                                name,
                                StringComparison.OrdinalIgnoreCase))
                            {
                                duplicate = true;
                                break;
                            }
                        }

                        if (!duplicate)
                            existing.HeartNames.Add(name);
                    }
                }

                existing.Text =
                    RobotSpeechPlanner.Hearts(
                        existing.HeartCount,
                        existing.HeartNames
                    );

                Debug.Log(
                    $"HEART MERGED -> count={existing.HeartCount} " +
                    $"names={string.Join(", ", existing.HeartNames)}"
                );

                return;
            }
        }

        speechQueue.Add(job);

        Debug.Log(
            $"SPEECH QUEUE ADD -> [{job.Id}] " +
            $"{job.EventType} priority={job.Priority} " +
            $"queue={speechQueue.Count}"
        );
    }

    private bool HasPendingLetters()
    {
        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null)
                continue;

            if (job.EventType == RobotEventType.Letter &&
                (job.State == RobotSpeechJob.JobState.Queued ||
                 job.State == RobotSpeechJob.JobState.Generating ||
                 job.State == RobotSpeechJob.JobState.Ready ||
                 job.State == RobotSpeechJob.JobState.Playing))
            {
                return true;
            }
        }

        return false;
    }

    private void TrimLowValueSpeechQueue()
    {
        // Only QUEUED jobs are discardable. Never touch Generating, Ready or
        // Playing jobs; those are already in use by TTS/playback.

        TrimOldestQueuedCategory(
            RobotEventType.Comment,
            maxQueuedComments,
            "COMMENT FLUSH (LETTERS PENDING)"
        );

        TrimOldestQueuedCategory(
            RobotEventType.Join,
            maxQueuedJoins,
            "JOIN/FOLLOW FLUSH (LETTERS PENDING)"
        );

        TrimOldestQueuedCategory(
            RobotEventType.Heart,
            maxQueuedHearts,
            "HEART FLUSH (LETTERS PENDING)"
        );
    }

    private void TrimOldestQueuedCategory(
        RobotEventType type,
        int maxQueued,
        string logPrefix)
    {
        if (maxQueued < 1)
            maxQueued = 1;

        int count = CountQueuedCategory(type);

        if (count <= maxQueued)
            return;

        int toRemove = count - maxQueued;
        int removed = 0;

        // Oldest queued jobs have the smallest EnqueuedAt.
        while (removed < toRemove)
        {
            RobotSpeechJob oldest = null;

            foreach (RobotSpeechJob job in speechQueue)
            {
                if (job == null ||
                    job.State != RobotSpeechJob.JobState.Queued ||
                    job.EventType != type)
                    continue;

                if (oldest == null ||
                    job.EnqueuedAt < oldest.EnqueuedAt)
                {
                    oldest = job;
                }
            }

            if (oldest == null)
                break;

            Debug.LogWarning(
                $"{logPrefix} -> discarded oldest [{oldest.Id}] " +
                $"{oldest.EventType}"
            );

            DiscardQueuedJob(oldest);
            removed++;
        }

        if (removed > 0)
        {
            Debug.Log(
                $"{logPrefix} -> removed={removed} " +
                $"kept={CountQueuedCategory(type)} " +
                $"limit={maxQueued}"
            );
        }
    }

    private int CountQueuedCategory(RobotEventType type)
    {
        int count = 0;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job != null &&
                job.State == RobotSpeechJob.JobState.Queued &&
                job.EventType == type)
            {
                count++;
            }
        }

        return count;
    }

    private bool IsGameSpeech(RobotSpeechJob job)
    {
        if (job == null)
            return false;

        return job.EventType == RobotEventType.Letter ||
               job.EventType == RobotEventType.WordGuess ||
               job.EventType == RobotEventType.Gift;
    }

    private bool IsFinalRoundResultSpeech(RobotSpeechJob job)
    {
        return job != null &&
               job.EventType == RobotEventType.Comment &&
               job.Priority >= 1200;
    }

    private bool HasQueuedGameSpeech()
    {
        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null ||
                job.State != RobotSpeechJob.JobState.Queued)
                continue;

            if (IsGameSpeech(job))
                return true;
        }

        return false;
    }

    private int CountReadyGameSpeechJobs()
    {
        int count = 0;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null ||
                job.State != RobotSpeechJob.JobState.Ready)
                continue;

            if (IsGameSpeech(job))
                count++;
        }

        return count;
    }

    private bool IsPendingState(RobotSpeechJob job)
    {
        return job != null &&
               (job.State == RobotSpeechJob.JobState.Queued ||
                job.State == RobotSpeechJob.JobState.Generating ||
                job.State == RobotSpeechJob.JobState.Ready ||
                job.State == RobotSpeechJob.JobState.Playing);
    }

    private bool HasPendingLetterJobs()
    {
        foreach (RobotSpeechJob job in speechQueue)
        {
            if (IsPendingState(job) && job.EventType == RobotEventType.Letter)
                return true;
        }

        return false;
    }

    private bool IsSystemCriticalJob(RobotSpeechJob job)
    {
        if (!IsPendingState(job))
            return false;

        if (job.IsRoundStartAnnouncement)
            return job.RoundId == currentRoundId;

        // Word guesses are a peer game lane, not a mandatory priority.
        // Only round announcements and cached final results can bypass the
        // equal Letter / WordGuess / Gift rotation.
        return IsFinalRoundResultSpeech(job);
    }

    private bool HasPendingSystemCriticalJobs()
    {
        foreach (RobotSpeechJob job in speechQueue)
        {
            if (IsSystemCriticalJob(job))
                return true;
        }

        return false;
    }

    private RobotSpeechJob FindOldestSystemCriticalJob(RobotSpeechJob.JobState state)
    {
        RobotSpeechJob best = null;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null ||
                job.State != state ||
                !IsSystemCriticalJob(job))
                continue;

            if (best == null ||
                job.Priority > best.Priority ||
                (job.Priority == best.Priority &&
                 job.EnqueuedAt < best.EnqueuedAt))
            {
                best = job;
            }
        }

        return best;
    }

    private int GetFairLaneIndex(RobotEventType type)
    {
        switch (type)
        {
            case RobotEventType.Letter: return 0;
            case RobotEventType.WordGuess: return 1;
            case RobotEventType.Gift: return 2;
            default: return -1;
        }
    }

    private RobotSpeechJob FindOldestJobInLane(
        RobotSpeechJob.JobState state,
        int lane)
    {
        RobotSpeechJob oldest = null;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null || job.State != state ||
                GetFairLaneIndex(job.EventType) != lane)
                continue;

            if (oldest == null || job.EnqueuedAt < oldest.EnqueuedAt)
                oldest = job;
        }

        return oldest;
    }

    // Fairness is applied separately to TTS generation and physical playback.
    // A lane receives a random batch of 1-5 consecutive jobs, then the
    // scheduler rotates to the next lane that actually has pending work.
    private RobotSpeechJob SelectFromFairLanes(
        RobotSpeechJob.JobState state,
        ref int laneCursor,
        ref int laneRemaining)
    {
        if (laneRemaining > 0 && laneCursor >= 0)
        {
            RobotSpeechJob current =
                FindOldestJobInLane(state, laneCursor);

            if (current != null)
            {
                laneRemaining--;
                Debug.Log(
                    $"SPEECH FAIR SELECT -> {current.EventType} " +
                    $"batchRemaining={laneRemaining} state={state}"
                );
                return current;
            }

            laneRemaining = 0;
        }

        for (int offset = 1; offset <= 3; offset++)
        {
            int candidateLane = (laneCursor + offset + 3) % 3;
            RobotSpeechJob candidate =
                FindOldestJobInLane(state, candidateLane);

            if (candidate == null)
                continue;

            laneCursor = candidateLane;
            laneRemaining = UnityEngine.Random.Range(1, 6) - 1;

            Debug.Log(
                $"SPEECH FAIR TURN -> lane={candidate.EventType} " +
                $"batchSize={laneRemaining + 1} state={state}"
            );

            return candidate;
        }

        laneRemaining = 0;
        return null;
    }

    private void StartGenerationIfNeeded()
    {
        if (generatingJob != null ||
            !SpeechOutputResolver.IsAvailable(ttsManager))
            return;

        int previousGenerationLaneCursor = generationLaneCursor;
        int previousGenerationLaneRemaining = generationLaneRemaining;

        RobotSpeechJob next = SelectNextQueuedJob();

        if (next == null)
            return;

        int readyCount = CountReadyJobs();
        int readyGameCount = CountReadyGameSpeechJobs();

        // Normally keep a small READY buffer.
        // IMPORTANT: once game speech is queued, the normal READY cap no
        // longer stops Chatterbox. We allow a dedicated game prefetch buffer
        // so Letter/Gift/WordGuess clips are generated continuously while
        // Robot 2 is speaking.
        bool isGameSpeech = IsGameSpeech(next);
        bool isFinalResult = IsFinalRoundResultSpeech(next);
        bool allowBeyondNormalBuffer =
            next.IsRoundStartAnnouncement ||
            isFinalResult ||
            (isGameSpeech &&
             (HasQueuedGameSpeech() || readyGameCount < maxGamePrefetchReadyJobs));

        if (readyCount >= readyBufferCapacity &&
            !allowBeyondNormalBuffer)
        {
            generationLaneCursor = previousGenerationLaneCursor;
            generationLaneRemaining = previousGenerationLaneRemaining;
            return;
        }

        // Once we already have the desired number of READY game clips, stop
        // generating game speech until one is consumed. This leaves memory
        // bounded while keeping the Chatterbox worker continuously occupied
        // whenever there is a queue backlog.
        if (isGameSpeech &&
            readyGameCount >= maxGamePrefetchReadyJobs)
        {
            generationLaneCursor = previousGenerationLaneCursor;
            generationLaneRemaining = previousGenerationLaneRemaining;
            return;
        }

        if (IsRoundSensitive(next))
        {
            bool isCurrentRoundStart =
                next.IsRoundStartAnnouncement &&
                next.RoundId == currentRoundId;

            bool isFutureRoundStartPrewarm =
                next == preparedRoundStartJob &&
                next.IsRoundStartAnnouncement &&
                next.RoundId == currentRoundId + 1;

            bool isValidCurrentRoundGameJob =
                !next.IsRoundStartAnnouncement &&
                wordGame != null &&
                wordGame.State == HangmanGameState.Playing &&
                next.RoundId == currentRoundId &&
                (next.EventType != RobotEventType.Letter ||
                 !wordGame.IsLetterUsed(next.Letter));

            if (!isCurrentRoundStart &&
                !isFutureRoundStartPrewarm &&
                !isValidCurrentRoundGameJob)
            {
                Debug.Log(
                    $"SPEECH QUEUE DISCARD -> [{next.Id}] " +
                    $"{next.EventType} stale/invalid round"
                );
                DiscardQueuedJob(next);
                return;
            }
        }

        // The job stays in the ONE queue for its full lifecycle.
        next.State = RobotSpeechJob.JobState.Generating;
        generatingJob = next;

        Debug.Log(
            $"SPEECH QUEUE SELECT -> [{next.Id}] " +
            $"{next.EventType} priority={next.Priority} " +
            $"queue={speechQueue.Count}"
        );

        bool started = ttsManager.GenerateSpeech(
            next,
            OnSpeechReady
        );

        if (!started)
        {
            generatingJob = null;
            RetryOrFail(next);
        }
    }

    private int CountReadyJobs()
    {
        int count = 0;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job != null &&
                job.State == RobotSpeechJob.JobState.Ready)
            {
                count++;
            }
        }

        return count;
    }

    private RobotSpeechJob SelectNextReadyJob()
    {
        // Preserve the configured pause before the cached victory/defeat line.
        if (finalRoundResultJobId >= 0 &&
            Time.realtimeSinceStartup < finalRoundResultPlayNotBefore)
            return null;

        // Round intro and cached final result remain system-critical.
        RobotSpeechJob mandatory =
            FindOldestSystemCriticalJob(RobotSpeechJob.JobState.Ready);

        if (mandatory != null)
            return mandatory;

        if (HasPendingSystemCriticalJobs())
            return null;

        // Letters, whole-word guesses and gifts are peers. No priority weights,
        // no "two letters before a gift": each has a fair random batch turn.
        RobotSpeechJob fairGameJob = SelectFromFairLanes(
            RobotSpeechJob.JobState.Ready,
            ref playbackLaneCursor,
            ref playbackLaneRemaining);

        if (fairGameJob != null)
            return fairGameJob;

        // Non-game / idle jobs retain their existing low-priority fallback.
        RobotSpeechJob best = null;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null ||
                job.State != RobotSpeechJob.JobState.Ready ||
                IsGameSpeech(job) ||
                (job.IsRoundStartAnnouncement &&
                 job.RoundId != currentRoundId))
                continue;

            if (best == null ||
                job.Priority > best.Priority ||
                (job.Priority == best.Priority &&
                 job.EnqueuedAt < best.EnqueuedAt))
                best = job;
        }

        return best;
    }

    private RobotSpeechJob SelectNextQueuedJob()
    {
        // Round announcements and cached final results are the only
        // system-critical exceptions to the equal game-lane rotation.
        RobotSpeechJob mandatory =
            FindOldestSystemCriticalJob(RobotSpeechJob.JobState.Queued);

        if (mandatory != null)
            return mandatory;

        if (HasPendingSystemCriticalJobs())
            return null;

        RobotSpeechJob fairGameJob = SelectFromFairLanes(
            RobotSpeechJob.JobState.Queued,
            ref generationLaneCursor,
            ref generationLaneRemaining);

        if (fairGameJob != null)
            return fairGameJob;

        // Keep the existing fallback for idle / non-game speech.
        RobotSpeechJob best = null;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null ||
                job.State != RobotSpeechJob.JobState.Queued ||
                IsGameSpeech(job))
                continue;

            if (best == null ||
                job.Priority > best.Priority ||
                (job.Priority == best.Priority &&
                 job.EnqueuedAt < best.EnqueuedAt))
                best = job;
        }

        return best;
    }

    private void OnSpeechReady(
        RobotSpeechJob job,
        AudioClip clip)
    {
        if (job == null)
            return;

        if (generatingJob == job)
            generatingJob = null;

        if (clip == null)
        {
            RetryOrFail(job);
            return;
        }

        if (job.IsRobot1Idle &&
            lastGameCommandAt > job.EnqueuedAt)
        {
            Debug.Log(
                $"ROBOT 1 IDLE READY DISCARDED -> [{job.Id}] " +
                "new game command arrived while idle was generating."
            );

            job.AudioClip = clip;
            DiscardQueuedJob(job);
            return;
        }

        if (IsRoundSensitive(job))
        {
            bool validCurrentRound =
                job.RoundId == currentRoundId;

            bool validFuturePrewarm =
                job == preparedRoundStartJob &&
                job.IsRoundStartAnnouncement &&
                job.RoundId == currentRoundId + 1;

            if (!validCurrentRound && !validFuturePrewarm)
            {
                Debug.Log(
                    $"TTS READY DISCARDED -> [{job.Id}] stale round " +
                    $"type={job.EventType}"
                );

                job.AudioClip = clip;
                DestroyClip(job);
                DiscardJob(job);
                return;
            }
        }

        // Returning from Chatterbox only changes the job state. The job
        // remains in the same logical speechQueue and cannot overwrite
        // another READY job.
        job.AudioClip = clip;
        job.State = RobotSpeechJob.JobState.Ready;
        generatedCount++;

        Debug.Log(
            $"SPEECH QUEUE READY -> [{job.Id}] " +
            $"{job.EventType} clip={clip.length:0.00}s"
        );

        // CONTINUOUS PREFETCH CHAIN:
        // The Chatterbox generator slot has just been released by
        // RobotTTSManager. Start the next game job immediately instead of
        // waiting for another EngineLoop frame. Playback remains serialized.
        if (IsGameSpeech(job))
        {
            Debug.Log(
                $"ROBOT 1 PREFETCH CHAIN -> completed [{job.Id}] " +
                $"{job.EventType} readyGame={CountReadyGameSpeechJobs()} " +
                $"queued={speechQueue.Count}"
            );

            StartGenerationIfNeeded();
        }
    }

    private void RetryOrFail(RobotSpeechJob job)
    {
        if (job == null)
            return;

        int retries =
            generationRetries.TryGetValue(job.Id, out int value)
                ? value
                : 0;

        if (retries < maxGenerationRetries)
        {
            generationRetries[job.Id] = retries + 1;
            job.State = RobotSpeechJob.JobState.Queued;
            // V20: preserve original queue position on retry.

            Debug.LogWarning(
                $"TTS RETRY -> [{job.Id}] " +
                $"{job.EventType} attempt={retries + 1}"
            );

            return;
        }

        failedCount++;
        Debug.LogError(
            $"TTS FAILED -> [{job.Id}] " +
            $"{job.EventType}"
        );

        DiscardJob(job);
    }

    private void StartPlayback(RobotSpeechJob job)
    {
        if (job == null ||
            job.AudioClip == null ||
            job.State != RobotSpeechJob.JobState.Ready ||
            !SpeechOutputResolver.IsAvailable(ttsManager))
            return;

        activeJob = job;
        job.State = RobotSpeechJob.JobState.Playing;

        Debug.Log(
            $"SPEECH QUEUE PLAY -> [{job.Id}] " +
            $"{job.EventType} robot={job.Robot} " +
            $"duration={job.AudioClip.length:0.00}s"
        );

        // Toy addresses the audience whenever its own voice starts.
        // This does not change generation, queue priority, or playback timing.
        ToyMovementCoordinator.Instance?.LookAtAudience();

        bool playbackStarted = ttsManager.PlayGenerated(
            job,
            OnActivePlaybackComplete,
            OnActivePlaybackFailed);

        if (!playbackStarted)
        {
            Debug.LogError(
                $"PLAYBACK START FAILED -> [{job.Id}]"
            );

            activeJob = null;
            RetryOrFail(job);
            return;
        }

    }

    private void OnActivePlaybackFailed(RobotSpeechJob failedJob)
    {
        if (failedJob == null)
            return;

        if (activeJob != failedJob)
            return;

        Debug.LogError(
            $"ROBOT PLAYBACK FAILED -> [{failedJob.Id}] " +
            $"{failedJob.EventType} {failedJob.Letter}"
        );

        activeJob = null;
        RetryOrFail(failedJob);
    }

    private void OnActivePlaybackComplete()
    {
        if (activeJob == null ||
            completedPlaybackJob != null)
            return;

        completedPlaybackJob = activeJob;

        Debug.Log(
            $"ROBOT PLAYBACK COMPLETE QUEUED -> " +
            $"[{completedPlaybackJob.Id}] " +
            $"{completedPlaybackJob.EventType}"
        );
    }

    /// <summary>
    /// Delivers the completed Toy gift to HallOfFameController.
    /// Uses the singleton first, then a scene lookup as a fallback.
    /// The explicit logs make a missing controller or unmatched FIFO marker
    /// visible instead of silently skipping the super-gift registration.
    /// </summary>
    private void NotifyHallOfFameGiftThankYouCompleted(RobotSpeechJob finished)
    {
        if (finished == null || finished.SourceEvent == null ||
            finished.SourceEvent.type != RobotEventType.Gift)
        {
            Debug.LogError(
                "ROBOT 1 HALL OF FAME HANDOFF FAILED -> completed gift has no valid source event."
            );
            return;
        }

        RobotEvent completedGift = finished.SourceEvent;
        HallOfFameController controller = HallOfFameController.Instance;

        if (controller == null)
        {
            Debug.LogWarning(
                "ROBOT 1 HALL OF FAME -> Instance is null; trying scene lookup."
            );
            controller = FindObjectOfType<HallOfFameController>();
        }

        if (controller == null)
        {
            Debug.LogError(
                "ROBOT 1 HALL OF FAME HANDOFF FAILED -> no active " +
                "HallOfFameController found | eventId=" + completedGift.giftEventId +
                " | the queued gift marker may remain unconsumed."
            );
            return;
        }

        Debug.Log(
            "ROBOT 1 HALL OF FAME HANDOFF -> notifying completion | eventId=" + completedGift.giftEventId +
            " | controller=" + controller.name,
            controller
        );

        // Pass the exact RobotEvent instance so Hall of Fame can use its unique
        // giftEventId, coin value and avatar URL. Do not reconstruct metadata
        // from username/gift name: repeated gifts can belong to distinct events.
        controller.NotifyToyGiftThankYouCompleted(completedGift);

        Debug.Log(
            "ROBOT 1 HALL OF FAME HANDOFF SENT | eventType=Gift",
            controller
        );
    }

    private void ProcessCompletedPlayback()
    {
        RobotSpeechJob finished = completedPlaybackJob;

        if (finished == null)
            return;

        completedPlaybackJob = null;

        Debug.Log(
            $"ROBOT GAME TRIGGER PHASE -> [{finished.Id}] " +
            $"{finished.EventType}"
        );

        // THIS IS THE ONLY GAME-ACTION POINT.
        // Audio must already be complete here.
        //
        // IMPORTANT:
        // Keep this action AFTER Toy playback finishes. Robot 2's
        // synchronization depends on the game result being created here,
        // not while the Toy is still speaking.
        if (finished.EventType == RobotEventType.Letter &&
            finished.RequiresGameAction)
        {
            if (finished.RoundId != currentRoundId)
            {
                Debug.Log(
                    $"LETTER GAME TRIGGER SKIPPED -> " +
                    "stale letter event"
                );
            }
            else if (wordGame != null &&
                     wordGame.State == HangmanGameState.Playing)
            {
                if (!wordGame.IsLetterUsed(finished.Letter))
                {
                    Debug.Log(
                        $"LETTER GAME TRIGGER -> " +
                        "letter event"
                    );

                    wordGame.GuessLetter(finished.Letter);

                    // Resolve the authoritative result first, then trigger a
                    // distinct physical reaction. The old code always called
                    // OnLetterReceived(), so every letter produced the same move.
                    bool correctResult = wordGame.IsLetterRevealed(finished.Letter);

                    if (correctResult)
                        ToyMovementCoordinator.Instance?.OnCorrectLetter();
                    else
                        ToyMovementCoordinator.Instance?.OnWrongLetter();

                    // The letter was already shown on Toy's visor halfway
                    // through the narration. At this point GuessLetter has
                    // updated the panel, so the matching movement runs alongside
                    // the visible CORRECT / WRONG result.
                    //
                    // If this letter completed the word, the final-round handler
                    // owns Robot 2's reaction; otherwise send the result to Tandus.
                    if (wordGame.State == HangmanGameState.Playing)
                    {
                        job2?.EnqueueGameReaction(
                            finished.Letter,
                            correctResult,
                            currentRoundId
                        );
                    }
                    else
                    {
                        Debug.Log(
                            "LETTER RESULT -> final game-result reaction owns Robot 2 speech."
                        );
                    }
                }
                else
                {
                    Debug.Log(
                        $"LETTER GAME TRIGGER SKIPPED -> " +
                    "letter already used"
                    );
                }
            }
        }

        // WORD GUESS:
        // The Toy has already spoken the player's guess. Only now do we
        // compare it with the authoritative WordGame word.
        //
        // A correct guess reveals every letter and wins the round.
        // A wrong guess counts as exactly one Hangman error. WordGame fires
        // OnWrongLetter so the existing wrong-letter SFX/visual pipeline is
        // reused without introducing another audio path.
        if (finished.EventType == RobotEventType.WordGuess &&
            finished.RequiresGameAction &&
            finished.SourceEvent != null)
        {
            if (finished.RoundId != currentRoundId)
            {
                Debug.Log(
                    $"WORD GUESS GAME TRIGGER SKIPPED -> " +
                    "stale word-guess event"
                );
            }
            else if (wordGame != null &&
                     wordGame.State == HangmanGameState.Playing)
            {
                string guessedWord =
                    finished.SourceEvent.text ?? string.Empty;

                Debug.Log(
                    $"WORD GUESS GAME TRIGGER -> " +
                    "word-guess event accepted"
                );

                bool correctGuess =
                    NormalizeWholeWordGuess(guessedWord) ==
                    NormalizeWholeWordGuess(wordGame.CurrentWord);

                if (correctGuess)
                {
                    HallOfFameController hall = HallOfFameController.Instance;
                    if (hall == null)
                        hall = FindObjectOfType<HallOfFameController>();

                    hall?.SetPendingWordGuessWinner(
                        finished.SourceEvent.username,
                        finished.SourceEvent.senderAvatarUrl);
                }

                // Set the winner attribution BEFORE this call: GuessWord raises
                // WordGame.OnGameWon synchronously for a correct full-word guess.
                wordGame.GuessWord(guessedWord);

                if (!correctGuess &&
                    wordGame.State == HangmanGameState.Playing)
                {
                    ToyMovementCoordinator.Instance?.OnWrongWord();
                }
            }
        }

        if (finished.EventType == RobotEventType.Gift &&
            finished.SourceEvent != null)
        {
            // Preserve the existing gift actions. The Toy's GIFT_MOVE is now
            // triggered once, when the gift narration audio actually starts
            // in RobotTTSManager.BeginToyTalking(). Do not trigger it again here.
            giftActionManager?.Execute(finished.SourceEvent);

            // Do not silently drop the Hall of Fame handoff when its static
            // Instance has not been initialized (or has become stale).
            NotifyHallOfFameGiftThankYouCompleted(finished);
        }

        finished.State = RobotSpeechJob.JobState.Completed;
        generationRetries.Remove(finished.Id);

        if (finished.IsRobot1Idle)
        {
            Debug.Log(
                $"ROBOT 1 IDLE COMPLETE -> [{finished.Id}] -> " +
                "conversation may continue with Tandus."
            );

            Robot1IdleSpeechCompleted?.Invoke(finished.Text);
        }

        if (finished.Id == finalRoundResultJobId)
        {
            finalRoundResultJobId = -1;
            finalRoundResultPlayNotBefore = -999f;
        }

        speechQueue.Remove(finished);
        DestroyClip(finished);


        consecutiveHighPriority =
            finished.Priority >= wordGuessWeight
                ? consecutiveHighPriority + 1
                : 0;

        activeJob = null;

        Debug.Log(
            $"ROBOT GAME TRIGGER DONE -> [{finished.Id}] " +
            $"next job may start on next engine frame."
        );
    }

    private void DiscardJob(RobotSpeechJob job)
    {
        DiscardQueuedJob(job);
    }

    private void DiscardQueuedJob(RobotSpeechJob job)
    {
        if (job == null)
            return;

        speechQueue.Remove(job);

        if (generatingJob == job)
            generatingJob = null;

        if (activeJob == job)
            activeJob = null;

        if (completedPlaybackJob == job)
            completedPlaybackJob = null;

        // Never leave Tandus waiting forever if Toy's cached final phrase
        // exhausts its playback/generation retries or is otherwise discarded.
        if (job.Id == finalRoundResultJobId)
        {
            finalRoundResultJobId = -1;
            finalRoundResultPlayNotBefore = -999f;
            Debug.LogWarning(
                $"ROBOT FINAL ROUND RESULT RELEASED -> [{job.Id}] was discarded; " +
                "Tandus may continue the post-game sequence."
            );
        }

        DestroyClip(job);

        discardedCount++;
        job.State = RobotSpeechJob.JobState.Failed;
    }

    private void DestroyClip(RobotSpeechJob job)
    {
        if (job == null ||
            job.AudioClip == null)
            return;

        Destroy(job.AudioClip);
        job.AudioClip = null;
    }

    private void UpdateState()
    {
        if (activeJob != null)
            State = EngineState.Speaking;
        else if (generatingJob != null)
            State = EngineState.Generating;
        else if (CountReadyJobs() > 0)
            State = EngineState.Speaking;
        else if (speechQueue.Count > 0)
            State = EngineState.Idle;
        else
            State = EngineState.Idle;
    }

    private void PrintStatsPeriodically()
    {
        if (Time.realtimeSinceStartup - lastStatsTime < 5f)
            return;

        lastStatsTime = Time.realtimeSinceStartup;

        Debug.Log(
            $"SPEECH QUEUE | " +
            $"queued={speechQueue.Count} " +
            $"generating={(generatingJob != null ? 1 : 0)} " +
            $"ready={CountReadyJobs()} " +
            $"playing={(activeJob != null ? 1 : 0)} " +
            $"generated={generatedCount} " +
            $"failed={failedCount} " +
            $"discarded={discardedCount}"
        );
    }

    public bool HasPendingWork()
    {
        return speechQueue.Count > 0 ||
               generatingJob != null ||
               CountReadyJobs() > 0 ||
               activeJob != null ||
               completedPlaybackJob != null ||
               heartsPending > 0 ||
               pendingComments.Count > 0 ||
               pendingJoinNames.Count > 0;
    }
}

}
