namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Runtime word entry used by HangmanUI and WordGame.
[Serializable]
public class WordEntry
{
    public string id;
    public string word;
    public string category;

    public WordEntry() { }

    public WordEntry(string id, string word, string category)
    {
        this.id = id;
        this.word = word;
        this.category = category;
    }
}

public class WordDatabase : MonoBehaviour
{
    [Serializable]
    private class JsonWordEntry
    {
        public string id;
        public string word;
    }

    [Serializable]
    private class WordCategory
    {
        public string id;
        public string name;
        public List<JsonWordEntry> words;
    }

    [Serializable]
    private class WordDatabaseData
    {
        public int version;
        public string language;
        public string normalization;
        public List<WordCategory> categories;
    }

    [Serializable]
    private class UsedWordsData
    {
        public List<string> usedWordIds = new List<string>();
    }

    private const string DatabaseResourcePath = "Words/HangmanWords";
    private const string ProgressFileName = "HangmanProgress.json";

    private readonly List<WordEntry> allWords = new List<WordEntry>();
    private readonly List<WordEntry> availableWords = new List<WordEntry>();
    private readonly HashSet<string> usedWordIds = new HashSet<string>();

    private string ProgressPath => Path.Combine(Application.persistentDataPath, ProgressFileName);

    private void Awake()
    {
        Debug.Log($"PROGRESS PATH: {Application.persistentDataPath}");

        LoadDatabase();
        LoadProgress();
        ValidateProgress();
        RebuildAvailableWords();
    }

    private void LoadDatabase()
    {
        TextAsset jsonFile = Resources.Load<TextAsset>(DatabaseResourcePath);

        if (jsonFile == null)
        {
            Debug.LogError($"WordDatabase: JSON not found at Resources/{DatabaseResourcePath}.json");
            return;
        }

        WordDatabaseData data = JsonUtility.FromJson<WordDatabaseData>(jsonFile.text);

        if (data == null || data.categories == null)
        {
            Debug.LogError("WordDatabase: Invalid JSON database.");
            return;
        }

        allWords.Clear();
        HashSet<string> databaseIds = new HashSet<string>();

        foreach (WordCategory category in data.categories)
        {
            if (category == null || category.words == null)
                continue;

            foreach (JsonWordEntry entry in category.words)
            {
                if (entry == null ||
                    string.IsNullOrWhiteSpace(entry.id) ||
                    string.IsNullOrWhiteSpace(entry.word))
                {
                    Debug.LogWarning($"WordDatabase: Invalid word entry in category '{category.name}'.");
                    continue;
                }

                if (!databaseIds.Add(entry.id))
                {
                    Debug.LogError($"WordDatabase: Duplicate word ID '{entry.id}'. Entry ignored.");
                    continue;
                }

                allWords.Add(new WordEntry(
                    entry.id,
                    NormalizeWord(entry.word),
                    category.name
                ));
            }
        }

        Debug.Log($"WordDatabase: Loaded {allWords.Count} words from {data.categories.Count} categories.");
    }

    private void LoadProgress()
    {
        usedWordIds.Clear();

        if (!File.Exists(ProgressPath))
            return;

        try
        {
            string json = File.ReadAllText(ProgressPath);
            UsedWordsData data = JsonUtility.FromJson<UsedWordsData>(json);

            if (data?.usedWordIds == null)
                return;

            foreach (string id in data.usedWordIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                    usedWordIds.Add(id);
            }
        }
        catch (Exception ex)
        {
            Debug.LogError($"WordDatabase: Could not load progress: {ex.Message}");
        }
    }

    private void SaveProgress()
    {
        try
        {
            UsedWordsData data = new UsedWordsData();
            data.usedWordIds.AddRange(usedWordIds);

            string json = JsonUtility.ToJson(data, true);
            File.WriteAllText(ProgressPath, json);
        }
        catch (Exception ex)
        {
            Debug.LogError($"WordDatabase: Could not save progress: {ex.Message}");
        }
    }

    private void ValidateProgress()
    {
        if (allWords.Count == 0)
            return;

        HashSet<string> validIds = new HashSet<string>();

        foreach (WordEntry word in allWords)
            validIds.Add(word.id);

        usedWordIds.RemoveWhere(id => !validIds.Contains(id));
        SaveProgress();
    }

    private void RebuildAvailableWords()
    {
        availableWords.Clear();

        foreach (WordEntry word in allWords)
        {
            if (!usedWordIds.Contains(word.id))
                availableWords.Add(word);
        }
    }

    public WordEntry GetRandomWord()
    {
        if (allWords.Count == 0)
        {
            Debug.LogError("WordDatabase: No words available in database.");
            return null;
        }

        // When every word has been used, start a new cycle.
        if (availableWords.Count == 0)
            ResetProgress();

        if (availableWords.Count == 0)
            return null;

        int index = UnityEngine.Random.Range(0, availableWords.Count);
        WordEntry selectedWord = availableWords[index];

        // Mark immediately so the same word cannot be selected again,
        // even if the application closes during the round.
        usedWordIds.Add(selectedWord.id);
        availableWords.RemoveAt(index);
        SaveProgress();

        return selectedWord;
    }

    public bool HasMoreWords()
    {
        return availableWords.Count > 0;
    }

    public bool IsWordUsed(string wordId)
    {
        return !string.IsNullOrWhiteSpace(wordId) && usedWordIds.Contains(wordId);
    }

    public bool WordExists(string wordId)
    {
        if (string.IsNullOrWhiteSpace(wordId))
            return false;

        foreach (WordEntry word in allWords)
        {
            if (word.id == wordId)
                return true;
        }

        return false;
    }

    public int GetTotalWordCount()
    {
        return allWords.Count;
    }

    public int GetUsedWordCount()
    {
        return usedWordIds.Count;
    }

    public int GetRemainingWordCount()
    {
        return availableWords.Count;
    }

    public string GetProgressText()
    {
        return $"{GetUsedWordCount()} / {GetTotalWordCount()}";
    }

    public void ResetProgress()
    {
        usedWordIds.Clear();
        RebuildAvailableWords();
        SaveProgress();

        Debug.Log("WordDatabase: Word cycle reset. All words are available again.");
    }

    public void DeleteProgress()
    {
        usedWordIds.Clear();
        RebuildAvailableWords();

        try
        {
            if (File.Exists(ProgressPath))
                File.Delete(ProgressPath);
        }
        catch (Exception ex)
        {
            Debug.LogError($"WordDatabase: Could not delete progress: {ex.Message}");
        }
    }

    private string NormalizeWord(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return value.Trim().ToUpperInvariant();
    }
}

}
