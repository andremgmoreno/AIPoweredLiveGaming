namespace AIPoweredLiveGaming
{
using UnityEngine;

/// <summary>
/// Mirrors the real Tandus AudioSource state to the visor.
/// This keeps the speaking face synchronized with actual playback rather than
/// with LLM/TTS generation or with a queued speech job.
/// </summary>
[DisallowMultipleComponent]
public sealed class TandusSpeechExpressionController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private RobotVoiceManager voiceManager;
    [SerializeField] private TandusVisorController visor;
    [SerializeField] private bool logTransitions = true;

    private bool initialized;
    private bool lastSpeaking;

    private void Awake() => ResolveReferences();

    private void Start()
    {
        ResolveReferences();
        bool speakingNow = voiceManager != null && voiceManager.IsTandusSpeaking;
        initialized = true;
        lastSpeaking = speakingNow;

        // Handle scene startup during an already-running Tandus audio clip.
        if (speakingNow && visor != null)
            visor.SetSpeaking(true);
    }

    private void Update()
    {
        ResolveReferences();
        if (voiceManager == null || visor == null)
            return;

        bool speakingNow = voiceManager.IsTandusSpeaking;
        if (!initialized)
        {
            initialized = true;
            lastSpeaking = speakingNow;
            if (speakingNow)
                visor.SetSpeaking(true);
            return;
        }

        if (speakingNow == lastSpeaking)
            return;

        lastSpeaking = speakingNow;
        visor.SetSpeaking(speakingNow);

        if (logTransitions)
            Debug.Log(speakingNow
                ? "[TANDUS FACE] Actual audio started -> speaking expression."
                : "[TANDUS FACE] Actual audio ended -> restore game expression.", this);
    }

    private void ResolveReferences()
    {
        if (voiceManager == null)
            voiceManager = FindObjectOfType<RobotVoiceManager>();
        if (visor == null)
            visor = FindObjectOfType<TandusVisorController>();
    }

    private void OnDisable()
    {
        if (lastSpeaking && visor != null)
            visor.SetSpeaking(false);
        lastSpeaking = false;
        initialized = false;
    }
}

}
