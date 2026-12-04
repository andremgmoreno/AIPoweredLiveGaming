namespace AIPoweredLiveGaming
{
using UnityEngine;

public class RobotSpeechLoadTester : MonoBehaviour
{
    [SerializeField] private bool showOverlay = true;
    private RobotSpeechEngine engine;
    private RobotTTSManager tts;

    private void Start()
    {
        engine = FindObjectOfType<RobotSpeechEngine>();
        tts = FindObjectOfType<RobotTTSManager>();
    }

    private void OnGUI()
    {
        if (!showOverlay || engine == null || tts == null) return;
        GUI.Box(new Rect(10, 10, 330, 150), "AI-Powered Live Gaming SPEECH ENGINE V13");
        GUI.Label(new Rect(25, 40, 300, 20), $"State: {engine.State}");
        GUI.Label(new Rect(25, 62, 300, 20), $"Pending: {engine.PendingJobs}");
        GUI.Label(new Rect(25, 84, 300, 20), $"Ready: {engine.ReadyJobs}");
        GUI.Label(new Rect(25, 106, 300, 20), $"Generating: {tts.IsGenerating}");
        GUI.Label(new Rect(25, 128, 300, 20), $"High streak: {engine.ConsecutiveHighPriority}");
    }
}

}
