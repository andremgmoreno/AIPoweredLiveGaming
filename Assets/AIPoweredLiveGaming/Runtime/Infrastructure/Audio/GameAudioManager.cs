namespace AIPoweredLiveGaming
{
using System.Collections;
using UnityEngine;

public class GameAudioManager : MonoBehaviour
{
    public static GameAudioManager Instance { get; private set; }

    [Header("Audio Sources")]
    [SerializeField] private AudioSource musicSourceA;
    [SerializeField] private AudioSource musicSourceB;
    [SerializeField] private AudioSource sfxSource;
    [SerializeField] private AudioSource characterSource;
    [SerializeField] private AudioSource voiceToySource;
    [SerializeField] private AudioSource voiceTandusSource;

    [Header("Ambient Music Playlist")]
    [SerializeField] private AudioClip[] ambientMusic;
    [SerializeField, Range(0f, 1f)] private float ambientVolume = 0.35f;
    [SerializeField] private float musicCrossfadeDuration = 1.5f;
    [SerializeField] private bool shuffleMusic = true;

    [Header("Game SFX")]
    [SerializeField] private AudioClip correctLetterSFX;
    [SerializeField] private AudioClip wrongLetterSFX;
    [SerializeField] private AudioClip victorySFX;
    [SerializeField] private AudioClip loseSFX;

    [Header("SFX Volumes")]
    [SerializeField, Range(0f, 1f)] private float correctLetterVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float wrongLetterVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float victoryVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float loseVolume = 1f;

    [Header("Voice Ducking")]
    [SerializeField, Range(0f, 1f)] private float musicVolumeWhileVoice = 0.12f;
    [SerializeField] private float voiceFadeDuration = 0.25f;

    private WordGame wordGame;
    private Coroutine musicCoroutine;
    private Coroutine duckingCoroutine;

    // True while a gameplay SFX (correct / wrong / win / lose) is playing.
    // Robot 2 uses this as a playback gate so social speech cannot start
    // on top of the result sound.
    public bool IsGameSfxPlaying =>
        sfxSource != null && sfxSource.isPlaying;

    private AudioSource activeMusicSource;
    private int currentMusicIndex = -1;
    private bool ambientMusicMuted;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        ConfigureMusicSource(musicSourceA);
        ConfigureMusicSource(musicSourceB);

        activeMusicSource = musicSourceA;
    }

    private void Start()
    {
        wordGame = FindObjectOfType<WordGame>();

        if (wordGame != null)
        {
            wordGame.OnCorrectLetter += HandleCorrectLetter;
            wordGame.OnWrongLetter += HandleWrongLetter;
            wordGame.OnGameWon += HandleGameWon;
            wordGame.OnGameLost += HandleGameLost;
        }

        StartAmbientMusic();
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F10))
            ToggleAmbientMusicMute();
    }

    private void ToggleAmbientMusicMute()
    {
        ambientMusicMuted = !ambientMusicMuted;

        if (musicSourceA != null)
            musicSourceA.mute = ambientMusicMuted;

        if (musicSourceB != null)
            musicSourceB.mute = ambientMusicMuted;

        Debug.Log($"GameAudioManager: ambient music {(ambientMusicMuted ? "MUTED" : "UNMUTED")} (F10).", this);
    }

    private void OnDestroy()
    {
        if (wordGame != null)
        {
            wordGame.OnCorrectLetter -= HandleCorrectLetter;
            wordGame.OnWrongLetter -= HandleWrongLetter;
            wordGame.OnGameWon -= HandleGameWon;
            wordGame.OnGameLost -= HandleGameLost;
        }
    }

    private void ConfigureMusicSource(AudioSource source)
    {
        if (source == null)
            return;

        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.volume = 0f;
    }

    private void StartAmbientMusic()
    {
        if (ambientMusic == null || ambientMusic.Length == 0)
            return;

        if (musicCoroutine != null)
            StopCoroutine(musicCoroutine);

        musicCoroutine = StartCoroutine(AmbientMusicLoop());
    }

    private IEnumerator AmbientMusicLoop()
    {
        AudioSource current = activeMusicSource;
        AudioClip firstClip = GetNextMusicClip();

        if (firstClip == null || current == null)
            yield break;

        current.clip = firstClip;
        current.volume = 0f;
        current.Play();

        yield return FadeSource(current, 0f, ambientVolume, musicCrossfadeDuration);

        while (true)
        {
            while (current.isPlaying &&
                   current.time < current.clip.length - musicCrossfadeDuration)
            {
                yield return null;
            }

            AudioClip nextClip = GetNextMusicClip();

            if (nextClip == null)
                yield break;

            AudioSource next = current == musicSourceA
                ? musicSourceB
                : musicSourceA;

            if (next == null)
            {
                current.clip = nextClip;
                current.volume = ambientVolume;
                current.Play();
                continue;
            }

            next.clip = nextClip;
            next.volume = 0f;
            next.Play();

            yield return Crossfade(current, next, musicCrossfadeDuration);

            current.Stop();
            current.volume = 0f;
            current = next;
            activeMusicSource = current;
        }
    }

    private AudioClip GetNextMusicClip()
    {
        if (ambientMusic == null || ambientMusic.Length == 0)
            return null;

        if (ambientMusic.Length == 1)
        {
            currentMusicIndex = 0;
            return ambientMusic[0];
        }

        int nextIndex;

        if (shuffleMusic)
        {
            do
            {
                nextIndex = Random.Range(0, ambientMusic.Length);
            }
            while (nextIndex == currentMusicIndex);
        }
        else
        {
            nextIndex = (currentMusicIndex + 1) % ambientMusic.Length;
        }

        currentMusicIndex = nextIndex;
        return ambientMusic[currentMusicIndex];
    }

    private IEnumerator Crossfade(
        AudioSource outgoing,
        AudioSource incoming,
        float duration)
    {
        float startOutgoing = outgoing.volume;
        float startIncoming = incoming.volume;

        if (duration <= 0f)
        {
            outgoing.volume = 0f;
            incoming.volume = ambientVolume;
            yield break;
        }

        float time = 0f;

        while (time < duration)
        {
            time += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(time / duration);

            outgoing.volume = Mathf.Lerp(startOutgoing, 0f, t);
            incoming.volume = Mathf.Lerp(startIncoming, ambientVolume, t);

            yield return null;
        }

        outgoing.volume = 0f;
        incoming.volume = ambientVolume;
    }

    private IEnumerator FadeSource(
        AudioSource source,
        float from,
        float to,
        float duration)
    {
        if (source == null)
            yield break;

        if (duration <= 0f)
        {
            source.volume = to;
            yield break;
        }

        float time = 0f;

        while (time < duration)
        {
            time += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(time / duration);
            source.volume = Mathf.Lerp(from, to, t);
            yield return null;
        }

        source.volume = to;
    }

    private void HandleCorrectLetter(char letter)
    {
        PlaySFX(correctLetterSFX, correctLetterVolume);
    }

    private void HandleWrongLetter(char letter)
    {
        PlaySFX(wrongLetterSFX, wrongLetterVolume);
    }

    private void HandleGameWon()
    {
        PlaySFX(victorySFX, victoryVolume);
    }

    private void HandleGameLost()
    {
        PlaySFX(loseSFX, loseVolume);
    }

    public void PlaySFX(AudioClip clip, float volume = 1f)
    {
        if (sfxSource == null || clip == null)
            return;

        sfxSource.PlayOneShot(clip, volume);
    }

    public void PlayCharacterSFX(AudioClip clip, float volume = 1f)
    {
        if (characterSource == null || clip == null)
            return;

        characterSource.PlayOneShot(clip, volume);
    }

    public void PlayToyVoice(AudioClip clip, float volume = 1f)
    {
        if (voiceToySource == null || clip == null)
            return;

        StartVoiceDucking();
        voiceToySource.PlayOneShot(clip, volume);
    }

    public void StopToyVoice()
    {
        if (voiceToySource == null)
            return;

        voiceToySource.Stop();
        CheckVoiceDucking();
    }

    public void PlayTandusVoice(AudioClip clip, float volume = 1f)
    {
        if (voiceTandusSource == null || clip == null)
            return;

        StartVoiceDucking();
        voiceTandusSource.PlayOneShot(clip, volume);
    }

    public void StopTandusVoice()
    {
        if (voiceTandusSource == null)
            return;

        voiceTandusSource.Stop();
        CheckVoiceDucking();
    }

    private void StartVoiceDucking()
    {
        if (duckingCoroutine != null)
            StopCoroutine(duckingCoroutine);

        duckingCoroutine = StartCoroutine(
            FadeMusicVolume(musicVolumeWhileVoice)
        );
    }

    private void CheckVoiceDucking()
    {
        bool toyPlaying =
            voiceToySource != null && voiceToySource.isPlaying;

        bool tandusPlaying =
            voiceTandusSource != null && voiceTandusSource.isPlaying;

        if (toyPlaying || tandusPlaying)
            return;

        if (duckingCoroutine != null)
            StopCoroutine(duckingCoroutine);

        duckingCoroutine = StartCoroutine(
            FadeMusicVolume(ambientVolume)
        );
    }

    private IEnumerator FadeMusicVolume(float targetVolume)
    {
        float startVolume = activeMusicSource != null
            ? activeMusicSource.volume
            : 0f;

        if (voiceFadeDuration <= 0f)
        {
            SetActiveMusicVolume(targetVolume);
            duckingCoroutine = null;
            yield break;
        }

        float time = 0f;

        while (time < voiceFadeDuration)
        {
            time += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(time / voiceFadeDuration);

            SetActiveMusicVolume(
                Mathf.Lerp(startVolume, targetVolume, t)
            );

            yield return null;
        }

        SetActiveMusicVolume(targetVolume);
        duckingCoroutine = null;
    }

    private void SetActiveMusicVolume(float volume)
    {
        if (musicSourceA != null && musicSourceA.isPlaying)
            musicSourceA.volume = volume;

        if (musicSourceB != null && musicSourceB.isPlaying)
            musicSourceB.volume = volume;
    }

    public void StopMusic()
    {
        if (musicCoroutine != null)
        {
            StopCoroutine(musicCoroutine);
            musicCoroutine = null;
        }

        if (musicSourceA != null)
            musicSourceA.Stop();

        if (musicSourceB != null)
            musicSourceB.Stop();
    }

    public void ResumeMusic()
    {
        if (musicCoroutine == null)
            StartAmbientMusic();
    }

    public void StopAllVoices()
    {
        if (voiceToySource != null)
            voiceToySource.Stop();

        if (voiceTandusSource != null)
            voiceTandusSource.Stop();

        if (duckingCoroutine != null)
            StopCoroutine(duckingCoroutine);

        duckingCoroutine = StartCoroutine(
            FadeMusicVolume(ambientVolume)
        );
    }
}

}
