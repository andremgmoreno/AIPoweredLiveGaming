namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Local Ollama client for Tandus social speech.
/// One request is processed at a time, while Kokoro can keep generating/playback independently.
/// V2: stronger conversational grounding + mandatory name usage.
/// </summary>
public class TandusLLMClient : MonoBehaviour
{
    private class PendingRequest
    {
        public string prompt;
        public string fallback;
        public Action<string> callback;
        public string label;
        public List<string> requiredNames;
    }

    [Header("Ollama")]
    [SerializeField] private string endpoint = "http://localhost:11434/api/generate";
    [SerializeField] private string model = "qwen3.5:4b-q4_K_M-cpu";
    [SerializeField] private bool forceCpu = true;

    [Header("Generation")]
    [SerializeField, Range(0f, 1.5f)] private float temperature = 0.85f;
    [SerializeField, Range(16, 96)] private int maxResponseTokens = 64;
    [SerializeField, Range(1f, 1.5f)] private float repeatPenalty = 1.15f;
    [SerializeField, Range(16, 128)] private int repeatLastN = 64;
    [SerializeField] private string keepAlive = "10m";
    [SerializeField, Range(10, 40)] private int responseTimeoutSeconds = 20;
    [SerializeField, Range(2, 16)] private int cpuThreads = 6;

    [Header("Shared AI-Powered Live Gaming World Facts")]
    [SerializeField] private AIPoweredLiveGamingWorldFacts worldFactsSource;

    [Header("Social Safety")]
    [SerializeField] private bool useSafetyFilter = true;

    private readonly Queue<PendingRequest> requestQueue = new();
    private readonly Queue<string> recentGeneratedReplies = new();
    private readonly Queue<string> recentViewerMessages = new();
    private const int RecentReplyMemoryLimit = 3;
    private const int RecentViewerMemoryLimit = 2;
    private bool requestRunning;

    // Tracks the HTTP request currently owned by this client so ambient work
    // can be cancelled when the Robot 1 <-> Tandus idle conversation starts.
    private CancellationTokenSource activeCancellation;
    private Task<AIResponse> activeTask;
    private string activeRequestLabel;

    private static readonly string SystemPrompt = TandusPersonalityPromptProfile.BuildSocialSystemPrompt();

    private static readonly string[] ForbiddenTerms =
    {
        "pedofil", "pedófil", "abuso sexual", "porn", "sexo", "sexual", "estupro",
        "matar", "morte", "assass", "suicid", "droga", "cocaína", "heroína",
        "nazista", "hitler", "racista", "racismo", "homofob", "estupro"
    };

    public bool IsBusy => requestRunning || requestQueue.Count > 0;

    private void Awake()
    {
        Debug.Log(
            $"TANDUS LLM CONFIG -> model={model} | forceCpu={forceCpu} | " +
            $"num_gpu={(forceCpu ? 0 : -1)} | threads={cpuThreads} | maxTokens={maxResponseTokens}"
        );
    }

    private void OnDestroy()
    {
        CancellationTokenSource cancellation = activeCancellation;
        Task<AIResponse> task = activeTask;
        activeCancellation = null;
        activeTask = null;
        if (cancellation != null)
        {
            cancellation.Cancel();
            if (task == null || task.IsCompleted)
            {
                if (task != null && task.IsFaulted)
                    _ = task.Exception;
                cancellation.Dispose();
            }
            else
            {
                task.ContinueWith(completed =>
                {
                    if (completed.IsFaulted)
                        _ = completed.Exception;
                    cancellation.Dispose();
                });
            }
        }
    }

