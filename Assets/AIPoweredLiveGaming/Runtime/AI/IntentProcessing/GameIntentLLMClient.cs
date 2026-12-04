using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace AIPoweredLiveGaming
{
    [Serializable]
    public sealed class GameIntentContext
    {
        public bool gameActive;
        public string category;
        public string maskedWord;
        public string usedLetters;
        public int remainingAttempts;
        public int roundId;
        public string platform;
    }

    [Serializable]
    public sealed class GameIntentLLMResult
    {
        public string intent;
        public string value;
        public float confidence;
        public string language;
    }

    /// <summary>
    /// Provider-neutral orchestration for ambiguous Hangman chat. It retains the
    /// callback API used by the parser while delegating transport and prompting.
    /// </summary>
    public sealed class GameIntentLLMClient : MonoBehaviour, IGameIntentService
    {
        private AIAndSpeechOrchestrator aiOrchestrator;
        private IPromptProvider<HangmanIntentPromptContext> promptProvider;
        private CancellationTokenSource activeCancellation;
        private Task activeTask;
        private int requestSerial;

        public bool IsBusy => activeTask != null;
        public string Model => AIServiceHost.Shared.Provider?.Model ?? "missing";
        public string Endpoint => AIServiceHost.Shared.Provider?.Endpoint ?? string.Empty;

        private void Awake()
        {
            InitializeServices();
        }

        public bool Classify(
            PendingGameChatMessage message,
            GameIntentContext context,
            Action<PendingGameChatMessage, GameIntentLLMResult> onSuccess,
            Action<PendingGameChatMessage, string> onFailure)
        {
            if (IsBusy || message == null || context == null)
                return false;

            if (!InitializeServices())
            {
                onFailure?.Invoke(message, "AI provider unavailable.");
                return true;
            }

            int serial = ++requestSerial;
            activeCancellation = new CancellationTokenSource();
            activeTask = ClassifyAsync(
                message,
                context,
                serial,
                activeCancellation,
                onSuccess,
                onFailure);
            return true;
        }

        public void AbortActive()
        {
            requestSerial++;
            CancellationTokenSource cancellation = activeCancellation;
            activeCancellation = null;
            activeTask = null;

            if (cancellation != null)
                cancellation.Cancel();
        }

        private void OnDestroy()
        {
            AbortActive();
        }

        private bool InitializeServices()
        {
            if (aiOrchestrator != null && promptProvider != null)
                return true;

            AIServiceHost host = AIServiceHost.Shared;
            if (host == null || host.Orchestrator == null)
                return false;

            aiOrchestrator = host.Orchestrator;
            promptProvider = new HangmanIntentPromptProvider();
            return true;
        }

        private async Task ClassifyAsync(
            PendingGameChatMessage message,
            GameIntentContext context,
            int serial,
            CancellationTokenSource cancellation,
            Action<PendingGameChatMessage, GameIntentLLMResult> onSuccess,
            Action<PendingGameChatMessage, string> onFailure)
        {
            float startedAt = Time.realtimeSinceStartup;
            CancellationToken token = cancellation.Token;

            try
            {
                AIRequest request = promptProvider.CreateRequest(
                    new HangmanIntentPromptContext { Message = message, Game = context });
                AIResponse response = await aiOrchestrator.GenerateAsync(request, token);

                if (serial != requestSerial || this == null)
                    return;

                if (response == null || !response.Succeeded)
                {
                    long status = response != null ? response.StatusCode : 0;
                    string category = response != null ? response.ErrorCategory : "empty-response";
                    Debug.LogWarning(
                        "GAME INTENT LLM FAILED | status=" + status +
                        " | category=" + category,
                        this);
                    onFailure?.Invoke(message, status > 0
                        ? "Ollama HTTP " + status + ": request failed"
                        : "Ollama request failed: " + category);
                    return;
                }

                GameIntentLLMResult parsed = ParseClassification(response.Content);
                if (parsed == null || string.IsNullOrWhiteSpace(parsed.intent))
                {
                    Debug.LogWarning("GAME INTENT LLM INVALID CLASSIFICATION | category=invalid-json", this);
                    onFailure?.Invoke(message, "Model returned invalid intent JSON.");
                    return;
                }

                float elapsed = Time.realtimeSinceStartup - startedAt;
                Debug.Log(
                    "GAME INTENT LLM -> " + parsed.intent +
                    " | confidence=" + parsed.confidence.ToString("0.00") +
                    " | language=" + (parsed.language ?? "unknown") +
                    " | " + elapsed.ToString("0.00") + "s",
                    this);
                onSuccess?.Invoke(message, parsed);
            }
            catch (OperationCanceledException)
            {
                // Round resets and component teardown intentionally suppress stale callbacks.
            }
            catch (Exception ex)
            {
                if (serial == requestSerial && this != null)
                {
                    Debug.LogWarning(
                        "GAME INTENT LLM FAILED | category=" + ex.GetType().Name,
                        this);
                    onFailure?.Invoke(message, "AI request failed: " + ex.GetType().Name);
                }
            }
            finally
            {
                if (serial == requestSerial && this != null)
                {
                    activeTask = null;
                    activeCancellation = null;
                }

                cancellation.Dispose();
            }
        }

        private static GameIntentLLMResult ParseClassification(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            string json = raw.Trim();
            json = json.Replace("<think>", string.Empty).Replace("</think>", string.Empty).Trim();

            string fence = new string((char)96, 3);
            if (json.StartsWith(fence, StringComparison.Ordinal))
            {
                int firstNewLine = json.IndexOf('\n');
                if (firstNewLine >= 0)
                    json = json.Substring(firstNewLine + 1);
                int closingFence = json.LastIndexOf(fence, StringComparison.Ordinal);
                if (closingFence >= 0)
                    json = json.Substring(0, closingFence);
                json = json.Trim();
            }

            int firstBrace = json.IndexOf('{');
            int lastBrace = json.LastIndexOf('}');
            if (firstBrace < 0 || lastBrace <= firstBrace)
                return null;

            json = json.Substring(firstBrace, lastBrace - firstBrace + 1);

            try
            {
                GameIntentLLMResult result = JsonUtility.FromJson<GameIntentLLMResult>(json);
                if (result == null)
                    return null;

                result.intent = (result.intent ?? string.Empty).Trim().ToUpperInvariant();
                result.value = string.IsNullOrWhiteSpace(result.value) ||
                               string.Equals(result.value, "null", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : result.value.Trim();
                result.language = (result.language ?? "unknown").Trim().ToLowerInvariant();
                result.confidence = Mathf.Clamp01(result.confidence);
                return result;
            }
            catch
            {
                return null;
            }
        }
    }
}
