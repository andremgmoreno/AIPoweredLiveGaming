namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Keeps TikTok comment avatar URLs until the matching RobotEvent is consumed by
/// Robot2SpeechEngine. This avoids changing RobotEvent or RobotEventProcessor.
/// </summary>
public static class TandusCommentAvatarRegistry
{
    private const int MaxPendingAvatarUrls = 64;

    private static readonly Dictionary<string, Queue<string>> AvatarUrlsByComment =
        new Dictionary<string, Queue<string>>(StringComparer.OrdinalIgnoreCase);

    private static readonly Queue<string> RegistrationOrder =
        new Queue<string>();

    private static int pendingAvatarCount;

    /// <summary>
    /// Call from TikTokLiveBridge with the original Chat.Sender object.
    /// Only normal comments are registered; letters and word-guess commands
    /// continue through their existing paths without leaving stale entries.
    /// </summary>
    public static void RegisterFromTikTokChat(
        string username,
        string message,
        object tiktokSender)
    {
        if (string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(message) ||
            tiktokSender == null)
        {
            return;
        }

        string cleanMessage = message.Trim();

        if (cleanMessage.Length == 1 && char.IsLetter(cleanMessage[0]))
            return;

        if (cleanMessage.StartsWith("!chute ", StringComparison.OrdinalIgnoreCase) ||
            cleanMessage.StartsWith("!guess ", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!GardenAvatarUrlResolver.TryResolve(
                tiktokSender,
                out string avatarUrl,
                out string avatarSource) ||
            string.IsNullOrWhiteSpace(avatarUrl))
        {
            return;
        }

        Register(username, cleanMessage, avatarUrl);

        Debug.Log(
            "TANDUS COMMENT AVATAR CAPTURED | @" + username +
            " | source=" + avatarSource
        );
    }

    /// <summary>
    /// Registers an already-resolved avatar only after the natural-language
    /// parser has decided that the original message is social chat. Game
    /// guesses therefore never leave orphaned comment-avatar entries.
    /// </summary>
    public static void RegisterResolved(string username, string message, string avatarUrl)
    {
        if (string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(message) ||
            string.IsNullOrWhiteSpace(avatarUrl))
            return;

        Register(username.Trim(), message.Trim(), avatarUrl.Trim());
    }

    /// <summary>
    /// Consumes the profile URL for the exact username/comment pair.
    /// The queue supports repeated identical comments from the same viewer.
    /// </summary>
    public static string Consume(string username, string message)
    {
        string key = BuildKey(username, message);

        if (!AvatarUrlsByComment.TryGetValue(key, out Queue<string> urls) ||
            urls.Count == 0)
        {
            return string.Empty;
        }

        string avatarUrl = urls.Dequeue();
        pendingAvatarCount = Mathf.Max(0, pendingAvatarCount - 1);
        RemoveRegistrationOrderEntry(key);

        if (urls.Count == 0)
            AvatarUrlsByComment.Remove(key);

        return avatarUrl ?? string.Empty;
    }

    private static void Register(
        string username,
        string message,
        string avatarUrl)
    {
        string key = BuildKey(username, message);

        while (pendingAvatarCount >= MaxPendingAvatarUrls)
            RemoveOldestPending();

        if (!AvatarUrlsByComment.TryGetValue(key, out Queue<string> urls))
        {
            urls = new Queue<string>();
            AvatarUrlsByComment.Add(key, urls);
        }

        urls.Enqueue(avatarUrl);
        RegistrationOrder.Enqueue(key);
        pendingAvatarCount++;
    }

    private static void RemoveRegistrationOrderEntry(string key)
    {
        int entriesToInspect = RegistrationOrder.Count;
        bool removed = false;

        for (int i = 0; i < entriesToInspect; i++)
        {
            string queuedKey = RegistrationOrder.Dequeue();

            if (!removed && string.Equals(
                    queuedKey,
                    key,
                    StringComparison.OrdinalIgnoreCase))
            {
                removed = true;
                continue;
            }

            RegistrationOrder.Enqueue(queuedKey);
        }
    }

    private static void RemoveOldestPending()
    {
        while (RegistrationOrder.Count > 0)
        {
            string key = RegistrationOrder.Dequeue();

            if (!AvatarUrlsByComment.TryGetValue(key, out Queue<string> urls) ||
                urls.Count == 0)
            {
                continue;
            }

            urls.Dequeue();
            pendingAvatarCount = Mathf.Max(0, pendingAvatarCount - 1);

            if (urls.Count == 0)
                AvatarUrlsByComment.Remove(key);

            return;
        }
    }

    private static string BuildKey(string username, string message)
    {
        return (username ?? string.Empty).Trim() +
               "\u001F" +
               (message ?? string.Empty).Trim();
    }
}

}