    public void RequestComment(
        List<RobotEvent> comments,
        string category,
        string fallback,
        Action<string> callback)
    {
        if (comments == null || comments.Count == 0)
        {
            callback?.Invoke(string.Empty);
            return;
        }

        // Comments are intentionally handled one at a time. This keeps the
        // response focused and prevents a single speech from becoming a summary.
        RobotEvent item = comments.Find(x => x != null && !string.IsNullOrWhiteSpace(x.text));
        if (item == null)
        {
            callback?.Invoke(string.Empty);
            return;
        }

        string viewerName = string.IsNullOrWhiteSpace(item.username)
            ? "espectador"
            : item.username.Trim();

        string viewerText = item.text.Trim();
        if (viewerText.Length > 180)
            viewerText = viewerText.Substring(0, 177).TrimEnd() + "...";

        RememberViewerMessage(viewerName + ": " + viewerText);

        StringBuilder content = new StringBuilder();
        content.AppendLine("INTERAÇÃO: comentário de uma pessoa na live.");
        if (!string.IsNullOrWhiteSpace(category))
            content.AppendLine("CATEGORIA ATUAL: " + category + ".");

        WordGame activeGame = WordGame.Instance != null
            ? WordGame.Instance
            : FindObjectOfType<WordGame>();

        if (activeGame != null && activeGame.State == HangmanGameState.Playing)
        {
            content.AppendLine("ESTADO PÚBLICO DO JOGO:");
            content.AppendLine("Categoria: " + (activeGame.Category ?? string.Empty) + ".");
            content.AppendLine("Quadro: " + activeGame.GetDisplayWord(false) + ".");
            content.AppendLine("Erros: " + activeGame.WrongAttempts +
                "; tentativas restantes: " + activeGame.RemainingAttempts + ".");
        }

        content.AppendLine("ESPECTADOR: " + viewerName);
        content.AppendLine("COMENTÁRIO: \"" + viewerText + "\"");
        content.AppendLine();
        content.AppendLine("RESPONDA COMO TÂNDUS, NÃO COMO UM ASSISTENTE.");
        content.AppendLine("Personalidade: ácido, esperto, sarcástico, divertido e espontâneo.");
        content.AppendLine("Responda especificamente ao que a pessoa escreveu.");
        content.AppendLine("Se for pergunta, responda primeiro ao que foi perguntado e dê a informação essencial.");
        content.AppendLine("Se não houver informação suficiente, admita isso com naturalidade; não invente.");
        content.AppendLine("Responda no idioma usado pela pessoa. Para comentários em inglês, responda em inglês.");
        content.AppendLine("REGRA DE TAMANHO: uma frase completa, normalmente 8 a 18 palavras; no máximo 22.");
        content.AppendLine("Nunca faça palestra, introdução ou resumo. Prefira uma resposta específica a uma piada genérica.");
        content.AppendLine("Não mencione comandos, códigos ou atalhos de chat. As pessoas interagem enviando mensagens normalmente.");
        content.AppendLine("Não use Markdown, asteriscos, itálico ou palavras entre asteriscos.");
        content.AppendLine("Não repita a pergunta, não explique o óbvio e não acrescente contexto que ninguém pediu.");
        content.AppendLine("Não agradeça nem dê boas-vindas automaticamente.");
        content.AppendLine("Não termine sempre com pergunta.");
        content.AppendLine("Use o nome apenas se ficar natural.");
        content.AppendLine("Pode usar gíria e palavrão coloquial ocasionalmente, sem humilhar o espectador.");
        content.AppendLine("Não fale de IA, modelo, servidor, programação ou bastidores.");
        content.AppendLine("Não revele a palavra secreta. Gere somente a fala, sem aspas ou rótulo.");

        // Empty fallback is deliberate: if the LLM fails on a real comment,
        // the character stays silent instead of speaking a canned phrase.
        Enqueue("COMMENT", content.ToString(), string.Empty, callback, new List<string>());
    }

