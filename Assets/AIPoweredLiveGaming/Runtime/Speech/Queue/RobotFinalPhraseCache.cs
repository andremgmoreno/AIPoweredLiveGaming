namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Persistent end-of-round phrase cache for Toy/Chatterbox.
///
/// - Existing WAV files are loaded from Application.persistentDataPath.
/// - Only phrases whose WAV is missing or unreadable are generated.
/// - ALL missing phrases are generated at startup, before normal Robot 1
///   speech generation/playback is allowed to continue.
/// - Live events are still collected and buffered during the warmup.
/// - Cached master AudioClips stay in memory and are cloned for playback.
/// </summary>
[AddComponentMenu("Scripts/Robot Final Phrase Cache")]
public class RobotFinalPhraseCache : MonoBehaviour
{
    [Header("Persistent Cache")]
    [SerializeField] private bool loadAndGenerateOnStart = true;
    [SerializeField, Range(0f, 5f)] private float startupDelay = 0.5f;
    [SerializeField] private string cacheVersion = "v1";

    [Header("Generic Victory Phrases")]
    [SerializeField]
    private string[] victoryPhrases =
    {
        "Aê! O Chat levou essa!",
        "Boa! Ponto pro Chat!",
        "Mandou bem! Vitória do Chat!",
        "É isso! Essa rodada é do Chat!",
        "Boa demais! O Chat ganhou!",
        "Essa foi do Chat!",
        "Acertou! Mais um ponto pro Chat!",
        "Que jogada! O Chat venceu!",
        "Mandou muito bem! O Chat levou!",
        "Boa! O Chat fechou essa rodada!"
    };

    [Header("Generic Defeat Phrases")]
    [SerializeField]
    private string[] defeatPhrases =
    {
        "Ih! Dessa vez deu Forca!",
        "Essa rodada foi da Forca!",
        "A Forca levou essa!",
        "Não foi dessa vez pro Chat!",
        "Essa escapou! Ponto pra Forca!",
        "A Forca ganhou essa rodada!",
        "Boa tentativa! A Forca venceu!",
        "Essa foi da Forca!",
        "Fim dessa rodada! Ponto pra Forca!",
        "A Forca levou essa!"
    };

    private readonly List<PhraseClip> victoryCache = new();
    private readonly List<PhraseClip> defeatCache = new();

    private RobotTTSManager ttsManager;
    private Coroutine warmupCoroutine;
    private int nextCacheJobId = 800000;

    private string CacheDirectory =>
        Path.Combine(Application.persistentDataPath, "RobotFinalPhraseCache", cacheVersion);

    private struct PhraseClip
    {
        public string Text;
        public AudioClip Clip;
        public string FilePath;

        public PhraseClip(string text, AudioClip clip, string filePath)
        {
            Text = text;
            Clip = clip;
            FilePath = filePath;
        }
    }

    public int VictoryReady => victoryCache.Count;
    public int DefeatReady => defeatCache.Count;
    public int TotalReady => victoryCache.Count + defeatCache.Count;
    public int TotalExpected =>
        CountValid(victoryPhrases) + CountValid(defeatPhrases);
    public bool IsFullyReady => TotalReady >= TotalExpected && TotalExpected > 0;
    public bool IsWarmupRunning => warmupCoroutine != null;

    private void Awake()
    {
        if (loadAndGenerateOnStart)
            warmupCoroutine = StartCoroutine(LoadAndFillCacheRoutine());
    }

    private void ResolveReferences()
    {
        if (ttsManager == null)
            ttsManager = FindObjectOfType<RobotTTSManager>();
    }

    private IEnumerator LoadAndFillCacheRoutine()
    {
        RobotSpeechEngine engine = null;

        // The cache must finish before normal Robot 1 generation/playback
        // resumes. We still collect live events during this period.
        while (engine == null)
        {
            engine = RobotSpeechEngine.Instance;
            if (engine == null)
                yield return null;
        }

        while (!engine.BeginStartupFinalPhraseWarmup())
            yield return null;

        bool warmupHeld = true;

        try
        {
            if (startupDelay > 0f)
                yield return new WaitForSecondsRealtime(startupDelay);

            EnsureCacheDirectory();

            Debug.Log(
                $"ROBOT FINAL PHRASE CACHE START -> " +
                $"win={CountValid(victoryPhrases)} " +
                $"lose={CountValid(defeatPhrases)} " +
                $"path={CacheDirectory} | STARTUP EXCLUSIVE"
            );

            yield return LoadExistingList(
                victoryPhrases,
                victoryCache,
                "WIN"
            );

            yield return LoadExistingList(
                defeatPhrases,
                defeatCache,
                "LOSE"
            );

            Debug.Log(
                $"ROBOT FINAL PHRASE CACHE LOADED -> " +
                $"win={VictoryReady}/{CountValid(victoryPhrases)} " +
                $"lose={DefeatReady}/{CountValid(defeatPhrases)} " +
                $"missing={Mathf.Max(0, TotalExpected - TotalReady)}"
            );

            // Generate EVERY missing WAV now. Nothing is deferred until the
            // player wins/loses a round later.
            yield return GenerateMissingList(
                victoryPhrases,
                victoryCache,
                "WIN"
            );

            yield return GenerateMissingList(
                defeatPhrases,
                defeatCache,
                "LOSE"
            );

            Debug.Log(
                $"ROBOT FINAL PHRASE CACHE COMPLETE -> " +
                $"win={VictoryReady}/{CountValid(victoryPhrases)} " +
                $"lose={DefeatReady}/{CountValid(defeatPhrases)}"
            );
        }
        finally
        {
            if (warmupHeld)
            {
                engine.EndStartupFinalPhraseWarmup();
                warmupHeld = false;
            }

            warmupCoroutine = null;
        }
    }

