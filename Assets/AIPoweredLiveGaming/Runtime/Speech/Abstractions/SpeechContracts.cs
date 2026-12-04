using System;
using UnityEngine;

namespace AIPoweredLiveGaming
{
    public enum SpeechPriority
    {
        Ambient = 5,
        Normal = 20,
        High = 50,
        Critical = 100
    }

    public enum SpeechTarget
    {
        Toy,
        Tandus
    }

    [Serializable]
    public sealed class SpeechRequest
    {
        public int RequestId;
        public string Text;
        public SpeechPriority Priority;
        public SpeechTarget Target;
        public RobotEventType EventType;
        public int RoundId;
        public bool RequiresGameAction;
        public bool IsAmbientTalk;
        public bool IsRobot1Idle;
        public bool IsRobot2IdleReply;
        public bool IsRoundStartAnnouncement;
    }

    /// <summary>Request boundary implemented by the existing per-robot speech queues.</summary>
    public interface ISpeechService
    {
        SpeechTarget Target { get; }
        int PendingJobs { get; }
        bool TryEnqueue(SpeechRequest request);
        bool CancelPending(int requestId);
    }

    /// <summary>TTS generation boundary; current implementations use Unity's asynchronous request lifecycle.</summary>
    public interface ITextToSpeechProvider
    {
        bool IsGenerating { get; }
        bool GenerateSpeech(RobotSpeechJob job, Action<RobotSpeechJob, AudioClip> onReady);
    }

    /// <summary>Playback boundary shared by Toy and Tandus output managers.</summary>
    public interface ISpeechPlayback
    {
        bool IsSpeaking { get; }
        bool PlayGenerated(RobotSpeechJob job, Action onComplete, Action<RobotSpeechJob> onFailed);
        void StopAll();
    }

    public interface ISpeechPlaybackStartNotifications
    {
        bool PlayGenerated(
            RobotSpeechJob job,
            Action onComplete,
            Action<RobotSpeechJob> onFailed,
            Action<RobotSpeechJob> onStarted);
    }

    public interface IRobotSpeechOutput : ITextToSpeechProvider, ISpeechPlayback
    {
        bool IsSecondaryPipeline { get; }
    }

    public static class SpeechOutputResolver
    {
        public static bool IsAvailable(IRobotSpeechOutput output)
        {
            return output is UnityEngine.Object unityObject && unityObject != null;
        }

        public static IRobotSpeechOutput Find(bool secondaryPipeline)
        {
            MonoBehaviour[] components = UnityEngine.Object.FindObjectsOfType<MonoBehaviour>();
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] is IRobotSpeechOutput output &&
                    output.IsSecondaryPipeline == secondaryPipeline)
                    return output;
            }

            return null;
        }
    }
}
