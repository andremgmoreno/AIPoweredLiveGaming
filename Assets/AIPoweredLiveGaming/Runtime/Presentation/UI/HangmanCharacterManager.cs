namespace AIPoweredLiveGaming
{
using UnityEngine;

[DefaultExecutionOrder(-1000)]
public class HangmanCharacterManager : MonoBehaviour
{
    [Header("Characters in Round Order")]
    [SerializeField] private HangmanVisual[] characters;

    [Header("Starting Character")]
    [SerializeField] private int startingCharacter = 0;

    private WordGame wordGame;
    private int currentCharacterIndex;

    private void Awake()
    {
        wordGame = FindObjectOfType<WordGame>();

        if (characters == null || characters.Length == 0)
        {
            Debug.LogError("HangmanCharacterManager: no characters assigned.");
            return;
        }

        currentCharacterIndex = Mathf.Clamp(
            startingCharacter,
            0,
            characters.Length - 1
        );
    }

    private void Start()
    {
        // All HangmanVisual instances have finished Awake by now.
        // Apply the initial selection once, so only the starting character
        // can be visible.
        ApplySelection();
    }

    private void OnEnable()
    {
        if (wordGame == null)
            wordGame = FindObjectOfType<WordGame>();

        if (wordGame == null)
            return;

        wordGame.OnGameStarted += HandleGameStarted;
        wordGame.OnGameWon += HandleRoundFinished;
        wordGame.OnGameLost += HandleRoundFinished;
    }

    private void OnDisable()
    {
        if (wordGame == null)
            return;

        wordGame.OnGameStarted -= HandleGameStarted;
        wordGame.OnGameWon -= HandleRoundFinished;
        wordGame.OnGameLost -= HandleRoundFinished;
    }

    private void HandleGameStarted(string word, string category)
    {
        // Select the character for this new round.
        ApplySelection();
    }

    private void HandleRoundFinished()
    {
        if (characters == null || characters.Length == 0)
            return;

        // Keep the current character visible while its existing
        // win/lose animation plays and during the 5-second round delay.
        currentCharacterIndex =
            (currentCharacterIndex + 1) % characters.Length;
    }

    private void ApplySelection()
    {
        if (characters == null)
            return;

        for (int i = 0; i < characters.Length; i++)
        {
            if (characters[i] == null)
                continue;

            characters[i].SetSelected(i == currentCharacterIndex);
        }
    }

    public int CurrentCharacterIndex => currentCharacterIndex;
}

}
