using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace AIPoweredLiveGaming
{
    public interface IKokoroTtsProvider
    {
        bool IsGenerating { get; }
        Task<KokoroTtsResponse> GenerateAsync(KokoroTtsRequest request, CancellationToken cancellationToken);
    }

    public sealed class KokoroTtsRequest
    {
        public KokoroTtsConfiguration Configuration;
        public string Text;
        public string ClipName;
    }

    public sealed class KokoroTtsResponse
    {
        public bool Succeeded { get; private set; }
        public byte[] WavData { get; private set; }
        public AudioClip Clip { get; private set; }
        public string ErrorCategory { get; private set; }

        public static KokoroTtsResponse Success(byte[] wavData, AudioClip clip)
        {
            return new KokoroTtsResponse { Succeeded = true, WavData = wavData, Clip = clip };
        }

        public static KokoroTtsResponse Failure(string category)
        {
            return new KokoroTtsResponse { ErrorCategory = category ?? "unknown" };
        }
    }

    /// <summary>Shared Kokoro transport and WAV decoder. Clip creation stays on Unity's main thread.</summary>
    public sealed class KokoroTtsProvider : MonoBehaviour, IKokoroTtsProvider
    {
        private static KokoroTtsProvider instance;
        private int activeRequests;
        public bool IsGenerating => Volatile.Read(ref activeRequests) > 0;

        public static KokoroTtsProvider Shared
        {
            get
            {
                if (instance != null)
                    return instance;
                instance = FindObjectOfType<KokoroTtsProvider>();
                if (instance == null)
                {
                    GameObject host = new GameObject("KokoroTtsProvider");
                    instance = host.AddComponent<KokoroTtsProvider>();
                }
                return instance;
            }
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
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
        }

        public async Task<KokoroTtsResponse> GenerateAsync(
            KokoroTtsRequest request,
            CancellationToken cancellationToken)
        {
            if (request == null || request.Configuration == null ||
                string.IsNullOrWhiteSpace(request.Configuration.Endpoint) ||
                string.IsNullOrWhiteSpace(request.Text) || string.IsNullOrWhiteSpace(request.Configuration.Voice))
                return KokoroTtsResponse.Failure("invalid-request");

            cancellationToken.ThrowIfCancellationRequested();
            byte[] body = Encoding.UTF8.GetBytes(JsonUtility.ToJson(new Payload
            {
                text = request.Text,
                voice = request.Configuration.Voice,
                speed = request.Configuration.Speed
            }));

            using (UnityWebRequest webRequest = new UnityWebRequest(request.Configuration.Endpoint, UnityWebRequest.kHttpVerbPOST))
            {
                webRequest.uploadHandler = new UploadHandlerRaw(body);
                webRequest.downloadHandler = new DownloadHandlerBuffer();
                webRequest.timeout = Mathf.Clamp(request.Configuration.TimeoutSeconds, 1, 120);
                webRequest.SetRequestHeader("Content-Type", "application/json");
                Interlocked.Increment(ref activeRequests);
                try
                {
                    UnityWebRequestAsyncOperation operation = webRequest.SendWebRequest();
                    while (!operation.isDone)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    if (webRequest.result != UnityWebRequest.Result.Success)
                    {
                        bool timeout = webRequest.result == UnityWebRequest.Result.ConnectionError &&
                            !string.IsNullOrWhiteSpace(webRequest.error) &&
                            webRequest.error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0;
                        return KokoroTtsResponse.Failure(timeout ? "timeout" : "http-request");
                    }

                    byte[] wav = webRequest.downloadHandler != null ? webRequest.downloadHandler.data : null;
                    AudioClip clip = DecodeWav(wav, request.ClipName);
                    if (cancellationToken.IsCancellationRequested)
                    {
                        if (clip != null)
                            Destroy(clip);
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                    return clip != null
                        ? KokoroTtsResponse.Success(wav, clip)
                        : KokoroTtsResponse.Failure("invalid-wav");
                }
                catch (OperationCanceledException)
                {
                    webRequest.Abort();
                    throw;
                }
                catch (Exception ex)
                {
                    return KokoroTtsResponse.Failure("transport-" + ex.GetType().Name);
                }
                finally
                {
                    Interlocked.Decrement(ref activeRequests);
                }
            }
        }

        private static AudioClip DecodeWav(byte[] wavData, string clipName)
        {
            if (wavData == null || wavData.Length < 44)
                return null;
            try
            {
                using (MemoryStream stream = new MemoryStream(wavData))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    if (new string(reader.ReadChars(4)) != "RIFF") return null;
                    reader.ReadInt32();
                    if (new string(reader.ReadChars(4)) != "WAVE") return null;
                    ushort channels = 0, bits = 0;
                    int sampleRate = 0;
                    byte[] pcm = null;
                    while (stream.Position + 8 <= stream.Length)
                    {
                        string id = new string(reader.ReadChars(4));
                        int size = reader.ReadInt32();
                        if (size < 0 || stream.Position + size > stream.Length) return null;
                        if (id == "fmt ")
                        {
                            ushort format = reader.ReadUInt16();
                            channels = reader.ReadUInt16();
                            sampleRate = reader.ReadInt32();
                            reader.ReadInt32();
                            reader.ReadUInt16();
                            bits = reader.ReadUInt16();
                            if (size > 16) reader.ReadBytes(size - 16);
                            if (format != 1) return null;
                        }
                        else if (id == "data")
                        {
                            pcm = reader.ReadBytes(size);
                            break;
                        }
                        else reader.ReadBytes(size);
                    }
                    if (pcm == null || channels == 0 || sampleRate == 0 || bits != 16)
                        return null;
                    int sampleCount = pcm.Length / 2;
                    float[] samples = new float[sampleCount];
                    for (int i = 0; i < sampleCount; i++)
                        samples[i] = BitConverter.ToInt16(pcm, i * 2) / 32768f;
                    int frames = sampleCount / channels;
                    AudioClip clip = AudioClip.Create(
                        string.IsNullOrWhiteSpace(clipName) ? "KokoroSpeech" : clipName,
                        frames, channels, sampleRate, false);
                    clip.SetData(samples, 0);
                    return clip;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("KOKORO WAV DECODE FAILED | category=" + ex.GetType().Name);
                return null;
            }
        }

        [Serializable]
        private sealed class Payload
        {
            public string text;
            public string voice;
            public float speed;
        }
    }
}
