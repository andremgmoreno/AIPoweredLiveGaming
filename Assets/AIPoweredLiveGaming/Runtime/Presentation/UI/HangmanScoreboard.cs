namespace AIPoweredLiveGaming
{
using TMPro;
using UnityEngine;

/// <summary>
/// Persistent scoreboard for the Hangman live game.
/// CHAT gains a point when the chat wins the round; FORCA gains a point
/// when the hangman survives and the round is lost.
///
/// Uses TWO independent TMP labels.
/// This component ONLY writes the numeric value into the labels and does not
/// modify font, size, color, alignment, material, margins, or any other TMP UI setting.
/// </summary>
[AddComponentMenu("Scripts/Hangman Scoreboard")]
public class HangmanScoreboard : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private TMP_Text chatScoreText;
    [SerializeField] private TMP_Text forcaScoreText;

    private WordGame wordGame;
    private int chatScore;
    private int forcaScore;

    private void Awake()
    {
        if (wordGame == null)
            wordGame = FindObjectOfType<WordGame>();

        Refresh();
    }

    private void OnEnable()
    {
        if (wordGame == null)
            wordGame = FindObjectOfType<WordGame>();

        if (wordGame == null)
            return;

        wordGame.OnGameWon += HandleGameWon;
        wordGame.OnGameLost += HandleGameLost;
        Refresh();
    }

    private void OnDisable()
    {
        if (wordGame == null)
            return;

        wordGame.OnGameWon -= HandleGameWon;
        wordGame.OnGameLost -= HandleGameLost;
    }

    private void HandleGameWon()
    {
        chatScore++;
        Refresh();
    }

    private void HandleGameLost()
    {
        forcaScore++;
        Refresh();
    }

    private void Refresh()
    {
        // IMPORTANT: do not change any TMP visual property here.
        // The appearance comes entirely from ScoreChat / ScoreForca in Unity.
        if (chatScoreText != null)
            chatScoreText.text = chatScore.ToString();

        if (forcaScoreText != null)
            forcaScoreText.text = forcaScore.ToString();
    }

    public void ResetScore()
    {
        chatScore = 0;
        forcaScore = 0;
        Refresh();
    }

    public int ChatScore => chatScore;
    public int ForcaScore => forcaScore;
}

}