    private IEnumerator LoadExistingList(
        string[] phrases,
        List<PhraseClip> target,
        string category)
    {
        if (phrases == null)
            yield break;

        for (int i = 0; i < phrases.Length; i++)
        {
            string text = phrases[i];
            if (string.IsNullOrWhiteSpace(text))
                continue;

            string filePath = GetPhrasePath(category, text);

            if (!File.Exists(filePath))
                continue;

            yield return LoadWav(filePath, text, target, category, i + 1);
        }
    }

    private IEnumerator LoadWav(
        string filePath,
        string text,
        List<PhraseClip> target,
        string category,
        int phraseIndex)
    {
        string url = new Uri(filePath).AbsoluteUri;

        using (UnityWebRequest request =
               UnityWebRequestMultimedia.GetAudioClip(url, AudioType.WAV))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning(
                    $"ROBOT FINAL PHRASE CACHE INVALID FILE -> {category} #{phraseIndex} " +
                    $"{request.error} -> will regenerate"
                );
                yield break;
            }

            AudioClip clip =
                DownloadHandlerAudioClip.GetContent(request);

            if (clip == null)
            {
                Debug.LogWarning(
                    $"ROBOT FINAL PHRASE CACHE LOAD FAILED -> {category} #{phraseIndex}"
                );
                yield break;
            }

            clip.name = $"RobotFinalPhrase_{category}_{phraseIndex}";

            target.Add(
                new PhraseClip(
                    text,
                    clip,
                    filePath
                )
            );

