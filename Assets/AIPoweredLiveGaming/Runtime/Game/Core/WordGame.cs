namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

public enum HangmanGameState
{
    Waiting,
    Playing,
    Won,
    Lost
}

public class WordGame : MonoBehaviour
{
    public static WordGame Instance { get; private set; }

    public HangmanGameState State { get; private set; } = HangmanGameState.Waiting;

    public string CurrentWord { get; private set; }
    public string Category { get; private set; }

    public IReadOnlyCollection<char> CorrectLetters => correctLetters;
    public IReadOnlyCollection<char> WrongLetters => wrongLetters;

    public int MaxWrongAttempts { get; private set; } = 6;
    public int WrongAttempts => wrongAttempts;
    public int RemainingAttempts => Mathf.Max(0, MaxWrongAttempts - WrongAttempts);

    public bool IsWon => State == HangmanGameState.Won;
    public bool IsLost => State == HangmanGameState.Lost;

    public event Action<char> OnCorrectLetter;
    public event Action<char> OnWrongLetter;
    public event Action<string, string> OnGameStarted;
    public event Action OnGameWon;
    public event Action OnGameLost;
    public event Action OnGameReset;
    public event Action<string> OnCorrectWordGuess;
    public event Action<string> OnWrongWordGuess;

    // Stores the base letter pressed by the player:
    // A matches A, Á, À, Â and Ã.
    // C matches C and Ç, etc.
    private readonly HashSet<char> correctLetters = new();
    private readonly HashSet<char> wrongLetters = new();
    private int wrongAttempts;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    public void StartGame(string word, string category, int maxWrongAttempts = 6)
    {
        if (string.IsNullOrWhiteSpace(word))
            return;

        // Keep the original accented spelling for display.
        CurrentWord = Normalize(word);
        Category = category ?? string.Empty;
        MaxWrongAttempts = Mathf.Max(1, maxWrongAttempts);

        correctLetters.Clear();
        wrongLetters.Clear();
        wrongAttempts = 0;

        State = HangmanGameState.Playing;

        OnGameReset?.Invoke();
        OnGameStarted?.Invoke(CurrentWord, Category);
    }

    public void GuessLetter(char letter)
    {
        if (State != HangmanGameState.Playing)
            return;

        // The keyboard sends A-Z. Convert the pressed character to its
        // accent-insensitive/base form before checking the word.
        letter = BaseLetter(letter);

        if (!char.IsLetter(letter))
            return;

        if (correctLetters.Contains(letter) || wrongLetters.Contains(letter))
            return;

        if (WordContainsBaseLetter(letter))
        {
            correctLetters.Add(letter);
            OnCorrectLetter?.Invoke(letter);

            if (IsWordComplete())
            {
                State = HangmanGameState.Won;
                OnGameWon?.Invoke();
            }
        }
        else
        {
            wrongLetters.Add(letter);
            wrongAttempts++;
            OnWrongLetter?.Invoke(letter);

            if (wrongAttempts >= MaxWrongAttempts)
            {
                State = HangmanGameState.Lost;
                OnGameLost?.Invoke();
            }
        }
    }

    /// <summary>
    /// Processes a full-word guess after Robot 1 has finished speaking it.
    /// Comparison ignores accents, spaces and punctuation.
    /// </summary>
    public bool GuessWord(string guess)
    {
        if (State != HangmanGameState.Playing)
            return false;

        string normalizedGuess = NormalizeWordForComparison(guess);
        string normalizedWord = NormalizeWordForComparison(CurrentWord);

        if (string.IsNullOrEmpty(normalizedGuess))
            return false;

        if (string.Equals(normalizedGuess, normalizedWord, StringComparison.Ordinal))
        {
            foreach (char character in CurrentWord)
            {
                if (char.IsLetter(character))
                    correctLetters.Add(BaseLetter(character));
            }

            Debug.Log("WORD GUESS CORRECT");

            // Notify Tandus before the round is marked as won.
            OnCorrectWordGuess?.Invoke(guess);

            State = HangmanGameState.Won;
            OnGameWon?.Invoke();
            return true;
        }

        // A wrong full-word guess consumes exactly one attempt.
        wrongAttempts++;

        Debug.Log(
            $"WORD GUESS WRONG -> attempts={wrongAttempts}/{MaxWrongAttempts}"
        );

        // Notify Tandus before a possible defeat is raised.
        // The coordinator waits one frame and skips Bow if this guess ends the round.
        OnWrongWordGuess?.Invoke(guess);

        // Reuse the existing wrong-letter event so the current wrong SFX
        // and HangmanVisual automatically react to a wrong word guess.
        // '\0' means there is no specific keyboard letter to mark.
        OnWrongLetter?.Invoke('\0');

        if (wrongAttempts >= MaxWrongAttempts)
        {
            State = HangmanGameState.Lost;
            OnGameLost?.Invoke();
        }

        return false;
    }

