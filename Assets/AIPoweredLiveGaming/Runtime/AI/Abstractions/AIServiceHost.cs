using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace AIPoweredLiveGaming
{
    /// <summary>Owns the shared application AI service and its provider components.</summary>
    public sealed class AIServiceHost : MonoBehaviour
    {
        private static AIServiceHost instance;
        private IAIService service;
        private AIAndSpeechOrchestrator orchestrator;
        private SpeechOrchestrationService speechService;
        private LLMProviderRegistry providerRegistry;
        public ILLMProvider Provider { get; private set; }
        public AIAndSpeechOrchestrator Orchestrator
        {
            get
            {
                Initialize();
                return orchestrator;
            }
        }

        public static AIServiceHost Shared
        {
            get
            {
                if (instance != null)
                    return instance;

                instance = FindObjectOfType<AIServiceHost>();
                if (instance == null)
                {
                    GameObject host = new GameObject("AIServiceHost");
                    instance = host.AddComponent<AIServiceHost>();
                }

                return instance;
            }
        }

        public IAIService Service
        {
            get
            {
                Initialize();
                return service;
            }
        }

        public Task<AIResponse> GenerateAsync(AIRequest request, CancellationToken cancellationToken)
        {
            return Service.GenerateAsync(request, cancellationToken);
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
            Initialize();
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
        }

        private void Initialize()
        {
            if (service != null)
                return;

            providerRegistry = providerRegistry ?? new LLMProviderRegistry();
            OllamaLLMProvider ollamaProvider = null;
            MonoBehaviour[] components = FindObjectsOfType<MonoBehaviour>();
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] is ILLMProvider candidate)
                {
                    string providerId = candidate is OllamaLLMProvider
                        ? "ollama"
                        : candidate.GetType().Name;
                    providerRegistry.Register(providerId, candidate);
                    if (candidate is OllamaLLMProvider ollama)
                        ollamaProvider = ollama;
                }
            }

            if (ollamaProvider == null)
            {
                ollamaProvider = gameObject.AddComponent<OllamaLLMProvider>();
                providerRegistry.Register("ollama", ollamaProvider);
            }
            Provider = ollamaProvider;
            service = new AIService(providerRegistry);
            speechService = new SpeechOrchestrationService();
            orchestrator = new AIAndSpeechOrchestrator(service, speechService);
        }

        public void RegisterProvider(string providerId, ILLMProvider provider)
        {
            Initialize();
            providerRegistry.Register(providerId, provider);
        }
    }
}