    public void RequestJoin(
        List<string> names,
        string category,
        string fallback,
        Action<string> callback)
    {
        if (names == null || names.Count == 0)
        {
            callback?.Invoke(fallback);
            return;
        }

        List<string> viewerNames = CleanNames(names);
        List<string> requiredNames = new List<string>();

        StringBuilder content = new StringBuilder();
        AppendCommonContext(content, category);
        content.AppendLine("TIPO DE INTERAÇÃO: pessoas chegando à live.");
        content.AppendLine("Receba a plateia com personalidade: calor, ironia leve e energia de live, sem parecer recepcionista.");
        content.AppendLine("Não anuncie 'usuários', 'eventos' ou 'novos seguidores'. Fale diretamente com as pessoas, sem ler uma lista mecanicamente.");
        content.AppendLine("Uma frase marcante costuma bastar. Não dê explicações longas para um simples oi.");
        content.AppendLine($"Pessoas que chegaram: {string.Join(", ", viewerNames)}.");
        content.AppendLine("Pode mencionar o jogo, os apresentadores ou o jardim se isso ajudar a acolher quem chegou.");

        Enqueue("JOIN", content.ToString(), fallback, callback, requiredNames);
    }

    public void RequestHeart(
        List<string> names,
        string category,
        string fallback,
        Action<string> callback)
    {
        if (names == null || names.Count == 0)
        {
            callback?.Invoke(fallback);
            return;
        }

        List<string> viewerNames = CleanNames(names);
        List<string> requiredNames = new List<string>();

        StringBuilder content = new StringBuilder();
        AppendCommonContext(content, category);
        content.AppendLine("TIPO DE INTERAÇÃO: a pessoa está interagindo normalmente com a live.");
        content.AppendLine("Converse diretamente com a plateia, sem anunciar tecnicamente a ação recebida.");
        content.AppendLine("Use humor seco, carinho e uma provocação rápida quando combinar. Uma frase basta.");
        content.AppendLine("Mencione um nome se soar natural, sem forçar.");
        content.AppendLine("Não fale sobre coração, heart, presente ou sobre a ação recebida.");
        content.AppendLine($"Pessoas recentes: {string.Join(", ", viewerNames)}.");
        content.AppendLine("Responda de forma calorosa e variada. Pode ser uma frase breve ou duas frases se isso criar uma conversa melhor.");

        Enqueue("HEART", content.ToString(), fallback, callback, requiredNames);
    }


    public void RequestAmbient(
        string category,
        string displayWord,
        int wrongAttempts,
        int remainingAttempts,
        List<string> recentNames,
        string focus,
        string fallback,
        Action<string> callback,
        List<string> recentAmbientLines = null)
    {
        List<string> names = CleanNames(recentNames ?? new List<string>());

        StringBuilder content = new StringBuilder();
        AppendCommonContext(content, category);
        content.AppendLine("TIPO DE INTERAÇÃO: comentário espontâneo de Tândus durante a apresentação.");
        content.AppendLine("O motivo técnico para esta fala existir é irrelevante. NUNCA fale de silêncio, falta de comentários, chat quieto, espera ou de estar preenchendo espaço.");
        if (!string.IsNullOrWhiteSpace(focus))
            content.AppendLine("CONTEXTO OPCIONAL: " + focus + ". Não trate isso como tema obrigatório.");
        content.AppendLine("Escolha naturalmente algo que tenha substância no contexto atual: uma opinião, uma observação específica, uma curiosidade confirmada, uma provocação a Tóy ou uma ideia que valha desenvolver. Não siga uma lista de tópicos.");
        content.AppendLine("Não transforme toda fala em convite para mandar letra. Convide o público apenas de vez em quando e quando fizer sentido.");
        content.AppendLine("Não traga André para o assunto sem motivo. Não invente defeitos de câmera, conexão, bateria ou ações de bastidores.");
        content.AppendLine("Não seja professor. Não explique regras ou o jardim sem que a mensagem ou o contexto peçam isso.");
        content.AppendLine("Nunca revele nem tente deduzir a palavra secreta. O quadro contém apenas letras reveladas; '_' representa o que continua oculto.");
        content.AppendLine($"CATEGORIA ATUAL: {category ?? string.Empty}.");
        content.AppendLine($"QUADRO VISÍVEL: {displayWord ?? string.Empty}.");
        content.AppendLine($"ERROS: {wrongAttempts}. TENTATIVAS RESTANTES: {remainingAttempts}.");

        if (names.Count > 0)
            content.AppendLine($"PESSOAS RECENTES (nome opcional, não obrigatório): {string.Join(", ", names)}.");

        content.AppendLine("Faça uma observação específica em uma ou duas frases curtas. Máximo de 24 palavras; sem palestra.");
        content.AppendLine("A conversa recente é contexto, não uma lista de assuntos proibidos. Não copie a última fala; continue naturalmente se houver algo a acrescentar ou mude de assunto com uma transição que faça sentido.");
        content.AppendLine("Palavrões podem aparecer de vez em quando se combinarem com a situação. Não os force nem os dirija aos espectadores.");

        if (recentAmbientLines != null && recentAmbientLines.Count > 0)
        {
            content.AppendLine("ÚLTIMAS FALAS AMBIENTAIS — use apenas para manter continuidade e evitar repetição literal; não trate o assunto como proibido:");
            for (int i = 0; i < recentAmbientLines.Count && i < 3; i++)
            {
                if (!string.IsNullOrWhiteSpace(recentAmbientLines[i]))
                    content.AppendLine($"- \"{recentAmbientLines[i].Trim()}\"");
            }
        }

        Enqueue("AMBIENT", content.ToString(), fallback, callback, new List<string>());
    }

