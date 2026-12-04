namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Scheduler for Robot 1 idle conversations with Tândus.
///
/// Design goals:
/// - Keep RobotSpeechEngine responsible for Robot 1's existing game queue.
/// - Generate exactly one idle candidate in the background so the LLM work
///   can happen while the game is running.
/// - Wait at least idleSeconds of real game-command silence before allowing
///   the idle line to play.
/// - A new game command invalidates the prepared line; it is never allowed to
///   become a stale Robot 1 speech job.
/// - Robot 1 speaks first; Tândus replies only after Robot 1 playback ends.
/// - Normal Tândus ambient is suspended only during the short conversation.
/// - No canned fallback is used. Failed generation simply means no idle talk.
/// </summary>
public class RobotIdleConversationScheduler : MonoBehaviour
{
    [Header("Idle Trigger")]
    [SerializeField, Range(3f, 20f)]
    private float idleSeconds = 5f;

    [Tooltip("Start preparing the next idle line this many seconds before the idle trigger.")]
    [SerializeField, Range(0.5f, 5f)]
    private float prefetchLeadSeconds = 2.5f;

    [Tooltip("Minimum silence after a completed idle conversation before another one may start.")]
    [SerializeField, Range(2f, 20f)]
    private float conversationCooldownSeconds = 5f;

    [Header("Ollama")]
    [SerializeField]
    private string endpoint = "http://localhost:11434/api/generate";

    [SerializeField]
    private string model = "qwen3.5:4b-q4_K_M-cpu";

    [SerializeField]
    private bool forceCpu = true;

    [Header("Generation")]
    [SerializeField, Range(0.2f, 1.5f)]
    private float temperature = 0.80f;

    [SerializeField, Range(32, 192)]
    private int maxDialogueTokens = 80;

    [SerializeField, Range(1f, 1.5f)]
    private float repeatPenalty = 1.12f;

    [SerializeField, Range(16, 128)]
    private int repeatLastN = 64;

    [SerializeField]
    private string keepAlive = "10m";

    [SerializeField, Range(5, 30)]
    private int dialogueTimeoutSeconds = 25;

    private RobotSpeechEngine robot1;
    private Robot2SpeechEngine robot2;
    private WordGame wordGame;
    private Robot1LLMClient robot1LLM;
    private TandusLLMClient tandusLLM;
    // Kept serialized for scene compatibility; prompts use AIPoweredLiveGamingCharacterContext as the sole lore source.
    private AIPoweredLiveGamingWorldFacts worldFacts;

    private float lastActivityAt = -999f;
    private float lastConversationEndAt = -999f;

    private bool conversationActive;
    private bool waitingRobot1Playback;
    private bool waitingRobot2Playback;

    private bool prefetchGenerating;
    private int prefetchToken;
    private string prefetchedRobot1Line;
    private Coroutine prefetchRoutine;
    private CancellationTokenSource activeGenerationCancellation;
    private Task<AIResponse> activeGenerationTask;
    private int generationToken;
    private int currentRoundToken;

    // Keep only the last two exchanges: enough continuity without flooding
    // the small local model with a long transcript.
    private readonly List<string> recentIdleLines = new List<string>();
    private const int RecentIdleLineLimit = 4;

    private void Start()
    {
        ResolveReferences();
        Subscribe();

        float now = Time.realtimeSinceStartup;

        if (robot1 != null)
            lastActivityAt = robot1.LastGameCommandAt;
        else
            lastActivityAt = now;

        // RobotSpeechEngine may be started after the first WordGame event.
        // If a round is already Playing, prepare immediately in background.
        if (wordGame != null &&
            wordGame.State == HangmanGameState.Playing)
        {
            currentRoundToken++;
            lastActivityAt = robot1 != null
                ? robot1.LastGameCommandAt
                : now;
            StartBackgroundPrefetch("startup/current round");
        }

        Debug.Log(
            $"ROBOT 1 IDLE SCHEDULER -> READY | " +
            $"idle={idleSeconds:0.0}s | prefetchLead={prefetchLeadSeconds:0.0}s | " +
            $"cooldown={conversationCooldownSeconds:0.0}s | model={model} | forceCpu={forceCpu}"
        );
    }

