namespace AIPoweredLiveGaming
{
using UnityEngine;

public class ToyManualKeyboardController : MonoBehaviour
{
    private enum ControlMode
    {
        None,
        Rotate,
        Drive,
        Tandus
    }

    [Header("Toy manual control")]
    [SerializeField] private ToyMovementCoordinator coordinator;
    [SerializeField, Min(0.1f)] private float keepAliveInterval = 0.25f;
    [SerializeField, Range(0.05f, 0.5f)] private float manualPulseDuration = 0.16f;
    [SerializeField, Range(0.15f, 1f)] private float manualPulseRepeatInterval = 0.38f;

    [Header("Tandus manual control")]
    [SerializeField] private TandusMovementController tandusMovement;

    [Header("Feedback")]
    [SerializeField] private float feedbackDuration = 1.2f;
    [SerializeField] private float fadeDuration = 0.25f;

    private ControlMode mode = ControlMode.None;
    private float nextKeepAliveTime;
    private string currentAction;
    private string currentTandusAction;
    private float nextToyPulseTime;
    private float toyPulseStopTime;
    private bool toyPulseActive;
    private float nextTandusPulseTime;
    private Coroutine tandusPulseRoutine;

    // Temporary feedback
    private string feedbackMessage;
    private float feedbackUntil;

    private GUIStyle feedbackStyle;
    private GUIStyle shadowStyle;

    private void Awake()
    {
        if (coordinator == null)
            coordinator = ToyMovementCoordinator.Instance;

        if (coordinator == null)
            coordinator = FindObjectOfType<ToyMovementCoordinator>();

        if (tandusMovement == null)
            tandusMovement = FindObjectOfType<TandusMovementController>();
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F1))
            SelectToyMode(ControlMode.Drive, "DRIVE");

        if (Input.GetKeyDown(KeyCode.F2))
            SelectTandusMode();

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            ExitToyManualMode();
            ExitTandusManualMode();
            mode = ControlMode.None;

