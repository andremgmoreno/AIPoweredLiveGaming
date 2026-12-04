namespace AIPoweredLiveGaming
{
using System;

public enum RobotEventType
{
    Letter,
    WordGuess,
    Comment,
    Join,
    Heart,
    Gift
}

[System.Serializable]
public class RobotEvent
{
    public RobotEventType type;
    public string username;
    public string text;
    public char letter;

    // Immutable-in-practice identity and metadata for this exact finalized gift.
    // These values travel with SourceEvent through Toy's speech queue.
    public string giftEventId;
    public int giftTotalCoins;
    public string giftAvatarUrl;
    public string senderAvatarUrl;

    public RobotEvent(
        RobotEventType type,
        string username,
        string text = "",
        int giftTotalCoins = 0,
        string giftAvatarUrl = null,
        string giftEventId = null,
        string senderAvatarUrl = null)
    {
        this.type = type;
        this.username = username;
        this.text = text;
        this.senderAvatarUrl = senderAvatarUrl ?? string.Empty;

        if (!string.IsNullOrEmpty(text))
            letter = char.ToUpperInvariant(text[0]);

        if (type == RobotEventType.Gift)
        {
            this.giftEventId = string.IsNullOrWhiteSpace(giftEventId)
                ? Guid.NewGuid().ToString("N")
                : giftEventId.Trim();
            this.giftTotalCoins = Math.Max(0, giftTotalCoins);
            this.giftAvatarUrl = giftAvatarUrl ?? string.Empty;
        }
        else
        {
            this.giftEventId = string.Empty;
            this.giftTotalCoins = 0;
            this.giftAvatarUrl = string.Empty;
        }
    }
}

}