    private void OnDestroy()
    {
        Unsubscribe();
        CancelPrefetchRequest();
    }

    private void Subscribe()
    {
        if (robot1 != null)
        {
            robot1.GameCommandReceived -= OnGameCommandReceived;
            robot1.GameCommandReceived += OnGameCommandReceived;

            robot1.Robot1IdleSpeechCompleted -= OnRobot1IdleSpeechCompleted;
            robot1.Robot1IdleSpeechCompleted += OnRobot1IdleSpeechCompleted;
        }

        if (robot2 != null)
        {
            robot2.Robot1IdleReplyPlaybackCompleted -= OnRobot2IdleReplyCompleted;
            robot2.Robot1IdleReplyPlaybackCompleted += OnRobot2IdleReplyCompleted;
        }

        if (wordGame != null)
        {
            wordGame.OnGameStarted -= OnGameStarted;
            wordGame.OnGameStarted += OnGameStarted;

            wordGame.OnGameWon -= OnRoundEnded;
            wordGame.OnGameWon += OnRoundEnded;

            wordGame.OnGameLost -= OnRoundEnded;
            wordGame.OnGameLost += OnRoundEnded;
        }
    }

    private void Unsubscribe()
    {
        if (robot1 != null)
        {
            robot1.GameCommandReceived -= OnGameCommandReceived;
            robot1.Robot1IdleSpeechCompleted -= OnRobot1IdleSpeechCompleted;
        }

        if (robot2 != null)
            robot2.Robot1IdleReplyPlaybackCompleted -= OnRobot2IdleReplyCompleted;

        if (wordGame != null)
        {
            wordGame.OnGameStarted -= OnGameStarted;
            wordGame.OnGameWon -= OnRoundEnded;
            wordGame.OnGameLost -= OnRoundEnded;
        }
    }

    private void Update()
    {
        ResolveReferences();

        if (robot1 == null || robot2 == null || wordGame == null)
            return;

        if (wordGame.State != HangmanGameState.Playing)
        {
            if (conversationActive)
                EndConversation("round ended");

            return;
        }

        if (robot1.IsStartupWarmupActive ||
            robot2.IsGameReactionInProgress)
        {
            return;
        }

        if (conversationActive)
            return;

        // Never start a new conversation while Robot 1 still has normal game
        // speech waiting. This preserves the existing game queue priority.
        if (robot1.HasPendingGameSpeech)
            return;

        float now = Time.realtimeSinceStartup;
        float silence = now - Mathf.Max(lastActivityAt, lastConversationEndAt);

        // Prepare in the background so the idle conversation can begin promptly.
        if (!prefetchGenerating &&
            string.IsNullOrWhiteSpace(prefetchedRobot1Line) &&
            silence >= Mathf.Max(0f, idleSeconds - prefetchLeadSeconds))
        {
            StartBackgroundPrefetch("idle prefetch window");
        }

        if (silence < idleSeconds)
            return;

        if (string.IsNullOrWhiteSpace(prefetchedRobot1Line))
        {
            // The LLM is still generating. Nothing blocks the game; when the
            // request finishes, TryStartPreparedConversation() will run.
            return;
        }

        if (lastConversationEndAt >= lastActivityAt &&
            lastConversationEndAt > -100f &&
            now - lastConversationEndAt < conversationCooldownSeconds)
        {
            return;
        }

        StartPreparedConversation();
    }

