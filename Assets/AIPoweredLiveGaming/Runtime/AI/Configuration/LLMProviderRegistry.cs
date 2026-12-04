using System;
using System.Collections.Generic;

namespace AIPoweredLiveGaming
{
    /// <summary>Resolves named LLM transports without coupling consumers to a provider implementation.</summary>
    public sealed class LLMProviderRegistry
    {
        private readonly Dictionary<string, ILLMProvider> providers =
            new Dictionary<string, ILLMProvider>(StringComparer.OrdinalIgnoreCase);

        public void Register(string providerId, ILLMProvider provider)
        {
            if (string.IsNullOrWhiteSpace(providerId))
                throw new ArgumentException("A provider ID is required.", nameof(providerId));
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            providers[providerId.Trim()] = provider;
        }

        public bool TryResolve(string providerId, out ILLMProvider provider)
        {
            provider = null;
            return !string.IsNullOrWhiteSpace(providerId) &&
                   providers.TryGetValue(providerId.Trim(), out provider);
        }
    }
}
