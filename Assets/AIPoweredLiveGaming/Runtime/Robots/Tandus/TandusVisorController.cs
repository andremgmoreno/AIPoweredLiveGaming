namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Controls the ESP-HI native EmojiWidget through the local XiaoZhi MCP bridge.
/// Event expressions are temporary and return to Winking. Speech expressions stay
/// active until the actual speech playback completes, then also return to Winking.
/// Network failures are recoverable and never stop the game loop.
/// </summary>
[DisallowMultipleComponent]
public sealed class TandusVisorController : MonoBehaviour
{
    public enum TandusEmotion
    {
        // Keep existing numeric values stable for scenes and serialized data.
        Happy = 0,
        Laughing = 1,
        Sad = 2,
        Angry = 3,
        Surprised = 4,
        Thinking = 5,
        Winking = 6,
        Relaxed = 7,
        Confused = 8,
        Embarrassed = 9,
        Funny = 10,
        Loving = 11,
        Confident = 12,
        Delicious = 13,
        Crying = 14,
        Sleepy = 15,
        Silly = 16,
        Shocked = 17,
        Neutral = 18,
        Cool = 19,
        Kissy = 20
    }

    [Serializable]
    private sealed class EmotionRequest
    {
        public string emotion;
    }

    [Serializable]
    private sealed class BridgeResponse
    {
        public bool success;
        public string emotion;
        public string device_emotion;
        public string error;
        public string message;
    }

    [Header("Local XiaoZhi MCP Bridge")]
    [SerializeField] private string bridgeBaseUrl = "http://127.0.0.1:8766";
    [SerializeField, Min(1)] private int requestTimeoutSeconds = 10;
    [SerializeField] private bool logSuccessfulRequests = true;

    [Header("Failure Protection")]
    [SerializeField, Min(0.5f)] private float baseRetryCooldown = 5f;
    [SerializeField, Min(1f)] private float maxRetryCooldown = 30f;

    [Header("Expression Behaviour")]
    [Tooltip("All temporary game/event expressions return to this idle face.")]
    [SerializeField] private TandusEmotion idleEmotion = TandusEmotion.Winking;
    [Tooltip("Background-only acknowledgement window used to start the expression hold timer after the visor applies the face. It never delays speech or movement.")]
    [SerializeField, Range(0f, 2f)] private float commandLeadWaitSeconds = 0.85f;

    private TandusEmotion currentEmotion = TandusEmotion.Winking;
    private bool hasCurrentEmotion = true;
    private bool isSpeaking;

    // Only the newest pending expression is retained while a request/retry is active.
    private string pendingEmotion;
    private bool requestRunning;
    private bool httpRequestInFlight;
    private bool shuttingDown;
    private int consecutiveFailures;
    private Coroutine returnToWinkingRoutine;

    public bool IsSending => requestRunning;
    public bool IsSpeakingFaceActive => isSpeaking;
    public bool HasPendingEmotion => !string.IsNullOrEmpty(pendingEmotion);
    public bool IsBusy => httpRequestInFlight || HasPendingEmotion;

    /// <summary>
    /// Background-only acknowledgement wait used by the temporary-expression
    /// timer, so its visible hold duration starts after the visor has applied
    /// the face when possible. Speech and choreography never await this method.
    /// </summary>
    public IEnumerator WaitForCommand()
    {
        float deadline = Time.realtimeSinceStartup + Mathf.Max(0f, commandLeadWaitSeconds);

        while (IsBusy && Time.realtimeSinceStartup < deadline && !shuttingDown)
            yield return null;
    }

    private void OnEnable()
    {
        shuttingDown = false;

        if (!hasCurrentEmotion)
        {
            currentEmotion = idleEmotion;
            hasCurrentEmotion = true;
        }

        QueueEmotion(ToApiEmotion(currentEmotion));
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        returnToWinkingRoutine = null;
        requestRunning = false;
        httpRequestInFlight = false;

        // A disabled controller must never leave a temporary or speaking face
        // stranded on the physical visor. Re-enable always starts from Winking.
        isSpeaking = false;
        currentEmotion = idleEmotion;
        hasCurrentEmotion = true;
        pendingEmotion = ToApiEmotion(idleEmotion);
    }

