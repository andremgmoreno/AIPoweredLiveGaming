namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using UnityEngine;

public class RobotEventProcessor : MonoBehaviour
{
    public static RobotEventProcessor Instance { get; private set; }

    // Fired immediately when a gift enters the processor, before any thank-you speech.
    public event Action<RobotEvent> OnGiftReceived;

    [Header("Letter Queue")]
    [SerializeField] private int maxNamesPerLetter = 3;

    private readonly Queue<char> letterOrder = new();
    private readonly Dictionary<char, List<string>> letterNames = new();

    // Hall of Fame attribution: the first viewer who submitted each letter
    // receives the point if that letter is later confirmed as correct.
    // These dictionaries survive the speech engine draining letterNames and
    // are cleared only when the round-sensitive events are reset.
    private readonly Dictionary<char, string> firstLetterUsernames = new();
    private readonly Dictionary<char, string> firstLetterAvatarUrls = new();

    private readonly Queue<RobotEvent> wordGuessQueue = new();
    private readonly Queue<RobotEvent> commentQueue = new();
    private readonly Queue<RobotEvent> reactionQueue = new();
    private readonly Queue<RobotEvent> giftQueue = new();

    public int LetterQueueCount => letterOrder.Count;
    public int WordGuessQueueCount => wordGuessQueue.Count;
    public int CommentQueueCount => commentQueue.Count;
    public int ReactionQueueCount => reactionQueue.Count;
    public int GiftQueueCount => giftQueue.Count;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    // Backwards-compatible entry point for sources that do not provide avatars.
    public void AddLetter(string username, char letter)
    {
        AddLetter(username, letter, string.Empty);
    }

    // Live TikTok entry point. The first submitter for a letter is retained
    // independently from the speech queue so the correct answer can be
    // attributed after the speech job has already been consumed.
    public void AddLetter(string username, char letter, string avatarUrl)
    {
        letter = char.ToUpperInvariant(letter);

        if (!char.IsLetter(letter))
            return;

        // Do not queue letter guesses when there is no active round.
        // This prevents old chat events from leaking into the next round.
        if (WordGame.Instance != null &&
            WordGame.Instance.State != HangmanGameState.Playing)
        {
            Debug.Log("LETTER CHAT IGNORED (no active round)");
            return;
        }

        string cleanUsername = (username ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanUsername))
            cleanUsername = "alguém";

        // Preserve the FIRST sender/avatar for this letter. Later viewers may
        // still be included in Toy's spoken name batch, but do not replace the
        // person credited by the Hall of Fame.
        if (!firstLetterUsernames.ContainsKey(letter))
        {
            firstLetterUsernames.Add(letter, cleanUsername);
            firstLetterAvatarUrls.Add(letter, avatarUrl ?? string.Empty);

            Debug.Log(
                "LETTER ATTRIBUTION CAPTURED -> eventType=Letter" +
                " | avatar=" + (!string.IsNullOrWhiteSpace(avatarUrl)),
                this
            );
        }

        // IMPORTANT:
        // Never discard an incoming letter here just because it was already
        // played. The speech engine owns the lifecycle decision. Keeping the
        // event visible here prevents a chat event from disappearing before
        // it reaches the single speech queue.
        if (!letterNames.TryGetValue(letter, out List<string> names))
        {
            names = new List<string>();
            letterNames.Add(letter, names);
            letterOrder.Enqueue(letter);
        }

        bool duplicate = false;
        foreach (string existing in names)
        {
            if (string.Equals(
                    existing,
                    cleanUsername,
                    StringComparison.OrdinalIgnoreCase))
            {
                duplicate = true;
                break;
            }
        }

        if (names.Count < maxNamesPerLetter && !duplicate)
            names.Add(cleanUsername);