    private void ResolveReferences()
    {
        if (robot1 == null)
            robot1 = RobotSpeechEngine.Instance ?? FindObjectOfType<RobotSpeechEngine>();

        if (robot2 == null)
            robot2 = Robot2SpeechEngine.Instance ?? FindObjectOfType<Robot2SpeechEngine>();

        if (wordGame == null)
            wordGame = FindObjectOfType<WordGame>();

        if (worldFacts == null)
            worldFacts = AIPoweredLiveGamingWorldFacts.GetOrCreate();

        if (tandusLLM == null)
            tandusLLM = FindObjectOfType<TandusLLMClient>();

        if (robot1LLM == null)
        {
            robot1LLM = FindObjectOfType<Robot1LLMClient>();
            if (robot1LLM == null)
            {
                GameObject go = new GameObject("Robot1LLMClient");
                robot1LLM = go.AddComponent<Robot1LLMClient>();
            }
        }
    }

    private void OnGameStarted(string word, string category)
    {
        generationToken++;
        currentRoundToken++;

        conversationActive = false;
        waitingRobot1Playback = false;
        waitingRobot2Playback = false;
        prefetchedRobot1Line = null;
        lastConversationEndAt = -999f;

        CancelPrefetchRequest();

        lastActivityAt = Time.realtimeSinceStartup;

        Debug.Log(
            $"ROBOT 1 IDLE SCHEDULER -> NEW ROUND | " +
            $"roundToken={currentRoundToken} | category={category}"
        );

        // Start LLM generation immediately in background. Robot 1's normal
        // round-start speech keeps its existing priority and still speaks
        // first; this request only prepares future idle text.
        StartBackgroundPrefetch("new round");
    }

    private void OnRoundEnded()
    {
        generationToken++;
        prefetchedRobot1Line = null;
        CancelPrefetchRequest();

        if (conversationActive)
            EndConversation("round ended");
    }

    private void OnGameCommandReceived()
    {
        lastActivityAt = Time.realtimeSinceStartup;
        generationToken++;

        // A command makes any previously prepared idle line stale. We do not
        // stop physical audio; we only prevent stale idle speech from entering
        // the playback queue.
        prefetchedRobot1Line = null;
        CancelPrefetchRequest();

        if (conversationActive)
        {
            Debug.Log(
                "ROBOT 1 IDLE SCHEDULER -> CANCELLED | new game command arrived."
            );

            EndConversation("new game command");
        }
    }

    private void StartBackgroundPrefetch(string reason)
    {
        // Toy may prepare the next line while Tandus is generating/speaking.
        // Playback is still gated by conversationActive and the normal idle checks.
        if (prefetchGenerating)
            return;

        if (wordGame == null ||
            wordGame.State != HangmanGameState.Playing)
            return;

        prefetchedRobot1Line = null;
        int token = ++prefetchToken;

        prefetchGenerating = true;
        prefetchRoutine = StartCoroutine(
            GenerateIdleLine(
                BuildRobot1Prompt(),
                BuildRobot1SystemPrompt(),
                token,
                reason
            )
        );
    }

    private void StartPreparedConversation()
    {
        if (conversationActive ||
            string.IsNullOrWhiteSpace(prefetchedRobot1Line) ||
            wordGame == null ||
            wordGame.State != HangmanGameState.Playing)
        {
            return;
        }

        if (robot1.IsStartupWarmupActive ||
            robot2.IsGameReactionInProgress ||
            robot1.HasPendingGameSpeech)
        {
            return;
        }

        conversationActive = true;
        waitingRobot1Playback = true;

        // The two speakers are synchronized ONLY at PLAYBACK time.
        // Robot 2 can prepare its answer while Robot 1 is generating/playing
        // its audio. Robot2SpeechEngine already blocks physical playback
        // whenever another robot is speaking, so this does not create overlap.
        // This turns the idle dialogue into a pipeline instead of a strict
        // A -> wait -> B sequence.
        waitingRobot2Playback = true;

        // IMPORTANT: TandusAmbientTalkScheduler only prevents NEW ambient
        // requests while this conversation is active. There may already be
        // ambient requests queued/in-flight inside TandusLLMClient. Cancel
        // those now so the reply LLM does not sit behind ambient work.
        if (tandusLLM != null)
            tandusLLM.CancelAmbientRequests();

        string line = prefetchedRobot1Line;
        prefetchedRobot1Line = null;

        robot2.BeginRobot1IdleConversation();

        // START ROBOT 2 LLM NOW.
        // The answer uses the Robot 1 text, which is already known here.
        // There is no reason to wait for Robot 1's physical playback to end.
        // When the LLM finishes, EnqueueRobot1IdleReply() lets Robot 2's own
        // engine start Kokoro generation in the background. Playback remains
        // serialized by Robot2SpeechEngine/RobotVoiceManager.
        StartCoroutine(
            GenerateReply(
                BuildRobot2Prompt(line),
                BuildRobot2SystemPrompt(),
                generationToken
            )
        );

        if (!robot1.EnqueueRobot1IdleSpeech(line))
        {
            EndConversation("Robot 1 rejected idle line");
            return;
        }

        Debug.Log(
            $"ROBOT 1 IDLE CONVERSATION -> START | " +
            $"silence={Time.realtimeSinceStartup - lastActivityAt:0.0}s | " +
            $"Robot1={line} | Robot2 LLM=STARTED IN PARALLEL"
        );
    }