            Debug.Log(
                $"ROBOT FINAL PHRASE CACHE HIT -> {category} #{phraseIndex} -> {filePath}"
            );
        }
    }

    private IEnumerator GenerateMissingList(
        string[] phrases,
        List<PhraseClip> target,
        string category)
    {
        if (phrases == null)
            yield break;

        for (int i = 0; i < phrases.Length; i++)
        {
            string text = phrases[i];
            if (string.IsNullOrWhiteSpace(text))
                continue;

            // Already loaded into memory.
            if (ContainsPhrase(target, text))
                continue;

            string filePath = GetPhrasePath(category, text);

            // File may have appeared after the initial scan. Load it rather
            // than regenerating it.
            if (File.Exists(filePath))
            {
                yield return LoadWav(
                    filePath,
                    text,
                    target,
                    category,
                    i + 1
                );

                if (ContainsPhrase(target, text))
                    continue;
            }

            ResolveReferences();

            if (ttsManager == null)
            {
                Debug.LogError(
                    "ROBOT FINAL PHRASE CACHE -> RobotTTSManager not found."
                );
                yield break;
            }

            RobotSpeechJob job = new RobotSpeechJob
            {
                Id = nextCacheJobId++,
                EventType = RobotEventType.Comment,
                Robot = RobotVoiceManager.Robot.Toy,
                Text = text,
                Priority = 0,
                EnqueuedAt = Time.realtimeSinceStartup,
                EffectivePriority = 0,
                RoundId = 0,
                State = RobotSpeechJob.JobState.Queued,
                RequiresGameAction = false
            };

            Debug.Log(
                $"ROBOT FINAL PHRASE CACHE MISS -> " +
                $"{category} #{i + 1} -> generating at startup"
            );

            bool started = ttsManager.GenerateSpeech(job, null);

            if (!started)
            {
                Debug.LogWarning(
                    $"ROBOT FINAL PHRASE CACHE GENERATE REJECTED -> " +
                    $"{category} #{i + 1}"
                );

                // Do not silently continue to gameplay. Retry this phrase
                // during the same startup warmup until the generator accepts it.
                i--;
                yield return new WaitForSecondsRealtime(0.25f);
                continue;
            }

            while (ttsManager.IsGenerating)
                yield return null;

            if (job.State == RobotSpeechJob.JobState.Ready &&
                job.AudioClip != null)
            {
                SaveClipAsWav(job.AudioClip, filePath);

                target.Add(
                    new PhraseClip(
                        text,
                        job.AudioClip,
                        filePath
                    )
                );

                Debug.Log(
                    $"ROBOT FINAL PHRASE CACHE SAVED -> " +
                    $"{category} #{i + 1} -> {filePath}"
                );
            }
            else
            {
                Debug.LogWarning(
                    $"ROBOT FINAL PHRASE CACHE FAILED -> " +
                    $"{category} #{i + 1} | retrying during startup"
                );

                i--;
            }

            yield return null;
        }
    }

    private bool ContainsPhrase(
        List<PhraseClip> cache,
        string text)
    {
        foreach (PhraseClip item in cache)
        {
            if (string.Equals(
                item.Text,
                text,
                StringComparison.Ordinal))
                return item.Clip != null;
        }

        return false;
    }

    private void EnsureCacheDirectory()
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);
        }
        catch (Exception ex)
        {
            Debug.LogError(
                $"ROBOT FINAL PHRASE CACHE DIRECTORY ERROR -> {ex.Message}"
            );
        }
    }

    private string GetPhrasePath(
        string category,
        string text)
    {
        string hash = ComputeHash(
            cacheVersion + "|" +
            category + "|" +
            "ToyChatterbox|" +
            text
        );

        return Path.Combine(
            CacheDirectory,
            $"{category}_{hash}.wav"
        );
    }

    private string ComputeHash(string value)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] bytes =
                sha.ComputeHash(
                    Encoding.UTF8.GetBytes(value)
                );

            StringBuilder builder = new StringBuilder();
            foreach (byte item in bytes)
                builder.Append(item.ToString("x2"));

            return builder.ToString();
        }
    }

    private void SaveClipAsWav(
        AudioClip clip,
        string filePath)
    {
        try
        {
            EnsureCacheDirectory();

            int sampleCount =
                clip.samples * clip.channels;

            float[] data = new float[sampleCount];
            clip.GetData(data, 0);

            byte[] pcm = new byte[data.Length * 2];

            for (int i = 0; i < data.Length; i++)
            {
                float sample = Mathf.Clamp(data[i], -1f, 1f);
                short value = (short)Mathf.RoundToInt(sample * 32767f);

                byte[] bytes = BitConverter.GetBytes(value);
                pcm[i * 2] = bytes[0];
                pcm[i * 2 + 1] = bytes[1];
            }

            using (FileStream stream =
                   new FileStream(
                       filePath,
                       FileMode.Create,
                       FileAccess.Write,
                       FileShare.Read))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                int dataLength = pcm.Length;
                int byteRate =
                    clip.frequency *
                    clip.channels *
                    2;

                short blockAlign =
                    (short)(clip.channels * 2);

                writer.Write(new[] { 'R', 'I', 'F', 'F' });
                writer.Write(36 + dataLength);
                writer.Write(new[] { 'W', 'A', 'V', 'E' });
                writer.Write(new[] { 'f', 'm', 't', ' ' });
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)clip.channels);
                writer.Write(clip.frequency);
                writer.Write(byteRate);
                writer.Write(blockAlign);
                writer.Write((short)16);
                writer.Write(new[] { 'd', 'a', 't', 'a' });
                writer.Write(dataLength);
                writer.Write(pcm);
            }
        }
        catch (Exception ex)
        {
            Debug.LogError(
                $"ROBOT FINAL PHRASE CACHE SAVE ERROR -> " +
                $"{filePath} -> {ex.Message}"
            );
        }
    }

    public bool TryGetVictory(
        out AudioClip clip,
        out string text)
    {
        return TryGetRandom(
            victoryCache,
            out clip,
            out text
        );
    }

    public bool TryGetDefeat(
        out AudioClip clip,
        out string text)
    {
        return TryGetRandom(
            defeatCache,
            out clip,
            out text
        );
    }

    private bool TryGetRandom(
        List<PhraseClip> cache,
        out AudioClip clip,
        out string text)
    {
        clip = null;
        text = null;

        if (cache == null || cache.Count == 0)
            return false;

        for (int i = cache.Count - 1; i >= 0; i--)
        {
            if (cache[i].Clip == null)
                cache.RemoveAt(i);
        }

        if (cache.Count == 0)
            return false;

        PhraseClip selected =
            cache[UnityEngine.Random.Range(0, cache.Count)];

        clip = selected.Clip;
        text = selected.Text;
        return clip != null;
    }

    private int CountValid(string[] phrases)
    {
        if (phrases == null)
            return 0;

        int count = 0;
        foreach (string phrase in phrases)
        {
            if (!string.IsNullOrWhiteSpace(phrase))
                count++;
        }

        return count;
    }

    private void OnDestroy()
    {
        if (warmupCoroutine != null)
        {
            StopCoroutine(warmupCoroutine);
            warmupCoroutine = null;
        }

        RobotSpeechEngine engine = RobotSpeechEngine.Instance;
        engine?.EndStartupFinalPhraseWarmup();

        ReleaseCachedClips(victoryCache);
        ReleaseCachedClips(defeatCache);
    }

    private void ReleaseCachedClips(List<PhraseClip> cache)
    {
        if (cache == null)
            return;

        foreach (PhraseClip item in cache)
        {
            if (item.Clip != null)
                Destroy(item.Clip);
        }

        cache.Clear();
    }
}

}
