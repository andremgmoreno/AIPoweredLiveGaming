namespace AIPoweredLiveGaming
{
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// Immutable, Unity-independent state required to validate a game intent.
/// </summary>
public sealed class GameStateSnapshot
{
    private readonly HashSet<char> usedLetters;

    public bool IsActive { get; }
    public bool IsComplete { get; }

    public GameStateSnapshot(bool isActive, IEnumerable<char> usedLetters)
    {
        IsActive = isActive;
        IsComplete = usedLetters != null;
        this.usedLetters = new HashSet<char>();

        if (usedLetters == null)
            return;

        foreach (char letter in usedLetters)
            this.usedLetters.Add(BaseLetter(letter));
    }

    public bool IsLetterUsed(char letter)
    {
        return usedLetters.Contains(BaseLetter(letter));
    }

    private static char BaseLetter(char value)
    {
        // Match WordGame's accent behavior and preserve Spanish Ñ as distinct.
        if (value == 'ñ' || value == 'Ñ')
            return 'Ñ';

        string normalized = value
            .ToString()
            .Normalize(NormalizationForm.FormD);

        foreach (char character in normalized)
        {
            UnicodeCategory category =
                CharUnicodeInfo.GetUnicodeCategory(character);

            if (category != UnicodeCategory.NonSpacingMark)
                return char.ToUpperInvariant(character);
        }

        return char.ToUpperInvariant(value);
    }
}

}
