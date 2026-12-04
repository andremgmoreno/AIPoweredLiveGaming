namespace AIPoweredLiveGaming
{

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class HeartAttemptsUI : MonoBehaviour
{
    [Header("Sprites")]
    [SerializeField] private Sprite fullHeart;
    [SerializeField] private Sprite emptyHeart;

    [Header("Colors")]
    [SerializeField] private Color fullHeartColor = Color.white;
    [SerializeField]
    private Color emptyHeartColor =
        new Color32(135, 135, 135, 255);

    [Header("Layout")]
    [SerializeField] private int totalAttempts = 6;
    [SerializeField] private float heartSize = 58f;
    [SerializeField] private float spacing = 4f;

    private readonly List<Image> hearts = new();
    private WordGame wordGame;
    private int wrongAttempts;

    private void OnEnable()
    {
        wordGame = FindObjectOfType<WordGame>();

        if (wordGame != null)
        {
            wordGame.OnWrongLetter += HandleWrongLetter;
            wordGame.OnGameStarted += HandleGameStarted;
        }
        else
        {
            Debug.LogError("HeartAttemptsUI: WordGame not found!");
        }
    }

    private void OnDisable()
    {
        if (wordGame != null)
        {
            wordGame.OnWrongLetter -= HandleWrongLetter;
            wordGame.OnGameStarted -= HandleGameStarted;
        }
    }

    private void Awake()
    {
        CreateHearts();
        RefreshHearts();
    }

    private void HandleWrongLetter(char letter)
    {
        RegisterWrongGuess();
        Debug.Log(
            $"HEARTS: Wrong letter {letter} | " +
            $"{wrongAttempts}/{totalAttempts}"
        );
    }

    private void HandleGameStarted(string word, string category)
    {
        ResetHearts();
    }

    private void CreateHearts()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
            Destroy(transform.GetChild(i).gameObject);

        hearts.Clear();

        RectTransform container = GetComponent<RectTransform>();

        float totalWidth =
            totalAttempts * heartSize +
            (totalAttempts - 1) * spacing;

        container.sizeDelta = new Vector2(totalWidth, heartSize);

        for (int i = 0; i < totalAttempts; i++)
        {
            GameObject obj = new GameObject(
                "Heart_" + (i + 1),
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image)
            );

            obj.transform.SetParent(transform, false);

            RectTransform rect = obj.GetComponent<RectTransform>();

            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(heartSize, heartSize);

            float startX = -totalWidth / 2f + heartSize / 2f;

            rect.anchoredPosition = new Vector2(
                startX + i * (heartSize + spacing),
                0f
            );

            Image image = obj.GetComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;

            hearts.Add(image);
        }
    }

    public void RegisterWrongGuess()
    {
        wrongAttempts = Mathf.Clamp(
            wrongAttempts + 1, 0, totalAttempts
        );

        RefreshHearts();
    }

    public void ResetHearts()
    {
        wrongAttempts = 0;
        RefreshHearts();
    }

    private void RefreshHearts()
    {
        for (int i = 0; i < hearts.Count; i++)
        {
            bool isEmpty = i >= totalAttempts - wrongAttempts;

            hearts[i].sprite = isEmpty ? emptyHeart : fullHeart;
            hearts[i].color = isEmpty
                ? emptyHeartColor
                : fullHeartColor;

            hearts[i].enabled = hearts[i].sprite != null;
        }
    }
}

}
