namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using UnityEngine;

public class GiftActionManager : MonoBehaviour
{
    public static GiftActionManager Instance { get; private set; }

    public enum GiftAction
    {
        None,
        ThankYou,
        ExtraLife,
        SaveCharacter,
        RevealLetter,
        RemoveWrongAttempt,
        BonusGuess
    }

    [Serializable]
    public class GiftMapping
    {
        public string giftName;
        public GiftAction action = GiftAction.ThankYou;
    }

    [Header("Gift Mapping")]
    [SerializeField] private List<GiftMapping> mappings = new();

    public event Action<RobotEvent, GiftAction> OnGiftActionExecuted;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    public void Execute(RobotEvent gift)
    {
        if (gift == null)
            return;

        GiftAction action = GetAction(gift.text);

        Debug.Log(
            $"GIFT ACTION: {gift.username} | {gift.text} | {action}"
        );

        switch (action)
        {
            case GiftAction.ThankYou:
                ExecuteThankYou(gift);
                break;

            case GiftAction.ExtraLife:
                Debug.Log(
                    $"GIFT ACTION READY: ExtraLife from {gift.username}"
                );
                // Will connect to WordGame when the gift effect is implemented.
                break;

            case GiftAction.SaveCharacter:
                Debug.Log(
                    $"GIFT ACTION READY: SaveCharacter from {gift.username}"
                );
                break;

            case GiftAction.RevealLetter:
                Debug.Log(
                    $"GIFT ACTION READY: RevealLetter from {gift.username}"
                );
                break;

            case GiftAction.RemoveWrongAttempt:
                Debug.Log(
                    $"GIFT ACTION READY: RemoveWrongAttempt from {gift.username}"
                );
                break;

            case GiftAction.BonusGuess:
                Debug.Log(
                    $"GIFT ACTION READY: BonusGuess from {gift.username}"
                );
                break;

            case GiftAction.None:
            default:
                Debug.Log(
                    $"GIFT ACTION: no gameplay action configured for {gift.text}"
                );
                break;
        }

        OnGiftActionExecuted?.Invoke(gift, action);
    }

    private void ExecuteThankYou(RobotEvent gift)
    {
        // Speech is owned exclusively by RobotSpeechEngine.
        // No direct TTS call is allowed here.
        Debug.Log(
            $"ROBOT THANK YOU ACTION: {gift.username}"
        );
    }

    private GiftAction GetAction(string giftName)
    {
        if (string.IsNullOrWhiteSpace(giftName))
            return GiftAction.ThankYou;

        foreach (GiftMapping mapping in mappings)
        {
            if (mapping == null ||
                string.IsNullOrWhiteSpace(mapping.giftName))
            {
                continue;
            }

            if (string.Equals(
                    mapping.giftName.Trim(),
                    giftName.Trim(),
                    StringComparison.OrdinalIgnoreCase))
            {
                return mapping.action;
            }
        }

        // Every unconfigured gift still gets a thank-you response.
        return GiftAction.ThankYou;
    }
}

}
