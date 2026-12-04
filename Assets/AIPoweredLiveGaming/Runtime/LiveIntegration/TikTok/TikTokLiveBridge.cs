namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using TikTokLiveSharp.Client;
using TikTokLiveSharp.Events;
using TikTokLiveSharp.Events.Objects;
using TikTokLiveUnity;
using UnityEngine;

/// <summary>
/// Connects TikTokLiveUnity events to the Hangman's existing TikTokBridge.
/// Gift streaks are forwarded once, after their final amount is known.
/// </summary>
public sealed class TikTokLiveBridge : MonoBehaviour
{
    [Header("TikTok Connection")]
    [Tooltip("TikTok username of the LIVE host. Enter without the @ symbol.")]
    [SerializeField] private string hostUsername = "";

    [Tooltip("Connect automatically when this component starts.")]
    [SerializeField] private bool connectOnStart = true;

    [Header("Hangman Bridge")]
    [SerializeField] private TikTokBridge hangmanBridge;

    [Header("Event Routing")]
    [Tooltip("The Hangman processor has no dedicated Follow event yet. When enabled, a new follower is forwarded as a Join reaction.")]
    [SerializeField] private bool forwardFollowsAsJoinReactions = true;

    private TikTokLiveManager manager;
    private bool eventsSubscribed;

    private readonly HashSet<TikTokGift> pendingStreaks = new HashSet<TikTokGift>();
    private readonly HashSet<TikTokGift> processedGiftEvents = new HashSet<TikTokGift>();
    private readonly Queue<TikTokGift> processedGiftOrder = new Queue<TikTokGift>();

    private const int MaxRememberedGiftEvents = 256;

    private void Start()
    {
        ResolveReferences();

        if (hangmanBridge == null)
        {
            Debug.LogError(
                "TikTokLiveBridge: TikTokBridge was not found. Add the Hangman's TikTokBridge component to the scene.",
                this
            );
            return;
        }

        manager = TikTokLiveManager.Instance;
        if (manager == null)
        {
            Debug.LogError("TikTokLiveBridge: TikTokLiveManager could not be created.", this);
            return;
        }

        SubscribeToEvents();

        if (connectOnStart)
            ConnectToHost();
    }

    private void ResolveReferences()
    {
        if (hangmanBridge == null)
            hangmanBridge = TikTokBridge.Instance;

        if (hangmanBridge == null)
            hangmanBridge = FindObjectOfType<TikTokBridge>();
    }

    private void SubscribeToEvents()
    {
        if (manager == null || eventsSubscribed)
            return;

        manager.OnChatMessage += OnChatMessage;
        manager.OnJoin += OnJoin;
        manager.OnLike += OnLike;
        manager.OnFollow += OnFollow;
        manager.OnGift += OnGift;

        manager.OnConnected += OnConnected;
        manager.OnDisconnected += OnDisconnected;
        manager.OnException += OnManagerException;

        eventsSubscribed = true;
        Debug.Log("TikTokLiveBridge: subscribed to Chat, Join, Like, Follow and Gift events.", this);
    }

    private void ConnectToHost()
    {
        string cleanUsername = (hostUsername ?? string.Empty).Trim().TrimStart('@');

        if (string.IsNullOrWhiteSpace(cleanUsername))
        {
            Debug.LogWarning(
                "TikTokLiveBridge: Set Host Username in the Inspector. Events are subscribed, but no LIVE connection was started.",
                this
            );
            return;
        }

        if (manager.Connected)
        {
            Debug.Log("TikTokLiveBridge: TikTokLiveManager is already connected to @" + manager.HostName + ".", this);
            return;
        }

        if (manager.Connecting)
        {
            Debug.LogWarning("TikTokLiveBridge: TikTokLiveManager is already connecting. No second connection will be started.", this);
            return;
        }

        Debug.Log("TikTokLiveBridge: connecting to @" + cleanUsername + "...", this);

        manager.ConnectToStreamAsync(cleanUsername, exception =>
        {
            if (exception != null)
            {
                Debug.LogError(
                    "TikTokLiveBridge: connection failed for @" + cleanUsername + " | " + exception.Message,
                    this
                );
            }
        });
    }

    // =========================================================
    // CHAT
    // =========================================================

    private void OnChatMessage(TikTokLiveClient sender, Chat chat)
    {
        if (chat == null || chat.Sender == null)
            return;

        string username = chat.Sender.UniqueId;
        string message = chat.Message;

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(message))
            return;

        // Pass the actual SDK sender model so TikTokBridge can resolve the
        // profile URL for correct-letter attribution and the letter avatar.
        hangmanBridge.ReceiveChatMessage(username, message, chat.Sender);

