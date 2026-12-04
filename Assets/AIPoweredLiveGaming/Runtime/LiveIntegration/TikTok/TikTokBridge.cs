namespace AIPoweredLiveGaming
{
using System;
using UnityEngine;

public class TikTokBridge : MonoBehaviour
{
    public static TikTokBridge Instance { get; private set; }

    [Header("Live Garden")]
    [SerializeField] private LiveGardenManager liveGardenManager;

    [Header("Hall of Fame")]
    [SerializeField] private HallOfFameController hallOfFameController;

    private RobotEventProcessor eventProcessor;
    private NaturalLanguageGameParser gameIntentParser;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        eventProcessor = FindObjectOfType<RobotEventProcessor>();
        EnsureGameIntentParser();
        ResolveGardenReferences();
        ResolveHallOfFameReference();
    }

    private bool EnsureGameIntentParser()
    {
        if (gameIntentParser == null)
            gameIntentParser = GetComponent<NaturalLanguageGameParser>();

        if (gameIntentParser == null)
            gameIntentParser = FindObjectOfType<NaturalLanguageGameParser>();

        // Keep the integration self-contained: existing scenes only need the
        // TikTokBridge. The parser and its Ollama client are attached at runtime.
        if (gameIntentParser == null)
            gameIntentParser = gameObject.AddComponent<NaturalLanguageGameParser>();

        return gameIntentParser != null;
    }

    private bool EnsureProcessor()
    {
        if (eventProcessor == null)
            eventProcessor = RobotEventProcessor.Instance;

        if (eventProcessor == null)
            eventProcessor = FindObjectOfType<RobotEventProcessor>();

        return eventProcessor != null;
    }

    private void ResolveGardenReferences()
    {
        if (liveGardenManager == null)
            liveGardenManager = FindObjectOfType<LiveGardenManager>();
    }

    private void ResolveHallOfFameReference()
    {
        if (hallOfFameController == null)
            hallOfFameController = HallOfFameController.Instance;

        if (hallOfFameController == null)
            hallOfFameController = FindObjectOfType<HallOfFameController>();
    }

    // =========================================================
    // CHAT
    // =========================================================

    // Compatibility overload for existing simulators/callers that do not
    // provide the TikTok sender model. The live bridge uses the 3-arg overload.
    public void ReceiveChatMessage(string username, string message)
    {
        ReceiveChatMessage(username, message, null);
    }

    public void ReceiveChatMessage(string username, string message, object tiktokSender)
    {
        if (!EnsureProcessor())
            return;

        if (string.IsNullOrWhiteSpace(message))
            return;

        string text = message.Trim();
        string avatarUrl = string.Empty;

        if (tiktokSender != null &&
            GardenAvatarUrlResolver.TryResolve(
                tiktokSender,
                out string resolvedAvatarUrl,
                out string avatarSource))
        {
            avatarUrl = resolvedAvatarUrl;

            Debug.Log(
                "TIKTOK CHAT AVATAR RESOLVED | @" + username +
                " | source=" + avatarSource,
                this
            );
        }

        if (EnsureGameIntentParser())
        {
            gameIntentParser.SubmitChatMessage(
                username,
                text,
                avatarUrl,
                "TikTok");
            return;
        }

        // Defensive fallback for an unexpected component-creation failure.
        // Preserve the legacy command behavior rather than dropping chat.
        if (text.Length == 1 && char.IsLetter(text[0]))
        {
            eventProcessor.AddLetter(username, text[0], avatarUrl);
            return;
        }

        if (text.StartsWith("!chute ", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("!guess ", StringComparison.OrdinalIgnoreCase))
        {
            int separator = text.IndexOf(' ');
            string word = separator >= 0 ? text.Substring(separator + 1).Trim() : string.Empty;
            if (!string.IsNullOrEmpty(word))
                eventProcessor.AddWordGuess(username, word, avatarUrl);
            return;
        }

        TandusCommentAvatarRegistry.RegisterResolved(username, text, avatarUrl);
        eventProcessor.AddComment(username, text);
    }

    /// <summary>
    /// Generic entry point for other live-chat adapters (for example YouTube).
    /// Call this on Unity's main thread after resolving the platform avatar URL.
    /// </summary>
    public void ReceiveExternalChatMessage(
        string username,
        string message,
        string avatarUrl,
        string source = "External")
    {
        if (!EnsureProcessor() || string.IsNullOrWhiteSpace(message))
            return;

        if (EnsureGameIntentParser())
        {
            gameIntentParser.SubmitChatMessage(username, message, avatarUrl, source);
            return;
        }

        TandusCommentAvatarRegistry.RegisterResolved(username, message, avatarUrl);
        eventProcessor.AddComment(username, message);
    }

    // =========================================================
    // TIKTOK EVENTS
    // =========================================================

    public void ReceiveJoin(string username)
    {
        if (!EnsureProcessor())
            return;

        eventProcessor.AddJoin(username);
    }

    public void ReceiveHeart(string username)
    {
        if (!EnsureProcessor())
            return;

        eventProcessor.AddHeart(username);
    }

    /// <summary>
    /// Legacy entry point. Keeps existing robot gift speech unchanged.
    /// It has no coin amount, so it does not update the Garden or Hall of Fame.
    /// </summary>
    public void ReceiveGift(string username, string giftName)
    {
        if (!EnsureProcessor())
            return;

        if (string.IsNullOrWhiteSpace(giftName))
            return;

        // Legacy callback has no coin/avatar data. The event still receives
        // a unique ID and follows the same Toy speech path.
        eventProcessor.AddGift(username, giftName, 0, string.Empty);
    }

    /// <summary>
    /// Receives one finalized TikTok gift event. The TikTokLiveBridge calls
    /// this only after a normal gift or a gift streak is complete.
    /// </summary>
    public void ReceiveGift(
        string username,
        string giftName,
        int coinsPerGift,
        int giftCount,
        object tiktokSender)
    {
        if (string.IsNullOrWhiteSpace(username))
            return;

        // Queue only once the finalized metadata is known, so the exact same
        // event object carries gift identity, coins and avatar into Toy's job.
        bool queuedForToySpeech =
            EnsureProcessor() && !string.IsNullOrWhiteSpace(giftName);

        if (coinsPerGift <= 0 || giftCount <= 0)
        {
            if (queuedForToySpeech)
                eventProcessor.AddGift(username, giftName, 0, string.Empty);

            Debug.LogWarning(
                "TikTokBridge: Final gift ignored because coin value or quantity is zero. " +
                "User=@" + username + " | coins=" + coinsPerGift +
                " | giftCount=" + giftCount,
                this
            );
            return;
        }

        long totalCoinsLong = (long)coinsPerGift * giftCount;
        if (totalCoinsLong > int.MaxValue)
            totalCoinsLong = int.MaxValue;
        int totalCoins = (int)totalCoinsLong;

        // Resolve the sender once, then share the URL with both systems.
        // The Hall of Fame has its own lightweight display cache; the Garden
        // continues using its existing GardenAvatarLoader/cache unchanged.
        string avatarUrl = string.Empty;
        if (tiktokSender != null &&
            GardenAvatarUrlResolver.TryResolve(
                tiktokSender,
                out string resolvedAvatarUrl,
                out string avatarSource))
        {
            avatarUrl = resolvedAvatarUrl;

            Debug.Log(
                "TIKTOK AVATAR | Highest-quality profile source selected for @" +
                username + " | " + avatarSource,
                this
            );
        }
        else if (tiktokSender != null)
        {
            Debug.LogWarning(
                "TIKTOK AVATAR | No profile image URL found for @" + username +
                " | senderType=" + tiktokSender.GetType().FullName,
                this
            );
        }

        // One enriched event now carries all metadata. There is no separate
        // Hall of Fame FIFO and no later username/gift-name matching step.
        if (queuedForToySpeech)
        {
            RobotEvent giftEvent = eventProcessor.AddGift(
                username,
                giftName,
                totalCoins,
                avatarUrl
            );

            if (giftEvent != null)
            {
                Debug.Log(
                    "TIKTOK GIFT -> unified event created | id=" +
                    giftEvent.giftEventId + " | @" + username +
                    " | coins=" + totalCoins,
                    this
                );
            }
        }

        // Preserve existing Garden behavior. A missing Garden reference must
        // not prevent the Hall of Fame from recording a qualifying gift.
        ResolveGardenReferences();
        if (liveGardenManager == null)
        {
            Debug.LogWarning(
                "TikTokBridge: LiveGardenManager was not found. Gift speech and Hall of Fame processing were kept, but no garden time was added.",
                this
            );
            return;
        }

        if (!string.IsNullOrWhiteSpace(avatarUrl))
        {
            liveGardenManager.SetAvatarUrl(username, avatarUrl);
            Debug.Log(
                "TIKTOK GARDEN AVATAR | URL supplied to GardenAvatarLoader for @" + username,
                this
            );
        }

        bool added = liveGardenManager.AddCoins(
            username,
            username,
            totalCoins
        );

        if (added)
        {
            Debug.Log(
                "TIKTOK GARDEN | @" + username +
                " | coinsPerGift=" + coinsPerGift +
                " | count=" + giftCount +
                " | totalCoins=" + totalCoins +
                " | addedMinutes=" + totalCoins,
                this
            );
        }
    }
}

}
