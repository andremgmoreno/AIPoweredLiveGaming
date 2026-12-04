namespace AIPoweredLiveGaming
{
    /// <summary>Per-output Kokoro settings sourced from the existing robot component configuration.</summary>
    public sealed class KokoroTtsConfiguration
    {
        public string Endpoint { get; set; }
        public string Voice { get; set; }
        public float Speed { get; set; } = 1f;
        public int TimeoutSeconds { get; set; } = 60;
    }
}