        Debug.Log("TIKTOK LIVE CHAT | @" + username + " | " + message, this);
    }

    // =========================================================
    // JOIN
    // =========================================================

    private void OnJoin(TikTokLiveClient sender, Join join)
    {
        if (join == null || join.User == null)
            return;

        string username = join.User.UniqueId;
        if (string.IsNullOrWhiteSpace(username))
            return;

        hangmanBridge.ReceiveJoin(username);
        Debug.Log("TIKTOK LIVE JOIN | @" + username, this);
    }

    // =========================================================
    // LIKE
    // =========================================================

    private void OnLike(TikTokLiveClient sender, Like like)
    {
        if (like == null || like.Sender == null)
            return;

        string username = like.Sender.UniqueId;
        if (string.IsNullOrWhiteSpace(username))
            return;

        hangmanBridge.ReceiveHeart(username);
        Debug.Log("TIKTOK LIVE LIKE | @" + username + " | count=" + like.Count, this);
    }

    // =========================================================
    // FOLLOW
    // =========================================================

    private void OnFollow(TikTokLiveClient sender, Follow follow)
    {
        if (follow == null || follow.User == null)
            return;

        string username = follow.User.UniqueId;
        if (string.IsNullOrWhiteSpace(username))
            return;

        if (forwardFollowsAsJoinReactions)
            hangmanBridge.ReceiveJoin(username);

        Debug.Log(
            "TIKTOK LIVE FOLLOW | @" + username + " | forwardedAsJoin=" + forwardFollowsAsJoinReactions,
            this
        );
    }

    // =========================================================
    // GIFTS AND STREAKS
    // =========================================================

    private void OnGift(TikTokLiveClient sender, TikTokGift gift)
    {
        if (gift == null || gift.Gift == null || gift.Sender == null)
            return;

        if (gift.StreakFinished)
        {
            UnsubscribeFromStreak(gift);
            ProcessFinalGiftOnce(gift, gift.Amount);
            return;
        }

        if (pendingStreaks.Add(gift))
        {
            gift.OnStreakFinished += OnGiftStreakFinished;
            Debug.Log(
                "TIKTOK LIVE GIFT STREAK STARTED | @" + gift.Sender.UniqueId + " | " + gift.Gift.Name,
                this
            );
        }
    }

    private void OnGiftStreakFinished(TikTokGift gift, long finalAmount)
    {
        if (gift == null)
            return;

        UnsubscribeFromStreak(gift);
        ProcessFinalGiftOnce(gift, finalAmount);
    }

    private void UnsubscribeFromStreak(TikTokGift gift)
    {
        if (gift == null)
            return;

        if (pendingStreaks.Remove(gift))
            gift.OnStreakFinished -= OnGiftStreakFinished;
    }

    private void ProcessFinalGiftOnce(TikTokGift gift, long finalAmount)
    {
        if (gift == null || gift.Gift == null || gift.Sender == null)
            return;

        if (!processedGiftEvents.Add(gift))
            return;

        processedGiftOrder.Enqueue(gift);
        while (processedGiftOrder.Count > MaxRememberedGiftEvents)
        {
            TikTokGift oldest = processedGiftOrder.Dequeue();
            processedGiftEvents.Remove(oldest);
        }

        string username = gift.Sender.UniqueId;
        if (string.IsNullOrWhiteSpace(username))
            return;

        int coinsPerGift = Mathf.Max(0, gift.Gift.DiamondCost);
        int finalGiftCount = (int)Math.Min(Math.Max(0L, finalAmount), int.MaxValue);

        if (finalGiftCount <= 0)
        {
            Debug.LogWarning(
                "TikTokLiveBridge: completed gift has no positive final quantity. User=@" +
                username + " | gift=" + gift.Gift.Name,
                this
            );
        }

        // The bridge resolves the sender avatar, keeps the Garden pipeline,
        // and forwards qualifying gifts to the Hall of Fame threshold check.
        hangmanBridge.ReceiveGift(
            username,
            gift.Gift.Name,
            coinsPerGift,
            finalGiftCount,
            gift.Sender
        );

        Debug.Log(
            "TIKTOK LIVE GIFT FINAL | @" + username +
            " | gift=" + gift.Gift.Name +
            " | coinsPerGift=" + coinsPerGift +
            " | finalCount=" + finalGiftCount,
            this
        );
    }

    // =========================================================
    // CONNECTION STATUS
    // =========================================================

    private void OnConnected(TikTokLiveClient sender, bool connected)
    {
        Debug.Log(
            connected ? "TIKTOK LIVE CONNECTION | CONNECTED" : "TIKTOK LIVE CONNECTION | NOT CONNECTED",
            this
        );
    }

    private void OnDisconnected(TikTokLiveClient sender, bool disconnected)
    {
        Debug.Log("TIKTOK LIVE CONNECTION | DISCONNECTED", this);
    }

    private void OnManagerException(object sender, Exception exception)
    {
        if (exception != null)
            Debug.LogError("TikTokLiveManager exception: " + exception, this);
    }

    private void OnDestroy()
    {
        if (manager != null && eventsSubscribed)
        {
            manager.OnChatMessage -= OnChatMessage;
            manager.OnJoin -= OnJoin;
            manager.OnLike -= OnLike;
            manager.OnFollow -= OnFollow;
            manager.OnGift -= OnGift;

            manager.OnConnected -= OnConnected;
            manager.OnDisconnected -= OnDisconnected;
            manager.OnException -= OnManagerException;
        }

        foreach (TikTokGift gift in pendingStreaks)
        {
            if (gift != null)
                gift.OnStreakFinished -= OnGiftStreakFinished;
        }

        pendingStreaks.Clear();
        processedGiftEvents.Clear();
        processedGiftOrder.Clear();
        eventsSubscribed = false;
    }
}

}
