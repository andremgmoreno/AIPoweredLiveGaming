namespace AIPoweredLiveGaming
{
using UnityEngine;

public class RobotVoiceManager : MonoBehaviour
{
    public static RobotVoiceManager Instance { get; private set; }

    public enum Robot
    {
        Toy,
        Tandus
    }

    [Header("Default Voice Volumes")]
    [SerializeField, Range(0f, 1f)] private float toyVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float tandusVolume = 1f;

    private GameAudioManager audioManager;

    public bool IsToySpeaking => GetToySource() != null && GetToySource().isPlaying;
    public bool IsTandusSpeaking => GetTandusSource() != null && GetTandusSource().isPlaying;
    public bool IsAnyRobotSpeaking => IsToySpeaking || IsTandusSpeaking;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        audioManager = FindObjectOfType<GameAudioManager>();
    }

    public void Speak(Robot robot, AudioClip clip, float volume = -1f)
    {
        if (clip == null)
            return;

        if (audioManager == null)
            audioManager = GameAudioManager.Instance;

        if (audioManager == null)
            return;

        switch (robot)
        {
            case Robot.Toy:
                audioManager.PlayToyVoice(clip, volume >= 0f ? volume : toyVolume);
                break;

            case Robot.Tandus:
                audioManager.PlayTandusVoice(clip, volume >= 0f ? volume : tandusVolume);
                break;
        }
    }

    public void SpeakToy(AudioClip clip, float volume = -1f)
    {
        Speak(Robot.Toy, clip, volume);
    }

    public void SpeakTandus(AudioClip clip, float volume = -1f)
    {
        Speak(Robot.Tandus, clip, volume);
    }

    public void Stop(Robot robot)
    {
        if (audioManager == null)
            return;

        switch (robot)
        {
            case Robot.Toy:
                audioManager.StopToyVoice();
                break;

            case Robot.Tandus:
                audioManager.StopTandusVoice();
                break;
        }
    }

    public void StopAll()
    {
        if (audioManager != null)
            audioManager.StopAllVoices();
    }

    private AudioSource GetToySource()
    {
        GameObject go = GameObject.Find("VoiceToySource");
        return go != null ? go.GetComponent<AudioSource>() : null;
    }

    private AudioSource GetTandusSource()
    {
        GameObject go = GameObject.Find("VoiceTandusSource");
        return go != null ? go.GetComponent<AudioSource>() : null;
    }
}

}
