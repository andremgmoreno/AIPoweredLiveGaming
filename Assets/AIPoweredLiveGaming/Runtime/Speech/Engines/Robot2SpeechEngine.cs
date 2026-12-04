namespace AIPoweredLiveGaming
{
// AI-Powered Live Gaming ROBOT 2 ENGINE V3
// Robot 2 = CAT / COMMENTATOR
// TTS: Kokoro / pm_santa
//
// IMPORTANT ARCHITECTURE:
// - Robot 1 / Chatterbox owns GAME messages: Letter, WordGuess, and Gift.
// - Robot 2 / Kokoro owns SOCIAL messages: Comment, Join, Heart.
// - Both engines GENERATE independently in the background.
// - PLAYBACK is serialized: only one physical robot voice speaks at a time.
// - Robot 2 game reaction is created ONLY after Robot 1 has triggered WordGame.
// - Robot 2 NEVER predicts a result from CurrentWord.
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class Robot2SpeechEngine : MonoBehaviour, ISpeechService
{
    public static Robot2SpeechEngine Instance { get; private set; }

    [Header("Social Channel")]
    [SerializeField] private bool enabledChannel = true;

    [Header("Comments")]
    [SerializeField, Range(0.2f, 3f)] private float commentBatchWindow = 0.7f;
    [SerializeField, Range(1, 4)] private int maxCommentBatch = 3;
    [SerializeField, Range(20, 120)] private int maxCommentLength = 80;
    [SerializeField, Min(0f)] private float minimumCommentCaptionSeconds = 5f;

    [Header("Joins")]
    [SerializeField, Range(0.2f, 3f)] private float joinBatchWindow = 0.8f;
    [SerializeField, Range(1, 8)] private int maxJoinBatch = 4;

    [Header("Hearts")]
    [SerializeField, Range(0.2f, 3f)] private float heartBatchWindow = 1.0f;
    [SerializeField, Range(1, 30)] private int heartsPerSpeech = 8;
    [SerializeField, Range(1, 5)] private int maxHeartNames = 3;

    [Header("Game Reaction Timing")]
    [SerializeField, Range(0.1f, 3f)] private float gameReactionDelay = 1.5f;

    [Header("Queue")]
    [SerializeField, Range(2, 20)] private int maxQueuedJobs = 8;
    [SerializeField, Range(1f, 30f)] private float starvationSeconds = 6f;

    private RobotEventProcessor eventProcessor;
    private IRobotSpeechOutput ttsManager;
    private WordGame wordGame;
    private RobotVoiceManager voiceManager;
    private TandusLLMClient llmClient;
    private TandusGameCoordinator tandusGameCoordinator;
    private HallOfFameController hallOfFameController;
    private TandusCommentCaptionOverlay commentCaptionOverlay;

    private sealed class SourceCommentCaptionData
    {
        public string Username;
        public string Caption;
        public string AvatarUrl;
    }

    // Only social speech jobs created from actual public comments receive a caption.
    // Caption and profile URL remain tied to the exact queued Tandus speech job.
    private readonly Dictionary<int, SourceCommentCaptionData> sourceCommentCaptionsByJobId =
        new Dictionary<int, SourceCommentCaptionData>();

    // Holds only the NEXT comment playback until the previous comment has
    // remained readable for its minimum on-screen duration. LLM and Kokoro
    // generation continue normally while this visual/playback gate is active.
    private int visibleCommentCaptionJobId = -1;
    private float visibleCommentCaptionStartedAt = -1f;
    private bool completedCommentCaptionWaitingToHide;

    [Header("Tandus LLM")]
    [SerializeField] private bool enableLLM = true;
    [SerializeField, Range(0f, 1f)] private float llmCommentChance = 1f;
    [SerializeField, Range(0f, 1f)] private float llmJoinChance = 0.5f;
    [SerializeField, Range(0f, 1f)] private float llmHeartChance = 0.5f;

    // This queue belongs ONLY to Robot 2.
    // Robot 1 has a completely separate queue and TTS manager.
    private readonly List<RobotSpeechJob> speechQueue = new();

    private RobotSpeechJob generatingJob;
    private RobotSpeechJob activeJob;
    private RobotSpeechJob completedJob;

    // True only for selected important Tandus lines that explicitly turn Toy
    // toward Tandus. Ordinary social/ambient lines do not move Toy.

    private readonly List<RobotEvent> pendingComments = new();
    private readonly List<string> pendingJoinNames = new();
    private readonly List<string> pendingHeartNames = new();
    private readonly List<string> recentViewerNames = new();

    private float commentBatchStartedAt = -1f;
    private float joinBatchStartedAt = -1f;
    private float heartBatchStartedAt = -1f;
    private int heartsPending;

    private int nextJobId = 100000;

    // Playback gate: only one robot may speak at a time.
    // TTS generation remains fully independent and can run in parallel.
    private bool gameReactionGate;
    private int gameReactionJobId = -1;
    private int socialFlushRemaining;
    private int socialFlushTarget;
    private float gameReactionPlayNotBefore = -999f;
    private bool gameReactionDelayStarted;
    private string pendingRoundResultText;
    private int pendingRoundResultRoundId = -1;
    private bool pendingRoundResultWon;
    private readonly Dictionary<int, TandusVisorController.TandusEmotion> speechExpressionsByJobId =
        new Dictionary<int, TandusVisorController.TandusEmotion>();
    private bool activeJobIsRoundResult;
    private bool activeJobIsRoundWinner;
    private int roundWinnerCalloutJobId = -1;
    private string pendingRoundWinnerUsername;
    private string activeRoundWinnerUsername;
    private int pendingPostGameRoundId = -1;
    private bool roundWinnerPresentationQueued;

    /// <summary>
    /// HangmanUI waits on this before starting the next round. It becomes true
    /// only after Tandus finishes the word/result line, the champion callout,
    /// and the Hall of Fame panel has fully closed.
    /// </summary>
    public bool IsPostGameSequenceComplete { get; private set; } = true;

    // Robot 1 <-> Tandus idle conversation mode. While active, normal
    // ambient/social playback is held so the two presenters can complete
    // their short exchange without another line cutting in.
    private bool robot1IdleConversationActive;

    // Idle-only ordering gate: Tandus may prepare its reply in parallel,
    // but cannot start playback until Toy's opening idle line has finished.
    private bool robot1IdleOpeningLineCompleted;
    private RobotSpeechEngine robot1IdleOrderingSource;

    public event Action<string> Robot1IdleReplyPlaybackCompleted;

    public bool IsSpeaking => activeJob != null;

    public int PendingJobs => speechQueue.Count;
    public SpeechTarget Target => SpeechTarget.Tandus;

    public bool TryEnqueue(SpeechRequest request)
    {
        if (request == null || request.Target != SpeechTarget.Tandus ||
            string.IsNullOrWhiteSpace(request.Text) || speechQueue.Count >= maxQueuedJobs)
            return false;

        int id = request.RequestId > 0 ? request.RequestId : nextJobId++;
        RobotSpeechJob job = new RobotSpeechJob
        {
            Id = id,
            EventType = request.EventType,
            Robot = RobotVoiceManager.Robot.Tandus,
            Text = request.Text,
            Priority = (int)request.Priority,
            EffectivePriority = (int)request.Priority,
            EnqueuedAt = Time.realtimeSinceStartup,
            RoundId = request.RoundId,
            RequiresGameAction = request.RequiresGameAction,
            IsAmbientTalk = request.IsAmbientTalk,
            IsRobot2IdleReply = request.IsRobot2IdleReply,
            IsRoundStartAnnouncement = request.IsRoundStartAnnouncement,
            State = RobotSpeechJob.JobState.Queued
        };

        speechQueue.Add(job);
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
                sourceCommentCaptionsByJobId.Remove(requestId);
                return true;
            }
        }

        return false;
    }

    public bool IsRobot1IdleConversationActive =>
        robot1IdleConversationActive;

    public bool IsGameReactionInProgress =>
        gameReactionGate || gameReactionJobId >= 0 ||
        !string.IsNullOrWhiteSpace(pendingRoundResultText);

    // Social backlog NEVER blocks Robot 1.
    // Toy only waits while Tandus is physically speaking, or while a
    // post-game reaction is waiting to be spoken.
    public bool BlocksRobot1Playback =>
        activeJob != null ||
        HasPendingSuperGiftCallout ||
        (gameReactionGate && !activeJobIsRoundResult);

    private bool HasPendingSuperGiftCallout
    {
        get
        {
            foreach (RobotSpeechJob job in speechQueue)
            {
                if (job != null &&
                    job.IsSuperGiftCallout &&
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
    }


    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private void Start()
    {
        ResolveReferences();

        Debug.Log(
            "ROBOT 2 ENGINE V27 | SOCIAL + AMBIENT LLM | POST-GAME REACTION | KOKORO | pm_santa"
        );
    }

    private void OnDestroy()
    {
        UnsubscribeRobot1IdleOrdering();
        commentCaptionOverlay?.HideAll();
        sourceCommentCaptionsByJobId.Clear();

        if (Instance == this)
            Instance = null;
    }

    private void ResolveReferences()
    {
        if (eventProcessor == null)
            eventProcessor = FindObjectOfType<RobotEventProcessor>();

        if (!SpeechOutputResolver.IsAvailable(ttsManager))
            ttsManager = SpeechOutputResolver.Find(true);

        if (voiceManager == null)
            voiceManager = FindObjectOfType<RobotVoiceManager>();

        if (wordGame == null)
            wordGame = FindObjectOfType<WordGame>();

        if (llmClient == null)
            llmClient = FindObjectOfType<TandusLLMClient>();

        if (tandusGameCoordinator == null)
            tandusGameCoordinator = FindObjectOfType<TandusGameCoordinator>();

        if (hallOfFameController == null)
        {
            hallOfFameController = HallOfFameController.Instance;

            if (hallOfFameController == null)
                hallOfFameController = FindObjectOfType<HallOfFameController>();
        }

        if (llmClient == null)
            llmClient = gameObject.AddComponent<TandusLLMClient>();

        if (commentCaptionOverlay == null)
            commentCaptionOverlay = FindObjectOfType<TandusCommentCaptionOverlay>();
    }

    private void Update()
    {
        if (!enabledChannel)
            return;

        ResolveReferences();

        CollectSocialEvents();

        if (completedJob != null)
            ProcessCompletedPlayback();

        UpdateCommentCaptionMinimumDisplay();

        // ONLY PLAYBACK is serialized between robots.
        // Generation below continues regardless of who is speaking.
        //
        // IMPORTANT GAME-REACTION RULE:
        // Once Robot 1 has triggered the real game result, Tandus' reaction
        // becomes the FIRST Robot 2 playback. Social comments/joins/hearts
        // may continue generating in the background, but they MUST NOT play
        // until this reaction has been spoken.
        if (activeJob == null && CanStartPlayback())
        {
            if (gameReactionGate)
            {
                RobotSpeechJob reaction = FindGameReactionReady();

                // While the reaction is still generating, or waiting for its
                // audio clip, Robot 2 remains silent. This guarantees that
                // no comment/heart/join can slip in before the reaction.
                if (reaction != null)
                {
                    if (activeJobIsRoundResult || activeJobIsRoundWinner)
                    {
                        // Whole-round result and the chained champion callout
                        // are one ordered post-game sequence. No extra reaction
                        // delay is added between Tandus' two lines.
                        Debug.Log(
                            $"ROBOT 2 POST-GAME LINE -> NO EXTRA DELAY -> " +
                            $"[{reaction.Id}] type={(activeJobIsRoundWinner ? "CHAMPION" : "WORD_RESULT")}"
                        );

                        StartPlayback(reaction);
                    }
                    else
                    {
                        // Normal letter reaction keeps the existing delay so
                        // the game hit/miss SFX can be heard first.
                        if (!gameReactionDelayStarted)
                        {
                            gameReactionDelayStarted = true;
                            gameReactionPlayNotBefore =
                                Time.realtimeSinceStartup + gameReactionDelay;

                            Debug.Log(
                                $"ROBOT 2 GAME REACTION START DELAY -> [{reaction.Id}] " +
                                $"{gameReactionDelay:0.00}s"
                            );
                        }

                        if (Time.realtimeSinceStartup >= gameReactionPlayNotBefore)
                            StartPlayback(reaction);
                    }
                }
            }
            else if (FindSuperGiftCalloutReady() != null)
            {
                StartPlayback(FindSuperGiftCalloutReady());
            }
            else if (robot1IdleConversationActive)
            {
                RobotSpeechJob ready = FindRobot1IdleReplyReady();

                // The reply's LLM/Kokoro generation is allowed to finish early.
                // Only physical playback waits for Toy's completed idle line.
                if (robot1IdleOpeningLineCompleted && ready != null)
                    StartPlayback(ready);
            }
            else
            {
                RobotSpeechJob ready = SelectReady();

                if (ready != null)
                {
                    // Normal social playback is still subordinate to a READY
                    // Robot 1 game speech.
                    if (Robot1HasPlaybackPriority())
                    {
                        Debug.Log(
                            "ROBOT 2 SOCIAL YIELD -> Robot 1 game speech is ready."
                        );
                    }
                    else if (ready.EventType == RobotEventType.Comment &&
                             IsPreviousCommentCaptionStillHeld())
                    {
                        // Do not start reading the next public comment until
                        // the previous one has had its minimum reading time.
                        // The LLM/Kokoro generation pipeline above/below keeps
                        // running; only physical playback is held here.
                    }
                    else
                    {
                        StartPlayback(ready);
                    }
                }
            }
        }

        // Robot 2 has its OWN generation state.
        // Robot 1 generation is completely independent.
        if (generatingJob == null)
        {
            RobotSpeechJob next = SelectQueued();
            if (next != null)
                StartGeneration(next);
        }
    }

    private void CollectSocialEvents()
    {
        if (eventProcessor == null)
            return;

        CollectCommentsDirectly();
        CollectReactionsDirectly();
    }

    private void CollectCommentsDirectly()
    {
        while (pendingComments.Count == 0)
        {
            if (!eventProcessor.TryGetNextComment(
                    out RobotEvent first))
            {
                return;
            }

            pendingComments.Add(first);
            commentBatchStartedAt = Time.realtimeSinceStartup;
            break;
        }

        while (pendingComments.Count < maxCommentBatch &&
               eventProcessor.TryGetNextComment(
                   out RobotEvent next))
        {
            pendingComments.Add(next);
        }

        bool expired =
            Time.realtimeSinceStartup -
            commentBatchStartedAt >= commentBatchWindow;

        if (!expired &&
            pendingComments.Count < maxCommentBatch)
        {
            return;
        }

        List<string> parts = new List<string>();

        foreach (RobotEvent item in pendingComments)
        {
            if (item == null ||
                string.IsNullOrWhiteSpace(item.text))
                continue;

            string username =
                string.IsNullOrWhiteSpace(item.username)
                    ? "alguém"
                    : item.username.Trim();

            RememberViewerName(username);

            string comment = item.text.Trim();

            if (comment.Length > maxCommentLength)
                comment =
                    comment.Substring(0, maxCommentLength) + "...";

            parts.Add($"{username}: {comment}");

            if (parts.Count >= maxCommentBatch)
                break;
        }

        List<RobotEvent> snapshot = new List<RobotEvent>(pendingComments);

        pendingComments.Clear();
        commentBatchStartedAt = -1f;

        // Consume the avatar associated by TikTokLiveBridge with the exact
        // username/comment pair. The first source comment owns the photo slot.
        string sourceCommentAvatarUrl = string.Empty;
        bool primaryCommentSelected = false;
        for (int i = 0; i < snapshot.Count; i++)
        {
            RobotEvent sourceComment = snapshot[i];
            if (sourceComment == null || string.IsNullOrWhiteSpace(sourceComment.text))
                continue;

            string candidateAvatarUrl = TandusCommentAvatarRegistry.Consume(
                sourceComment.username,
                sourceComment.text
            );

            if (!primaryCommentSelected)
            {
                sourceCommentAvatarUrl = candidateAvatarUrl;
                primaryCommentSelected = true;
            }
        }

        if (parts.Count == 0)
            return;

        string fallback = BuildCommentFallback(snapshot);
        string sourceCommentCaption = BuildCommentCaption(snapshot);
        string sourceCommentUsername = GetPrimaryCommentUsername(snapshot);
        bool useLLM = enableLLM && llmClient != null && UnityEngine.Random.value <= llmCommentChance;

        Debug.Log(
            $"ROBOT 2 COMMENT BATCH -> count={parts.Count} | " +
            $"LLM={(useLLM ? "YES" : "NO")}"
        );

        if (useLLM)
        {
            llmClient.RequestComment(
                snapshot,
                wordGame != null ? wordGame.Category : string.Empty,
                fallback,
                text => EnqueueSocial(
                    text, RobotEventType.Comment, 50,
                    sourceCommentCaption, sourceCommentAvatarUrl, sourceCommentUsername)
            );
        }
        else
        {
            EnqueueSocial(
                fallback, RobotEventType.Comment, 50,
                sourceCommentCaption, sourceCommentAvatarUrl, sourceCommentUsername);
        }
    }

    private string GetPrimaryCommentUsername(List<RobotEvent> comments)
    {
        if (comments == null)
            return string.Empty;

        for (int i = 0; i < comments.Count; i++)
        {
            RobotEvent item = comments[i];
            if (item != null && !string.IsNullOrWhiteSpace(item.username))
                return item.username.Trim().TrimStart('@');
        }

        return string.Empty;
    }

    private string BuildCommentCaption(List<RobotEvent> comments)
    {
        if (comments == null || comments.Count == 0)
            return string.Empty;

        int commentCount = Mathf.Min(comments.Count, Math.Min(maxCommentBatch, 3));
        int maxCommentCharacters = commentCount <= 1 ? 180 :
                                   commentCount == 2 ? 90 : 60;
        List<string> rows = new List<string>();

        for (int i = 0; i < comments.Count && i < commentCount; i++)
        {
            RobotEvent item = comments[i];
            if (item == null || string.IsNullOrWhiteSpace(item.text))
                continue;

            string comment = item.text.Trim()
                .Replace("\r", " ")
                .Replace("\n", " ");

            if (comment.Length > maxCommentCharacters)
                comment = comment.Substring(0, maxCommentCharacters - 1).TrimEnd() + "…";

            // The first viewer's username is shown in the yellow nameplate.
            // For additional comments in the same batch, keep their attribution
            // in the body so no message becomes anonymous.
            if (i > 0)
            {
                string username = string.IsNullOrWhiteSpace(item.username)
                    ? "visitante"
                    : item.username.Trim().TrimStart('@');
                if (username.Length > 18)
                    username = username.Substring(0, 17) + "…";

                comment = "<color=#F5C16A>@" + EscapeCaptionRichText(username) + ":</color> " +
                          EscapeCaptionRichText(comment);
            }
            else
            {
                comment = EscapeCaptionRichText(comment);
            }

            rows.Add(comment);
        }

        return string.Join("\n", rows);
    }

    private static string EscapeCaptionRichText(string value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value.Replace("&", "&amp;")
                    .Replace("<", "&lt;")
                    .Replace(">", "&gt;");
    }

    private string BuildCommentFallback(List<RobotEvent> comments)
    {
        if (comments == null || comments.Count == 0)
            return "Opa! Fala aí, gente.";

        string name = string.IsNullOrWhiteSpace(comments[0].username)
            ? "você"
            : comments[0].username.Trim();

        string[] options =
        {
            $"E aí, {name}! Gostei dessa confiança.",
            $"Boa, {name}! Essa foi boa.",
            $"Haha, {name}! Você não perde uma.",
            $"E aí, {name}! Continua falando que eu tô ouvindo.",
            $"Boa, {name}! Essa live tá ficando interessante."
        };

        return options[UnityEngine.Random.Range(0, options.Length)];
    }

    private string BuildJoinFallback(List<string> names)
    {
        if (names == null || names.Count == 0)
            return "Fala, gente! Sejam bem-vindos.";

        if (names.Count == 1)
        {
            string name = names[0];
            string[] options =
            {
                $"E aí, {name}! Seja bem-vindo. Que bom te ver aqui.",
                $"Fala, {name}! Senta aí e participa da bagunça.",
                $"Opa, {name}! Chega mais, a partida tá rolando."
            };
            return options[UnityEngine.Random.Range(0, options.Length)];
        }

        return $"E aí, {string.Join(", ", names)}! Sejam bem-vindos.";
    }

    private string BuildHeartFallback(List<string> names)
    {
        if (names == null || names.Count == 0)
            return "E aí, gente! Que bom ter vocês por aqui.";

        string name = names[0];
        string[] options =
        {
            $"E aí, {name}! Que bom te ver por aqui.",
            $"Boa, {name}! Fica com a gente.",
            $"Opa, {name}! Tamo junto.",
            $"Fala, {name}! Tá curtindo a bagunça?"
        };
        return options[UnityEngine.Random.Range(0, options.Length)];
    }

    private void CollectReactionsDirectly()
    {
        while (eventProcessor.TryGetNextReaction(
            out RobotEvent reaction))
        {
            if (reaction == null)
                continue;

            if (reaction.type == RobotEventType.Join)
            {
                AddJoin(reaction.username);
            }
            else if (reaction.type == RobotEventType.Heart)
            {
                AddHeart(reaction.username);
            }
        }

        FlushJoinBatch();
        FlushHeartBatch();
    }

    private void AddJoin(string username)
    {
        string clean =
            string.IsNullOrWhiteSpace(username)
                ? "alguém"
                : username.Trim();

        RememberViewerName(clean);

        if (pendingJoinNames.Count == 0)
            joinBatchStartedAt = Time.realtimeSinceStartup;

        if (pendingJoinNames.Count < maxJoinBatch)
            pendingJoinNames.Add(clean);

        if (pendingJoinNames.Count >= maxJoinBatch)
            FlushJoinBatch();
    }

    private void FlushJoinBatch()
    {
        if (pendingJoinNames.Count == 0)
            return;

        bool expired =
            Time.realtimeSinceStartup -
            joinBatchStartedAt >= joinBatchWindow;

        if (pendingJoinNames.Count < maxJoinBatch &&
            !expired)
        {
            return;
        }

        List<string> namesSnapshot = new List<string>(pendingJoinNames);
        string fallback = BuildJoinFallback(namesSnapshot);
        bool useLLM = enableLLM && llmClient != null && UnityEngine.Random.value <= llmJoinChance;

        if (useLLM)
        {
            llmClient.RequestJoin(
                namesSnapshot,
                wordGame != null ? wordGame.Category : string.Empty,
                fallback,
                text => EnqueueSocial(text, RobotEventType.Join, 30)
            );
        }
        else
        {
            EnqueueSocial(fallback, RobotEventType.Join, 30);
        }

        pendingJoinNames.Clear();
        joinBatchStartedAt = -1f;
    }

    private void AddHeart(string username)
    {
        heartsPending++;

        string clean =
            string.IsNullOrWhiteSpace(username)
                ? "alguém"
                : username.Trim();

        RememberViewerName(clean);

        if (!pendingHeartNames.Contains(clean) &&
            pendingHeartNames.Count < maxHeartNames)
        {
            pendingHeartNames.Add(clean);
        }

        if (heartBatchStartedAt < 0f)
            heartBatchStartedAt = Time.realtimeSinceStartup;
    }

    private void FlushHeartBatch()
    {
        if (heartsPending <= 0)
            return;

        bool expired =
            Time.realtimeSinceStartup -
            heartBatchStartedAt >= heartBatchWindow;

        if (heartsPending < heartsPerSpeech &&
            !expired)
        {
            return;
        }

        List<string> namesSnapshot = new List<string>(pendingHeartNames);
        string fallback = BuildHeartFallback(namesSnapshot);
        bool useLLM = enableLLM && llmClient != null && UnityEngine.Random.value <= llmHeartChance;

        if (useLLM)
        {
            llmClient.RequestHeart(
                namesSnapshot,
                wordGame != null ? wordGame.Category : string.Empty,
                fallback,
                text => EnqueueSocial(text, RobotEventType.Heart, 20)
            );
        }
        else
        {
            EnqueueSocial(fallback, RobotEventType.Heart, 20);
        }

        heartsPending = 0;
        pendingHeartNames.Clear();
        heartBatchStartedAt = -1f;
    }

    /// <summary>
    /// Enqueues Tandus' extra thank-you for a super gift. This does not play
    /// immediately: it uses the normal Kokoro generation/playback queue.
    /// Robot 1 is held after Toy's thank-you until this callout has completed.
    /// </summary>
    public bool EnqueueSuperGiftCallout(string username, string avatarUrl, int totalCoins)
    {
        if (!enabledChannel || string.IsNullOrWhiteSpace(username) || totalCoins <= 0)
            return false;

        string cleanName = username.Trim();
        string phrase = BuildSuperGiftPhrase(cleanName);

        // A super-gift callout is important, but it must not evict another
        // active/generating/game-result job. Remove disposable queued social
        // work first; if the queue is entirely critical, allow this one job to
        // exceed the soft cap rather than lose a paid gift acknowledgement.
        while (speechQueue.Count >= maxQueuedJobs)
        {
            RobotSpeechJob removable = null;

            foreach (RobotSpeechJob candidate in speechQueue)
            {
                if (candidate == null ||
                    candidate.State == RobotSpeechJob.JobState.Playing ||
                    candidate.State == RobotSpeechJob.JobState.Generating ||
                    candidate.Id == gameReactionJobId ||
                    candidate.IsSuperGiftCallout)
                    continue;

                if (candidate.State != RobotSpeechJob.JobState.Queued &&
                    candidate.State != RobotSpeechJob.JobState.Ready)
                    continue;

                if (removable == null ||
                    (candidate.IsAmbientTalk && !removable.IsAmbientTalk) ||
                    (candidate.IsAmbientTalk == removable.IsAmbientTalk &&
                     candidate.Priority < removable.Priority))
                {
                    removable = candidate;
                }
            }

            if (removable == null)
                break;

            speechQueue.Remove(removable);
            sourceCommentCaptionsByJobId.Remove(removable.Id);
            DestroyClip(removable);
            Debug.LogWarning(
                $"ROBOT 2 SUPER GIFT -> removed queued {removable.EventType} [{removable.Id}] to make room."
            );
        }

        RobotSpeechJob job = new RobotSpeechJob
        {
            Id = nextJobId++,
            EventType = RobotEventType.Comment,
            Robot = RobotVoiceManager.Robot.Tandus,
            Text = phrase,
            Priority = 1200,
            EffectivePriority = 1200,
            EnqueuedAt = Time.realtimeSinceStartup,
            RoundId = 0,
            RequiresGameAction = false,
            State = RobotSpeechJob.JobState.Queued,
            IsAmbientTalk = false,
            IsRobot1Idle = false,
            IsRobot2IdleReply = false,
            IsSuperGiftCallout = true,
            SuperGiftUsername = cleanName,
            SuperGiftAvatarUrl = avatarUrl ?? string.Empty,
            SuperGiftCoins = totalCoins
        };

        speechQueue.Add(job);

        Debug.Log(
            $"ROBOT 2 SUPER GIFT QUEUED -> [{job.Id}] coins={totalCoins}"
        );

        return true;
    }

    private string BuildSuperGiftPhrase(string username)
    {
        string[] phrases =
        {
            $"Uau, {username}! Esse super presente merece um lugar especial no nosso castelo! Muito obrigado!",
            $"Olha só, {username}! Que presente incrível! Você acaba de entrar para o Hall da Fama do AI-Powered Live Gaming!",
            $"Sensacional, {username}! Seu super presente fez história por aqui. Valeu demais!"
        };

        return phrases[UnityEngine.Random.Range(0, phrases.Length)];
    }

    private RobotSpeechJob FindSuperGiftCalloutReady()
    {
        RobotSpeechJob first = null;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null ||
                !job.IsSuperGiftCallout ||
                job.State != RobotSpeechJob.JobState.Ready)
                continue;

            if (first == null || job.EnqueuedAt < first.EnqueuedAt)
                first = job;
        }

        return first;
    }

    private RobotSpeechJob FindSuperGiftCalloutQueued()
    {
        RobotSpeechJob first = null;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null ||
                !job.IsSuperGiftCallout ||
                job.State != RobotSpeechJob.JobState.Queued)
                continue;

            if (first == null || job.EnqueuedAt < first.EnqueuedAt)
                first = job;
        }

        return first;
    }

    private void OnSuperGiftAudioStarted(RobotSpeechJob job)
    {
        if (job == null || !job.IsSuperGiftCallout)
            return;

        // This callback is raised by Robot2TTSManager only after the actual
        // Tandus AudioSource has started. Resolve the component again here so
        // a temporarily unset static Instance cannot silently skip the panel.
        if (hallOfFameController == null)
        {
            hallOfFameController = HallOfFameController.Instance;

            if (hallOfFameController == null)
                hallOfFameController = FindObjectOfType<HallOfFameController>();
        }

        if (hallOfFameController == null)
        {
            Debug.LogError(
                $"ROBOT 2 SUPER GIFT -> [{job.Id}] audio started, " +
                "but HallOfFameController could not be resolved."
            );
            return;
        }

        bool presentationQueued = hallOfFameController.PresentSuperGiftDuringSpeech(
            job.Id,
            job.SuperGiftUsername,
            job.AudioClip != null ? job.AudioClip.length : 0f
        );

        if (!presentationQueued)
        {
            Debug.LogError(
                $"ROBOT 2 SUPER GIFT AUDIO START -> [{job.Id}] " +
                "Hall of Fame presentation COULD NOT BE QUEUED."
            );
            return;
        }

        Debug.Log(
            $"ROBOT 2 SUPER GIFT AUDIO START -> [{job.Id}] " +
            "Hall of Fame presentation queued"
        );
    }

    private void OnRoundWinnerAudioStarted(RobotSpeechJob job)
    {
        if (job == null || job.Id != roundWinnerCalloutJobId)
            return;

        if (hallOfFameController == null)
        {
            hallOfFameController = HallOfFameController.Instance;
            if (hallOfFameController == null)
                hallOfFameController = FindObjectOfType<HallOfFameController>();
        }

        if (hallOfFameController == null)
        {
            roundWinnerPresentationQueued = false;
            Debug.LogError(
                $"ROBOT 2 ROUND WINNER AUDIO START -> [{job.Id}] " +
                "HallOfFameController not found."
            );
            return;
        }

        roundWinnerPresentationQueued = hallOfFameController.PresentRoundWinnerDuringSpeech(
            job.Id,
            activeRoundWinnerUsername,
            job.AudioClip != null ? job.AudioClip.length : 0f
        );

        Debug.Log(
            $"ROBOT 2 ROUND WINNER AUDIO START -> [{job.Id}] " +
            $"hallQueued={roundWinnerPresentationQueued}"
        );
    }

    /// <summary>
    /// Called by Robot 1 only AFTER WordGame.GuessLetter has completed.
    /// This is the authoritative game-result reaction path.
    /// </summary>
    public void EnqueueGameReaction(
        char letter,
        bool correct,
        int roundId)
    {
        if (!enabledChannel || roundId <= 0)
            return;

        if (gameReactionJobId >= 0)
        {
            Debug.LogWarning(
                $"ROBOT 2 GAME REACTION BUSY -> duplicate {letter} ignored."
            );
            return;
        }

        string spoken = RobotSpeechPlanner.SpokenLetter(letter);
        string phrase = correct
            ? $"Boa! Tem {spoken}!"
            : $"Essa não! Não tem {spoken}!";

        RobotSpeechJob job = CreateGameReactionJob(phrase, roundId);

        if (job == null)
            return;

        speechExpressionsByJobId[job.Id] = correct
            ? TandusVisorController.TandusEmotion.Sleepy
            : TandusVisorController.TandusEmotion.Angry;

        gameReactionGate = true;
        gameReactionJobId = job.Id;
        activeJobIsRoundResult = false;

        // The game result is already authoritative here.
        // Do NOT start the reaction delay here. The delay must be applied
        // immediately before Tandus actually starts speaking the reaction.
        // Kokoro generation starts immediately and is never delayed.

        // Give the social channel a short flush after the game reaction.
        // Meanwhile Robot 1 is free to generate its next Chatterbox clip.
        socialFlushRemaining = CountPendingSocialJobs();
        socialFlushTarget = Mathf.Min(2, socialFlushRemaining);
        socialFlushRemaining = socialFlushTarget;

        Debug.Log(
            $"ROBOT 2 GAME REACTION -> [{job.Id}] " +
            $"result={(correct ? "CORRECT" : "WRONG")}"
        );
    }

    /// <summary>
    /// Final result of the whole Hangman round. This is intentionally
    /// stronger than a normal letter reaction: it becomes the next mandatory
    /// Tandus playback and keeps social speech behind it. If Tandus is already
    /// physically speaking, the result is held and chained immediately after
    /// the current line.
    /// </summary>
    public void SetPendingRoundWinner(string username)
    {
        pendingRoundWinnerUsername = string.IsNullOrWhiteSpace(username)
            ? null
            : username.Trim().TrimStart('@');

        Debug.Log(
            "ROBOT 2 ROUND WINNER ATTRIBUTION -> " +
            (string.IsNullOrWhiteSpace(pendingRoundWinnerUsername) ? "none" : "attributed")
        );
    }

    /// <summary>
    /// Final result of the whole Hangman round. Tandus first reads the solved
    /// word in this line. A separate champion line is chained only after this
    /// playback completes; its audio-start callback then opens the Players
    /// Hall of Fame board.
    /// </summary>
    public void EnqueueRoundResult(
        bool won,
        string word,
        int roundId,
        string winnerUsername = null)
    {
        if (!enabledChannel || roundId <= 0)
            return;

        string safeWord = string.IsNullOrWhiteSpace(word)
            ? "a palavra"
            : word.Trim();

        if (!string.IsNullOrWhiteSpace(winnerUsername))
            SetPendingRoundWinner(winnerUsername);
        else if (!won)
            SetPendingRoundWinner(null);

        pendingRoundResultText = won
            ? $"Aí sim! O Chat descobriu {safeWord}! Ponto pro Chat!"
            : $"Essa foi da Forca! A palavra era {safeWord}. Ponto pra Forca!";

        pendingRoundResultRoundId = roundId;
        pendingRoundResultWon = won;
        pendingPostGameRoundId = roundId;
        IsPostGameSequenceComplete = false;
        roundWinnerPresentationQueued = false;
        gameReactionGate = true;
        socialFlushRemaining = 0;
        socialFlushTarget = 0;

        // If Tandus is currently speaking, keep that physical line intact.
        // The final result will be inserted immediately after it.
        EnsurePendingRoundResultJob();

        Debug.Log(
            $"ROBOT 2 FINAL GAME RESULT -> round={roundId} " +
            $"result={(won ? "CHAT" : "FORCA")} | " +
            $"winnerAttributed={!string.IsNullOrWhiteSpace(pendingRoundWinnerUsername)}"
        );
    }

    private void EnsurePendingRoundResultJob()
    {
        if (string.IsNullOrWhiteSpace(pendingRoundResultText) ||
            pendingRoundResultRoundId <= 0)
            return;

        // A previous mandatory game reaction must finish first.
        if (gameReactionJobId >= 0 ||
            activeJob != null)
            return;

        RobotSpeechJob job = CreateMandatoryGameReactionJob(
            pendingRoundResultText,
            pendingRoundResultRoundId
        );

        if (job == null)
            return;

        speechExpressionsByJobId[job.Id] = pendingRoundResultWon
            ? TandusVisorController.TandusEmotion.Sleepy
            : TandusVisorController.TandusEmotion.Angry;

        gameReactionGate = true;
        gameReactionJobId = job.Id;
        activeJobIsRoundResult = true;
        gameReactionDelayStarted = false;
        gameReactionPlayNotBefore = -999f;

        pendingRoundResultText = null;
        pendingRoundResultRoundId = -1;
        pendingRoundResultWon = false;
    }

    private void QueueRoundWinnerAnnouncement()
    {
        if (string.IsNullOrWhiteSpace(pendingRoundWinnerUsername))
        {
            CompletePostGameSequence(pendingPostGameRoundId, "no chat-attributed winner");
            return;
        }

        string winner = pendingRoundWinnerUsername.Trim().TrimStart('@');
        int roundId = pendingPostGameRoundId;
        string phrase =
            $"E o campeão desta rodada é {winner}! " +
            "Você entrou para o nosso Top Players! Parabéns!";

        RobotSpeechJob job = CreateMandatoryGameReactionJob(phrase, roundId);
        if (job == null)
        {
            Debug.LogError(
                $"ROBOT 2 ROUND WINNER ANNOUNCEMENT FAILED -> round={roundId} " +
                "could not create mandatory callout job."
            );
            CompletePostGameSequence(roundId, "champion job could not be queued");
            return;
        }

        activeRoundWinnerUsername = winner;
        roundWinnerCalloutJobId = job.Id;
        roundWinnerPresentationQueued = false;
        speechExpressionsByJobId[job.Id] = TandusVisorController.TandusEmotion.Sleepy;

        gameReactionGate = true;
        gameReactionJobId = job.Id;
        activeJobIsRoundResult = false;
        activeJobIsRoundWinner = true;
        gameReactionDelayStarted = false;
        gameReactionPlayNotBefore = -999f;

        Debug.Log(
            $"ROBOT 2 CHAIN CHAMPION ANNOUNCEMENT -> round={roundId} " +
            $"job=[{job.Id}] winnerAttributed=true"
        );
    }

    private IEnumerator CompletePostGameSequenceAfterHall(int roundId)
    {
        // The champion audio can finish just before the castle/panel exit
        // animation. Keep the next round locked until the complete HOF queue,
        // including this Players board, has finished closing.
        if (roundWinnerPresentationQueued)
        {
            if (hallOfFameController == null)
            {
                hallOfFameController = HallOfFameController.Instance;
                if (hallOfFameController == null)
                    hallOfFameController = FindObjectOfType<HallOfFameController>();
            }

            while (hallOfFameController != null &&
                   hallOfFameController.IsPresentationBusy)
            {
                yield return null;
            }
        }

        CompletePostGameSequence(
            roundId,
            roundWinnerPresentationQueued
                ? "champion audio and Hall of Fame presentation complete"
                : "champion audio complete; Hall presentation unavailable"
        );
    }

    private void CompletePostGameSequence(int roundId, string reason)
    {
        if (roundId > 0 && pendingPostGameRoundId > 0 &&
            roundId != pendingPostGameRoundId)
        {
            Debug.LogWarning(
                $"ROBOT 2 POST-GAME COMPLETION IGNORED -> stale round={roundId} " +
                $"pending={pendingPostGameRoundId}"
            );
            return;
        }

        gameReactionGate = false;
        gameReactionJobId = -1;
        activeJobIsRoundResult = false;
        activeJobIsRoundWinner = false;
        gameReactionDelayStarted = false;
        gameReactionPlayNotBefore = -999f;
        socialFlushRemaining = 0;
        socialFlushTarget = 0;

        IsPostGameSequenceComplete = true;
        pendingRoundWinnerUsername = null;
        activeRoundWinnerUsername = null;
        roundWinnerCalloutJobId = -1;
        roundWinnerPresentationQueued = false;

        Debug.Log(
            $"ROBOT 2 POST-GAME SEQUENCE COMPLETE -> round={roundId} | {reason}"
        );
    }

    private void HandleMandatoryGamePlaybackFailure(RobotSpeechJob job, string reason)
    {
        if (job == null || job.Id != gameReactionJobId)
            return;

        bool failedRoundResult = activeJobIsRoundResult;
        bool failedRoundWinner = activeJobIsRoundWinner;
        int roundId = pendingPostGameRoundId;

        gameReactionJobId = -1;
        activeJobIsRoundResult = false;
        activeJobIsRoundWinner = false;
        gameReactionDelayStarted = false;
        gameReactionPlayNotBefore = -999f;

        Debug.LogError(
            $"ROBOT 2 MANDATORY GAME AUDIO FAILED -> [{job.Id}] " +
            $"round={roundId} reason={reason}"
        );

        if (failedRoundWinner && roundWinnerPresentationQueued)
            StartCoroutine(CompletePostGameSequenceAfterHall(roundId));
        else
            CompletePostGameSequence(roundId, "mandatory Tandus audio failed: " + reason);
    }

    private RobotSpeechJob CreateMandatoryGameReactionJob(
        string text,
        int roundId)
    {
        // Final result must not disappear just because social speech filled
        // Robot 2's queue. Remove the lowest-value queued/READY social line
        // first. Never interrupt the currently speaking or generating clip.
        while (speechQueue.Count >= maxQueuedJobs)
        {
            RobotSpeechJob removable = null;

            foreach (RobotSpeechJob candidate in speechQueue)
            {
                if (candidate == null ||
                    candidate.State == RobotSpeechJob.JobState.Playing ||
                    candidate.State == RobotSpeechJob.JobState.Generating ||
                    candidate.Id == gameReactionJobId)
                    continue;

                if (candidate.State != RobotSpeechJob.JobState.Queued &&
                    candidate.State != RobotSpeechJob.JobState.Ready)
                    continue;

                if (removable == null ||
                    candidate.Priority < removable.Priority ||
                    (candidate.Priority == removable.Priority &&
                     candidate.EnqueuedAt < removable.EnqueuedAt))
                {
                    removable = candidate;
                }
            }

            if (removable == null)
                return null;

            Debug.LogWarning(
                $"ROBOT 2 FINAL RESULT -> removing [{removable.Id}] " +
                $"{removable.EventType} to make mandatory room."
            );

            speechQueue.Remove(removable);
            sourceCommentCaptionsByJobId.Remove(removable.Id);
            DestroyClip(removable);
        }

        return CreateGameReactionJob(text, roundId);
    }

    private RobotSpeechJob CreateGameReactionJob(
        string text,
        int roundId)
    {
        if (speechQueue.Count >= maxQueuedJobs)
        {
            RobotSpeechJob removable = null;

            foreach (RobotSpeechJob candidate in speechQueue)
            {
                if (candidate == null ||
                    candidate.State != RobotSpeechJob.JobState.Queued)
                    continue;

                if (candidate.Id != gameReactionJobId)
                {
                    removable = candidate;
                    break;
                }
            }

            if (removable != null)
            {
                speechQueue.Remove(removable);
                sourceCommentCaptionsByJobId.Remove(removable.Id);
                DestroyClip(removable);
            }
            else
            {
                return null;
            }
        }

        RobotSpeechJob job = new RobotSpeechJob
        {
            Id = nextJobId++,
            EventType = RobotEventType.Letter,
            Robot = RobotVoiceManager.Robot.Tandus,
            Text = text,
            Priority = 1000,
            EffectivePriority = 1000,
            EnqueuedAt = Time.realtimeSinceStartup,
            RoundId = roundId,
            RequiresGameAction = false,
            State = RobotSpeechJob.JobState.Queued
        };

        speechQueue.Add(job);
        return job;
    }


    // Round introductions previously spoken by Toy now use Tandus' existing
    // Kokoro generation and playback queue. No separate audio path is created.
    private int roundStartPhraseIndex;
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
        "Hora de testar o Chat! A dica da vez é {0}!"
    };

    public void EnqueueRoundStartAnnouncement(string category, int roundId)
    {
        string cleanCategory = string.IsNullOrWhiteSpace(category)
            ? "surpresa"
            : category.Trim();

        string template = roundStartPhrases[roundStartPhraseIndex++ % roundStartPhrases.Length];
        string line = string.Format(template, cleanCategory);

        EnqueueSocial(line, RobotEventType.Comment, 1100);

        Debug.Log(
            $"TANDUS ROUND START -> round={roundId} | category={cleanCategory}"
        );
    }

    public void BeginRobot1IdleConversation()
    {
        if (robot1IdleConversationActive)
            return;

        robot1IdleConversationActive = true;
        robot1IdleOpeningLineCompleted = false;

        robot1IdleOrderingSource = RobotSpeechEngine.Instance;
        if (robot1IdleOrderingSource == null)
            robot1IdleOrderingSource = FindObjectOfType<RobotSpeechEngine>();

        if (robot1IdleOrderingSource != null)
        {
            robot1IdleOrderingSource.Robot1IdleSpeechCompleted -=
                OnRobot1IdleOpeningLineCompleted;
            robot1IdleOrderingSource.Robot1IdleSpeechCompleted +=
                OnRobot1IdleOpeningLineCompleted;
        }
        else
        {
            Debug.LogWarning(
                "ROBOT 2 IDLE ORDER -> RobotSpeechEngine not found; " +
                "Tandus idle reply playback remains gated."
            );
        }

        // Ambient is disposable. Remove only queued/READY ambient jobs;
        // never interrupt a physical line already speaking.
        for (int i = speechQueue.Count - 1; i >= 0; i--)
        {
            RobotSpeechJob job = speechQueue[i];

            if (job == null ||
                !job.IsAmbientTalk ||
                job.State == RobotSpeechJob.JobState.Playing ||
                job.State == RobotSpeechJob.JobState.Generating)
            {
                continue;
            }

            speechQueue.RemoveAt(i);
            sourceCommentCaptionsByJobId.Remove(job.Id);
            DestroyClip(job);
        }

        Debug.Log(
            "ROBOT 1 IDLE CONVERSATION -> START | " +
            "Tandus ambient temporarily suspended."
        );
    }

    private void OnRobot1IdleOpeningLineCompleted(string text)
    {
        if (!robot1IdleConversationActive || robot1IdleOpeningLineCompleted)
            return;

        robot1IdleOpeningLineCompleted = true;

        Debug.Log(
            "ROBOT 2 IDLE ORDER -> TOY FINISHED; TANDUS MAY PLAY"
        );
    }

    private void UnsubscribeRobot1IdleOrdering()
    {
        if (robot1IdleOrderingSource != null)
        {
            robot1IdleOrderingSource.Robot1IdleSpeechCompleted -=
                OnRobot1IdleOpeningLineCompleted;
        }

        robot1IdleOrderingSource = null;
    }

    public void EndRobot1IdleConversation()
    {
        if (!robot1IdleConversationActive)
            return;

        robot1IdleConversationActive = false;
        robot1IdleOpeningLineCompleted = false;
        UnsubscribeRobot1IdleOrdering();

        Debug.Log(
            "ROBOT 1 IDLE CONVERSATION -> END | " +
            "Tandus ambient released."
        );
    }

    public bool EnqueueRobot1IdleReply(string text)
    {
        if (!robot1IdleConversationActive ||
            string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        // Remove an old unfinished reply if one somehow remains.
        for (int i = speechQueue.Count - 1; i >= 0; i--)
        {
            RobotSpeechJob old = speechQueue[i];

            if (old != null &&
                old.IsRobot2IdleReply &&
                old.State != RobotSpeechJob.JobState.Playing &&
                old.State != RobotSpeechJob.JobState.Generating)
            {
                speechQueue.RemoveAt(i);
                sourceCommentCaptionsByJobId.Remove(old.Id);
                DestroyClip(old);
            }
        }

        if (speechQueue.Count >= maxQueuedJobs)
        {
            RobotSpeechJob removable = null;

            foreach (RobotSpeechJob candidate in speechQueue)
            {
                if (candidate == null ||
                    candidate.State != RobotSpeechJob.JobState.Queued)
                    continue;

                if (candidate.IsAmbientTalk)
                {
                    removable = candidate;
                    break;
                }
            }

            if (removable != null)
            {
                speechQueue.Remove(removable);
                sourceCommentCaptionsByJobId.Remove(removable.Id);
                DestroyClip(removable);
            }
        }

        RobotSpeechJob job = new RobotSpeechJob
        {
            Id = nextJobId++,
            EventType = RobotEventType.Comment,
            Robot = RobotVoiceManager.Robot.Tandus,
            Text = text.Trim(),
            Priority = 900,
            EffectivePriority = 900,
            EnqueuedAt = Time.realtimeSinceStartup,
            RoundId = 0,
            RequiresGameAction = false,
            State = RobotSpeechJob.JobState.Queued,
            IsAmbientTalk = false,
            IsRobot1Idle = false,
            IsRobot2IdleReply = true
        };

        speechQueue.Add(job);

        Debug.Log(
            $"ROBOT 2 IDLE REPLY QUEUE -> [{job.Id}] type={job.EventType}"
        );

        return true;
    }

    private RobotSpeechJob FindRobot1IdleReplyReady()
    {
        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job != null &&
                job.IsRobot2IdleReply &&
                job.State == RobotSpeechJob.JobState.Ready)
            {
                return job;
            }
        }

        return null;
    }

    private RobotSpeechJob FindRobot1IdleReplyQueued()
    {
        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job != null &&
                job.IsRobot2IdleReply &&
                job.State == RobotSpeechJob.JobState.Queued)
            {
                return job;
            }
        }

        return null;
    }

    private void EnqueueSocial(
        string text,
        RobotEventType eventType,
        int priority,
        string sourceCommentCaption = null,
        string sourceCommentAvatarUrl = null,
        string sourceCommentUsername = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        if (speechQueue.Count >= maxQueuedJobs)
        {
            RobotSpeechJob oldest = null;

            foreach (RobotSpeechJob candidate in speechQueue)
            {
                if (candidate == null ||
                    candidate.State != RobotSpeechJob.JobState.Queued)
                    continue;

                if (oldest == null ||
                    candidate.EnqueuedAt < oldest.EnqueuedAt)
                {
                    oldest = candidate;
                }
            }

            if (oldest != null)
            {
                speechQueue.Remove(oldest);
                sourceCommentCaptionsByJobId.Remove(oldest.Id);
                DestroyClip(oldest);
            }
            else
            {
                return;
            }
        }

        RobotSpeechJob job = new RobotSpeechJob
        {
            Id = nextJobId++,
            EventType = eventType,

            // Robot 2 always routes through Robot2TTSManager/Kokoro.
            Robot = RobotVoiceManager.Robot.Tandus,

            Text = text,
            Priority = priority,
            EffectivePriority = priority,
            EnqueuedAt = Time.realtimeSinceStartup,
            RoundId = 0,
            RequiresGameAction = false,
            State = RobotSpeechJob.JobState.Queued
        };

        speechQueue.Add(job);

        if (eventType == RobotEventType.Comment &&
            !string.IsNullOrWhiteSpace(sourceCommentCaption))
        {
            sourceCommentCaptionsByJobId[job.Id] = new SourceCommentCaptionData
            {
                Username = sourceCommentUsername ?? string.Empty,
                Caption = sourceCommentCaption,
                AvatarUrl = sourceCommentAvatarUrl ?? string.Empty
            };
        }

        Debug.Log(
            $"ROBOT 2 SOCIAL QUEUE -> [{job.Id}] " +
            $"{eventType}"
        );
    }

    private RobotSpeechJob SelectQueued()
    {
        RobotSpeechJob superGift = FindSuperGiftCalloutQueued();
        if (superGift != null)
            return superGift;

        if (robot1IdleConversationActive)
        {
            return FindRobot1IdleReplyQueued();
        }

        RobotSpeechJob best = null;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null ||
                job.State != RobotSpeechJob.JobState.Queued)
                continue;

            if (best == null ||
                job.Priority > best.Priority ||
                (job.Priority == best.Priority &&
                 job.EnqueuedAt < best.EnqueuedAt))
            {
                best = job;
            }
        }

        if (best == null)
            return null;

        float age =
            Time.realtimeSinceStartup -
            best.EnqueuedAt;

        if (age >= starvationSeconds)
        {
            RobotSpeechJob oldest = null;

            foreach (RobotSpeechJob job in speechQueue)
            {
                if (job == null ||
                    job.State != RobotSpeechJob.JobState.Queued)
                    continue;

                if (oldest == null ||
                    job.EnqueuedAt < oldest.EnqueuedAt)
                {
                    oldest = job;
                }
            }

            return oldest ?? best;
        }

        return best;
    }

    private RobotSpeechJob SelectReady()
    {
        RobotSpeechJob superGift = FindSuperGiftCalloutReady();
        if (superGift != null)
            return superGift;

        if (robot1IdleConversationActive)
            return FindRobot1IdleReplyReady();

        RobotSpeechJob best = null;
        RobotSpeechJob bestRealSocial = null;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null ||
                job.State != RobotSpeechJob.JobState.Ready)
                continue;

            if (!job.IsAmbientTalk &&
                (job.EventType == RobotEventType.Comment ||
                 job.EventType == RobotEventType.Join ||
                 job.EventType == RobotEventType.Heart))
            {
                if (bestRealSocial == null ||
                    job.Priority > bestRealSocial.Priority ||
                    (job.Priority == bestRealSocial.Priority &&
                     job.EnqueuedAt < bestRealSocial.EnqueuedAt))
                {
                    bestRealSocial = job;
                }
            }

            if (best == null ||
                job.Priority > best.Priority ||
                (job.Priority == best.Priority &&
                 job.EnqueuedAt < best.EnqueuedAt))
            {
                best = job;
            }
        }

        return bestRealSocial ?? best;
    }

    private bool Robot1HasPlaybackPriority()
    {
        RobotSpeechEngine robot1 = RobotSpeechEngine.Instance;

        return robot1 != null &&
               robot1.HasPlaybackPriorityOverRobot2Social;
    }

    private bool CanStartPlayback()
    {
        if (voiceManager == null)
            voiceManager = FindObjectOfType<RobotVoiceManager>();

        if (wordGame == null)
            wordGame = FindObjectOfType<WordGame>();

        if (llmClient == null)
            llmClient = FindObjectOfType<TandusLLMClient>();

        if (llmClient == null)
            llmClient = gameObject.AddComponent<TandusLLMClient>();

        // The round-result line must follow Toy's cached match commentary.
        // Keep generating Kokoro in parallel, but do not start playback while
        // Toy's final result is waiting for its delay or physically speaking.
        if (activeJobIsRoundResult)
        {
            RobotSpeechEngine toy = RobotSpeechEngine.Instance;
            if (toy == null)
                toy = FindObjectOfType<RobotSpeechEngine>();

            if (toy != null && toy.IsFinalRoundResultPendingOrPlaying)
                return false;
        }

        // Do not overlap Toy/Tandus audio. This gate is ONLY for playback;
        // it never stops Kokoro from generating the next clips.
        if (voiceManager != null && voiceManager.IsAnyRobotSpeaking)
            return false;

        // The game also has its own audio effects (correct / wrong / win /
        // lose). Robot 2 must NEVER start a new voice clip while one of
        // those effects is still playing. This is important especially for
        // SOCIAL comments: the game-reaction delay used to protect only the
        // first reaction, while a public comment could start immediately
        // after it and land on top of the game SFX.
        GameAudioManager audio = GameAudioManager.Instance;
        if (audio != null && audio.IsGameSfxPlaying)
            return false;

        return true;
    }

    private RobotSpeechJob FindGameReactionReady()
    {
        if (gameReactionJobId < 0)
            return null;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job != null &&
                job.Id == gameReactionJobId &&
                job.State == RobotSpeechJob.JobState.Ready)
            {
                return job;
            }
        }

        return null;
    }

    private void StartGeneration(RobotSpeechJob job)
    {
        if (!SpeechOutputResolver.IsAvailable(ttsManager) ||
            job == null)
            return;

        generatingJob = job;
        job.State = RobotSpeechJob.JobState.Generating;

        Debug.Log(
            $"ROBOT 2 KOKORO GENERATE -> [{job.Id}] " +
            $"{job.EventType}"
        );

        if (!ttsManager.GenerateSpeech(
                job,
                OnSpeechReady))
        {
            generatingJob = null;
            RemoveJob(job, true);
            HandleMandatoryGamePlaybackFailure(job, "GenerateSpeech returned false");
        }
    }

    private void OnSpeechReady(
        RobotSpeechJob job,
        AudioClip clip)
    {
        if (generatingJob == job)
            generatingJob = null;

        if (job == null)
            return;

        if (clip == null)
        {
            RemoveJob(job, true);
            HandleMandatoryGamePlaybackFailure(job, "Kokoro returned a null clip");
            return;
        }

        if (robot1IdleConversationActive &&
            job.IsAmbientTalk)
        {
            Debug.Log(
                $"ROBOT 2 AMBIENT READY DROPPED -> [{job.Id}] " +
                "idle conversation is active."
            );

            job.AudioClip = clip;
            RemoveJob(job, false);
            return;
        }

        job.AudioClip = clip;
        job.State = RobotSpeechJob.JobState.Ready;

        Debug.Log(
            $"ROBOT 2 KOKORO READY -> [{job.Id}] " +
            $"clip={clip.length:0.00}s"
        );
    }

    private void StartPlayback(RobotSpeechJob job)
    {
        if (!SpeechOutputResolver.IsAvailable(ttsManager) ||
            job == null ||
            job.AudioClip == null)
            return;

        if (job.IsSuperGiftCallout)
        {
            if (hallOfFameController == null)
            {
                hallOfFameController = HallOfFameController.Instance;

                if (hallOfFameController == null)
                    hallOfFameController = FindObjectOfType<HallOfFameController>();
            }

            if (hallOfFameController != null && hallOfFameController.IsPresenting)
            {
                // Wait until the previous Hall of Fame presentation has gone down.
                // Robot 1 remains held by BlocksRobot1Playback while this callout waits.
                return;
            }
        }

        if (job.Id == roundWinnerCalloutJobId)
        {
            if (hallOfFameController == null)
            {
                hallOfFameController = HallOfFameController.Instance;
                if (hallOfFameController == null)
                    hallOfFameController = FindObjectOfType<HallOfFameController>();
            }

            // Do not start saying the champion while a previous gift board is
            // still visible or queued. The Players board is requested from the
            // audio-start callback immediately after this check passes.
            if (hallOfFameController != null &&
                hallOfFameController.IsPresentationBusy)
            {
                return;
            }
        }

        activeJob = job;
        job.State = RobotSpeechJob.JobState.Playing;

        if (sourceCommentCaptionsByJobId.TryGetValue(
                job.Id,
                out SourceCommentCaptionData sourceCaption))
        {
            GetCommentCaptionOverlay()?.Show(
                job.Id,
                sourceCaption.Username,
                sourceCaption.Caption,
                sourceCaption.AvatarUrl
            );

            visibleCommentCaptionJobId = job.Id;
            visibleCommentCaptionStartedAt = Time.realtimeSinceStartup;
            completedCommentCaptionWaitingToHide = false;
        }

        // Keep Toy movement sparse: turn toward Tandus only for game reactions,
        // the round-winner callout, and super-gift callouts. Regular comments,
        // joins, hearts, and ambient conversation stay movement-free.
        bool turnToyTowardTandus = ShouldTurnToyTowardTandus(job);
        if (turnToyTowardTandus)
        {
            Debug.Log($"[TOY LOOK] Important Tandus line -> LOOK_TANDUS [{job.Id}]");
            ToyMovementCoordinator.Instance?.LookAtTandus();
        }

        Debug.Log(
            $"ROBOT 2 KOKORO PLAY -> [{job.Id}] {job.EventType}"
        );

        // Queue the visor expression FIRST. QueueEmotion starts the HTTP request
        // immediately and asynchronously; do not wait for its acknowledgement.
        // Audio playback starts in the same frame so speech is never delayed by
        // bridge/network latency.
        tandusGameCoordinator?.PrepareForSpeech(SelectSpeechExpression(job));
        StartTTSPlayback(job);
    }

    private TandusCommentCaptionOverlay GetCommentCaptionOverlay()
    {
        if (commentCaptionOverlay == null)
            commentCaptionOverlay = FindObjectOfType<TandusCommentCaptionOverlay>();

        if (commentCaptionOverlay == null)
        {
            Debug.LogWarning(
                "[TANDUS COMMENT CAPTION] No scene-authored overlay was found. " +
                "Add TandusCommentCaptionOverlay to the UI Canvas and assign its references.",
                this
            );
        }

        return commentCaptionOverlay;
    }

    private bool IsPreviousCommentCaptionStillHeld()
    {
        if (visibleCommentCaptionJobId < 0 || !completedCommentCaptionWaitingToHide)
            return false;

        float elapsed = Time.realtimeSinceStartup - visibleCommentCaptionStartedAt;
        return elapsed < minimumCommentCaptionSeconds;
    }

    private void CompleteCommentCaptionAfterPlayback(int jobId)
    {
        sourceCommentCaptionsByJobId.Remove(jobId);

        if (visibleCommentCaptionJobId != jobId)
        {
            commentCaptionOverlay?.Hide(jobId);
            return;
        }

        completedCommentCaptionWaitingToHide = true;
        UpdateCommentCaptionMinimumDisplay();
    }

    private void UpdateCommentCaptionMinimumDisplay()
    {
        if (!completedCommentCaptionWaitingToHide || visibleCommentCaptionJobId < 0)
            return;

        float elapsed = Time.realtimeSinceStartup - visibleCommentCaptionStartedAt;
        if (elapsed < minimumCommentCaptionSeconds)
            return;

        int finishedJobId = visibleCommentCaptionJobId;
        visibleCommentCaptionJobId = -1;
        visibleCommentCaptionStartedAt = -1f;
        completedCommentCaptionWaitingToHide = false;
        commentCaptionOverlay?.Hide(finishedJobId);

        Debug.Log(
            $"TANDUS COMMENT CAPTION MINIMUM DISPLAY COMPLETE -> [{finishedJobId}] " +
            $"{minimumCommentCaptionSeconds:0.0}s"
        );
    }

    private void HideCommentCaption(int jobId)
    {
        sourceCommentCaptionsByJobId.Remove(jobId);

        if (visibleCommentCaptionJobId == jobId)
        {
            visibleCommentCaptionJobId = -1;
            visibleCommentCaptionStartedAt = -1f;
            completedCommentCaptionWaitingToHide = false;
        }

        commentCaptionOverlay?.Hide(jobId);
    }

    private bool ShouldTurnToyTowardTandus(RobotSpeechJob job)
    {
        if (job == null)
            return false;

        // During the existing Toy <-> Tandus idle conversation, Toy should
        // look toward Tandus for Tandus' reply. Other ordinary social/ambient
        // lines keep the existing movement-free behaviour.
        return job.IsRobot2IdleReply ||
               job.Id == gameReactionJobId ||
               job.Id == roundWinnerCalloutJobId ||
               job.IsSuperGiftCallout;
    }

    private TandusVisorController.TandusEmotion SelectSpeechExpression(
        RobotSpeechJob job)
    {
        if (job != null && speechExpressionsByJobId.TryGetValue(job.Id, out var eventExpression))
        {
            speechExpressionsByJobId.Remove(job.Id);
            return eventExpression;
        }

        if (job == null)
            return TandusVisorController.TandusEmotion.Confused;

        // Social/ambient lines use Sleepy; questions and guesses use Confused.
        // Actual game outcomes are assigned explicitly when their jobs are queued.
        switch (job.EventType)
        {
            case RobotEventType.Gift:
            case RobotEventType.Join:
            case RobotEventType.Heart:
            case RobotEventType.Comment:
                return TandusVisorController.TandusEmotion.Sleepy;

            case RobotEventType.Letter:
            case RobotEventType.WordGuess:
            default:
                return TandusVisorController.TandusEmotion.Confused;
        }
    }

    private void StartTTSPlayback(RobotSpeechJob job)
    {
        if (!SpeechOutputResolver.IsAvailable(ttsManager) || job == null || activeJob != job)
            return;

        bool started;
        ISpeechPlaybackStartNotifications playbackStartNotifications =
            ttsManager as ISpeechPlaybackStartNotifications;
        if (job.IsSuperGiftCallout)
        {
            started = playbackStartNotifications != null
                ? playbackStartNotifications.PlayGenerated(
                    job, OnPlaybackComplete, OnPlaybackFailed, OnSuperGiftAudioStarted)
                : ttsManager.PlayGenerated(job, OnPlaybackComplete, OnPlaybackFailed);
        }
        else if (job.Id == roundWinnerCalloutJobId)
        {
            started = playbackStartNotifications != null
                ? playbackStartNotifications.PlayGenerated(
                    job, OnPlaybackComplete, OnPlaybackFailed, OnRoundWinnerAudioStarted)
                : ttsManager.PlayGenerated(job, OnPlaybackComplete, OnPlaybackFailed);
        }
        else
        {
            started = ttsManager.PlayGenerated(
                job,
                OnPlaybackComplete,
                OnPlaybackFailed
            );
        }

        if (!started)
        {
            Debug.LogWarning(
                $"ROBOT 2 KOKORO PLAY NOT STARTED -> [{job.Id}]"
            );

            tandusGameCoordinator?.FinishSpeech();
            // Tandus no longer performs a return step when speech fails.
            RemoveJob(job, true);
            HandleMandatoryGamePlaybackFailure(job, "PlayGenerated returned false");
        }
    }

    private void OnPlaybackComplete()
    {
        // Robot2TTSManager invokes this only after the Tandus AudioSource ends.
        tandusGameCoordinator?.FinishSpeech();

        if (activeJob != null)
            completedJob = activeJob;
    }

    private void OnPlaybackFailed(RobotSpeechJob job)
    {
        if (job == null || activeJob != job)
            return;

        // No return movement: Tandus remains where it is when speech fails.
        tandusGameCoordinator?.FinishSpeech();
        RemoveJob(job, true);
        HandleMandatoryGamePlaybackFailure(job, "playback failed");
    }

    private void ProcessCompletedPlayback()
    {
        RobotSpeechJob job = completedJob;
        if (job == null)
            return;

        completedJob = null;
        FinalizeCompletedPlayback(job);
    }

    private void FinalizeCompletedPlayback(RobotSpeechJob job)
    {
        if (job == null)
            return;

        job.State = RobotSpeechJob.JobState.Completed;
        CompleteCommentCaptionAfterPlayback(job.Id);

        speechQueue.Remove(job);
        activeJob = null;

        bool wasGameReaction = job.Id == gameReactionJobId;

        DestroyClip(job);

        if (wasGameReaction)
        {
            bool wasRoundResult = activeJobIsRoundResult;
            bool wasRoundWinner = activeJobIsRoundWinner;

            gameReactionJobId = -1;
            gameReactionDelayStarted = false;
            gameReactionPlayNotBefore = -999f;
            activeJobIsRoundResult = false;
            activeJobIsRoundWinner = false;

            if (!wasRoundResult &&
                !string.IsNullOrWhiteSpace(pendingRoundResultText))
            {
                // A whole-round result arrived while an earlier letter
                // reaction was still speaking. Chain the final result now;
                // Robot 1 remains blocked until Tandus has said it.
                gameReactionGate = true;
                socialFlushRemaining = 0;
                socialFlushTarget = 0;
                EnsurePendingRoundResultJob();

                Debug.Log(
                    $"ROBOT 2 GAME REACTION COMPLETE -> [{job.Id}] -> " +
                    "CHAIN FINAL ROUND RESULT"
                );
            }
            else if (wasRoundResult)
            {
                // First Tandus line has read the solved word. If a chat winner
                // was attributed, chain a separate champion line; that line's
                // audio-start callback opens the Players Hall of Fame board.
                if (!string.IsNullOrWhiteSpace(pendingRoundWinnerUsername))
                {
                    QueueRoundWinnerAnnouncement();
                }
                else
                {
                    CompletePostGameSequence(
                        pendingPostGameRoundId,
                        "Tandus word/result line complete; no chat winner"
                    );
                }

                Debug.Log(
                    $"ROBOT 2 FINAL GAME RESULT COMPLETE -> [{job.Id}] " +
                    "-> CHAIN CHAMPION IF ATTRIBUTED"
                );
            }
            else if (wasRoundWinner)
            {
                StartCoroutine(
                    CompletePostGameSequenceAfterHall(pendingPostGameRoundId)
                );

                Debug.Log(
                    $"ROBOT 2 ROUND WINNER ANNOUNCEMENT COMPLETE -> [{job.Id}] " +
                    "-> WAIT FOR HALL EXIT"
                );
            }
            else
            {
                gameReactionGate = false;
                socialFlushRemaining = 0;
                socialFlushTarget = 0;

                Debug.Log(
                    $"ROBOT 2 GAME REACTION COMPLETE -> [{job.Id}] -> ROBOT 1 RELEASED"
                );
            }
        }
        else
        {
            if (job.IsRobot2IdleReply)
            {
                Debug.Log(
                    $"ROBOT 2 IDLE REPLY COMPLETE -> [{job.Id}] -> " +
                    "conversation finished."
                );

                Robot1IdleReplyPlaybackCompleted?.Invoke(job.Text);
            }

            if (socialFlushRemaining > 0)
                socialFlushRemaining--;

            // Only the social jobs that were already waiting when the game
            // reaction completed belong to this flush. New social events keep
            // generating in the background but do not block Toy forever.
            if (socialFlushRemaining <= 0)
                socialFlushRemaining = 0;

            if (gameReactionGate &&
                !string.IsNullOrWhiteSpace(pendingRoundResultText))
            {
                // A round ended while a social line was physically speaking.
                // Do not let that result get lost: enqueue it now and keep
                // Robot 1 blocked until Tandus has delivered the final line.
                EnsurePendingRoundResultJob();

                Debug.Log(
                    $"ROBOT 2 SOCIAL COMPLETE -> [{job.Id}] -> " +
                    "CHAIN FINAL ROUND RESULT"
                );
            }
            else
            {
                Debug.Log(
                    $"ROBOT 2 SOCIAL COMPLETE -> [{job.Id}]"
                );
            }
        }

        // Social completion NEVER controls Robot 1's game gate.
    }
    private int CountPendingSocialJobs()
    {
        int count = 0;

        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null || job.Id == gameReactionJobId)
                continue;

            if (job.EventType == RobotEventType.Comment ||
                job.EventType == RobotEventType.Join ||
                job.EventType == RobotEventType.Heart)
            {
                if (job.State == RobotSpeechJob.JobState.Queued ||
                    job.State == RobotSpeechJob.JobState.Generating ||
                    job.State == RobotSpeechJob.JobState.Ready ||
                    job.State == RobotSpeechJob.JobState.Playing)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private bool HasPendingSocialJobs()
    {
        foreach (RobotSpeechJob job in speechQueue)
        {
            if (job == null || job.Id == gameReactionJobId)
                continue;

            if (job.State == RobotSpeechJob.JobState.Queued ||
                job.State == RobotSpeechJob.JobState.Generating ||
                job.State == RobotSpeechJob.JobState.Ready ||
                job.State == RobotSpeechJob.JobState.Playing)
            {
                return true;
            }
        }

        return generatingJob != null &&
               generatingJob.Id != gameReactionJobId;
    }

    private void RemoveJob(
        RobotSpeechJob job,
        bool failed)
    {
        if (job == null)
            return;

        speechQueue.Remove(job);
        HideCommentCaption(job.Id);

        if (generatingJob == job)
            generatingJob = null;

        if (activeJob == job)
            activeJob = null;

        if (completedJob == job)
            completedJob = null;

        DestroyClip(job);

        job.State = failed
            ? RobotSpeechJob.JobState.Failed
            : RobotSpeechJob.JobState.Completed;
    }

    private void DestroyClip(RobotSpeechJob job)
    {
        if (job == null ||
            job.AudioClip == null)
            return;

        Destroy(job.AudioClip);
        job.AudioClip = null;
    }

    public bool HasPendingAmbientOrSocialSpeech
    {
        get
        {
            foreach (RobotSpeechJob job in speechQueue)
            {
                if (job == null)
                    continue;

                if (job.State != RobotSpeechJob.JobState.Queued &&
                    job.State != RobotSpeechJob.JobState.Generating &&
                    job.State != RobotSpeechJob.JobState.Ready)
                    continue;

                if (job.IsAmbientTalk)
                    return true;

                if (job.EventType == RobotEventType.Comment ||
                    job.EventType == RobotEventType.Join ||
                    job.EventType == RobotEventType.Heart ||
                    job.Id == gameReactionJobId)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public bool HasPendingRealSocialSpeech
    {
        get
        {
            if (pendingComments.Count > 0 ||
                pendingJoinNames.Count > 0 ||
                pendingHeartNames.Count > 0)
            {
                return true;
            }

            foreach (RobotSpeechJob job in speechQueue)
            {
                if (job == null ||
                    job.IsAmbientTalk)
                    continue;

                if (job.EventType == RobotEventType.Comment ||
                    job.EventType == RobotEventType.Join ||
                    job.EventType == RobotEventType.Heart)
                {
                    if (job.State == RobotSpeechJob.JobState.Queued ||
                        job.State == RobotSpeechJob.JobState.Generating ||
                        job.State == RobotSpeechJob.JobState.Ready)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    public bool HasAmbientTalkPending
    {
        get
        {
            foreach (RobotSpeechJob job in speechQueue)
            {
                if (job != null &&
                    job.IsAmbientTalk &&
                    (job.State == RobotSpeechJob.JobState.Queued ||
                     job.State == RobotSpeechJob.JobState.Generating ||
                     job.State == RobotSpeechJob.JobState.Ready))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public List<string> GetRecentViewerNames(int maxCount)
    {
        int count = Mathf.Clamp(maxCount, 0, 5);
        List<string> result = new List<string>();

        for (int i = 0; i < recentViewerNames.Count && result.Count < count; i++)
            result.Add(recentViewerNames[i]);

        return result;
    }

    public bool EnqueueAmbientTalk(string text, int roundId)
    {
        if (!enabledChannel ||
            string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (speechQueue.Count >= maxQueuedJobs)
        {
            // Ambient speech is disposable. Never evict a real comment/join/
            // heart or game reaction just to create room for idle chatter.
            Debug.Log(
                "ROBOT 2 AMBIENT DROP -> queue full. Real social/game speech wins."
            );
            return false;
        }

        RobotSpeechJob job = new RobotSpeechJob
        {
            Id = nextJobId++,
            EventType = RobotEventType.Comment,
            Robot = RobotVoiceManager.Robot.Tandus,
            Text = text.Trim(),
            Priority = 5,
            EffectivePriority = 5,
            EnqueuedAt = Time.realtimeSinceStartup,
            RoundId = roundId,
            RequiresGameAction = false,
            State = RobotSpeechJob.JobState.Queued,
            IsAmbientTalk = true
        };

        speechQueue.Add(job);

        Debug.Log(
            $"ROBOT 2 AMBIENT QUEUE -> [{job.Id}] round={roundId} type={job.EventType}"
        );

        return true;
    }

    private void RememberViewerName(string username)
    {
        if (string.IsNullOrWhiteSpace(username) ||
            string.Equals(username, "alguém", StringComparison.OrdinalIgnoreCase))
            return;

        string clean = username.Trim();

        recentViewerNames.RemoveAll(
            x => string.Equals(x, clean, StringComparison.OrdinalIgnoreCase));

        recentViewerNames.Insert(0, clean);

        while (recentViewerNames.Count > 8)
            recentViewerNames.RemoveAt(recentViewerNames.Count - 1);
    }

    public void StopAll()
    {
        commentCaptionOverlay?.HideAll();
        sourceCommentCaptionsByJobId.Clear();

        if (SpeechOutputResolver.IsAvailable(ttsManager))
            ttsManager.StopAll();

        tandusGameCoordinator?.FinishSpeech();

        foreach (RobotSpeechJob job in speechQueue)
            DestroyClip(job);

        speechQueue.Clear();

        generatingJob = null;
        activeJob = null;
        completedJob = null;
        gameReactionGate = false;
        gameReactionJobId = -1;
        gameReactionDelayStarted = false;
        gameReactionPlayNotBefore = -999f;
        socialFlushRemaining = 0;
        socialFlushTarget = 0;
        pendingRoundResultText = null;
        pendingRoundResultRoundId = -1;
        pendingRoundResultWon = false;
        pendingRoundWinnerUsername = null;
        activeRoundWinnerUsername = null;
        pendingPostGameRoundId = -1;
        roundWinnerCalloutJobId = -1;
        roundWinnerPresentationQueued = false;
        IsPostGameSequenceComplete = true;
        speechExpressionsByJobId.Clear();
        activeJobIsRoundResult = false;
        activeJobIsRoundWinner = false;
        robot1IdleConversationActive = false;

        pendingComments.Clear();
        pendingJoinNames.Clear();
        pendingHeartNames.Clear();
        recentViewerNames.Clear();

        heartsPending = 0;
        commentBatchStartedAt = -1f;
        joinBatchStartedAt = -1f;
        heartBatchStartedAt = -1f;
    }
}

}
