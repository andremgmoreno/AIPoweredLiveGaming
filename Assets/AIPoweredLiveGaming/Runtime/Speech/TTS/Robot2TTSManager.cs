namespace AIPoweredLiveGaming
{
// AI-Powered Live Gaming ROBOT 2 TTS V1
// Kokoro-only pipeline. Independent from the Chatterbox/Toy TTS manager.
using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public class Robot2TTSManager : MonoBehaviour, IRobotSpeechOutput, ISpeechPlaybackStartNotifications
{
    public static Robot2TTSManager Instance { get; private set; }

    [Header("Kokoro")]
    [SerializeField] private string kokoroUrl = "http://127.0.0.1:7861/tts";
    // The live co-host voice is intentionally fixed to Santa.
    // This prevents an old serialized Inspector value such as pm_alex
    // from silently overriding the intended voice.
    [SerializeField] private string kokoroVoice = "pm_santa";
    [SerializeField, Range(0.5f, 2f)] private float kokoroSpeed = 1f;

    [Header("Playback")]
    [SerializeField, Range(0.2f, 3f)] private float playbackStartTimeout = 1.0f;
    [SerializeField, Range(0.10f, 1.0f)] private float playbackEndPadding = 0.20f;
    [SerializeField] private bool destroyClipsAfterPlayback = true;

    private Coroutine generationCoroutine;
    private CancellationTokenSource generationCancellation;
    private Task<KokoroTtsResponse> generationTask;
    private RobotSpeechJob generatingJob;
    private Coroutine playbackCoroutine;
    private RobotSpeechJob currentJob;
    private AudioClip currentClip;
    private int playbackToken;
    private RobotVoiceManager voiceManager;
    private Action<RobotSpeechJob, AudioClip> generationCallback;

    public bool IsGenerating => generationCoroutine != null;
    public bool IsSpeaking => playbackCoroutine != null;
    public bool IsSecondaryPipeline => true;

    private const string SantaVoiceId = "pm_santa";

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        voiceManager = FindObjectOfType<RobotVoiceManager>();

        // Force the intended co-host voice even when this component was
        // created from an older prefab/scene with pm_alex serialized.
        if (!string.Equals(kokoroVoice, SantaVoiceId, StringComparison.OrdinalIgnoreCase))
        {
            Debug.LogWarning(
                $"ROBOT 2 KOKORO VOICE OVERRIDE -> {kokoroVoice} -> {SantaVoiceId}"
            );
            kokoroVoice = SantaVoiceId;
        }

        Debug.Log(
            $"ROBOT 2 TTS V2 | KOKORO INDEPENDENT PIPELINE | voice={SantaVoiceId}"
        );
    }

    public bool GenerateSpeech(
        RobotSpeechJob job,
        Action<RobotSpeechJob, AudioClip> onReady)
    {
        if (job == null || string.IsNullOrWhiteSpace(job.Text))
            return false;

        if (generationCoroutine != null)
            return false;

        generationCallback = onReady;
        generationCoroutine = StartCoroutine(GenerateRoutine(job));
        return true;
    }

    private IEnumerator GenerateRoutine(RobotSpeechJob job)
    {
        job.State = RobotSpeechJob.JobState.Generating;
        generatingJob = job;
        float started = Time.realtimeSinceStartup;
        CancellationTokenSource cancellation = new CancellationTokenSource();
        generationCancellation = cancellation;
        Task<KokoroTtsResponse> task = null;
        Exception startError = null;
        try
        {
            task = KokoroTtsProvider.Shared.GenerateAsync(
                new KokoroTtsRequest
                {
                    Configuration = new KokoroTtsConfiguration
                    {
                        Endpoint = kokoroUrl,
                        Voice = SantaVoiceId,
                        Speed = kokoroSpeed,
                        TimeoutSeconds = 60
                    },
                    Text = job.Text.Trim(),
                    ClipName = $"Robot2Voice_{job.Id}"
                }, cancellation.Token);
            generationTask = task;
        }
        catch (Exception ex) { startError = ex; }

        Debug.Log($"ROBOT 2 KOKORO START [{job.Id}] voice={SantaVoiceId}");
        if (task != null)
            while (!task.IsCompleted)
                yield return null;

        KokoroTtsResponse response = null;
        Exception failure = startError;
        if (task != null)
        {
            try { response = task.GetAwaiter().GetResult(); }
            catch (Exception ex) { failure = ex; }
        }
        if (generationTask == task)
            generationTask = null;
        if (generationCancellation == cancellation)
            generationCancellation = null;
        bool wasCancelled = cancellation.IsCancellationRequested;
        cancellation.Dispose();
        generationCoroutine = null;

        AudioClip clip = response != null && response.Succeeded ? response.Clip : null;
        if (clip == null)
        {
            job.State = wasCancelled ? RobotSpeechJob.JobState.Cancelled : RobotSpeechJob.JobState.Failed;
            if (!wasCancelled)
                Debug.LogError($"ROBOT 2 KOKORO FAIL [{job.Id}] category={response?.ErrorCategory ?? failure?.GetType().Name ?? "provider-error"}");
        }
        else
        {
            job.AudioClip = clip;
            job.State = RobotSpeechJob.JobState.Ready;
            Debug.Log($"ROBOT 2 KOKORO READY [{job.Id}] {Time.realtimeSinceStartup - started:0.00}s clip={clip.length:0.00}s");
            Action<RobotSpeechJob, AudioClip> callback = generationCallback;
            generationCallback = null;
            callback?.Invoke(job, clip);
        }
        if (generationCoroutine == null)
            generationCallback = null;
        if (generatingJob == job)
            generatingJob = null;
    }

    // Backwards-compatible overload used by all existing Tandus speech.
    public bool PlayGenerated(
        RobotSpeechJob job,
        Action onComplete,
        Action<RobotSpeechJob> onFailed)
    {
        return PlayGenerated(job, onComplete, onFailed, null);
    }

    // Optional callback is invoked only after the AudioSource is confirmed
    // to be playing. Hall of Fame uses it to synchronize the castle entrance
    // with Tandus' actual super-gift audio start.
    public bool PlayGenerated(
        RobotSpeechJob job,
        Action onComplete,
        Action<RobotSpeechJob> onFailed,
        Action<RobotSpeechJob> onStarted)
    {
        if (job == null || job.AudioClip == null)
            return false;

        if (playbackCoroutine != null)
            return false;

        if (voiceManager == null)
            voiceManager = FindObjectOfType<RobotVoiceManager>();

        if (voiceManager != null && voiceManager.IsTandusSpeaking)
            return false;

        int token = ++playbackToken;
        playbackCoroutine = StartCoroutine(
            PlaybackRoutine(job, onComplete, onFailed, token, onStarted)
        );

        return true;
    }

    private IEnumerator PlaybackRoutine(
        RobotSpeechJob job,
        Action onComplete,
        Action<RobotSpeechJob> onFailed,
        int token,
        Action<RobotSpeechJob> onStarted)
    {
        currentJob = job;
        currentClip = job.AudioClip;
        job.State = RobotSpeechJob.JobState.Playing;

        if (voiceManager == null)
            voiceManager = FindObjectOfType<RobotVoiceManager>();

        if (voiceManager == null)
        {
            FailPlayback(job, onFailed);
            yield break;
        }

        voiceManager.SpeakTandus(currentClip);

        float deadline =
            Time.realtimeSinceStartup + playbackStartTimeout;

        while (Time.realtimeSinceStartup < deadline &&
               !voiceManager.IsTandusSpeaking)
        {
            yield return null;
        }

        if (!voiceManager.IsTandusSpeaking)
        {
            FailPlayback(job, onFailed);
            yield break;
        }

        Debug.Log(
            $"ROBOT 2 AUDIO START [{job.Id}] " +
            $"duration={currentClip.length:0.00}s"
        );

        try
        {
            onStarted?.Invoke(job);
        }
        catch (Exception ex)
        {
            // A presentation callback must not strand Tandus playback state.
            Debug.LogError(
                "ROBOT 2 PLAYBACK START LISTENER FAILED | category=" +
                ex.GetType().Name
            );
        }

        float end =
            Time.realtimeSinceStartup +
            currentClip.length +
            playbackEndPadding;

        while (Time.realtimeSinceStartup < end)
            yield return null;

        if (token != playbackToken || currentJob != job)
        {
            FailPlayback(job, onFailed);
            yield break;
        }

        AudioClip clip = currentClip;
        currentJob = null;
        currentClip = null;
        playbackCoroutine = null;

        try
        {
            onComplete?.Invoke();
        }
        catch (Exception ex)
        {
            // Keep clip cleanup reliable even if a consumer callback fails.
            Debug.LogError(
                "ROBOT 2 PLAYBACK COMPLETE LISTENER FAILED | category=" +
                ex.GetType().Name
            );
        }

        if (destroyClipsAfterPlayback && clip != null)
            Destroy(clip);
    }

    private void FailPlayback(
        RobotSpeechJob job,
        Action<RobotSpeechJob> onFailed)
    {
        currentJob = null;
        currentClip = null;
        playbackCoroutine = null;
        job.State = RobotSpeechJob.JobState.Failed;
        onFailed?.Invoke(job);
    }

    public void StopAll()
    {
        playbackToken++;

        if (playbackCoroutine != null)
        {
            StopCoroutine(playbackCoroutine);
            playbackCoroutine = null;
        }

        if (generationCoroutine != null)
        {
            StopCoroutine(generationCoroutine);
            generationCoroutine = null;
        }

        if (generatingJob != null && generatingJob.State == RobotSpeechJob.JobState.Generating)
            generatingJob.State = RobotSpeechJob.JobState.Cancelled;
        generatingJob = null;
        CancelGenerationRequest();

        if (voiceManager != null)
            voiceManager.Stop(RobotVoiceManager.Robot.Tandus);

        if (currentClip != null && destroyClipsAfterPlayback)
            Destroy(currentClip);

        currentJob = null;
        currentClip = null;
        generationCallback = null;
    }

    private void CancelGenerationRequest()
    {
        CancellationTokenSource cancellation = generationCancellation;
        Task<KokoroTtsResponse> task = generationTask;
        generationCancellation = null;
        generationTask = null;
        if (cancellation == null)
            return;
        cancellation.Cancel();
        if (task == null || task.IsCompleted)
        {
            if (task != null && task.Status == TaskStatus.RanToCompletion &&
                task.Result != null && task.Result.Clip != null)
                Destroy(task.Result.Clip);
            if (task != null && task.IsFaulted)
                _ = task.Exception;
            cancellation.Dispose();
        }
        else
        {
            task.ContinueWith(completed =>
            {
                if (completed.IsFaulted)
                    _ = completed.Exception;
                cancellation.Dispose();
            });
        }
    }

    private void OnDestroy()
    {
        // A duplicate manager can be destroyed by Awake while the active
        // singleton is still playing. Only the owner may stop Tandus audio.
        if (Instance != this)
            return;

        StopAll();
        Instance = null;
    }

}

}
