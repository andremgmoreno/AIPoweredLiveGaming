namespace AIPoweredLiveGaming
{
// AI-Powered Live Gaming ROBOT TTS V23
// DUAL KOKORO ROUTING + UNIQUE WAV CACHE + EXCLUSIVE PLAYBACK
using System;
using System.Threading.Tasks;
using System.Collections;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public class RobotTTSManager : MonoBehaviour, IRobotSpeechOutput
{
    public static RobotTTSManager Instance { get; private set; }

    [Header("Kokoro Servers")]
    [SerializeField] private string kokoroUrl = "http://127.0.0.1:7861/tts";
    private const string ToyKokoroUrl = "http://127.0.0.1:7862/tts";
    private const string ToyVoiceId = "pm_alex";
    private const string TandusVoiceId = "pm_santa";
    [SerializeField, Range(0.5f, 2f)] private float kokoroSpeed = 1f;

    [Header("Playback")]
    [SerializeField, Range(0.2f, 3f)] private float playbackStartTimeout = 1.0f;

    // One generation worker; the speech engine owns the job buffer.
    private const int workerCount = 1;

    private Coroutine generationCoroutine;
    private CancellationTokenSource generationCancellation;
    private Task<KokoroTtsResponse> generationTask;
    private RobotSpeechJob generatingJob;
    private Coroutine playbackCoroutine;
    private RobotSpeechJob currentPlayingJob;
    private AudioClip currentClip;
    private int playbackToken;
    private RobotVoiceManager voiceManager;
    private Action<RobotSpeechJob, AudioClip> generationCallback;
    private bool toyTalkSignalActive;

    /// <summary>
    /// Raised when the AudioSource has actually started playing a Robot speech job.
    /// This is intentionally emitted after the real playback-start check, not when
    /// playback is merely queued. Consumers can safely use this as the exact
    /// synchronization point for starting work that may run while the robot speaks.
    /// </summary>
    public event Action<RobotSpeechJob> PlaybackStarted;

    private string AudioCacheDirectory =>
        Path.Combine(
            Application.persistentDataPath,
            "RobotTTSCache"
        );

    public bool IsSpeaking { get; private set; }
    public bool IsGenerating => generationCoroutine != null;
    public bool IsSecondaryPipeline => false;
    public int ActiveWorkerCount => IsGenerating ? 1 : 0;
    public int WorkerCount => workerCount;
    public bool IsBusy => IsSpeaking || IsGenerating;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        voiceManager = FindObjectOfType<RobotVoiceManager>();
        Directory.CreateDirectory(AudioCacheDirectory);
        Debug.Log("ROBOT TTS V23 | DUAL KOKORO | TOY=7862 | TANDUS=7861 | ONE PLAYBACK");
    }

    /// <summary>
    /// Starts exactly one TTS generation. There is intentionally NO hidden
    /// generation queue here. RobotSpeechEngine owns the buffer and decides
    /// what gets generated next.
    /// </summary>
    public bool GenerateSpeech(
        RobotSpeechJob job,
        Action<RobotSpeechJob, AudioClip> onReady)
    {
        if (job == null || string.IsNullOrWhiteSpace(job.Text))
            return false;

        if (IsGenerating)
        {
            Debug.LogWarning(
                $"TTS GENERATE REJECTED -> already generating [{job.Id}]"
            );
            return false;
        }

        generationCallback = onReady;
        generationCoroutine = StartCoroutine(GenerateJob(job));
        return true;
    }

    private IEnumerator GenerateJob(RobotSpeechJob job)
    {
        bool isToy = job.Robot == RobotVoiceManager.Robot.Toy;
        string url = isToy ? ToyKokoroUrl : kokoroUrl;
        string voice = isToy ? ToyVoiceId : TandusVoiceId;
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
                        Endpoint = url,
                        Voice = voice,
                        Speed = kokoroSpeed,
                        TimeoutSeconds = 120
                    },
                    Text = PrepareText(job.Text),
                    ClipName = BuildClipName(job)
                }, cancellation.Token);
            generationTask = task;
        }
        catch (Exception ex) { startError = ex; }

        Debug.Log($"TTS GENERATE START [{job.Id}] {job.EventType}");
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
                Debug.LogError($"TTS GENERATE FAIL [{job.Id}] category={response?.ErrorCategory ?? failure?.GetType().Name ?? "provider-error"}");
        }
        else
        {
            if (response.WavData != null)
            {
                string savedPath = SaveWavForJob(job, response.WavData);
                Debug.Log($"TTS WAV SAVED [{job.Id}] -> {savedPath}");
            }
            job.AudioClip = clip;
            job.State = RobotSpeechJob.JobState.Ready;
            Debug.Log($"TTS GENERATE READY [{job.Id}] {Time.realtimeSinceStartup - started:0.00}s clip={clip.length:0.00}s");
            Action<RobotSpeechJob, AudioClip> callback = generationCallback;
            generationCallback = null;
            callback?.Invoke(job, clip);
        }
        if (generationCoroutine == null)
            generationCallback = null;
        if (generatingJob == job)
            generatingJob = null;
    }

    /// <summary>
    /// Starts playback only when the engine has confirmed that no other
    /// speech is playing. This method NEVER stops another playback.
    /// </summary>
    public bool PlayGenerated(
        RobotSpeechJob job,
        Action onComplete,
        Action<RobotSpeechJob> onFailed)
    {
        if (job == null || job.AudioClip == null)
        {
            Debug.LogError("TTS PLAY REJECTED -> missing job/audio");
            return false;
        }

        if (IsSpeaking || playbackCoroutine != null)
        {
            Debug.LogError(
                $"TTS PLAY REJECTED -> playback already active [{job.Id}]"
            );
            return false;
        }

        if (voiceManager == null)
            voiceManager = FindObjectOfType<RobotVoiceManager>();

        // Protect the AudioSource even if an unexpected legacy component,
        // animation, or external system is still touching it.
        if (voiceManager != null &&
            voiceManager.IsAnyRobotSpeaking)
        {
            Debug.LogWarning(
                $"TTS PLAY DEFERRED -> AudioSource already busy [{job.Id}]"
            );
            return false;
        }

        int token = ++playbackToken;

        playbackCoroutine =
            StartCoroutine(
                PlaybackRoutine(job, onComplete, onFailed, token)
            );

        return true;
    }

    private IEnumerator PlaybackRoutine(
        RobotSpeechJob job,
        Action onComplete,
        Action<RobotSpeechJob> onFailed,
        int token)
    {
        currentPlayingJob = job;
        currentClip = job.AudioClip;
        job.State = RobotSpeechJob.JobState.Playing;
        IsSpeaking = true;

        if (voiceManager == null)
            voiceManager = FindObjectOfType<RobotVoiceManager>();

        if (voiceManager == null)
        {
            Debug.LogError(
                "TTS PLAYBACK ERROR -> RobotVoiceManager not found"
            );

            FailPlayback(job, onFailed);
            yield break;
        }

        bool isToy =
            job.Robot == RobotVoiceManager.Robot.Toy;

        if (isToy)
            voiceManager.SpeakToy(currentClip);
        else
            voiceManager.SpeakTandus(currentClip);

        // Wait until Unity actually starts the AudioSource.
        float startDeadline =
            Time.realtimeSinceStartup +
            playbackStartTimeout;

        while (Time.realtimeSinceStartup < startDeadline &&
               !IsRobotSpeaking(isToy))
        {
            yield return null;
        }

        if (!IsRobotSpeaking(isToy))
        {
            Debug.LogError(
                $"TTS PLAYBACK DID NOT START [{job.Id}]"
            );

            FailPlayback(job, onFailed);
            yield break;
        }

        Debug.Log(
            $"ROBOT AUDIO START [{job.Id}] " +
            $"{job.EventType} {job.Letter} " +
            $"duration={currentClip.length:0.00}s"
        );

        // Lip-sync is signalled only for Toy and only after Unity confirms
        // that Toy's real AudioSource has started. Tandus is unchanged.
        if (isToy)
            BeginToyTalking(job);

        // This is the real AudioSource-start boundary. It is deliberately
        // fired only after Unity confirms that the robot is actually speaking.
        try
        {
            PlaybackStarted?.Invoke(job);
        }
        catch (Exception ex)
        {
            Debug.LogError("TTS playback listener failed | category=" + ex.GetType().Name);
        }

        // Gift: keep the speech visor for the first half, then switch to the heart.
        // Game Letter: keep the speech visor for the first half, then show the
        // letter on Toy's visor while the narration continues.
        // In both cases, only the visor changes; the AudioSource keeps playing.
        bool giftHeartTransitionPending =
            isToy && job.EventType == RobotEventType.Gift;

        bool letterDisplayTransitionPending =
            isToy && job.EventType == RobotEventType.Letter;

        bool visorTransitionPending =
            giftHeartTransitionPending || letterDisplayTransitionPending;

        float visorTransitionTime = visorTransitionPending
            ? Time.realtimeSinceStartup +
              (currentClip.length * (letterDisplayTransitionPending ? 0.30f : 0.50f))
            : float.MaxValue;

        while (IsRobotSpeaking(isToy))
        {
            if (visorTransitionPending &&
                Time.realtimeSinceStartup >= visorTransitionTime)
            {
                visorTransitionPending = false;

                if (giftHeartTransitionPending)
                {
                    Debug.Log(
                        $"[TOY GIFT] Switching speech visor to heart at 50% " +
                        $"of narration [{job.Id}]"
                    );
                }
                else
                {
                    Debug.Log(
                        $"[TOY LETTER] Showing letter {job.Letter} on visor at 30% " +
                        $"of narration [{job.Id}]"
                    );
                }

                // Gift: TALK_STOP -> GIFT_HEART.
                // Letter: TALK_STOP -> SHOW_LETTER:<letter>.
                // Neither sequence stops or pauses the narration audio.
                EndToyTalking(job);
            }

            yield return null;
        }

        Debug.Log(
            $"ROBOT AUDIO FINISHED [{job.Id}] " +
            $"{job.EventType} {job.Letter}"
        );

        if (isToy)
            EndToyTalking(job);
        else
            ToyMovementCoordinator.Instance?.OnTandusSpeechFinished();

        if (token != playbackToken ||
            currentPlayingJob != job)
        {
            Debug.LogWarning(
                $"TTS PLAYBACK COMPLETION STALE -> [{job.Id}]"
            );
            FailPlayback(job, onFailed);
            yield break;
        }

        FinishPlayback(job, onComplete);
    }

    private bool IsRobotSpeaking(bool isToy)
    {
        if (voiceManager == null)
            return false;

        return isToy
            ? voiceManager.IsToySpeaking
            : voiceManager.IsTandusSpeaking;
    }

    private void FailPlayback(
        RobotSpeechJob job,
        Action<RobotSpeechJob> onFailed)
    {
        if (job == null)
            return;

        job.State = RobotSpeechJob.JobState.Failed;

        if (job.Robot == RobotVoiceManager.Robot.Toy)
            EndToyTalking(job);
        else
            ToyMovementCoordinator.Instance?.OnTandusSpeechFinished();

        IsSpeaking = false;
        currentPlayingJob = null;
        currentClip = null;
        playbackCoroutine = null;

        onFailed?.Invoke(job);
    }

    private void BeginToyTalking(RobotSpeechJob job)
    {
        if (toyTalkSignalActive)
            return;

        ToyBluetoothClient bluetooth = ToyBluetoothClient.Instance;
        if (bluetooth == null)
        {
            Debug.LogWarning($"[TOY LIPSYNC] Bluetooth client missing [{job?.Id}]");
            return;
        }

        // Gifts keep their existing physical movement and queue order.
        // If the Toy is facing Tandus, the audience turn is queued AFTER the
        // gift gesture so GIFT_MOVE starts exactly as it did before.
        if (job != null && job.EventType == RobotEventType.Gift)
            ToyMovementCoordinator.Instance?.OnGift();

        // Keep looking at Tandus after Tandus speaks. Only turn back when
        // Toy's own real AudioSource has actually started playing.
        // RequestFacing coalesces this into a no-op if Toy already faces audience.
        ToyMovementCoordinator.Instance?.LookAtAudience();

        toyTalkSignalActive = true;
        _ = bluetooth.SendCommandAsync("TALK_START");
        Debug.Log($"[TOY LIPSYNC] TALK_START [{job?.Id}]");
    }

    private void EndToyTalking(RobotSpeechJob job)
    {
        if (!toyTalkSignalActive)
            return;

        // Clear first so duplicate cleanup paths cannot send duplicate stops.
        toyTalkSignalActive = false;

        ToyBluetoothClient bluetooth = ToyBluetoothClient.Instance;
        if (bluetooth != null)
        {
            if (job != null && job.EventType == RobotEventType.Gift)
            {
                _ = SendGiftHeartAsync(bluetooth, job);
            }
            else if (job != null &&
                     job.EventType == RobotEventType.Letter)
            {
                _ = SendLetterVisorAsync(bluetooth, job);
            }
            else
            {
                _ = bluetooth.SendCommandAsync("TALK_STOP");
            }
        }

        Debug.Log($"[TOY LIPSYNC] TALK_STOP [{job?.Id}]");
    }


    private async Task SendGiftHeartAsync(
        ToyBluetoothClient bluetooth,
        RobotSpeechJob job)
    {
        try
        {
            // Preserve BLE command order: stop the speech visor first, then
            // show the heart. This changes only the visor; audio keeps playing.
            await bluetooth.SendCommandAsync("TALK_STOP");
            await bluetooth.SendCommandAsync("GIFT_HEART");
            Debug.Log($"[TOY GIFT] HEART DISPLAYED DURING NARRATION [{job.Id}]");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[TOY GIFT] Could not display heart [{job?.Id}] | category={ex.GetType().Name}");
        }
    }

    private async Task SendLetterVisorAsync(
        ToyBluetoothClient bluetooth,
        RobotSpeechJob job)
    {
        try
        {
            // Stop the talking animation before placing the letter on the visor.
            await bluetooth.SendCommandAsync("TALK_STOP");

            // Send the visor command through the same connected Bluetooth
            // client used for TALK_STOP. Do not route this display-only command
            // through ToyMovementCoordinator, whose connection guard can
            // reject it independently. This does not enqueue or trigger a move.
            string letter = char.ToUpperInvariant(job.Letter).ToString();
            await bluetooth.SendCommandAsync("SHOW_LETTER:" + letter);

            Debug.Log(
                $"[TOY LETTER] SHOW_LETTER SENT DURING NARRATION [{job.Id}] " +
                $"-> {letter}"
            );
        }
        catch (Exception ex)
        {
            Debug.LogWarning(
                $"[TOY LETTER] Could not display letter [{job?.Id}]: {ex.Message}"
            );
        }
    }

    private void FinishPlayback(
        RobotSpeechJob job,
        Action onComplete)
    {
        job.State = RobotSpeechJob.JobState.Completed;

        IsSpeaking = false;
        currentPlayingJob = null;
        currentClip = null;
        playbackCoroutine = null;

        // RobotSpeechEngine owns clip lifetime.
        onComplete?.Invoke();
    }

    public void StopAll()
    {
        playbackToken++;

        if (playbackCoroutine != null)
        {
            StopCoroutine(playbackCoroutine);
            playbackCoroutine = null;
        }

        if (toyTalkSignalActive)
            EndToyTalking(currentPlayingJob);
        else if (currentPlayingJob != null &&
                 currentPlayingJob.Robot == RobotVoiceManager.Robot.Tandus)
            ToyMovementCoordinator.Instance?.OnTandusSpeechFinished();

        if (voiceManager != null)
            voiceManager.StopAll();

        currentClip = null;
        currentPlayingJob = null;
        IsSpeaking = false;

        if (generationCoroutine != null)
        {
            StopCoroutine(generationCoroutine);
            generationCoroutine = null;
        }

        if (generatingJob != null && generatingJob.State == RobotSpeechJob.JobState.Generating)
            generatingJob.State = RobotSpeechJob.JobState.Cancelled;
        generatingJob = null;
        CancelGenerationRequest();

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

    private string BuildClipName(RobotSpeechJob job)
    {
        if (job == null)
            return "RobotVoice_unknown";

        string type = job.EventType.ToString();

        string letter =
            job.EventType == RobotEventType.Letter
                ? "_" + char.ToUpperInvariant(job.Letter)
                : string.Empty;

        return
            $"RobotVoice_{job.Id:0000}_{type}{letter}";
    }

    private string SaveWavForJob(
        RobotSpeechJob job,
        byte[] wavBytes)
    {
        Directory.CreateDirectory(AudioCacheDirectory);

        string fileName =
            BuildClipName(job) +
            "_" +
            DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") +
            ".wav";

        string path =
            Path.Combine(
                AudioCacheDirectory,
                fileName
            );

        File.WriteAllBytes(path, wavBytes);
        return path;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        StopAll();
    }

    private string PrepareText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        return text
            .Replace("Toy", "Tói")
            .Replace("toy", "tói");
    }

}

}
