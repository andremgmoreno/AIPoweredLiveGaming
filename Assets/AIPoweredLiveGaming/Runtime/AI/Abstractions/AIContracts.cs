using System;
using System.Threading;
using System.Threading.Tasks;

namespace AIPoweredLiveGaming
{
    public sealed class AIRequest
    {
        public string ProviderId { get; set; } = "ollama";
        public string Endpoint { get; set; }
        public string Model { get; set; }
        public string Purpose { get; set; }
        public string SystemPrompt { get; set; }
        public string Prompt { get; set; }
        public string ResponseFormat { get; set; } = "json";
        public string KeepAlive { get; set; } = "10m";
        public float Temperature { get; set; } = 0.1f;
        public int MaxOutputTokens { get; set; } = 72;
        public float RepeatPenalty { get; set; } = 1.05f;
        public int RepeatLastN { get; set; } = 48;
        public bool ForceCpu { get; set; } = true;
        public int CpuThreads { get; set; } = 6;
        public bool IncludeCpuThreads { get; set; } = true;
        public int TimeoutSeconds { get; set; } = 18;
    }

    public sealed class AIResponse
    {
        public bool Succeeded { get; private set; }
        public string Content { get; private set; }
        public long StatusCode { get; private set; }
        public string ErrorCategory { get; private set; }

        private AIResponse() { }

        public static AIResponse Success(string content, long statusCode)
        {
            return new AIResponse
            {
                Succeeded = true,
                Content = content ?? string.Empty,
                StatusCode = statusCode
            };
        }

        public static AIResponse Failure(string category, long statusCode = 0)
        {
            return new AIResponse
            {
                Succeeded = false,
                Content = string.Empty,
                StatusCode = statusCode,
                ErrorCategory = string.IsNullOrWhiteSpace(category) ? "unknown" : category
            };
        }
    }

    public interface IAIService
    {
        Task<AIResponse> GenerateAsync(AIRequest request, CancellationToken cancellationToken);
    }

    public interface ILLMProvider
    {
        string Model { get; }
        string Endpoint { get; }
        Task<AIResponse> GenerateAsync(AIRequest request, CancellationToken cancellationToken);
    }

    public interface IPromptProvider<in TContext>
    {
        AIRequest CreateRequest(TContext context);
    }

    public interface IGameIntentService
    {
        bool IsBusy { get; }
        string Model { get; }
        void AbortActive();
        bool Classify(
            PendingGameChatMessage message,
            GameIntentContext context,
            Action<PendingGameChatMessage, GameIntentLLMResult> onSuccess,
            Action<PendingGameChatMessage, string> onFailure);
    }
}
