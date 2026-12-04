namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Dedicated Ollama client for Robot 1 idle generation.
/// Compact live dialogue, limited CPU threads and no main-thread blocking.
/// </summary>
public class Robot1LLMClient : MonoBehaviour
{
    [Header("Ollama")]
    [SerializeField] private string endpoint = "http://localhost:11434/api/generate";
    [SerializeField] private string model = "qwen3.5:4b-q4_K_M-cpu";
    [SerializeField] private bool forceCpu = true;

    [Header("Generation")]
    [SerializeField, Range(0.2f, 1.5f)] private float temperature = 0.85f;
    [SerializeField, Range(16, 96)] private int maxIdleResponseTokens = 64;
    [SerializeField, Range(1f, 1.5f)] private float repeatPenalty = 1.15f;
    [SerializeField, Range(16, 128)] private int repeatLastN = 64;
    [SerializeField, Range(2, 16)] private int cpuThreads = 6;
    [SerializeField] private string keepAlive = "10m";
    [SerializeField, Range(5, 30)] private int timeoutSeconds = 20;

    private CancellationTokenSource activeCancellation;
    private Task<AIResponse> activeTask;
    private Coroutine requestRoutine;
    private int requestSerial;

    public bool IsBusy => activeTask != null || requestRoutine != null;

    private void Awake()
    {
        Debug.Log(
            $"ROBOT 1 LLM CLIENT -> READY | model={model} | " +
            $"forceCpu={forceCpu} | num_gpu={(forceCpu ? 0 : -1)} | " +
            $"threads={cpuThreads} | maxTokens={maxIdleResponseTokens} | " +
            $"timeout={timeoutSeconds}s"
        );
    }

    private void OnDestroy()
    {
        Cancel();
    }

    public bool Generate(
        string prompt,
        string systemPrompt,
        string label,
        int token,
        Func<int> currentTokenProvider,
        Action<string> onSuccess,
        Action onFailure)
    {
        if (IsBusy)
        {
            Debug.LogWarning($"ROBOT 1 LLM BUSY -> REJECTED | {label}");
            return false;
        }

        if (string.IsNullOrWhiteSpace(prompt))
        {
            onFailure?.Invoke();
            return false;
        }

        int serial = ++requestSerial;
        requestRoutine = StartCoroutine(
            GenerateRoutine(
                prompt,
                systemPrompt,
                label,
                token,
                currentTokenProvider,
                serial,
                onSuccess,
                onFailure
            )
        );

        return true;
    }

    public void Cancel()
    {
        requestSerial++;

        CancellationTokenSource cancellation = activeCancellation;
        Task<AIResponse> task = activeTask;
        activeCancellation = null;
        activeTask = null;
        if (cancellation != null)
        {
            cancellation.Cancel();
            if (task == null || task.IsCompleted)
                cancellation.Dispose();
            else
                task.ContinueWith(_ => cancellation.Dispose());
        }

        if (requestRoutine != null)
        {
            StopCoroutine(requestRoutine);
            requestRoutine = null;
        }
    }

    private IEnumerator GenerateRoutine(
        string prompt,
        string systemPrompt,
        string label,
        int token,
        Func<int> currentTokenProvider,
        int serial,
        Action<string> onSuccess,
        Action onFailure)
    {
        float startedAt = Time.realtimeSinceStartup;

        string effectiveSystemPrompt = ToyPresenterPromptProfile.BuildLiveSystemPrompt(systemPrompt);

        AIRequest request = new AIRequest
        {
            ProviderId = "ollama",
            Endpoint = endpoint,
            Model = model,
            Purpose = label,
            Prompt = prompt,
            SystemPrompt = effectiveSystemPrompt,
            Temperature = temperature,
            MaxOutputTokens = maxIdleResponseTokens,
            RepeatPenalty = repeatPenalty,
            RepeatLastN = repeatLastN,
            ForceCpu = forceCpu,
            CpuThreads = cpuThreads,
            KeepAlive = keepAlive,
            TimeoutSeconds = timeoutSeconds
        };
        CancellationTokenSource cancellation = new CancellationTokenSource();
        activeCancellation = cancellation;
        Task<AIResponse> task;
        try
        {
            task = AIServiceHost.Shared.Orchestrator.GenerateAsync(request, cancellation.Token);
            activeTask = task;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"ROBOT 1 LLM FAILED -> {label} | category={ex.GetType().Name}");
            activeCancellation = null;
            cancellation.Dispose();
            requestRoutine = null;
            onFailure?.Invoke();
            yield break;
        }

        Debug.Log($"ROBOT 1 LLM START -> {label} | model={model} | threads={cpuThreads}");
        while (!task.IsCompleted)
            yield return null;

        if (activeTask == task)
            activeTask = null;
        if (activeCancellation == cancellation)
            activeCancellation = null;
        bool wasCancelled = cancellation.IsCancellationRequested;
        cancellation.Dispose();
        requestRoutine = null;

        if (serial != requestSerial || wasCancelled)
            yield break;
        if (currentTokenProvider != null && token != currentTokenProvider())
        {
            Debug.Log($"ROBOT 1 LLM STALE -> {label}");
            yield break;
        }

        AIResponse aiResponse;
        try { aiResponse = task.GetAwaiter().GetResult(); }
        catch (Exception ex)
        {
            Debug.LogWarning($"ROBOT 1 LLM FAILED -> {label} | category={ex.GetType().Name}");
            onFailure?.Invoke();
            yield break;
        }

        if (aiResponse == null || !aiResponse.Succeeded)
        {
            Debug.LogWarning($"ROBOT 1 LLM ERROR -> {label} | status={aiResponse?.StatusCode ?? 0} | category={aiResponse?.ErrorCategory ?? "empty-response"} | elapsed={Time.realtimeSinceStartup - startedAt:0.00}s");
            onFailure?.Invoke();
            yield break;
        }

        string text = CompactSpeech(CleanResponse(aiResponse.Content), 22);
        if (string.IsNullOrWhiteSpace(text))
        {
            Debug.LogWarning($"ROBOT 1 LLM EMPTY -> {label}");
            onFailure?.Invoke();
            yield break;
        }

        Debug.Log($"ROBOT 1 LLM READY -> {label} | {Time.realtimeSinceStartup - startedAt:0.00}s");
        onSuccess?.Invoke(text);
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

        if (result.StartsWith("Robot 1:", StringComparison.OrdinalIgnoreCase))
            result = result.Substring("Robot 1:".Length).Trim();

        if (result.StartsWith("Robot1:", StringComparison.OrdinalIgnoreCase))
            result = result.Substring("Robot1:".Length).Trim();

        return result;
    }

    private string CompactSpeech(string text, int maxWords)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        string value = text.Trim();
        int sentenceEnd = -1;

        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '.' || value[i] == '!' || value[i] == '?' || value[i] == '…')
            {
                sentenceEnd = i;
                break;
            }
        }

        // Never disguise a token-truncated fragment by appending a period.
        if (sentenceEnd < 0)
            return null;

        value = value.Substring(0, sentenceEnd + 1).Trim();
        string[] words = value.Split(
            new[] { ' ', '\t', '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries
        );

        // Do not cut a sentence in the middle. Reject overlong output instead.
        if (words.Length > maxWords)
            return null;

        return value;
    }
}

}