    private void OnApplicationQuit()
    {
        shuttingDown = true;
    }

    /// <summary>
    /// Immediately displays an expression without scheduling an automatic return.
    /// Primarily useful for explicit/manual visor commands.
    /// </summary>
    public void SetEmotion(TandusEmotion emotion)
    {
        StopReturnToWinking();
        currentEmotion = emotion;
        hasCurrentEmotion = true;
        QueueEmotion(ToApiEmotion(emotion));
    }

    public void SetEmotion(string emotionName)
    {
        if (string.Equals(emotionName, "speaking", StringComparison.OrdinalIgnoreCase))
        {
            BeginSpeaking(TandusEmotion.Confused);
            return;
        }

        if (Enum.TryParse(emotionName, true, out TandusEmotion emotion) &&
            Enum.IsDefined(typeof(TandusEmotion), emotion))
        {
            SetEmotion(emotion);
            return;
        }

        Debug.LogWarning($"[TANDUS VISOR] Unsupported emotion '{emotionName}'.", this);
    }

    /// <summary>
    /// Displays an event expression for the requested time, then returns to Winking.
    /// A new event replaces the previous timer. When called during speech, the event
    /// expression is shown but the speech end remains responsible for the final reset.
    /// </summary>
    public void ShowTemporaryEmotion(TandusEmotion emotion, float durationSeconds)
    {
        StopReturnToWinking();
        currentEmotion = emotion;
        hasCurrentEmotion = true;
        QueueEmotion(ToApiEmotion(emotion));

        if (isSpeaking || !isActiveAndEnabled || shuttingDown)
            return;

        returnToWinkingRoutine = StartCoroutine(
            ReturnToWinkingAfterCommand(Mathf.Max(0.1f, durationSeconds)));
    }

    /// <summary>
    /// Called immediately before Tandus starts a spoken line. The selected face
    /// stays stable for the complete line; there is no blinking/alternating cycle.
    /// </summary>
    public void BeginSpeaking(TandusEmotion speechEmotion)
    {
        StopReturnToWinking();
        isSpeaking = true;
        currentEmotion = speechEmotion;
        hasCurrentEmotion = true;
        QueueEmotion(ToApiEmotion(speechEmotion));
    }

    /// <summary>
    /// Called when the real Tandus AudioSource finishes (or playback fails).
    /// Always returns the visor to its idle Winking face.
    /// </summary>
    public void EndSpeaking()
    {
        isSpeaking = false;
        StopReturnToWinking();
        ReturnToWinkingNow();
    }

    /// <summary>Backwards-compatible entry point used by older callers.</summary>
    public void SetSpeaking(bool speaking)
    {
        if (speaking)
            BeginSpeaking(TandusEmotion.Confused);
        else
            EndSpeaking();
    }

    /// <summary>Backwards-compatible entry point; prepares a default speaking face.</summary>
    public void PrimeSpeakingExpression()
    {
        BeginSpeaking(TandusEmotion.Confused);
    }

    /// <summary>Restores the normal idle face immediately.</summary>
    public void SetIdle()
    {
        isSpeaking = false;
        StopReturnToWinking();
        ReturnToWinkingNow();
    }

    private IEnumerator ReturnToWinkingAfterCommand(float durationSeconds)
    {
        // Start the visible hold time after the visor has had a chance to apply
        // the new expression, not at the moment the HTTP request is enqueued.
        yield return WaitForCommand();
        yield return new WaitForSecondsRealtime(durationSeconds);
        returnToWinkingRoutine = null;

        if (!isSpeaking && !shuttingDown)
            ReturnToWinkingNow();
    }

    private void ReturnToWinkingNow()
    {
        currentEmotion = idleEmotion;
        hasCurrentEmotion = true;
        QueueEmotion(ToApiEmotion(idleEmotion));
    }

    private void StopReturnToWinking()
    {
        if (returnToWinkingRoutine == null)
            return;

        StopCoroutine(returnToWinkingRoutine);
        returnToWinkingRoutine = null;
    }

