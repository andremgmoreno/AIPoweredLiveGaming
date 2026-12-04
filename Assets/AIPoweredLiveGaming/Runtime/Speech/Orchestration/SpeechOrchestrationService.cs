using UnityEngine;

namespace AIPoweredLiveGaming
{
    /// <summary>Routes requests into the existing robot-owned priority queues.</summary>
    public sealed class SpeechOrchestrationService
    {
        public bool TryEnqueue(SpeechRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Text))
                return false;

            MonoBehaviour[] components = Object.FindObjectsOfType<MonoBehaviour>();
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] is ISpeechService speechService &&
                    speechService.Target == request.Target && speechService.TryEnqueue(request))
                    return true;
            }
            return false;
        }

        public bool CancelPending(SpeechTarget target, int requestId)
        {
            MonoBehaviour[] components = Object.FindObjectsOfType<MonoBehaviour>();
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] is ISpeechService speechService &&
                    speechService.Target == target && speechService.CancelPending(requestId))
                    return true;
            }
            return false;
        }
    }
}