        Debug.Log(
            $"LETTER EVENT IN -> pendingGroups={letterOrder.Count}"
        );
    }

    /// <summary>
    /// Returns the first viewer who submitted this letter in the active round.
    /// </summary>
    public bool TryGetFirstLetterAttribution(
        char letter,
        out string username,
        out string avatarUrl)
    {
        letter = char.ToUpperInvariant(letter);

        if (firstLetterUsernames.TryGetValue(letter, out username))
        {
            if (!firstLetterAvatarUrls.TryGetValue(letter, out avatarUrl))
                avatarUrl = string.Empty;

            return !string.IsNullOrWhiteSpace(username);
        }

        username = string.Empty;
        avatarUrl = string.Empty;
        return false;
    }

    /// <summary>
    /// Clears first-submitter credit when a new round starts or round data resets.
    /// </summary>
    public void ClearLetterAttributions()
    {
        firstLetterUsernames.Clear();
        firstLetterAvatarUrls.Clear();

        Debug.Log("LETTER ATTRIBUTIONS CLEARED -> new round");
    }

    public void AddWordGuess(string username, string word)
    {
        AddWordGuess(username, word, string.Empty);
    }

    public void AddWordGuess(string username, string word, string avatarUrl)
    {
        if (string.IsNullOrWhiteSpace(word))
            return;

        wordGuessQueue.Enqueue(
            new RobotEvent(
                RobotEventType.WordGuess,
                username,
                word.Trim(),
                senderAvatarUrl: avatarUrl
            )
        );
    }

    public void AddComment(string username, string comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
            return;

        const int maxRawComments = 10;

        if (commentQueue.Count >= maxRawComments)
        {
            commentQueue.Dequeue();

            Debug.LogWarning(
                "COMMENT EVENT FLUSH -> dropped oldest | type=Comment"
            );
        }

        commentQueue.Enqueue(
            new RobotEvent(
                RobotEventType.Comment,
                username,
                comment.Trim()
            )
        );
    }

    public void AddJoin(string username)
    {
        reactionQueue.Enqueue(
            new RobotEvent(RobotEventType.Join, username)
        );
    }

    public void AddHeart(string username)
    {
        reactionQueue.Enqueue(
            new RobotEvent(RobotEventType.Heart, username)
        );

        const int maxRawHearts = 10;
        TrimOldestRawReactionType(
            RobotEventType.Heart,
            maxRawHearts,
            "HEART EVENT FLUSH"
        );
    }

    private void TrimOldestRawReactionType(
        RobotEventType type,
        int maxAllowed,
        string logPrefix)
    {
        int count = 0;

        foreach (RobotEvent item in reactionQueue)
        {
            if (item != null && item.type == type)
                count++;
        }

        if (count <= maxAllowed)
            return;

        Queue<RobotEvent> rebuilt = new Queue<RobotEvent>(
            reactionQueue.Count
        );

        bool removedOne = false;
        int remainingOfType = count;

        foreach (RobotEvent item in reactionQueue)
        {
            if (item != null &&
                item.type == type &&
                !removedOne &&
                remainingOfType > maxAllowed)
            {
                removedOne = true;
                remainingOfType--;

                Debug.LogWarning(
                    $"{logPrefix} -> discarded oldest | type={type}"
                );

                continue;
            }

            if (item != null && item.type == type)
                remainingOfType--;

            rebuilt.Enqueue(item);
        }

        reactionQueue.Clear();

        foreach (RobotEvent item in rebuilt)
            reactionQueue.Enqueue(item);
    }

    public RobotEvent AddGift(string username, string giftName)
    {
        return AddGift(username, giftName, 0, string.Empty);
    }

    /// <summary>
    /// Enqueues one finalized gift with its own identity and Hall of Fame data.
    /// The returned object is the exact instance later carried by SourceEvent.
    /// </summary>
    public RobotEvent AddGift(
        string username,
        string giftName,
        int totalCoins,
        string avatarUrl,
        string giftEventId = null)
    {
        if (string.IsNullOrWhiteSpace(giftName))
            return null;

        RobotEvent gift = new RobotEvent(
            RobotEventType.Gift,
            username,
            giftName.Trim(),
            totalCoins,
            avatarUrl,
            giftEventId
        );

        giftQueue.Enqueue(gift);

        Debug.Log(
            "GIFT EVENT ENQUEUED -> id=" + gift.giftEventId +
            " | type=Gift" +
            " | coins=" + gift.giftTotalCoins +
            " | pending=" + giftQueue.Count,
            this
        );

        // Notify listeners immediately. The speech engine can process the
        // queued gift independently; listeners must not delay event capture.
        try
        {
            OnGiftReceived?.Invoke(gift);
        }
        catch (Exception ex)
        {
            Debug.LogError("GIFT EVENT LISTENER FAILED | category=" + ex.GetType().Name, this);
        }

        return gift;
    }


    public void ClearLetters()
    {
        letterOrder.Clear();
        letterNames.Clear();
    }

    public void ClearWordGuesses()
    {
        wordGuessQueue.Clear();
    }

    public void ClearRoundSensitiveEvents()
    {
        ClearLetters();
        ClearWordGuesses();
        ClearLetterAttributions();
    }

    public bool TryGetNextGift(out RobotEvent item)
    {
        if (giftQueue.Count == 0)
        {
            item = null;
            return false;
        }

        item = giftQueue.Dequeue();
        return true;
    }

    public bool TryPeekNextLetter(out char letter, out List<string> names)
    {
        while (letterOrder.Count > 0)
        {
            letter = letterOrder.Peek();
            if (letterNames.TryGetValue(letter, out names))
                return true;
            letterOrder.Dequeue();
        }

        letter = '\0';
        names = null;
        return false;
    }

    public bool RemoveNextLetter(out char letter, out List<string> names)
    {
        if (!TryPeekNextLetter(out letter, out names))
            return false;

        letterOrder.Dequeue();
        letterNames.Remove(letter);
        return true;
    }

    public bool TryGetNextLetter(out char letter, out List<string> names)
    {
        return RemoveNextLetter(out letter, out names);
    }

    public bool TryGetNextWordGuess(out RobotEvent item)
    {
        if (wordGuessQueue.Count == 0)
        {
            item = null;
            return false;
        }

        item = wordGuessQueue.Dequeue();
        return true;
    }

    public bool TryGetNextComment(out RobotEvent item)
    {
        if (commentQueue.Count == 0)
        {
            item = null;
            return false;
        }

        item = commentQueue.Dequeue();
        return true;
    }

    public bool TryGetNextReaction(out RobotEvent item)
    {
        if (reactionQueue.Count == 0)
        {
            item = null;
            return false;
        }

        item = reactionQueue.Dequeue();
        return true;
    }
}

}
