namespace AIPoweredLiveGaming
{
using UnityEngine;

/// <summary>
/// Controls two UI curtain panels.
/// F5 closes the curtains; F6 opens them.
/// The animation uses unscaled time, so it can finish while the game is paused.
/// </summary>
public class CurtainController : MonoBehaviour
{
    [Header("Curtain Panels")]
    [SerializeField] private RectTransform curtainLeft;
    [SerializeField] private RectTransform curtainRight;

    [Header("Animation")]
    [SerializeField, Min(0.05f)] private float animationDuration = 1.0f;
    [SerializeField] private bool startWithCurtainsOpen = true;
    [SerializeField] private bool useSmoothStep = true;

    [Header("Keyboard")]
    [SerializeField] private bool listenToFunctionKeys = true;
    [SerializeField] private KeyCode closeKey = KeyCode.F5;
    [SerializeField] private KeyCode openKey = KeyCode.F6;

    [Header("Gameplay Pause")]
    [Tooltip("When enabled, the game time scale becomes 0 after the curtains finish closing and is restored after they finish opening. TikTok's connection is not disconnected. Unity systems that rely on scaled time or WaitForSeconds will pause too.")]
    [SerializeField] private bool pauseTimeScaleWhenClosed = true;

    private Vector2 leftClosedPosition;
    private Vector2 rightClosedPosition;
    private Vector2 leftOpenPosition;
    private Vector2 rightOpenPosition;

    private Vector2 leftAnimationStart;
    private Vector2 rightAnimationStart;
    private Vector2 leftAnimationTarget;
    private Vector2 rightAnimationTarget;

    private float animationElapsed;
    private bool isAnimating;
    private bool isClosed;
    private bool pauseAfterClosing;
    private bool restoreTimeScaleAfterOpening;

    private float timeScaleBeforePause = 1f;
    private bool controllerPausedTimeScale;

    public bool IsClosed => isClosed && !isAnimating;
    public bool IsAnimating => isAnimating;

    private void Awake()
    {
        if (!ValidateReferences())
        {
            enabled = false;
            return;
        }

        // The positions authored in the scene are treated as the CLOSED layout.
        // Do not change the current RectTransform size, Y position, pivot or scale.
        leftClosedPosition = curtainLeft.anchoredPosition;
        rightClosedPosition = curtainRight.anchoredPosition;

        float travelDistance = GetTravelDistance();
        leftOpenPosition = leftClosedPosition + Vector2.left * travelDistance;
        rightOpenPosition = rightClosedPosition + Vector2.right * travelDistance;
    }

    private void Start()
    {
        if (startWithCurtainsOpen)
        {
            curtainLeft.anchoredPosition = leftOpenPosition;
            curtainRight.anchoredPosition = rightOpenPosition;
            isClosed = false;
        }
        else
        {
            curtainLeft.anchoredPosition = leftClosedPosition;
            curtainRight.anchoredPosition = rightClosedPosition;
            isClosed = true;

            if (pauseTimeScaleWhenClosed)
                PauseGameTimeScale();
        }
    }

    private void Update()
    {
        if (listenToFunctionKeys)
        {
            if (Input.GetKeyDown(closeKey))
                CloseCurtains();
            else if (Input.GetKeyDown(openKey))
                OpenCurtains();
        }

        if (isAnimating)
            UpdateAnimation();
    }

    /// <summary>Starts closing both panels toward their authored scene positions.</summary>
    public void CloseCurtains()
    {
        if (!ReferencesAreValid())
            return;

        if (!isAnimating && isClosed)
            return;

        BeginAnimation(leftClosedPosition, rightClosedPosition);
        pauseAfterClosing = true;
        restoreTimeScaleAfterOpening = false;
    }

    /// <summary>Moves both panels off-screen and restores game time when fully open.</summary>
    public void OpenCurtains()
    {
        if (!ReferencesAreValid())
            return;

        if (!isAnimating && !isClosed && !controllerPausedTimeScale)
            return;

        BeginAnimation(leftOpenPosition, rightOpenPosition);
        pauseAfterClosing = false;
        restoreTimeScaleAfterOpening = true;
    }

    private void BeginAnimation(Vector2 leftTarget, Vector2 rightTarget)
    {
        leftAnimationStart = curtainLeft.anchoredPosition;
        rightAnimationStart = curtainRight.anchoredPosition;
        leftAnimationTarget = leftTarget;
        rightAnimationTarget = rightTarget;
        animationElapsed = 0f;
        isAnimating = true;
    }

    private void UpdateAnimation()
    {
        animationElapsed += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(animationElapsed / Mathf.Max(0.05f, animationDuration));

        if (useSmoothStep)
            t = t * t * (3f - 2f * t);

        curtainLeft.anchoredPosition = Vector2.LerpUnclamped(
            leftAnimationStart,
            leftAnimationTarget,
            t
        );

        curtainRight.anchoredPosition = Vector2.LerpUnclamped(
            rightAnimationStart,
            rightAnimationTarget,
            t
        );

        if (animationElapsed < animationDuration)
            return;

        curtainLeft.anchoredPosition = leftAnimationTarget;
        curtainRight.anchoredPosition = rightAnimationTarget;
        isAnimating = false;

        if (pauseAfterClosing)
        {
            isClosed = true;
            if (pauseTimeScaleWhenClosed)
                PauseGameTimeScale();
        }
        else
        {
            isClosed = false;
            if (restoreTimeScaleAfterOpening)
                RestoreGameTimeScale();
        }
    }

    private void PauseGameTimeScale()
    {
        if (controllerPausedTimeScale)
            return;

        timeScaleBeforePause = Time.timeScale;
        if (timeScaleBeforePause <= 0f)
            timeScaleBeforePause = 1f;

        Time.timeScale = 0f;
        controllerPausedTimeScale = true;
        Debug.Log("CURTAIN | Closed. Game time paused; TikTok connection remains active.", this);
    }

    private void RestoreGameTimeScale()
    {
        if (!controllerPausedTimeScale)
            return;

        Time.timeScale = timeScaleBeforePause;
        controllerPausedTimeScale = false;
        Debug.Log("CURTAIN | Open. Game time restored.", this);
    }

    private float GetTravelDistance()
    {
        RectTransform parentRect = curtainLeft.parent as RectTransform;
        float parentWidth = parentRect != null ? parentRect.rect.width : Screen.width;
        float panelWidth = Mathf.Max(curtainLeft.rect.width, curtainRight.rect.width);

        // Move each panel far enough that its full RectTransform clears the Canvas.
        return parentWidth + panelWidth;
    }

    private bool ValidateReferences()
    {
        if (curtainLeft != null && curtainRight != null)
            return true;

        Debug.LogError(
            "CurtainController: assign both Curtain Left and Curtain Right RectTransforms in the Inspector.",
            this
        );
        return false;
    }

    private bool ReferencesAreValid()
    {
        return curtainLeft != null && curtainRight != null;
    }

    private void OnDisable()
    {
        // Avoid leaving the entire Unity project paused if this component is disabled.
        RestoreGameTimeScale();
    }

    private void OnDestroy()
    {
        RestoreGameTimeScale();
    }
}

}
