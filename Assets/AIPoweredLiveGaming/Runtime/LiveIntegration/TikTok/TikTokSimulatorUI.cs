namespace AIPoweredLiveGaming
{
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class TikTokSimulatorUI : MonoBehaviour
{
    [Header("Development UI")]
    [SerializeField] private bool showOnStart = true;
    [SerializeField] private KeyCode toggleKey = KeyCode.F8;

    [Header("Panel")]
    [SerializeField] private float panelWidth = 430f;
    [SerializeField] private float panelHeight = 650f;

    private TikTokBridge bridge;
    private RobotEventProcessor processor;

    private GameObject root;
    private GameObject panel;

    private Button eventTypeButton;
    private TMP_Text eventTypeButtonText;

    private TMP_Text usernameText;
    private TMP_Text messageText;
    private TMP_Text giftText;

    private TMP_Text feedText;
    private TMP_Text queueText;
    private TMP_Text statusText;

    private int eventTypeIndex;
    private readonly string[] eventTypes = { "CHAT", "JOIN", "HEART", "GIFT" };

    private int usernameIndex;
    private readonly string[] usernames =
    {
        "Ana",
        "João",
        "Carmen",
        "Pedro",
        "Rita"
    };

    private int messageIndex;
    private readonly string[] messages =
    {
        "A",
        "B",
        "C",
        "D",
        "AMOR",
        "CASA",
        "GATO"
    };

    private int giftIndex;
    private readonly string[] gifts =
    {
        "Rose",
        "Heart",
        "Galaxy",
        "Lion"
    };

    private readonly List<string> feedLines = new();

    private void Awake()
    {
        bridge = FindObjectOfType<TikTokBridge>();
        processor = FindObjectOfType<RobotEventProcessor>();

        EnsureEventSystem();
        CreateSimulatorCanvas();
        CreateInterface();
        SetVisible(showOnStart);
    }

    private void Update()
    {
        if (Input.GetKeyDown(toggleKey) && root != null)
            SetVisible(!root.activeSelf);

        if (root != null && root.activeSelf)
            RefreshQueueText();
    }

    private void CreateSimulatorCanvas()
    {
        GameObject canvasObject = new GameObject("TikTokSimulatorCanvas");

        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1536f, 1024f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasObject.AddComponent<GraphicRaycaster>();
    }

    private void CreateInterface()
    {
        GameObject canvasObject = GameObject.Find("TikTokSimulatorCanvas");

        root = new GameObject("TikTokSimulatorUI");
        root.transform.SetParent(canvasObject.transform, false);

        RectTransform rootRect = root.AddComponent<RectTransform>();
        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.pivot = new Vector2(0.5f, 0.5f);
        rootRect.anchoredPosition = Vector2.zero;
        rootRect.sizeDelta = Vector2.zero;

        panel = CreatePanel(root.transform, panelWidth, panelHeight);

        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(1f, 0.5f);
        panelRect.anchorMax = new Vector2(1f, 0.5f);
        panelRect.pivot = new Vector2(1f, 0.5f);
        panelRect.anchoredPosition = new Vector2(-25f, 0f);

        CreateLabel(panel.transform, "TIKTOK DEV SIMULATOR",
            new Vector2(20, -20), 24, true);

        CreateLabel(panel.transform, "Event type",
            new Vector2(20, -65), 14, false);

        eventTypeButton = CreateButton(
            panel.transform,
            "",
            new Vector2(20, -90),
            390f,
            38f
        );

        eventTypeButtonText = eventTypeButton.GetComponentInChildren<TMP_Text>();
        eventTypeButton.onClick.AddListener(CycleEventType);
        UpdateEventTypeButton();

        CreateLabel(panel.transform, "Username",
            new Vector2(20, -145), 14, false);

        Button usernameButton = CreateButton(
            panel.transform,
            usernames[usernameIndex],
            new Vector2(20, -170),
            390f,
            38f
        );

        usernameText = usernameButton.GetComponentInChildren<TMP_Text>();
        usernameButton.onClick.AddListener(CycleUsername);

        CreateLabel(panel.transform, "Message",
            new Vector2(20, -220), 14, false);

        Button messageButton = CreateButton(
            panel.transform,
            messages[messageIndex],
            new Vector2(20, -245),
            390f,
            38f
        );

        messageText = messageButton.GetComponentInChildren<TMP_Text>();
        messageButton.onClick.AddListener(CycleMessage);

        CreateLabel(panel.transform, "Gift name",
            new Vector2(20, -295), 14, false);

        Button giftButton = CreateButton(
            panel.transform,
            gifts[giftIndex],
            new Vector2(20, -320),
            390f,
            38f
        );

        giftText = giftButton.GetComponentInChildren<TMP_Text>();
        giftButton.onClick.AddListener(CycleGift);

        Button sendButton = CreateButton(
            panel.transform,
            "SEND EVENT",
            new Vector2(20, -375),
            390f,
            45f
        );

        sendButton.onClick.AddListener(SendCurrentEvent);

        statusText = CreateText(
            panel.transform,
            "Ready.",
            new Vector2(20, -425),
            390f,
            28f,
            13,
            false
        );

        queueText = CreateText(
            panel.transform,
            "Queues",
            new Vector2(20, -455),
            390f,
            70f,
            14,
            false
        );

        CreateLabel(panel.transform, "TikTok chat feed",
            new Vector2(20, -535), 14, true);

        feedText = CreateText(
            panel.transform,
            "",
            new Vector2(20, -560),
            390f,
            70f,
            13,
            false
        );

        RefreshQueueText();
    }

    private void CycleEventType()
    {
        eventTypeIndex = (eventTypeIndex + 1) % eventTypes.Length;
        UpdateEventTypeButton();
    }

    private void UpdateEventTypeButton()
    {
        if (eventTypeButtonText != null)
            eventTypeButtonText.text = eventTypes[eventTypeIndex];
    }

    private void CycleUsername()
    {
        usernameIndex = (usernameIndex + 1) % usernames.Length;

        if (usernameText != null)
            usernameText.text = usernames[usernameIndex];
    }

    private void CycleMessage()
    {
        messageIndex = (messageIndex + 1) % messages.Length;

        if (messageText != null)
            messageText.text = messages[messageIndex];
    }

    private void CycleGift()
    {
        giftIndex = (giftIndex + 1) % gifts.Length;

        if (giftText != null)
            giftText.text = gifts[giftIndex];
    }

    private void SendCurrentEvent()
    {
        Debug.Log("TikTokSimulatorUI: SEND EVENT clicked.");

        if (bridge == null)
            bridge = FindObjectOfType<TikTokBridge>();

        if (bridge == null)
        {
            SetStatus("ERROR: TikTokBridge not found.");
            Debug.LogError("TikTokSimulatorUI: TikTokBridge not found.");
            return;
        }

        string username = usernames[usernameIndex];

        switch (eventTypeIndex)
        {
            case 0:
                {
                    string message = messages[messageIndex];

                    bridge.ReceiveChatMessage(username, message);
                    AddFeed($"@{username}: {message}");
                    SetStatus($"CHAT sent: {username} → {message}");
                    break;
                }

            case 1:
                bridge.ReceiveJoin(username);
                AddFeed($"JOIN @{username}");
                SetStatus($"JOIN sent: {username}");
                break;

            case 2:
                bridge.ReceiveHeart(username);
                AddFeed($"HEART @{username}");
                SetStatus($"HEART sent: {username}");
                break;

            case 3:
                {
                    string gift = gifts[giftIndex];

                    bridge.ReceiveGift(username, gift);
                    AddFeed($"GIFT @{username}: {gift}");
                    SetStatus($"GIFT sent: {username} → {gift}");
                    break;
                }
        }

        RefreshQueueText();
    }

    private void AddFeed(string line)
    {
        feedLines.Add(line);

        while (feedLines.Count > 5)
            feedLines.RemoveAt(0);

        if (feedText != null)
            feedText.text = string.Join("\n", feedLines);
    }

    private void SetStatus(string message)
    {
        if (statusText != null)
            statusText.text = message;
    }

    private void RefreshQueueText()
    {
        if (queueText == null)
            return;

        if (processor == null)
            processor = FindObjectOfType<RobotEventProcessor>();

        if (processor == null)
        {
            queueText.text =
                "LETTERS   -\n" +
                "GUESSES   -\n" +
                "COMMENTS  -\n" +
                "REACTIONS -";
            return;
        }

        queueText.text =
            $"LETTERS   {processor.LetterQueueCount}\n" +
            $"GUESSES   {processor.WordGuessQueueCount}\n" +
            $"COMMENTS  {processor.CommentQueueCount}\n" +
            $"REACTIONS {processor.ReactionQueueCount}";
    }

    public void SetVisible(bool visible)
    {
        if (root != null)
            root.SetActive(visible);
    }

    private void EnsureEventSystem()
    {
        EventSystem eventSystem = FindObjectOfType<EventSystem>();

        if (eventSystem == null)
        {
            GameObject go = new GameObject("TikTokSimulatorEventSystem");
            eventSystem = go.AddComponent<EventSystem>();
            go.AddComponent<StandaloneInputModule>();
        }
        else if (eventSystem.GetComponent<BaseInputModule>() == null)
        {
            eventSystem.gameObject.AddComponent<StandaloneInputModule>();
        }
    }

    private GameObject CreatePanel(Transform parent, float width, float height)
    {
        GameObject go = new GameObject("TikTok Simulator");
        go.transform.SetParent(parent, false);

        Image image = go.AddComponent<Image>();
        image.color = new Color(0.035f, 0.035f, 0.045f, 0.94f);
        image.raycastTarget = true;

        RectTransform rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(width, height);

        return go;
    }

    private TMP_Text CreateLabel(
        Transform parent,
        string text,
        Vector2 position,
        float size,
        bool bold)
    {
        return CreateText(parent, text, position, 390f, 35f, size, bold);
    }

    private TMP_Text CreateText(
        Transform parent,
        string text,
        Vector2 position,
        float width,
        float height,
        float fontSize,
        bool bold)
    {
        GameObject go = new GameObject("Text");
        go.transform.SetParent(parent, false);

        TMP_Text textComponent = go.AddComponent<TextMeshProUGUI>();
        textComponent.text = text;
        textComponent.fontSize = fontSize;
        textComponent.color = Color.white;
        textComponent.alignment = TextAlignmentOptions.TopLeft;
        textComponent.enableWordWrapping = true;
        textComponent.raycastTarget = false;

        if (bold)
            textComponent.fontStyle = FontStyles.Bold;

        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(width, height);

        return textComponent;
    }

    private Button CreateButton(
        Transform parent,
        string text,
        Vector2 position,
        float width,
        float height)
    {
        GameObject go = new GameObject("Button");
        go.transform.SetParent(parent, false);

        Image image = go.AddComponent<Image>();
        image.color = new Color(0.12f, 0.12f, 0.15f, 1f);

        Button button = go.AddComponent<Button>();
        button.interactable = true;

        GameObject textObject = new GameObject("Text");
        textObject.transform.SetParent(go.transform, false);

        TextMeshProUGUI label = textObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = 16;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;

        RectTransform textRect = label.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;

        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = new Vector2(width, height);

        return button;
    }
}

}
