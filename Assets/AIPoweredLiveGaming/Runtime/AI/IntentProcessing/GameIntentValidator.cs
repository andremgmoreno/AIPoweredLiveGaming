namespace AIPoweredLiveGaming
{
using System;
using System.Text.RegularExpressions;

public enum GameIntentValidationStatus
{
    Accepted,
    InactiveRound,
    StaleRound,
    LowConfidence,
    InvalidValue,
    AlreadyUsed
}

/// <summary>
/// Validates a parsed action against an immutable game-state snapshot. It has
/// no Unity dependency and never decides whether a guess is correct.
/// </summary>
public static class GameIntentValidator
{
    public const float MinimumLlmConfidence = 0.82f;
    public const float MinimumRuleConfidence = 0.80f;

    public static GameIntentValidationStatus Validate(
        GameIntentRuleEngine.Intent intent,
        string value,
        float confidence,
        bool fromLlm,
        GameStateSnapshot gameState,
        int messageRoundId,
        int currentRoundId,
        out string normalizedValue,
        out string reason)
    {
        normalizedValue = string.Empty;
        reason = string.Empty;

        if (gameState == null || !gameState.IsActive)
        {
            reason = "no-active-round";
            return GameIntentValidationStatus.InactiveRound;
        }

        if (!gameState.IsComplete)
        {
            reason = "incomplete-game-state";
            return GameIntentValidationStatus.InactiveRound;
        }

        if (messageRoundId != currentRoundId)
        {
            reason = "stale-round";
            return GameIntentValidationStatus.StaleRound;
        }

        float threshold = fromLlm ? MinimumLlmConfidence : MinimumRuleConfidence;
        if (confidence < threshold)
        {
            reason = "confidence-below-threshold";
            return GameIntentValidationStatus.LowConfidence;
        }

        if (intent == GameIntentRuleEngine.Intent.LetterGuess)
        {
            string candidate = (value ?? string.Empty).Trim();
            candidate = candidate.Trim('!', '?', '.', ',', ';', ':', '¿', '¡', '"', '\'', '(', ')', '[', ']');

            if (candidate.Length != 1 || !char.IsLetter(candidate[0]))
            {
                reason = "letter-must-be-one-character";
                return GameIntentValidationStatus.InvalidValue;
            }

            char letter = char.ToUpperInvariant(candidate[0]);
            if (gameState.IsLetterUsed(letter))
            {
                reason = "letter-already-used";
                return GameIntentValidationStatus.AlreadyUsed;
            }

            normalizedValue = letter.ToString();
            return GameIntentValidationStatus.Accepted;
        }

        if (intent == GameIntentRuleEngine.Intent.WordGuess)
        {
            string candidate = CleanWordCandidate(value);
            int letters = 0;
            foreach (char c in candidate)
            {
                if (char.IsLetter(c))
                    letters++;
            }

            if (candidate.Length < 2 || candidate.Length > 60 || letters < 2)
            {
                reason = "word-candidate-out-of-range";
                return GameIntentValidationStatus.InvalidValue;
            }

            normalizedValue = candidate;
            return GameIntentValidationStatus.Accepted;
        }

        reason = "intent-is-not-a-game-action";
        return GameIntentValidationStatus.InvalidValue;
    }

    public static string NormalizeWordKey(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        const char enyeMarker = '\uE000';
        string protectedValue = value.Trim()
            .Replace('ñ', enyeMarker)
            .Replace('Ñ', enyeMarker);
        string normalized = protectedValue.Normalize(System.Text.NormalizationForm.FormD);
        System.Text.StringBuilder builder = new System.Text.StringBuilder(normalized.Length);

        foreach (char c in normalized)
        {
            if (c == enyeMarker)
            {
                builder.Append('Ñ');
                continue;
            }

            System.Globalization.UnicodeCategory category =
                System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);

            if (category == System.Globalization.UnicodeCategory.NonSpacingMark ||
                category == System.Globalization.UnicodeCategory.SpacingCombiningMark)
                continue;

            if (char.IsLetterOrDigit(c))
                builder.Append(char.ToUpperInvariant(c));
        }

        return builder.ToString();
    }

    private static string CleanWordCandidate(string value)
    {
        string candidate = (value ?? string.Empty).Trim();
        candidate = candidate.Trim('"', '\'', '`', '!', '?', '.', ',', ';', ':', '¿', '¡', '(', ')', '[', ']');
        candidate = Regex.Replace(candidate, @"\s+", " ").Trim();

        string[] articles =
        {
            "o ", "a ", "os ", "as ", "um ", "uma ",
            "the ", "an ",
            "el ", "la ", "los ", "las ", "un ", "una "
        };

        bool changed;
        do
        {
            changed = false;
            foreach (string article in articles)
            {
                if (!candidate.StartsWith(article, StringComparison.OrdinalIgnoreCase))
                    continue;

                candidate = candidate.Substring(article.Length).Trim();
                changed = true;
                break;
            }
        }
        while (changed);

        return candidate;
    }
}

}