    public bool IsLetterRevealed(char letter)
    {
        return correctLetters.Contains(BaseLetter(letter));
    }

    public bool IsLetterUsed(char letter)
    {
        letter = BaseLetter(letter);

        return correctLetters.Contains(letter) ||
               wrongLetters.Contains(letter);
    }

    public bool ContainsLetter(char letter)
    {
        return WordContainsBaseLetter(BaseLetter(letter));
    }

    public string GetDisplayWord(bool revealAll = false)
    {
        if (string.IsNullOrEmpty(CurrentWord))
            return string.Empty;

        string result = string.Empty;

        foreach (char character in CurrentWord)
        {
            if (character == ' ')
            {
                result += "   ";
            }
            else if (!char.IsLetter(character))
            {
                // Keep punctuation such as '-' visible.
                result += character + " ";
            }
            else if (revealAll || IsLetterRevealed(character))
            {
                // Important: display the real character from the JSON,
                // including Á, Ã, Ç, É, Ê, Í, Ó, Ô, Õ, Ú, etc.
                result += character + " ";
            }
            else
            {
                result += "_ ";
            }
        }

        return result.TrimEnd();
    }

    private bool WordContainsBaseLetter(char baseLetter)
    {
        foreach (char character in CurrentWord)
        {
            if (char.IsLetter(character) &&
                BaseLetter(character) == baseLetter)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsWordComplete()
    {
        foreach (char character in CurrentWord)
        {
            if (char.IsLetter(character) &&
                !correctLetters.Contains(BaseLetter(character)))
            {
                return false;
            }
        }

        return true;
    }

    private char BaseLetter(char value)
    {
        // Spanish Ñ is a distinct alphabet letter, not an accented N.
        if (value == 'ñ' || value == 'Ñ')
            return 'Ñ';

        string normalized = value
            .ToString()
            .Normalize(NormalizationForm.FormD);

        foreach (char character in normalized)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(character);

            if (category != UnicodeCategory.NonSpacingMark)
                return char.ToUpperInvariant(character);
        }

        return char.ToUpperInvariant(value);
    }

    private string NormalizeWordForComparison(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        // Fold ordinary accents (A/Á, C/Ç, etc.) while keeping Ñ distinct
        // from N, which is required for Spanish word guesses.
        const char enyeMarker = '\uE000';
        string protectedValue = value.Trim()
            .Replace('ñ', enyeMarker)
            .Replace('Ñ', enyeMarker);

        string normalized = protectedValue.Normalize(NormalizationForm.FormD);
        StringBuilder builder = new StringBuilder(normalized.Length);

        foreach (char character in normalized)
        {
            if (character == enyeMarker)
            {
                builder.Append('Ñ');
                continue;
            }

            UnicodeCategory category =
                CharUnicodeInfo.GetUnicodeCategory(character);

            if (category == UnicodeCategory.NonSpacingMark)
                continue;

            if (char.IsLetterOrDigit(character))
                builder.Append(char.ToUpperInvariant(character));
        }

        return builder.ToString();
    }

    private string Normalize(string value)
    {
        return value.Trim().ToUpperInvariant();
    }
}

}