    private void OnRobot1IdleSpeechCompleted(string text)
    {
        if (!conversationActive || !waitingRobot1Playback)
            return;

        waitingRobot1Playback = false;

        // Robot 2's LLM was already started when the conversation began.
        // At this point we ONLY release Robot 2 for playback. If its LLM/TTS
        // work is already ready, Tandus can speak almost immediately.
        Debug.Log(
            $"ROBOT 1 IDLE -> TANDUS REPLY GATE RELEASED | {text}"
        );
    }

    private void OnRobot2IdleReplyCompleted(string text)
    {
        if (!conversationActive || !waitingRobot2Playback)
            return;

        waitingRobot2Playback = false;
        EndConversation("dialogue complete");
    }

    private IEnumerator GenerateIdleLine(
        string prompt,
        string systemPrompt,
        int token,
        string reason)
    {
        if (robot1LLM == null)
        {
            prefetchGenerating = false;
            prefetchRoutine = null;
            yield break;
        }

        float startedAt = Time.realtimeSinceStartup;

        bool started = robot1LLM.Generate(
            prompt,
            systemPrompt,
            "ROBOT 1 IDLE",
            token,
            () => prefetchToken,
            text =>
            {
                if (token != prefetchToken ||
                    wordGame == null ||
                    wordGame.State != HangmanGameState.Playing)
                {
                    Debug.Log(
                        "ROBOT 1 IDLE LLM -> STALE/DISCARDED | " + reason
                    );
                    return;
                }

                prefetchGenerating = false;
                prefetchedRobot1Line = text;
                RememberIdleLine("Tóy: " + text);

                Debug.Log(
                    $"ROBOT 1 IDLE PREFETCH READY -> " +
                    $"{Time.realtimeSinceStartup - startedAt:0.00}s | {text}"
                );

                TryStartPreparedConversation();
            },
            () =>
            {
                prefetchGenerating = false;
                // No fallback. A failed background generation simply leaves
                // the idle slot empty and the scheduler can try again later.
            }
        );

        // The HTTP request is owned by Robot1LLMClient and runs independently
        // of RobotSpeechEngine/TTS and independently of TandusLLMClient.
        prefetchGenerating = started;
        prefetchRoutine = null;

        yield return null;
    }

    private void TryStartPreparedConversation()
    {
        if (conversationActive ||
            string.IsNullOrWhiteSpace(prefetchedRobot1Line) ||
            robot1 == null ||
            robot2 == null ||
            wordGame == null ||
            wordGame.State != HangmanGameState.Playing)
        {
            return;
        }

        float silence = Time.realtimeSinceStartup -
                        Mathf.Max(lastActivityAt, lastConversationEndAt);

        bool cooldownComplete =
            lastConversationEndAt <= -100f ||
            lastConversationEndAt < lastActivityAt ||
            Time.realtimeSinceStartup - lastConversationEndAt >= conversationCooldownSeconds;

        if (silence >= idleSeconds && cooldownComplete)
            StartPreparedConversation();
    }