    private void QueueEmotion(string emotion)
    {
        if (shuttingDown)
            return;

        pendingEmotion = emotion;

        if (!requestRunning && isActiveAndEnabled)
            StartCoroutine(ProcessPendingEmotion());
    }

    private IEnumerator ProcessPendingEmotion()
    {
        requestRunning = true;

        while (!shuttingDown && isActiveAndEnabled && !string.IsNullOrEmpty(pendingEmotion))
        {
            string emotion = pendingEmotion;
            pendingEmotion = null;

            yield return SendEmotion(emotion);

            if (shuttingDown || !isActiveAndEnabled)
                break;

            if (consecutiveFailures > 0 && string.IsNullOrEmpty(pendingEmotion))
            {
                float multiplier = Mathf.Pow(2f, Mathf.Clamp(consecutiveFailures - 1, 0, 6));
                float cooldown = Mathf.Min(maxRetryCooldown, baseRetryCooldown * multiplier);
                float retryAt = Time.realtimeSinceStartup + cooldown;

                // A fresh event supersedes a failed old face immediately; do not
                // make the current event wait for the old command's retry delay.
                while (Time.realtimeSinceStartup < retryAt &&
                       string.IsNullOrEmpty(pendingEmotion) &&
                       !shuttingDown && isActiveAndEnabled)
                {
                    yield return null;
                }
            }
        }

        requestRunning = false;

        // A new request could have been queued at the end of the coroutine.
        if (!shuttingDown && isActiveAndEnabled && !string.IsNullOrEmpty(pendingEmotion))
            StartCoroutine(ProcessPendingEmotion());
    }

    private IEnumerator SendEmotion(string emotion)
    {
        if (!Uri.TryCreate(bridgeBaseUrl, UriKind.Absolute, out Uri baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            consecutiveFailures++;
            Debug.LogWarning("[TANDUS VISOR] Invalid Bridge Base URL. Expected an HTTP or HTTPS URL.", this);
            yield break;
        }

        string url = bridgeBaseUrl.TrimEnd('/') + "/emotion";
        var payload = new EmotionRequest { emotion = emotion };
        byte[] body = Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload));

        using (var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
        {
            request.uploadHandler = new UploadHandlerRaw(body);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = Mathf.Clamp(requestTimeoutSeconds, 1, 12);
            request.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
            request.SetRequestHeader("Accept", "application/json");

            httpRequestInFlight = true;
            yield return request.SendWebRequest();
            httpRequestInFlight = false;

            if (shuttingDown)
                yield break;

            string responseText = request.downloadHandler != null
                ? request.downloadHandler.text
                : string.Empty;

            if (request.result != UnityWebRequest.Result.Success)
            {
                consecutiveFailures++;
                Debug.LogWarning(
                    $"[TANDUS VISOR] Bridge unavailable; game continues. Emotion={emotion}, " +
                    $"HTTP={request.responseCode}, Error={request.error}. " +
                    $"Retry delay will increase up to {maxRetryCooldown:0.#}s.",
                    this);
                yield break;
            }

            BridgeResponse response = null;
            bool invalidResponse = false;

            try
            {
                response = JsonUtility.FromJson<BridgeResponse>(responseText);
            }
            catch (Exception ex)
            {
                invalidResponse = true;
                Debug.LogWarning($"[TANDUS VISOR] Invalid bridge response: {ex.Message}", this);
            }

            if (invalidResponse)
            {
                consecutiveFailures++;
                yield break;
            }

            if (response == null || !response.success)
            {
                consecutiveFailures++;
                Debug.LogWarning(
                    $"[TANDUS VISOR] XiaoZhi did not confirm '{emotion}'. Game continues. " +
                    $"Response={responseText}",
                    this);
                yield break;
            }

            consecutiveFailures = 0;

            if (logSuccessfulRequests)
            {
                Debug.Log(
                    $"[TANDUS VISOR] Emotion confirmed: {emotion} | " +
                    $"Device animation: {response.device_emotion}",
                    this);
            }
        }
    }

    private static string ToApiEmotion(TandusEmotion emotion)
    {
        return emotion.ToString().ToLowerInvariant();
    }

