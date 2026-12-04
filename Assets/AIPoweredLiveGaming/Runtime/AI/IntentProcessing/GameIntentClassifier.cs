namespace AIPoweredLiveGaming
{
using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Pure deterministic intent classification result. This type contains no
/// Unity or live-service references.
/// </summary>
public sealed class GameIntentResult
{
    public GameIntentRuleEngine.Intent Intent { get; private set; }
    public string Value { get; private set; }
    public float Confidence { get; private set; }
    public GameIntentRuleEngine.Language Language { get; private set; }
    public bool RequiresLlm { get; private set; }
    public string MatchedRule { get; private set; }
    public bool IsSecretWordMatch { get; private set; }

    internal GameIntentResult(
        GameIntentRuleEngine.Intent intent,
        string value,
        float confidence,
        GameIntentRuleEngine.Language language,
        bool requiresLlm,
        string matchedRule,
        bool isSecretWordMatch)
    {
        Intent = intent;
        Value = value;
        Confidence = confidence;
        Language = language;
        RequiresLlm = requiresLlm;
        MatchedRule = matchedRule;
        IsSecretWordMatch = isSecretWordMatch;
    }
}

/// <summary>
/// Applies the deterministic precedence used by the chat parser:
/// complete-answer match, explicit legacy command, then language rules.
/// It has no scene, network, hardware, or Unity dependencies.
/// </summary>
public static class GameIntentClassifier
{
    public static GameIntentResult Classify(string message, string secretWord = null)
    {
        if (TryMatchSecretWord(message, secretWord))
        {
            return new GameIntentResult(
                GameIntentRuleEngine.Intent.WordGuess,
                secretWord,
                1f,
                GameIntentRuleEngine.Language.Unknown,
                false,
                "secret-word-match",
                true);
        }

        GameIntentResult legacyResult = ClassifyLegacyCommand(message);
        if (legacyResult != null)
            return legacyResult;

        GameIntentRuleEngine.Result ruleResult =
            GameIntentRuleEngine.Parse(message ?? string.Empty);
        if (ruleResult == null)
            return null;

        return new GameIntentResult(
            ruleResult.intent,
            ruleResult.value,
            ruleResult.confidence,
            ruleResult.language,
            ruleResult.requiresLlm,
            ruleResult.matchedRule,
            false);
    }

    private static GameIntentResult ClassifyLegacyCommand(string message)
    {
        string text = message ?? string.Empty;

        if (text.StartsWith("!chute ", StringComparison.OrdinalIgnoreCase))
        {
            return CreateLegacyResult(
                GameIntentRuleEngine.Intent.WordGuess,
                text.Substring(7).Trim(),
                "legacy-chute-command");
        }

        if (text.StartsWith("!guess ", StringComparison.OrdinalIgnoreCase))
        {
            return CreateLegacyResult(
                GameIntentRuleEngine.Intent.WordGuess,
                text.Substring(7).Trim(),
                "legacy-guess-command");
        }

        if (text.StartsWith("!letter ", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("!letra ", StringComparison.OrdinalIgnoreCase))
        {
            int separator = text.IndexOf(' ');
            string letter = separator >= 0
                ? text.Substring(separator + 1).Trim()
                : string.Empty;
            return CreateLegacyResult(
                GameIntentRuleEngine.Intent.LetterGuess,
                letter,
                "legacy-letter-command");
        }

        return null;
    }

    private static GameIntentResult CreateLegacyResult(
        GameIntentRuleEngine.Intent intent,
        string value,
        string matchedRule)
    {
        return new GameIntentResult(
            intent,
            value,
            1f,
            GameIntentRuleEngine.Language.Unknown,
            false,
            matchedRule,
            false);
    }

    private static bool TryMatchSecretWord(string message, string secretWord)
    {
        if (string.IsNullOrWhiteSpace(secretWord) ||
            string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        string normalizedSecret = NormalizeForSecretWordMatch(secretWord);
        string normalizedMessage = NormalizeForSecretWordMatch(message);

        if (string.IsNullOrEmpty(normalizedSecret) ||
            string.IsNullOrEmpty(normalizedMessage))
        {
            return false;
        }

        // Preserve the parser's original whole-word boundaries and Unicode
        // letter/digit handling.
        string pattern = "(?<![\\p{L}\\p{N}])" +
                         Regex.Escape(normalizedSecret) +
                         "(?![\\p{L}\\p{N}])";

        return Regex.IsMatch(
            normalizedMessage,
            pattern,
            RegexOptions.CultureInvariant);
    }

    private static string NormalizeForSecretWordMatch(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        // Match the game's accent behavior: accents are ignored, but Spanish
        // Ñ remains distinct from N. Hyphens/apostrophes inside words are
        // ignored; other punctuation separates tokens.
        const char enyeMarker = '\uE000';
        string protectedValue = value.Trim()
            .Replace('ñ', enyeMarker)
            .Replace('Ñ', enyeMarker);

        string decomposed = protectedValue.Normalize(NormalizationForm.FormD);
        StringBuilder builder = new StringBuilder(decomposed.Length);
        bool previousWasSeparator = true;

        foreach (char character in decomposed)
        {
            if (character == enyeMarker)
            {
                builder.Append('Ñ');
                previousWasSeparator = false;
                continue;
            }

            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category == UnicodeCategory.NonSpacingMark ||
                category == UnicodeCategory.SpacingCombiningMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToUpperInvariant(character));
                previousWasSeparator = false;
                continue;
            }

            // Treat hyphen and apostrophe as formatting within a word.
            if (character == '-' || character == '\u2010' || character == '\u2011' ||
                character == '\'' || character == '\u2019')
            {
                continue;
            }

            if (!previousWasSeparator)
            {
                builder.Append(' ');
                previousWasSeparator = true;
            }
        }

        return builder.ToString().Trim();
    }
}

}
