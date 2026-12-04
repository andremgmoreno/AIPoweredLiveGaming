namespace AIPoweredLiveGaming
{
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

public class HangmanVisual : MonoBehaviour
{
    [Header("Character Selection")]
    [SerializeField] private bool selected = true;

    private CanvasGroup canvasGroup;
    private Canvas sortingCanvas;

    [Header("Body Parts")]
    [SerializeField] private GameObject head;
    [SerializeField] private GameObject body;
    [SerializeField] private GameObject leftArm;
    [SerializeField] private GameObject rightArm;
    [SerializeField] private GameObject leftLeg;
    [SerializeField] private GameObject rightLeg;

    [Header("Face Objects")]
    [SerializeField] private GameObject nose;
    [SerializeField] private GameObject hair;
    [SerializeField] private GameObject accessory;

    [Header("Face Images")]
    [SerializeField] private Image leftEyeImage;
    [SerializeField] private Image rightEyeImage;
    [SerializeField] private Image mouthImage;

    [Header("Left Eye Expressions")]
    [SerializeField] private Sprite leftEyeNormal;
    [SerializeField] private Sprite leftEyeWorried;
    [SerializeField] private Sprite leftEyeScared;
    [SerializeField] private Sprite leftEyeDesperate;
    [SerializeField] private Sprite leftEyeDefeated;
    [SerializeField] private Sprite leftEyeHappy;

    [Header("Right Eye Expressions")]
    [SerializeField] private Sprite rightEyeNormal;
    [SerializeField] private Sprite rightEyeWorried;
    [SerializeField] private Sprite rightEyeScared;
    [SerializeField] private Sprite rightEyeDesperate;
    [SerializeField] private Sprite rightEyeDefeated;
    [SerializeField] private Sprite rightEyeHappy;

    [Header("Mouth Expressions")]
    [SerializeField] private Sprite mouthNormal;
    [SerializeField] private Sprite mouthWorried;
    [SerializeField] private Sprite mouthScared;
    [SerializeField] private Sprite mouthDesperate;
    [SerializeField] private Sprite mouthDefeated;
    [SerializeField] private Sprite mouthHappy;

    [Header("Part Animation")]
    [SerializeField] private float animationDuration = 0.18f;
    [SerializeField] private float startScale = 0.65f;

    [Header("Result Animation")]
    private float winJumpHeight = 40f;
    private float winJumpDuration = 0.35f;
    private float loseShakeAngle = 5f;
    private float loseShakeDuration = 0.5f;

    [Header("Victory Dance")]
    private float danceDuration = 4.5f;
    private float danceBounceHeight = 5f;
    private float danceBounceSpeed = 5f;
    private float armDanceAngle = 2f;
    private float armDanceSpeed = 5f;

    [Header("Game")]
    [SerializeField] private WordGame wordGame;

    private Coroutine animationCoroutine;
    private Coroutine resultAnimationCoroutine;

    private RectTransform characterRect;
    private Vector2 characterOriginalPosition;
    private Quaternion characterOriginalRotation;

    private int originalSiblingIndex;

    private Quaternion leftArmOriginalRotation;
    private Quaternion rightArmOriginalRotation;

    private void Awake()
    {
        canvasGroup = GetComponent<CanvasGroup>();

        if (canvasGroup == null)
            canvasGroup = gameObject.AddComponent<CanvasGroup>();

        sortingCanvas = GetComponent<Canvas>();
        if (sortingCanvas == null)
            sortingCanvas = gameObject.AddComponent<Canvas>();

        sortingCanvas.overrideSorting = false;

        SetSelected(selected);

        if (wordGame == null)
            wordGame = FindObjectOfType<WordGame>();

        if (transform is RectTransform characterTransform)
        {
            characterRect = characterTransform;
            characterOriginalPosition = characterRect.anchoredPosition;
            characterOriginalRotation = characterRect.localRotation;
        }

        originalSiblingIndex = transform.GetSiblingIndex();

        if (leftArm != null)
        {
            RectTransform leftArmRect =
                leftArm.GetComponent<RectTransform>();

            if (leftArmRect != null)
                leftArmOriginalRotation = leftArmRect.localRotation;
        }

        if (rightArm != null)
        {
            RectTransform rightArmRect =
                rightArm.GetComponent<RectTransform>();

            if (rightArmRect != null)
                rightArmOriginalRotation = rightArmRect.localRotation;
        }
    }

    private void OnEnable()
    {
        if (wordGame == null)
            return;

        wordGame.OnGameStarted += HandleGameStarted;
        wordGame.OnWrongLetter += HandleWrongLetter;
        wordGame.OnGameWon += HandleGameWon;
        wordGame.OnGameLost += HandleGameLost;
    }

    private void OnDisable()
    {
        if (wordGame == null)
            return;

        wordGame.OnGameStarted -= HandleGameStarted;
        wordGame.OnWrongLetter -= HandleWrongLetter;
        wordGame.OnGameWon -= HandleGameWon;
        wordGame.OnGameLost -= HandleGameLost;

        StopCurrentAnimation();
        StopResultAnimation();
    }

    private void HandleGameStarted(string word, string category)
    {
        if (!selected)
            return;

        transform.SetSiblingIndex(originalSiblingIndex);

        StopResultAnimation();

        ResetCharacterTransform();
        ResetArmTransforms();
        ResetVisual();

        ApplyExpression(Expression.Normal);
    }

    private void HandleWrongLetter(char letter)
    {
        if (!selected)
            return;

        int attempts = wordGame.WrongAttempts;

        GameObject part = GetPartForAttempt(attempts);

        if (part != null)
            ShowPartAnimated(part);

        UpdateExpression(attempts);
    }

    private void HandleGameWon()
    {
        if (!selected)
            return;

        ShowCompleteCharacter();
        BringCharacterToFront();
        ApplyExpression(Expression.Happy);

        StopResultAnimation();
        resultAnimationCoroutine = StartCoroutine(WinAnimation());
    }

    private void HandleGameLost()
    {
        if (!selected)
            return;

        ApplyExpression(Expression.Defeated);

        StopResultAnimation();
        resultAnimationCoroutine = StartCoroutine(LoseAnimation());
    }

    private void BringCharacterToFront()
    {
        if (sortingCanvas == null)
            return;

        sortingCanvas.overrideSorting = true;
        sortingCanvas.sortingOrder = 1000;
    }

    private void ShowCompleteCharacter()
    {
        ShowPart(head);

        if (leftEyeImage != null)
            ShowPart(leftEyeImage.gameObject);

        if (rightEyeImage != null)
            ShowPart(rightEyeImage.gameObject);

        ShowPart(nose);

        if (mouthImage != null)
            ShowPart(mouthImage.gameObject);

        ShowPart(accessory);
        ShowPart(body);
        ShowPart(leftArm);
        ShowPart(rightArm);
        ShowPart(leftLeg);
        ShowPart(rightLeg);
        ShowPart(hair);

        transform.SetAsLastSibling();
    }

    private void ShowPart(GameObject part)
    {
        if (part == null)
            return;

        part.SetActive(true);
    }

    private GameObject GetPartForAttempt(int attempts)
    {
        switch (attempts)
        {
            case 1:
                return head;

            case 2:
                return leftEyeImage != null
                    ? leftEyeImage.gameObject
                    : null;

            case 3:
                return rightEyeImage != null
                    ? rightEyeImage.gameObject
                    : null;

            case 4:
                return nose;

            case 5:
                return mouthImage != null
                    ? mouthImage.gameObject
                    : null;

            case 6:
                return accessory;

            case 7:
                return body;

            case 8:
                return leftArm;

            case 9:
                return rightArm;

            case 10:
                return leftLeg;

            case 11:
                return rightLeg;

            case 12:
                return hair;

            default:
                return null;
        }
    }

    private void UpdateExpression(int attempts)
    {
        if (attempts >= 12)
        {
            ApplyExpression(Expression.Defeated);
        }
        else if (attempts >= 9)
        {
            ApplyExpression(Expression.Desperate);
        }
        else if (attempts >= 5)
        {
            ApplyExpression(Expression.Scared);
        }
        else if (attempts >= 2)
        {
            ApplyExpression(Expression.Worried);
        }
        else
        {
            ApplyExpression(Expression.Normal);
        }
    }

    private void ApplyExpression(Expression expression)
    {
        switch (expression)
        {
            case Expression.Normal:
                SetExpression(
                    leftEyeNormal,
                    rightEyeNormal,
                    mouthNormal
                );
                break;

            case Expression.Worried:
                SetExpression(
                    leftEyeWorried,
                    rightEyeWorried,
                    mouthWorried
                );
                break;

            case Expression.Scared:
                SetExpression(
                    leftEyeScared,
                    rightEyeScared,
                    mouthScared
                );
                break;

            case Expression.Desperate:
                SetExpression(
                    leftEyeDesperate,
                    rightEyeDesperate,
                    mouthDesperate
                );
                break;

            case Expression.Defeated:
                SetExpression(
                    leftEyeDefeated,
                    rightEyeDefeated,
                    mouthDefeated
                );
                break;

            case Expression.Happy:
                SetExpression(
                    leftEyeHappy,
                    rightEyeHappy,
                    mouthHappy
                );
                break;
        }
    }

    private void SetExpression(
        Sprite leftEye,
        Sprite rightEye,
        Sprite mouth)
    {
        if (leftEyeImage != null)
            leftEyeImage.sprite = leftEye;

        if (rightEyeImage != null)
            rightEyeImage.sprite = rightEye;

        if (mouthImage != null)
            mouthImage.sprite = mouth;
    }

    private void ResetVisual()
    {
        StopCurrentAnimation();

        HidePart(head);

        if (leftEyeImage != null)
            HidePart(leftEyeImage.gameObject);

        if (rightEyeImage != null)
            HidePart(rightEyeImage.gameObject);

        HidePart(nose);

        if (mouthImage != null)
            HidePart(mouthImage.gameObject);

        HidePart(accessory);
        HidePart(body);
        HidePart(leftArm);
        HidePart(rightArm);
        HidePart(leftLeg);
        HidePart(rightLeg);
        HidePart(hair);
    }

    private void ShowPartAnimated(GameObject part)
    {
        if (part == null)
            return;

        StopCurrentAnimation();
        animationCoroutine = StartCoroutine(AnimatePart(part));
    }

    private IEnumerator AnimatePart(GameObject part)
    {
        RectTransform rect = part.GetComponent<RectTransform>();

        part.SetActive(true);

        if (rect == null)
        {
            animationCoroutine = null;
            yield break;
        }

        // Preserve the scale defined by the character asset in the Inspector.
        // The animation temporarily scales from that value and restores it.
        Vector3 targetScale = rect.localScale;

        rect.localScale = targetScale * startScale;

        float elapsed = 0f;

        while (elapsed < animationDuration)
        {
            elapsed += Time.unscaledDeltaTime;

            float t = Mathf.Clamp01(elapsed / animationDuration);
            t = Mathf.SmoothStep(0f, 1f, t);

            rect.localScale = Vector3.Lerp(
                targetScale * startScale,
                targetScale,
                t
            );

            yield return null;
        }

        rect.localScale = targetScale;
        animationCoroutine = null;
    }

    private IEnumerator WinAnimation()
    {
        if (characterRect == null)
            yield break;

        Vector2 startPosition = characterOriginalPosition;

        Vector2 exitPosition =
            startPosition + new Vector2(0f, -80f);

        Vector2 jumpPosition =
            exitPosition + Vector2.up * winJumpHeight;

        float jumpHalfDuration =
            winJumpDuration * 0.5f;

        // Sai da forca e sobe
        float elapsed = 0f;

        while (elapsed < jumpHalfDuration)
        {
            elapsed += Time.unscaledDeltaTime;

            float t =
                Mathf.Clamp01(elapsed / jumpHalfDuration);

            t = Mathf.SmoothStep(0f, 1f, t);

            characterRect.anchoredPosition =
                Vector2.Lerp(
                    startPosition,
                    jumpPosition,
                    t
                );

            yield return null;
        }

        // Desce
        elapsed = 0f;

        while (elapsed < jumpHalfDuration)
        {
            elapsed += Time.unscaledDeltaTime;

            float t =
                Mathf.Clamp01(elapsed / jumpHalfDuration);

            t = Mathf.SmoothStep(0f, 1f, t);

            characterRect.anchoredPosition =
                Vector2.Lerp(
                    jumpPosition,
                    exitPosition,
                    t
                );

            yield return null;
        }

        characterRect.anchoredPosition = exitPosition;

        // Dancinha
        elapsed = 0f;

        while (elapsed < danceDuration)
        {
            elapsed += Time.unscaledDeltaTime;

            float bounce =
                Mathf.Sin(elapsed * danceBounceSpeed) *
                danceBounceHeight;

            characterRect.anchoredPosition =
                exitPosition + Vector2.up * bounce;

            // Braços alternando
            AnimateDanceArms(elapsed);

            yield return null;
        }

        // Hide first, then reset the position/rotation.
        // This prevents the character from visibly snapping back to the
        // gallows position before disappearing at the end of the round.
        HideBeforeReset();
        ResetCharacterTransform();
        ResetArmTransforms();

        resultAnimationCoroutine = null;
    }

    private void AnimateDanceArms(float time)
    {
        float leftAngle =
            Mathf.Sin(time * armDanceSpeed) *
            armDanceAngle;

        float rightAngle =
            Mathf.Sin(time * armDanceSpeed + Mathf.PI) *
            armDanceAngle;

        if (leftArm != null)
        {
            RectTransform rect =
                leftArm.GetComponent<RectTransform>();

            if (rect != null)
            {
                rect.localRotation =
                    leftArmOriginalRotation *
                    Quaternion.Euler(0f, 0f, leftAngle);
            }
        }

        if (rightArm != null)
        {
            RectTransform rect =
                rightArm.GetComponent<RectTransform>();

            if (rect != null)
            {
                rect.localRotation =
                    rightArmOriginalRotation *
                    Quaternion.Euler(0f, 0f, rightAngle);
            }
        }
    }

    private IEnumerator LoseAnimation()
    {
        if (characterRect == null)
            yield break;

        float elapsed = 0f;

        while (elapsed < loseShakeDuration)
        {
            elapsed += Time.unscaledDeltaTime;

            float t =
                Mathf.Clamp01(elapsed / loseShakeDuration);

            float damping = 1f - t;

            float angle =
                Mathf.Sin(elapsed * 35f) *
                loseShakeAngle *
                damping;

            characterRect.localRotation =
                Quaternion.Euler(
                    0f,
                    0f,
                    angle
                );

            yield return null;
        }

        // Keep the defeated character visible during the result delay.
        // The CharacterManager will hide it when the next round starts.
        ResetCharacterTransform();
        ResetArmTransforms();
        resultAnimationCoroutine = null;
    }

    private void HideBeforeReset()
    {
        if (canvasGroup != null)
        {
            canvasGroup.alpha = 0f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
        }

        if (sortingCanvas != null)
            sortingCanvas.overrideSorting = false;
    }

    private void ResetCharacterTransform()
    {
        if (characterRect == null)
            return;

        characterRect.anchoredPosition =
            characterOriginalPosition;

        characterRect.localRotation =
            characterOriginalRotation;
    }

    private void ResetArmTransforms()
    {
        if (leftArm != null)
        {
            RectTransform rect =
                leftArm.GetComponent<RectTransform>();

            if (rect != null)
                rect.localRotation = leftArmOriginalRotation;
        }

        if (rightArm != null)
        {
            RectTransform rect =
                rightArm.GetComponent<RectTransform>();

            if (rect != null)
                rect.localRotation = rightArmOriginalRotation;
        }
    }

    private void HidePart(GameObject part)
    {
        if (part == null)
            return;

        part.SetActive(false);
    }

    private void StopCurrentAnimation()
    {
        if (animationCoroutine != null)
        {
            StopCoroutine(animationCoroutine);
            animationCoroutine = null;
        }
    }

    private void StopResultAnimation()
    {
        if (resultAnimationCoroutine != null)
        {
            StopCoroutine(resultAnimationCoroutine);
            resultAnimationCoroutine = null;
        }

        ResetCharacterTransform();
        ResetArmTransforms();
    }

    public void SetSelected(bool value)
    {
        selected = value;

        if (canvasGroup == null)
            canvasGroup = GetComponent<CanvasGroup>();

        if (canvasGroup != null)
        {
            canvasGroup.alpha = selected ? 1f : 0f;
            canvasGroup.interactable = selected;
            canvasGroup.blocksRaycasts = selected;
        }

        if (sortingCanvas == null)
            sortingCanvas = GetComponent<Canvas>();

        if (sortingCanvas != null && !selected)
            sortingCanvas.overrideSorting = false;

        // Every selection starts from a completely clean character state.
        // This is important because the inactive characters remain in the
        // scene between rounds and their child Images/GameObjects may have
        // been left active from a previous initialization.
        StopResultAnimation();
        ResetVisual();
        ApplyExpression(Expression.Normal);
    }

    public bool IsSelected => selected;

    private enum Expression
    {
        Normal,
        Worried,
        Scared,
        Desperate,
        Defeated,
        Happy
    }
}

}