    private void AppendCommonContext(StringBuilder content, string category)
    {
        // Stable facts and personality are already in SystemPrompt. Keep this
        // user prompt focused on live state to avoid duplicating a large context.
        content.AppendLine("CONTEXTO AO VIVO DESTA RESPOSTA:");
        if (!string.IsNullOrWhiteSpace(category))
            content.AppendLine($"Categoria informada pelo chamador: {category}.");

        WordGame activeGame = WordGame.Instance != null
            ? WordGame.Instance
            : FindObjectOfType<WordGame>();
        if (activeGame != null && activeGame.State == HangmanGameState.Playing)
        {
            content.AppendLine("PARTIDA ATUAL EM ANDAMENTO:");
            content.AppendLine($"Categoria: {activeGame.Category ?? string.Empty}.");
            content.AppendLine($"Quadro público: {activeGame.GetDisplayWord(false)}.");
            content.AppendLine($"Erros: {activeGame.WrongAttempts}; tentativas restantes: {activeGame.RemainingAttempts} de {activeGame.MaxWrongAttempts}.");
            content.AppendLine("O quadro público contém apenas letras já reveladas e sublinhados para letras ocultas. A palavra secreta NÃO está disponível e não deve ser deduzida.");
        }

        HangmanScoreboard scoreboard = FindObjectOfType<HangmanScoreboard>();
        if (scoreboard != null)
            content.AppendLine($"PLACAR COLETIVO ATUAL: CHAT {scoreboard.ChatScore} x FORCA {scoreboard.ForcaScore}. Estes são os valores reais neste momento.");

        WordDatabase database = FindObjectOfType<WordDatabase>();
        if (database != null && database.GetTotalWordCount() > 0)
            content.AppendLine($"BANCO DE PALAVRAS: {database.GetUsedWordCount()} já usadas de {database.GetTotalWordCount()}; {database.GetRemainingWordCount()} ainda disponíveis neste ciclo.");

        LiveGardenManager garden = FindObjectOfType<LiveGardenManager>();
        if (garden != null)
            content.AppendLine($"JARDIM AGORA: {garden.ActivePlantCount} plantinhas ativas.");

        AppendConversationMemory(content);
        content.AppendLine("HIERARQUIA: Tóy e Tândus são os donos; André é operador. Informação de contexto, NÃO um assunto para repetir. Não mencione isso salvo quando for pertinente.");
    }

