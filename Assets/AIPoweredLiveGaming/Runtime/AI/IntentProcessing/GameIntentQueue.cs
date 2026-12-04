namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

/// <summary>
/// One unresolved live-chat message waiting for the single Ollama worker.
/// The original author and avatar travel with the message all the way through
/// classification so attribution is never reconstructed from display text.
/// </summary>
[Serializable]
public sealed class PendingGameChatMessage
{
    public string Username;
    public string Text;
    public string AvatarUrl;
    public string Source;
    public int RoundId;
    public float ReceivedAt;
}

/// <summary>
/// Bounded FIFO for ambiguous messages plus short-window ingress deduplication.
/// The parser owns this queue and feeds one LLM request at a time.
/// </summary>
public sealed class GameIntentQueue
{
    private readonly Queue<PendingGameChatMessage> pending =
        new Queue<PendingGameChatMessage>();

    private readonly Dictionary<string, float> recentMessages =
        new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

    private readonly int capacity;
    private readonly float dedupeWindowSeconds;
    private const int MaxDedupeEntries = 512;

    public int Count => pending.Count;

    public GameIntentQueue(int capacity, float dedupeWindowSeconds)
    {
        this.capacity = Math.Max(1, capacity);
        this.dedupeWindowSeconds = Math.Max(0.25f, dedupeWindowSeconds);
    }

    public bool TryMarkSeen(string username, string text, float now)
    {
        PruneRecent(now);

        string key = BuildKey(username, text);
        if (recentMessages.TryGetValue(key, out float lastSeen) &&
            now - lastSeen <= dedupeWindowSeconds)
        {
            return false;
        }

        recentMessages[key] = now;
        return true;
    }

    public bool TryEnqueue(PendingGameChatMessage message)
    {
        if (message == null || string.IsNullOrWhiteSpace(message.Text))
            return false;

        // Do not let a burst of ambiguous chat build an unbounded backlog.
        // The caller routes overflow to the normal social-comment path.
        if (pending.Count >= capacity)
            return false;

        pending.Enqueue(message);
        return true;
    }

    public bool TryDequeue(out PendingGameChatMessage message)
    {
        if (pending.Count == 0)
        {
            message = null;
            return false;
        }

        message = pending.Dequeue();
        return true;
    }

    public void Clear()
    {
        pending.Clear();
        recentMessages.Clear();
    }

    private void PruneRecent(float now)
    {
        if (recentMessages.Count == 0)
            return;

        List<string> expired = null;
        foreach (KeyValuePair<string, float> pair in recentMessages)
        {
            if (now - pair.Value > dedupeWindowSeconds)
            {
                if (expired == null)
                    expired = new List<string>();
                expired.Add(pair.Key);
            }
        }

        if (expired != null)
        {
            foreach (string key in expired)
                recentMessages.Remove(key);
        }

        if (recentMessages.Count <= MaxDedupeEntries)
            return;

        // At the hard cap, remove the oldest timestamps first.
        List<KeyValuePair<string, float>> ordered =
            new List<KeyValuePair<string, float>>(recentMessages);
        ordered.Sort((a, b) => a.Value.CompareTo(b.Value));

        int removeCount = recentMessages.Count - MaxDedupeEntries;
        for (int i = 0; i < removeCount; i++)
            recentMessages.Remove(ordered[i].Key);
    }

    private static string BuildKey(string username, string text)
    {
        string cleanUser = (username ?? string.Empty).Trim().ToLowerInvariant();
        string cleanText = Regex.Replace(
            (text ?? string.Empty).Trim().ToLowerInvariant(),
            @"\s+",
            " ");

        return cleanUser + "|" + cleanText;
    }
}

}
