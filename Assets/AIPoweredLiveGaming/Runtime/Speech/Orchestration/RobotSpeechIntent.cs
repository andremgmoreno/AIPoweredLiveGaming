namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;

/// <summary>
/// Structured facts about a speech event.
/// The game remains the source of truth; this object only carries facts
/// that a planner or future LLM can turn into natural speech.
/// </summary>
[Serializable]
public class RobotSpeechIntent
{
    public SpeechIntentType Type;
    public int RoundId;

    public string PlayerName;
    public List<string> PlayerNames;

    public char Letter;
    public string SpokenLetter;

    public string Word;
    public string Category;

    public int Count;

    public bool Correct;
    public bool Won;

    public string Text;

    public enum SpeechIntentType
    {
        RoundStart,
        LetterAsk,
        LetterResult,
        WordGuess,
        WordGuessResult,
        RoundResult,
        Gift,
        Comment,
        Join,
        Heart
    }

    public static RobotSpeechIntent CreateRoundStart(
        string category,
        int roundId)
    {
        return new RobotSpeechIntent
        {
            Type = SpeechIntentType.RoundStart,
            Category = category ?? string.Empty,
            RoundId = roundId
        };
    }

    public static RobotSpeechIntent CreateLetterAsk(
        char letter,
        List<string> names,
        int roundId,
        string spokenLetter)
    {
        return new RobotSpeechIntent
        {
            Type = SpeechIntentType.LetterAsk,
            Letter = letter,
            SpokenLetter = spokenLetter ?? string.Empty,
            PlayerNames = CloneNames(names),
            RoundId = roundId
        };
    }

    public static RobotSpeechIntent CreateLetterResult(
        char letter,
        bool correct,
        int roundId,
        string spokenLetter)
    {
        return new RobotSpeechIntent
        {
            Type = SpeechIntentType.LetterResult,
            Letter = letter,
            SpokenLetter = spokenLetter ?? string.Empty,
            Correct = correct,
            RoundId = roundId
        };
    }

    public static RobotSpeechIntent CreateWordGuess(
        string playerName,
        string word,
        int roundId)
    {
        return new RobotSpeechIntent
        {
            Type = SpeechIntentType.WordGuess,
            PlayerName = playerName ?? string.Empty,
            Word = word ?? string.Empty,
            RoundId = roundId
        };
    }

    public static RobotSpeechIntent CreateWordGuessResult(
        string playerName,
        string word,
        bool correct,
        int roundId)
    {
        return new RobotSpeechIntent
        {
            Type = SpeechIntentType.WordGuessResult,
            PlayerName = playerName ?? string.Empty,
            Word = word ?? string.Empty,
            Correct = correct,
            RoundId = roundId
        };
    }

    public static RobotSpeechIntent CreateRoundResult(
        bool won,
        string word,
        int roundId)
    {
        return new RobotSpeechIntent
        {
            Type = SpeechIntentType.RoundResult,
            Won = won,
            Word = word ?? string.Empty,
            RoundId = roundId
        };
    }

    public static RobotSpeechIntent CreateGift(
        string playerName,
        string giftName)
    {
        return new RobotSpeechIntent
        {
            Type = SpeechIntentType.Gift,
            PlayerName = playerName ?? string.Empty,
            Text = giftName ?? string.Empty
        };
    }

    public static RobotSpeechIntent CreateComment(
        string playerName,
        string text,
        int roundId)
    {
        return new RobotSpeechIntent
        {
            Type = SpeechIntentType.Comment,
            PlayerName = playerName ?? string.Empty,
            Text = text ?? string.Empty,
            RoundId = roundId
        };
    }

    public static RobotSpeechIntent CreateJoin(
        List<string> names,
        int roundId)
    {
        return new RobotSpeechIntent
        {
            Type = SpeechIntentType.Join,
            PlayerNames = CloneNames(names),
            RoundId = roundId
        };
    }

    public static RobotSpeechIntent CreateHeart(
        int count,
        List<string> names,
        int roundId)
    {
        return new RobotSpeechIntent
        {
            Type = SpeechIntentType.Heart,
            Count = count,
            PlayerNames = CloneNames(names),
            RoundId = roundId
        };
    }

    private static List<string> CloneNames(List<string> names)
    {
        return names == null
            ? null
            : new List<string>(names);
    }

    public override string ToString()
    {
        return $"Type={Type} | round={RoundId} | player={PlayerName} | " +
               $"letter={Letter} | word={Word} | category={Category} | " +
               $"correct={Correct} | won={Won} | count={Count}";
    }
}

}