    private IEnumerator GenerateReply(
        string prompt,
        string systemPrompt,
        int token)
    {
        bool replyQueued = false;

        yield return GenerateRequestCoroutine(
            prompt,
            systemPrompt,
            "ROBOT 2 IDLE REPLY LLM",
            token,
            text =>
            {
                if (!conversationActive ||
                    token != generationToken ||
                    wordGame == null ||
                    wordGame.State != HangmanGameState.Playing)
                {
                    return;
                }

                if (!robot2.EnqueueRobot1IdleReply(text))
                {
                    EndConversation("Tândus rejected idle reply");
                    return;
                }

                RememberIdleLine("Tândus: " + text);
                replyQueued = true;

                Debug.Log(
                    $"ROBOT 2 IDLE REPLY READY -> {text}"
                );

                // Start preparing Toy's next opening while Tandus's reply
                // is being synthesized/played. The prepared line cannot play
                // until this conversation ends and the idle gate is satisfied.
                StartBackgroundPrefetch("while Tandus speaks");
            }
        );

        if (!replyQueued && conversationActive && token == generationToken)
            EndConversation("Tandus reply unavailable or incomplete");
    }

    private IEnumerator GenerateRequestCoroutine(
        string prompt,
        string systemPrompt,
        string label,
        int token,
        Action<string> onSuccess)
    {
        AIRequest aiRequest = new AIRequest
        {
            ProviderId = "ollama",
            Endpoint = endpoint,
            Model = model,
            Purpose = label,
            Prompt = prompt,
            SystemPrompt = systemPrompt,
            ResponseFormat = string.Empty,
            Temperature = temperature,
            MaxOutputTokens = maxDialogueTokens,
            RepeatPenalty = repeatPenalty,
            RepeatLastN = repeatLastN,
            ForceCpu = forceCpu,
            CpuThreads = 0,
            IncludeCpuThreads = false,
            KeepAlive = keepAlive,
            TimeoutSeconds = dialogueTimeoutSeconds
        };
        CancellationTokenSource cancellation = new CancellationTokenSource();
        activeGenerationCancellation = cancellation;
        Task<AIResponse> task;
        try
        {
            task = AIServiceHost.Shared.Orchestrator.GenerateAsync(aiRequest, cancellation.Token);
            activeGenerationTask = task;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"ROBOT IDLE LLM FAILED -> {label} | category={ex.GetType().Name}");
            activeGenerationCancellation = null;
            cancellation.Dispose();
            yield break;
        }

        Debug.Log($"ROBOT IDLE LLM START -> {label} | model={model}");
        while (!task.IsCompleted)
            yield return null;

        if (activeGenerationTask == task)
            activeGenerationTask = null;
        if (activeGenerationCancellation == cancellation)
            activeGenerationCancellation = null;
        bool wasCancelled = cancellation.IsCancellationRequested;
        cancellation.Dispose();

        if (token != generationToken || wasCancelled)
            yield break;

        AIResponse aiResponse;
        try { aiResponse = task.GetAwaiter().GetResult(); }
        catch (Exception ex)
        {
            Debug.LogWarning($"ROBOT IDLE LLM FAILED -> {label} | category={ex.GetType().Name}");
            yield break;
        }
        if (aiResponse == null || !aiResponse.Succeeded)
        {
            Debug.LogWarning($"ROBOT IDLE LLM ERROR -> {label} | status={aiResponse?.StatusCode ?? 0} | category={aiResponse?.ErrorCategory ?? "empty-response"}");
            yield break;
        }