    [ContextMenu("Test Visor/Bridge Health")]
    private void TestBridgeHealth()
    {
        if (isActiveAndEnabled)
            StartCoroutine(CheckBridgeHealth());
    }

    private IEnumerator CheckBridgeHealth()
    {
        using (var request = UnityWebRequest.Get(bridgeBaseUrl.TrimEnd('/') + "/health"))
        {
            request.timeout = 3;
            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success)
                Debug.Log("[TANDUS VISOR] MCP bridge is online: " + request.downloadHandler.text, this);
            else
                Debug.LogWarning("[TANDUS VISOR] MCP bridge health check failed: " + request.error, this);
        }
    }

    [ContextMenu("Test Visor/Emotions/Neutral")]
    private void TestNeutral() => SetEmotion(TandusEmotion.Neutral);
    [ContextMenu("Test Visor/Emotions/Happy")]
    private void TestHappy() => SetEmotion(TandusEmotion.Happy);
    [ContextMenu("Test Visor/Emotions/Laughing")]
    private void TestLaughing() => SetEmotion(TandusEmotion.Laughing);
    [ContextMenu("Test Visor/Emotions/Funny")]
    private void TestFunny() => SetEmotion(TandusEmotion.Funny);
    [ContextMenu("Test Visor/Emotions/Sad")]
    private void TestSad() => SetEmotion(TandusEmotion.Sad);
    [ContextMenu("Test Visor/Emotions/Angry")]
    private void TestAngry() => SetEmotion(TandusEmotion.Angry);
    [ContextMenu("Test Visor/Emotions/Crying")]
    private void TestCrying() => SetEmotion(TandusEmotion.Crying);
    [ContextMenu("Test Visor/Emotions/Loving")]
    private void TestLoving() => SetEmotion(TandusEmotion.Loving);
    [ContextMenu("Test Visor/Emotions/Embarrassed")]
    private void TestEmbarrassed() => SetEmotion(TandusEmotion.Embarrassed);
    [ContextMenu("Test Visor/Emotions/Surprised")]
    private void TestSurprised() => SetEmotion(TandusEmotion.Surprised);
    [ContextMenu("Test Visor/Emotions/Shocked")]
    private void TestShocked() => SetEmotion(TandusEmotion.Shocked);
    [ContextMenu("Test Visor/Emotions/Thinking")]
    private void TestThinking() => SetEmotion(TandusEmotion.Thinking);
    [ContextMenu("Test Visor/Emotions/Winking")]
    private void TestWinking() => SetEmotion(TandusEmotion.Winking);
    [ContextMenu("Test Visor/Emotions/Cool")]
    private void TestCool() => SetEmotion(TandusEmotion.Cool);
    [ContextMenu("Test Visor/Emotions/Relaxed")]
    private void TestRelaxed() => SetEmotion(TandusEmotion.Relaxed);
    [ContextMenu("Test Visor/Emotions/Delicious")]
    private void TestDelicious() => SetEmotion(TandusEmotion.Delicious);
    [ContextMenu("Test Visor/Emotions/Kissy")]
    private void TestKissy() => SetEmotion(TandusEmotion.Kissy);
    [ContextMenu("Test Visor/Emotions/Confident")]
    private void TestConfident() => SetEmotion(TandusEmotion.Confident);
    [ContextMenu("Test Visor/Emotions/Sleepy")]
    private void TestSleepy() => SetEmotion(TandusEmotion.Sleepy);
    [ContextMenu("Test Visor/Emotions/Silly")]
    private void TestSilly() => SetEmotion(TandusEmotion.Silly);
    [ContextMenu("Test Visor/Emotions/Confused")]
    private void TestConfused() => SetEmotion(TandusEmotion.Confused);

    [ContextMenu("Test Visor/Speaking Face/Confused On")]
    private void TestSpeakingOn() => BeginSpeaking(TandusEmotion.Confused);
    [ContextMenu("Test Visor/Speaking Face/End - Winking")]
    private void TestSpeakingOff() => EndSpeaking();
    [ContextMenu("Test Visor/Temporary Expression/Shocked - 2 Seconds")]
    private void TestTemporaryShocked() => ShowTemporaryEmotion(TandusEmotion.Shocked, 2f);
}

}
