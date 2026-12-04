using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace AIPoweredLiveGaming
{
    /// <summary>Unity transport adapter for the local Ollama generate API.</summary>
    public sealed class OllamaLLMProvider : MonoBehaviour, ILLMProvider
    {
        [Serializable]
        private sealed class GenerateOptions
        {
            public float temperature;
            public int num_predict;
            public float repeat_penalty;
            public int repeat_last_n;
            public int num_gpu;
            public int num_thread;
        }

        [Serializable]
        private sealed class GeneratePayload
        {
            public string model;
            public string prompt;
            public string system;
            public bool stream;
            public bool think;
            public string format;
            public string keep_alive;
            public GenerateOptions options;
        }

        [Serializable]
        private sealed class GenerateEnvelope
        {
            public string response;
            public string error;
        }

        [Header("Local Ollama")]
        [SerializeField] private string endpoint = "http://localhost:11434/api/generate";
        [SerializeField] private string model = "qwen3.5:4b-q4_K_M-cpu";

        public string Model => model;
        public string Endpoint => endpoint;

        public async Task<AIResponse> GenerateAsync(AIRequest request, CancellationToken cancellationToken)
        {
            if (request == null)
                return AIResponse.Failure("invalid-request");
            string requestEndpoint = string.IsNullOrWhiteSpace(request.Endpoint) ? endpoint : request.Endpoint;
            string requestModel = string.IsNullOrWhiteSpace(request.Model) ? model : request.Model;
            if (string.IsNullOrWhiteSpace(requestEndpoint) || string.IsNullOrWhiteSpace(requestModel))
                return AIResponse.Failure("provider-configuration");
            if (string.IsNullOrWhiteSpace(request.Prompt))
                return AIResponse.Failure("empty-prompt");

            cancellationToken.ThrowIfCancellationRequested();
            GeneratePayload payload = new GeneratePayload
            {
                model = requestModel,
                prompt = request.Prompt,
                system = request.SystemPrompt,
                stream = false,
                think = false,
                format = request.ResponseFormat ?? string.Empty,
                keep_alive = string.IsNullOrWhiteSpace(request.KeepAlive) ? "10m" : request.KeepAlive,
                options = new GenerateOptions
                {
                    temperature = request.Temperature,
                    num_predict = request.MaxOutputTokens,
                    repeat_penalty = request.RepeatPenalty,
                    repeat_last_n = request.RepeatLastN,
                    num_gpu = request.ForceCpu ? 0 : -1,
                    num_thread = request.CpuThreads
                }
            };

            string jsonPayload = JsonUtility.ToJson(payload);
            if (string.IsNullOrWhiteSpace(request.ResponseFormat))
                jsonPayload = jsonPayload.Replace("\"format\":\"\",", string.Empty);
            if (!request.IncludeCpuThreads)
                jsonPayload = jsonPayload.Replace(",\"num_thread\":0", string.Empty);
            byte[] body = Encoding.UTF8.GetBytes(jsonPayload);
            using (UnityWebRequest webRequest = new UnityWebRequest(requestEndpoint, UnityWebRequest.kHttpVerbPOST))
            {
                webRequest.uploadHandler = new UploadHandlerRaw(body);
                webRequest.downloadHandler = new DownloadHandlerBuffer();
                webRequest.timeout = Mathf.Clamp(request.TimeoutSeconds, 1, 120);
                webRequest.SetRequestHeader("Content-Type", "application/json; charset=utf-8");

                UnityWebRequestAsyncOperation operation = webRequest.SendWebRequest();
                try
                {
                    while (!operation.isDone)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    long statusCode = webRequest.responseCode;
                    if (webRequest.result != UnityWebRequest.Result.Success)
                    {
                        bool timedOut = webRequest.result == UnityWebRequest.Result.ConnectionError &&
                            !string.IsNullOrWhiteSpace(webRequest.error) &&
                            webRequest.error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0;
                        return AIResponse.Failure(timedOut ? "timeout" : "http-request", statusCode);
                    }

                    string responseBody = webRequest.downloadHandler != null
                        ? webRequest.downloadHandler.text
                        : string.Empty;
                    GenerateEnvelope envelope = JsonUtility.FromJson<GenerateEnvelope>(responseBody);
                    if (envelope == null || !string.IsNullOrWhiteSpace(envelope.error))
                        return AIResponse.Failure("invalid-response", statusCode);
                    if (string.IsNullOrWhiteSpace(envelope.response))
                        return AIResponse.Failure("empty-response", statusCode);

                    return AIResponse.Success(envelope.response, statusCode);
                }
                catch (OperationCanceledException)
                {
                    webRequest.Abort();
                    throw;
                }
                catch (Exception ex)
                {
                    return AIResponse.Failure("transport-" + ex.GetType().Name);
                }
            }
        }
    }
}
