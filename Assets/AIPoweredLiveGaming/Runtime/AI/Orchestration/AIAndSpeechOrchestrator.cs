using System;
using System.Threading;
using System.Threading.Tasks;

namespace AIPoweredLiveGaming
{
    /// <summary>Coordinates shared AI generation with the existing robot speech queues.</summary>
    public sealed class AIAndSpeechOrchestrator
    {
        private readonly IAIService aiService;
        private readonly SpeechOrchestrationService speechService;

        public AIAndSpeechOrchestrator(IAIService aiService, SpeechOrchestrationService speechService)
        {
            this.aiService = aiService ?? throw new ArgumentNullException(nameof(aiService));
            this.speechService = speechService ?? throw new ArgumentNullException(nameof(speechService));
        }

        public Task<AIResponse> GenerateAsync(AIRequest request, CancellationToken cancellationToken)
        {
            return aiService.GenerateAsync(request, cancellationToken);
        }

        public async Task<AIResponse> GenerateAndQueueSpeechAsync(
            AIRequest request,
            SpeechRequest speechRequest,
            CancellationToken cancellationToken)
        {
            if (speechRequest == null)
                return AIResponse.Failure("invalid-speech-request");

            AIResponse response = await aiService.GenerateAsync(request, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (response == null || !response.Succeeded)
                return response ?? AIResponse.Failure("empty-response");
            if (string.IsNullOrWhiteSpace(response.Content))
                return AIResponse.Failure("empty-response", response.StatusCode);

            speechRequest.Text = response.Content;
            return speechService.TryEnqueue(speechRequest)
                ? response
                : AIResponse.Failure("speech-queue-rejected", response.StatusCode);
        }

        public bool TryEnqueueSpeech(SpeechRequest speechRequest)
        {
            return speechService.TryEnqueue(speechRequest);
        }

        public bool CancelPendingSpeech(SpeechTarget target, int requestId)
        {
            return speechService.CancelPending(target, requestId);
        }
    }
}
