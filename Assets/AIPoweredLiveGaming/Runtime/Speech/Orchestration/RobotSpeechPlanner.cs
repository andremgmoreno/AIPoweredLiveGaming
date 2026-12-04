namespace AIPoweredLiveGaming
{
using System.Collections.Generic;
using UnityEngine;

public static class RobotSpeechPlanner
{
    private static readonly object RandomLock = new object();
    private static readonly System.Random Random = new System.Random();

    // Short phrases are intentional: less audio to play and less work for Chatterbox.
    public static string Letter(char letter, List<string> names)
    {
        string nameList = BuildNameList(names);
        string spokenLetter = LetterName(letter);

        string[] options =
        {
            $"{nameList} foi de {spokenLetter}. Tem {spokenLetter}?",
            $"{nameList} mandou {spokenLetter}. Tem {spokenLetter}?",
            $"Boa, {nameList}. {spokenLetter}. Tem ou não tem?",
            $"{nameList} escolheu {spokenLetter}. Tem?"
        };

        return Pick(options);
    }

    public static string LetterName(char letter)
    {
        switch (char.ToUpperInvariant(letter))
        {
            case 'A': return "á";
            case 'B': return "Bê";
            case 'C': return "Cê";
            case 'D': return "Dê";
            case 'E': return "ê";
            case 'F': return "Éfe";
            case 'G': return "Gê";
            case 'H': return "Agá";
            case 'I': return "i";
            case 'J': return "Jota";
            case 'K': return "Cá";
            case 'L': return "Éle";
            case 'M': return "Éme";
            case 'N': return "Éne";
            case 'O': return "ô";
            case 'P': return "Pê";
            case 'Q': return "Quê";
            case 'R': return "Érre";
            case 'S': return "Ésse";
            case 'T': return "Tê";
            case 'U': return "u";
            case 'V': return "Vê";
            case 'W': return "Dáblio";
            case 'X': return "Xis";
            case 'Y': return "Ípsilon";
            case 'Z': return "Zê";
            default: return letter.ToString();
        }
    }

    public static string WordGuess(RobotEvent e)
    {
        return $"{e.username} chutou {e.text}. Acertou?";
    }

    public static string Comment(RobotEvent e)
    {
        string text = CleanComment(e.text, 65);
        return $"{e.username}: {text}";
    }

    public static string CommentBatch(List<RobotEvent> events)
    {
        if (events == null || events.Count == 0) return string.Empty;
        if (events.Count == 1) return Comment(events[0]);

        int count = Mathf.Min(events.Count, 3);
        string result = string.Empty;

        for (int i = 0; i < count; i++)
        {
            if (i > 0) result += " ";
            RobotEvent e = events[i];
            result += $"{e.username}: {CleanComment(e.text, 32)}.";
        }

        return result;
    }

    public static string Join(RobotEvent e)
    {
        return $"Chegou {e.username}!";
    }

    public static string Joins(List<string> names)
    {
        if (names == null || names.Count == 0) return string.Empty;
        return $"Chegaram {BuildNameList(names)}!";
    }

    public static string Hearts(int count, List<string> names)
    {
        string nameList = BuildNameList(names);

        if (count <= 1)
            return $"Valeu, {nameList}, pelo coração!";

        return $"Valeu, {nameList}, pelos {count} corações!";
    }

    public static string Gift(RobotEvent e)
    {
        return $"Valeu, {e.username}, pelo presente!";
    }

    private static string CleanComment(string text, int maxLength)
    {
        text = (text ?? string.Empty).Trim();
        if (text.Length > maxLength) text = text.Substring(0, maxLength).TrimEnd() + "...";
        return text;
    }

    private static string BuildNameList(List<string> names)
    {
        if (names == null || names.Count == 0) return "alguém";
        if (names.Count == 1) return names[0];
        if (names.Count == 2) return $"{names[0]} e {names[1]}";

        string result = string.Empty;
        for (int i = 0; i < names.Count; i++)
        {
            if (i > 0) result += i == names.Count - 1 ? " e " : ", ";
            result += names[i];
        }
        return result;
    }

    private static string Pick(string[] values)
    {
        lock (RandomLock)
            return values[Random.Next(values.Length)];
    }


    public static string SpokenLetter(char letter)
    {
        switch (char.ToUpperInvariant(letter))
        {
            case 'A': return "A";
            case 'B': return "Bê";
            case 'C': return "Cê";
            case 'D': return "Dê";
            case 'E': return "E";
            case 'F': return "Éfe";
            case 'G': return "Gê";
            case 'H': return "Agá";
            case 'I': return "I";
            case 'J': return "Jota";
            case 'K': return "Cá";
            case 'L': return "Éle";
            case 'M': return "Éme";
            case 'N': return "Éne";
            case 'O': return "O";
            case 'P': return "Pê";
            case 'Q': return "Quê";
            case 'R': return "Érre";
            case 'S': return "Ésse";
            case 'T': return "Tê";
            case 'U': return "U";
            case 'V': return "Vê";
            case 'W': return "Dáblio";
            case 'X': return "Xis";
            case 'Y': return "Ípsilon";
            case 'Z': return "Zê";
            default: return char.ToUpperInvariant(letter).ToString();
        }
    }
}

}