        string text = CleanResponse(aiResponse.Content);
        if (string.IsNullOrWhiteSpace(text))
        {
            Debug.LogWarning($"ROBOT IDLE LLM EMPTY -> {label}");
            yield break;
        }
        Debug.Log($"ROBOT IDLE LLM READY -> {label}");
        onSuccess?.Invoke(text);
    }

    private void CancelPrefetchRequest()
    {
        // Invalidate only Toy prefetch work; Tandus has its own conversation token.
        prefetchToken++;

        CancellationTokenSource cancellation = activeGenerationCancellation;
        Task<AIResponse> task = activeGenerationTask;
        activeGenerationCancellation = null;
        activeGenerationTask = null;
        if (cancellation != null)
        {
            cancellation.Cancel();
            if (task == null || task.IsCompleted)
                cancellation.Dispose();
            else
                task.ContinueWith(_ => cancellation.Dispose());
        }

        if (prefetchRoutine != null)
        {
            StopCoroutine(prefetchRoutine);
            prefetchRoutine = null;
        }

        if (robot1LLM != null && robot1LLM.IsBusy)
            robot1LLM.Cancel();

        prefetchGenerating = false;
    }

    private void EndConversation(string reason)
    {
        if (!conversationActive)
            return;

        conversationActive = false;
        waitingRobot1Playback = false;
        waitingRobot2Playback = false;
        lastConversationEndAt = Time.realtimeSinceStartup;
        lastActivityAt = lastConversationEndAt;
        generationToken++;

        robot2?.EndRobot1IdleConversation();

        Debug.Log(
            $"ROBOT 1 IDLE CONVERSATION -> END | reason={reason}"
        );

        // Ambient is not manually restarted here. TandusAmbientTalkScheduler
        // sees IsRobot1IdleConversationActive == false on the next Tick and
        // resumes its normal background prefetch flow.

        // Prepare the next possible idle in the background, but the normal
        // 5-second silence gate still decides when it may actually play.
        if (wordGame != null &&
            wordGame.State == HangmanGameState.Playing)
        {
            StartBackgroundPrefetch("after conversation");
        }
    }

    private string BuildRobot1SystemPrompt()
    {
        return ToyPresenterPromptProfile.BuildIdleSystemPrompt();
    }

    private string BuildRobot1Prompt()
    {
        StringBuilder prompt = new StringBuilder();
        prompt.AppendLine("Comece uma conversa espontânea como Tóy, durante a apresentação.");
        prompt.AppendLine("Faça perguntas pessoais pra ele. Coisas do cotidiano. Uma opinião, observação, ideia, curiosidade, pequena história ou provocação com Tândus.");
        prompt.AppendLine("Escolha o assunto livremente a partir do que está acontecendo e do histórico recente. Não siga uma sequência de temas nem tente cobrir todos os assuntos.");
        prompt.AppendLine("Não fale de silêncio, falta de comentários, espera ou de estar em idle. Isso nunca é assunto para o público.");
        prompt.AppendLine("Não mencione André, a hierarquia ou o significado de AI-Powered Live Gaming, a menos que o assunto peça isso diretamente. Não convide a mandar letra em toda fala.");
        prompt.AppendLine("Não invente acontecimentos, erros, pontos, resultados ou ações de bastidores. Nunca revele nem deduza a palavra escondida.");

        if (wordGame != null && wordGame.State == HangmanGameState.Playing)
        {
            prompt.AppendLine("ESTADO REAL DA RODADA:");
            prompt.AppendLine("Categoria: " + (wordGame.Category ?? string.Empty) + ".");
            prompt.AppendLine("Quadro visível: " + wordGame.GetDisplayWord(false) + ".");
            prompt.AppendLine("Erros: " + wordGame.WrongAttempts + "; tentativas restantes: " + wordGame.RemainingAttempts + ".");
            prompt.AppendLine("O quadro mostra somente letras reveladas e espaços ocultos; não deduza a palavra.");
        }

        AppendRecentIdleLines(prompt, null);
        prompt.AppendLine("Fale em português brasileiro natural. Use uma ou duas frases completas, normalmente 12 a 24 palavras no total. Tenha uma ideia específica e interessante; não faça discurso.");
        prompt.AppendLine("Não use comandos especiais de chat, Markdown, asteriscos ou palavras entre asteriscos.");
        return prompt.ToString();
    }

    private string BuildRobot2SystemPrompt()
    {
        return TandusPersonalityPromptProfile.BuildIdleSystemPrompt();
    }

    private string BuildRobot2Prompt(string robot1Line)
    {
        StringBuilder prompt = new StringBuilder();
        prompt.AppendLine("Tóy acabou de dizer:");
        prompt.AppendLine("\"" + robot1Line + "\"");
        prompt.AppendLine("Responda à ideia que Tóy realmente apresentou. Mostre que ouviu: concorde, discorde, acrescente um ponto, conte algo relacionado ou leve a conversa para um próximo pensamento natural.");
        prompt.AppendLine("Não repita a frase de Tóy com outras palavras e não mude para um assunto aleatório.");
        prompt.AppendLine("Não transforme toda resposta em provocação, palavrão ou disputa sobre quem manda. Não mencione André sem motivo concreto.");
        prompt.AppendLine("Não fale de silêncio, espera ou de estar em idle.");
        AppendRecentIdleLines(prompt, robot1Line);
        prompt.AppendLine("Fale em português brasileiro natural. Responda com uma ou duas frases completas, normalmente 12 a 24 palavras. Acrescente algo específico, sem discurso.");
        prompt.AppendLine("Não use comandos especiais de chat, Markdown, asteriscos ou palavras entre asteriscos.");
        return prompt.ToString();
    }

    private void AppendRecentIdleLines(StringBuilder prompt, string excludeExactLine)
    {
        if (recentIdleLines.Count == 0)
            return;

        prompt.AppendLine("CONVERSA IMEDIATAMENTE ANTERIOR (contexto para continuidade, não lista de assuntos proibidos):");
        int start = Mathf.Max(0, recentIdleLines.Count - 4);
        for (int i = start; i < recentIdleLines.Count; i++)
        {
            string line = recentIdleLines[i];
            if (!string.IsNullOrWhiteSpace(excludeExactLine) &&
                line.EndsWith(excludeExactLine, StringComparison.OrdinalIgnoreCase))
                continue;

            prompt.AppendLine("- " + line);
        }
        prompt.AppendLine("Continue naturalmente se houver algo novo a acrescentar. Caso contrário, inicie outro assunto com uma transição natural. Não repita a mesma frase ou piada.");
    }

    private void RememberIdleLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;

        recentIdleLines.Add(line.Trim());
        while (recentIdleLines.Count > RecentIdleLineLimit)
            recentIdleLines.RemoveAt(0);
    }

    private string CleanResponse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        string result = text.Trim();

        result = result.Replace("AI-Powered Live Gaming", "Tóytando");
        result = result.Replace("AI-Powered Live Gaming", "Tóytando");
        result = result.Replace("Toy", "Tóy");

        if (result.StartsWith("\"") && result.EndsWith("\"") && result.Length >= 2)
            result = result.Substring(1, result.Length - 2).Trim();

        result = result.Replace("```", "").Replace("*", "").Trim();
        result = result.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        while (result.Contains("  "))
            result = result.Replace("  ", " ");

        if (result.StartsWith("Tândus:", StringComparison.OrdinalIgnoreCase))
            result = result.Substring("Tândus:".Length).Trim();

        if (result.StartsWith("Tandus:", StringComparison.OrdinalIgnoreCase))
            result = result.Substring("Tandus:".Length).Trim();

        if (result.StartsWith("Robot 1:", StringComparison.OrdinalIgnoreCase))
            result = result.Substring("Robot 1:".Length).Trim();

        // If Ollama ran out of tokens during a later sentence, keep only
        // the first sentence that was actually completed. Never add a fake
        // period to a fragment.
        char last = result.Length > 0 ? result[result.Length - 1] : '\0';
        if (last != '.' && last != '!' && last != '?' && last != '…')
        {
            int sentenceEnd = result.IndexOfAny(new[] { '.', '!', '?', '…' });
            if (sentenceEnd < 0)
                return null;

            result = result.Substring(0, sentenceEnd + 1).Trim();
        }

        if (result.Length > 320)
            return null;

        return result;
    }

}

}