            ShowFeedback("OFF");
            return;
        }

        if (mode == ControlMode.Rotate || mode == ControlMode.Drive)
            UpdateToyArrows();
        else if (mode == ControlMode.Tandus)
            UpdateTandusArrows();

        if ((mode == ControlMode.Rotate || mode == ControlMode.Drive) &&
            Time.unscaledTime >= nextKeepAliveTime)
        {
            coordinator?.SendManualKeepAlive();

            nextKeepAliveTime =
                Time.unscaledTime + Mathf.Max(0.15f, keepAliveInterval);
        }
    }

    private void SelectToyMode(ControlMode selectedMode, string firmwareMode)
    {
        // Clear any previous message before trying again.
        // Failed attempts must remain completely invisible.
        ClearFeedback();

        if (coordinator == null)
            return;

        // Only show feedback when activation is accepted.
        if (!coordinator.SetManualControlMode(firmwareMode))
            return;

        // Stop Tandus before handing the keyboard back to Toy.
        ExitTandusManualMode();

        mode = selectedMode;
        currentAction = null;
        nextKeepAliveTime = Time.unscaledTime;

        coordinator.SendManualAction("STOP");
        toyPulseActive = false;
        currentAction = "STOP";
        nextToyPulseTime = Time.unscaledTime;

        ShowFeedback("F1");
    }

    private void SelectTandusMode()
    {
        ClearFeedback();

        if (tandusMovement == null)
        {
            Debug.LogWarning(
                "[TANDUS MANUAL] TandusMovementController was not found. " +
                "Assign it in the Inspector or add it to the scene.");
            return;
        }

        // Release Toy manual mode before switching to Tandus.
        ExitToyManualMode();

        mode = ControlMode.Tandus;
        currentTandusAction = null;
        nextTandusPulseTime = Time.unscaledTime;

        // Ensure the robot is stopped when manual control starts.
        tandusMovement.MoveDirection("S");

        ShowFeedback("F2");
    }

    private void UpdateToyArrows()
    {
        int vertical = 0;
        int horizontal = 0;

        bool up = Input.GetKey(KeyCode.UpArrow);
        bool down = Input.GetKey(KeyCode.DownArrow);
        bool left = Input.GetKey(KeyCode.LeftArrow);
        bool right = Input.GetKey(KeyCode.RightArrow);

        if (up != down)
            vertical = up ? 1 : -1;

        if (left != right)
            horizontal = left ? -1 : 1;

        // F1 is a drive mode. Never keep a motor command active for as long
        // as a key is held: issue short pulses and an explicit STOP between them.
        string action = ResolveAction(vertical, horizontal);
        float now = Time.unscaledTime;

        if (action == "STOP")
        {
            if (toyPulseActive || currentAction != "STOP")
                coordinator?.SendManualAction("STOP");

            currentAction = "STOP";
            toyPulseActive = false;
            nextToyPulseTime = now + manualPulseRepeatInterval;
            return;
        }

        if (action != currentAction)
        {
            // Stop the previous direction before changing direction.
            if (toyPulseActive)
                coordinator?.SendManualAction("STOP");

            currentAction = action;
            toyPulseActive = false;
            nextToyPulseTime = now;
        }

        if (toyPulseActive && now >= toyPulseStopTime)
        {
            coordinator?.SendManualAction("STOP");
            toyPulseActive = false;
        }

        if (!toyPulseActive && now >= nextToyPulseTime)
        {
            coordinator?.SendManualAction(action);
            toyPulseActive = true;
            toyPulseStopTime = now + Mathf.Clamp(manualPulseDuration, 0.05f, 0.5f);
            nextToyPulseTime = now + Mathf.Max(
                manualPulseRepeatInterval,
                manualPulseDuration + 0.08f
            );
        }
    }

    private void UpdateTandusArrows()
    {
        bool up = Input.GetKey(KeyCode.UpArrow);
        bool down = Input.GetKey(KeyCode.DownArrow);
        bool left = Input.GetKey(KeyCode.LeftArrow);
        bool right = Input.GetKey(KeyCode.RightArrow);

        string action = "S";

        // Tandus firmware accepts one direction at a time (F/B/L/R/S).
        if (up != down)
            action = up ? "F" : "B";
        else if (left != right)
            action = left ? "L" : "R";

        if (action == "S")
        {
            currentTandusAction = "S";
            return; // MoveDirectionFor sends STOP automatically after each pulse.
        }

        if (action != currentTandusAction)
        {
            currentTandusAction = action;
            nextTandusPulseTime = Time.unscaledTime;
        }

        // One coroutine at a time. The timed movement always ends with STOP,
        // and repeated pulses are spaced to prevent a backlog of HTTP commands.
        if (tandusPulseRoutine == null && Time.unscaledTime >= nextTandusPulseTime)
        {
            float pulse = Mathf.Clamp(manualPulseDuration, 0.05f, 0.5f);
            nextTandusPulseTime = Time.unscaledTime +
                Mathf.Max(manualPulseRepeatInterval, pulse + 0.1f);
            tandusPulseRoutine = StartCoroutine(RunTandusPulse(action, pulse));
        }
    }

    private System.Collections.IEnumerator RunTandusPulse(string action, float duration)
    {
        yield return tandusMovement.MoveDirectionFor(action, duration);
        tandusPulseRoutine = null;
    }

    private static string ResolveAction(int vertical, int horizontal)
    {
        if (vertical > 0 && horizontal < 0) return "FORWARD_LEFT";
        if (vertical > 0 && horizontal > 0) return "FORWARD_RIGHT";
        if (vertical < 0 && horizontal < 0) return "BACKWARD_LEFT";
        if (vertical < 0 && horizontal > 0) return "BACKWARD_RIGHT";

        if (vertical > 0) return "FORWARD";
        if (vertical < 0) return "BACKWARD";
        if (horizontal < 0) return "LEFT";
        if (horizontal > 0) return "RIGHT";

        return "STOP";
    }

    private void ExitToyManualMode()
    {
        if (coordinator != null &&
            (mode == ControlMode.Rotate || mode == ControlMode.Drive))
        {
            coordinator.ExitManualControl();
        }

        currentAction = null;
        toyPulseActive = false;
    }

    private void ExitTandusManualMode()
    {
        if (mode == ControlMode.Tandus && tandusMovement != null)
            tandusMovement.MoveDirection("S");

        currentTandusAction = null;
        // Do not cancel an in-flight timed pulse: its coroutine sends STOP.
    }

    private void ShowFeedback(string message)
    {
        feedbackMessage = message;
        feedbackUntil = Time.unscaledTime + feedbackDuration;
    }

    private void ClearFeedback()
    {
        feedbackMessage = null;
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            ExitToyManualMode();
            ExitTandusManualMode();
            mode = ControlMode.None;
            ClearFeedback();
        }
    }

    private void OnDisable()
    {
        ExitToyManualMode();
        ExitTandusManualMode();
        mode = ControlMode.None;
        ClearFeedback();
    }

    private void OnGUI()
    {
        if (string.IsNullOrEmpty(feedbackMessage))
            return;

        float remaining = feedbackUntil - Time.unscaledTime;

        if (remaining <= 0f)
        {
            ClearFeedback();
            return;
        }

        if (feedbackStyle == null)
        {
            feedbackStyle = new GUIStyle(GUI.skin.label);
            feedbackStyle.fontSize = Mathf.RoundToInt(
                Mathf.Clamp(Screen.height / 120f, 11f, 15f)
            );
            feedbackStyle.fontStyle = FontStyle.Bold;
            feedbackStyle.alignment = TextAnchor.MiddleCenter;
            feedbackStyle.normal.textColor = Color.white;
        }

        if (shadowStyle == null)
        {
            shadowStyle = new GUIStyle(feedbackStyle);
            shadowStyle.normal.textColor = Color.black;
        }

        float alpha = fadeDuration > 0f
            ? Mathf.Clamp01(remaining / fadeDuration)
            : 1f;

        // Small label, centered, very close to the bottom.
        Rect labelRect = new Rect(
            0f,
            Screen.height - 48f,
            Screen.width,
            26f
        );

        Color previousColor = GUI.color;

        GUI.color = new Color(1f, 1f, 1f, alpha);

        GUI.Label(
            new Rect(
                labelRect.x + 1f,
                labelRect.y + 1f,
                labelRect.width,
                labelRect.height
            ),
            feedbackMessage,
            shadowStyle
        );

        GUI.Label(labelRect, feedbackMessage, feedbackStyle);

        GUI.color = previousColor;
    }
}

}
