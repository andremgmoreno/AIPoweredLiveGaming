namespace AIPoweredLiveGaming
{
using System.Collections;
using UnityEngine;

public class LetterButtonEffect : MonoBehaviour
{
    [SerializeField] private float scaleAmount = 1.25f;
    [SerializeField] private float duration = 0.10f;

    private Vector3 originalScale;
    private Coroutine animationCoroutine;

    private Canvas temporaryCanvas;

    private void Awake()
    {
        originalScale = transform.localScale;
    }

    public void PlayClickEffect()
    {
        if (animationCoroutine != null)
            StopCoroutine(animationCoroutine);

        animationCoroutine = StartCoroutine(ClickAnimation());
    }

    private IEnumerator ClickAnimation()
    {
        // Cria Canvas SOMENTE neste botão
        temporaryCanvas = gameObject.AddComponent<Canvas>();

        temporaryCanvas.overrideSorting = true;
        temporaryCanvas.sortingOrder = 1000;

        Vector3 targetScale = originalScale * scaleAmount;

        float time = 0f;

        // =========================
        // CRESCE
        // =========================

        while (time < duration)
        {
            time += Time.unscaledDeltaTime;

            float t = time / duration;

            transform.localScale = Vector3.Lerp(
                originalScale,
                targetScale,
                t
            );

            yield return null;
        }

        time = 0f;

        // =========================
        // VOLTA
        // =========================

        while (time < duration)
        {
            time += Time.unscaledDeltaTime;

            float t = time / duration;

            transform.localScale = Vector3.Lerp(
                targetScale,
                originalScale,
                t
            );

            yield return null;
        }

        transform.localScale = originalScale;

        // Remove o Canvas temporário
        if (temporaryCanvas != null)
        {
            Destroy(temporaryCanvas);
            temporaryCanvas = null;
        }

        animationCoroutine = null;
    }
}

}