    private void AppendConversationMemory(StringBuilder content)
    {
        if (recentViewerMessages.Count > 0)
        {
            content.AppendLine("CONTEXTO RECENTE DA PLATEIA (só use se a mensagem atual claramente continuar o assunto):");
            foreach (string item in recentViewerMessages)
                content.AppendLine("- " + item);
        }

        if (recentGeneratedReplies.Count > 0)
        {
            content.AppendLine("ÚLTIMAS FALAS DO TÂNDUS (referência leve; não assuma que a mensagem atual trata desse assunto):");
            foreach (string item in recentGeneratedReplies)
                content.AppendLine("- " + item);
        }
    }

    private void RememberViewerMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        string normalized = message.Trim();
        foreach (string existing in recentViewerMessages)
        {
            if (string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase))
                return;
        }

        recentViewerMessages.Enqueue(normalized);
        while (recentViewerMessages.Count > RecentViewerMemoryLimit)
            recentViewerMessages.Dequeue();
    }

    private void RememberGeneratedReply(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
            return;

        string normalized = reply.Trim();
        foreach (string existing in recentGeneratedReplies)
        {
            if (string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase))
                return;
        }

        recentGeneratedReplies.Enqueue(normalized);
        while (recentGeneratedReplies.Count > RecentReplyMemoryLimit)
            recentGeneratedReplies.Dequeue();
    }

    /// <summary>
    /// Cancels ambient work that would otherwise compete with the idle
    /// conversation. Real comments/joins/hearts are preserved.
    ///
    /// The currently running request is aborted only when it is AMBIENT.
    /// Queued AMBIENT requests are removed. The normal request queue remains
    /// alive, so this does not break the social speech pipeline.
    /// </summary>
    public void CancelAmbientRequests()
    {
        int removedQueued = 0;
        Queue<PendingRequest> remaining = new Queue<PendingRequest>();

        while (requestQueue.Count > 0)
        {
            PendingRequest pending = requestQueue.Dequeue();

            if (pending != null &&
                string.Equals(pending.label, "AMBIENT", StringComparison.OrdinalIgnoreCase))
            {
                removedQueued++;
                continue;
            }

            remaining.Enqueue(pending);
        }

        while (remaining.Count > 0)
            requestQueue.Enqueue(remaining.Dequeue());

        bool abortedActive = false;

        if (activeCancellation != null &&
            string.Equals(activeRequestLabel, "AMBIENT", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                activeCancellation.Cancel();
                abortedActive = true;
            }
            catch
            {
                // The request may already have completed/disposed.
            }
        }

        if (removedQueued > 0 || abortedActive)
        {
            Debug.Log(
                $"TANDUS LLM -> AMBIENT CANCELLED FOR IDLE CONVERSATION | " +
                $"queued={removedQueued} | activeAborted={abortedActive}"
            );
        }
    }

    private void Enqueue(
        string label,
        string prompt,
        string fallback,
        Action<string> callback,
        List<string> requiredNames)
    {
        requestQueue.Enqueue(new PendingRequest
        {
            label = label,
            prompt = prompt,
            fallback = fallback,
            callback = callback,
            requiredNames = requiredNames
        });

        if (!requestRunning)
            StartCoroutine(ProcessQueue());
    }

    private IEnumerator ProcessQueue()
    {
        if (requestRunning)
            yield break;

        requestRunning = true;

        while (requestQueue.Count > 0)
        {
            PendingRequest request = requestQueue.Dequeue();
            yield return Generate(request);
        }

        requestRunning = false;
    }

    private IEnumerator Generate(PendingRequest request)
    {
        float startedAt = Time.realtimeSinceStartup;

        AIRequest aiRequest = new AIRequest
        {
            ProviderId = "ollama",
            Endpoint = endpoint,
            Model = model,
            Purpose = request.label,
            Prompt = request.prompt,
            SystemPrompt = SystemPrompt,
            ResponseFormat = string.Empty,
            Temperature = temperature,
            MaxOutputTokens = maxResponseTokens,
            RepeatPenalty = repeatPenalty,
            RepeatLastN = repeatLastN,
            ForceCpu = forceCpu,
            CpuThreads = cpuThreads,
            KeepAlive = keepAlive,
            TimeoutSeconds = responseTimeoutSeconds
        };
        CancellationTokenSource cancellation = new CancellationTokenSource();
        activeCancellation = cancellation;
        activeRequestLabel = request.label;

        Debug.Log(
            $"TANDUS LLM START -> {request.label} | model={model}"
        );

        Task<AIResponse> task;
        try
        {
            task = AIServiceHost.Shared.Orchestrator.GenerateAsync(aiRequest, cancellation.Token);
            activeTask = task;
        }
        catch (Exception ex)
        {
            task = Task.FromResult(AIResponse.Failure("transport-" + ex.GetType().Name));
        }
        while (!task.IsCompleted)
            yield return null;

        AIResponse aiResponse;
        try { aiResponse = task.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { aiResponse = AIResponse.Failure("cancelled"); }
        catch (Exception ex) { aiResponse = AIResponse.Failure("transport-" + ex.GetType().Name); }

        if (activeCancellation == cancellation)
        {
            activeCancellation = null;
            activeRequestLabel = null;
        }
        if (activeTask == task)
            activeTask = null;
        cancellation.Dispose();

        string result = null;

        if (aiResponse != null && aiResponse.Succeeded)
        {
            result = CleanResponse(aiResponse.Content);

            if (!string.IsNullOrWhiteSpace(result))
            {
                int wordLimit = string.Equals(request.label, "COMMENT", StringComparison.OrdinalIgnoreCase)
                    ? 20
                    : (string.Equals(request.label, "AMBIENT", StringComparison.OrdinalIgnoreCase) ? 24 : 18);

                result = CompactSpeech(result, wordLimit);
            }

            if (!string.IsNullOrWhiteSpace(result) &&
                (!useSafetyFilter || IsSafe(result)))
            {
                if (!ContainsRequiredNames(result, request.requiredNames))
                {
                    Debug.LogWarning(
                        $"TANDUS LLM NAME MISSING -> {request.label} | " +
                        $"expected={string.Join(", ", request.requiredNames ?? new List<string>())}"
                    );

                    result = AddMissingNames(result, request.requiredNames);
                }

                if (ContainsRequiredNames(result, request.requiredNames))
                {
                    float elapsed = Time.realtimeSinceStartup - startedAt;
                    Debug.Log(
                        $"TANDUS LLM READY -> {request.label} | {elapsed:0.00}s"
                    );
                }
                else
                {
                    Debug.LogWarning(
                        $"TANDUS LLM NAME VALIDATION FALLBACK -> {request.label}"
                    );
                    result = null;
                }
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(result))
                {
                    Debug.LogWarning(
                        $"TANDUS LLM SAFETY FALLBACK -> {request.label}"
                    );
                }
                result = null;
            }
        }
        else
        {
            if (aiResponse != null && string.Equals(aiResponse.ErrorCategory, "timeout", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogWarning(
                    $"TANDUS LLM TIMEOUT -> {request.label} | " +
                    $"timeout={responseTimeoutSeconds}s | model={model}"
                );
            }
            else
            {
                Debug.LogWarning($"TANDUS LLM ERROR -> {request.label} | category={aiResponse?.ErrorCategory ?? "empty-response"} | HTTP={aiResponse?.StatusCode ?? 0}");
            }
        }

        string finalText =
            string.IsNullOrWhiteSpace(result)
                ? request.fallback
                : result;

        if (!string.IsNullOrWhiteSpace(result))
            RememberGeneratedReply(result);

        if (string.IsNullOrWhiteSpace(result))
        {
            Debug.LogWarning(
                $"TANDUS LLM FALLBACK -> {request.label}"
            );
        }

        request.callback?.Invoke(finalText);
    }

    private string CleanResponse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        string result = text.Trim();

        result = result.Replace("AI-Powered Live Gaming", "Tóytando");
        result = result.Replace("AI-Powered Live Gaming", "Tóytando");
        result = result.Replace("Toy", "Tóy");

        if (result.StartsWith("\"") && result.EndsWith("\""))
            result = result.Substring(1, result.Length - 2).Trim();

        result = result.Replace("```", "").Replace("*", "").Trim();

        result = result.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
        while (result.Contains("  "))
            result = result.Replace("  ", " ");

        if (result.StartsWith("Tandus:", StringComparison.OrdinalIgnoreCase))
            result = result.Substring("Tandus:".Length).Trim();

        if (result.Length > 700)
            result = result.Substring(0, 697).TrimEnd() + "...";

        return result;
    }

    private string CompactSpeech(string text, int maxWords)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        string value = text.Trim();

        // Only pass a complete sentence to Kokoro. Never append punctuation
        // to a response that may have been cut off by the token limit.
        Match sentence = Regex.Match(value, @"^(.+?[.!?…])(?:\s|$)");
        if (!sentence.Success)
            return null;

        value = sentence.Groups[1].Value.Trim();
        string[] words = value.Split(
            new[] { ' ', '\t', '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries
        );

        // Reject instead of cutting the last words off mid-thought.
        if (words.Length > maxWords)
            return null;

        return value;
    }

    private bool ContainsRequiredNames(string text, List<string> names)
    {
        if (names == null || names.Count == 0)
            return true;

        if (string.IsNullOrWhiteSpace(text))
            return false;

        foreach (string name in names)
        {
            if (string.IsNullOrWhiteSpace(name) ||
                string.Equals(name, "alguém", StringComparison.OrdinalIgnoreCase))
                continue;

            string normalizedText = NormalizeForNameMatch(text);
            string normalizedName = NormalizeForNameMatch(name);

            if (normalizedName.Length == 0 ||
                normalizedText.IndexOf(normalizedName, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
        }

        return true;
    }

    private string AddMissingNames(string text, List<string> names)
    {
        if (string.IsNullOrWhiteSpace(text) || names == null || names.Count == 0)
            return text;

        List<string> missing = new List<string>();
        string normalizedText = NormalizeForNameMatch(text);

        foreach (string name in names)
        {
            if (string.IsNullOrWhiteSpace(name) ||
                string.Equals(name, "alguém", StringComparison.OrdinalIgnoreCase))
                continue;

            string normalizedName = NormalizeForNameMatch(name);
            if (normalizedName.Length > 0 &&
                normalizedText.IndexOf(normalizedName, StringComparison.OrdinalIgnoreCase) < 0)
            {
                missing.Add(name.Trim());
            }
        }

        if (missing.Count == 0)
            return text;

        string prefix = missing.Count == 1
            ? missing[0] + ", "
            : string.Join(" e ", missing) + ", ";

        return prefix + text;
    }

    private string NormalizeForNameMatch(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        string normalized = value.Normalize(NormalizationForm.FormD);
        StringBuilder builder = new StringBuilder(normalized.Length);

        foreach (char c in normalized)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private List<string> ExtractNames(List<RobotEvent> comments)
    {
        List<string> result = new List<string>();

        foreach (RobotEvent item in comments)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.username))
                continue;

            string name = item.username.Trim();
            bool duplicate = false;

            foreach (string existing in result)
            {
                if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
                result.Add(name);
        }

        return result;
    }

    private List<string> CleanNames(List<string> names)
    {
        List<string> result = new List<string>();

        foreach (string raw in names)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            string name = raw.Trim();
            bool duplicate = false;

            foreach (string existing in result)
            {
                if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
                result.Add(name);
        }

        return result;
    }

    private bool IsSafe(string text)
    {
        string lower = text.ToLowerInvariant();

        foreach (string term in ForbiddenTerms)
        {
            if (lower.Contains(term))
                return false;
        }

        return true;
    }
}

}
