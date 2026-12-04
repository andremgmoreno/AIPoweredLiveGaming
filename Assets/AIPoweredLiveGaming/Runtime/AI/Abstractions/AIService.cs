using System;
using System.Threading;
using System.Threading.Tasks;

namespace AIPoweredLiveGaming
{
    /// <summary>Provider-neutral orchestration boundary for text generation.</summary>
    public sealed class AIService : IAIService
    {
        private readonly LLMProviderRegistry providers;

        public AIService(ILLMProvider provider)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            providers = new LLMProviderRegistry();
            providers.Register("ollama", provider);
        }

        public AIService(LLMProviderRegistry providers)
        {
            this.providers = providers ?? throw new ArgumentNullException(nameof(providers));
        }

        public Task<AIResponse> GenerateAsync(AIRequest request, CancellationToken cancellationToken)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            cancellationToken.ThrowIfCancellationRequested();
            if (!providers.TryResolve(request.ProviderId, out ILLMProvider provider))
                return Task.FromResult(AIResponse.Failure("provider-unavailable"));
            return provider.GenerateAsync(request, cancellationToken);
        }
    }
}
