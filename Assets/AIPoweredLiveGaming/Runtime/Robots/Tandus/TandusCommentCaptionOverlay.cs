namespace AIPoweredLiveGaming
{
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>
/// Scene-authored AI-Powered Live Gaming live-comment banner.
/// All visual objects and RectTransforms are created and positioned in the
/// Unity Scene. This component only changes content, downloads the avatar,
/// and controls visibility. It never creates or repositions UI elements.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform), typeof(Image), typeof(CanvasGroup))]
public sealed class TandusCommentCaptionOverlay : MonoBehaviour
{
    public static TandusCommentCaptionOverlay Instance { get; private set; }

    [Header("Scene references — assign objects from the Hierarchy")]
    [SerializeField] private Image backgroundImage;
    [SerializeField] private CanvasGroup canvasGroup;
    [SerializeField] private TMP_Text usernameText;
    [SerializeField] private TMP_Text captionText;
    [SerializeField] private RawImage avatarImage;

    [Header("Preview in Scene")]
    [SerializeField] private bool showEditorPreview = true;
    [SerializeField] private string previewUsername = "@nome_do_usuario";
    [TextArea(2, 4)]
    [SerializeField]
    private string previewComment =
        "Adorei que vocês mostram a mensagem original antes da resposta, fica muito mais fácil acompanhar!";

    [Header("Runtime")]
    [SerializeField] private bool bringToFrontWhenShown = true;
    [SerializeField, Min(1)] private int requestTimeoutSeconds = 8;

    private int activeJobId = -1;
    private Coroutine avatarDownloadRoutine;
    private Texture2D activeAvatarTexture;

    private void Reset()
    {
        AutoAssignRootReferences();
    }

    private void Awake()
    {
        AutoAssignRootReferences();
        ValidateReferences();

        if (Application.isPlaying)
            Instance = this;
    }

    private void OnEnable()
    {
        AutoAssignRootReferences();

        if (Application.isPlaying)
        {
            if (Instance != null && Instance != this)
            {
                enabled = false;
                return;
            }

            Instance = this;
            HideAll();
        }
        else
        {
            ShowEditorPreview();
        }
    }

    private void OnValidate()
    {
        AutoAssignRootReferences();

        if (!Application.isPlaying && isActiveAndEnabled)
            ShowEditorPreview();
    }

    private void AutoAssignRootReferences()
    {
        if (backgroundImage == null)
            backgroundImage = GetComponent<Image>();

        if (canvasGroup == null)
            canvasGroup = GetComponent<CanvasGroup>();
    }

    private bool ValidateReferences()
    {
        bool valid = true;

        if (backgroundImage == null)
        {
            Debug.LogError("[COMMENT OVERLAY] Assign Background Image.", this);
            valid = false;
        }

        if (canvasGroup == null)
        {
            Debug.LogError("[COMMENT OVERLAY] Assign CanvasGroup.", this);
            valid = false;
        }

        if (usernameText == null)
        {
            Debug.LogError("[COMMENT OVERLAY] Assign Username Text.", this);
            valid = false;
        }

        if (captionText == null)
        {
            Debug.LogError("[COMMENT OVERLAY] Assign Caption Text.", this);
            valid = false;
        }

        if (avatarImage == null)
        {
            Debug.LogWarning("[COMMENT OVERLAY] Avatar Image is not assigned. Avatar photos will be skipped.", this);
        }

        return valid;
    }

    public void Show(int jobId, string richTextCaption)
    {
        Show(jobId, string.Empty, richTextCaption, string.Empty);
    }

    // Backwards-compatible overload.
    public void Show(int jobId, string richTextCaption, string avatarUrl)
    {
        Show(jobId, string.Empty, richTextCaption, avatarUrl);
    }

    public void Show(int jobId, string username, string richTextCaption, string avatarUrl)
    {
        if (string.IsNullOrWhiteSpace(richTextCaption))
            return;

        if (!ValidateReferences())
            return;

        activeJobId = jobId;
        usernameText.text = FormatUsername(username);
        captionText.text = richTextCaption;

        canvasGroup.alpha = 1f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;

        if (bringToFrontWhenShown)
            transform.SetAsLastSibling();

        SetAvatar(avatarUrl, jobId);
    }

    public void Hide(int jobId)
    {
        if (activeJobId != jobId)
            return;

        HideAll();
    }

    public void HideAll()
    {
        activeJobId = -1;

        if (avatarDownloadRoutine != null)
        {
            StopCoroutine(avatarDownloadRoutine);
            avatarDownloadRoutine = null;
        }

        if (avatarImage != null)
        {
            avatarImage.texture = null;
            avatarImage.enabled = false;
        }

        if (activeAvatarTexture != null)
        {
            Destroy(activeAvatarTexture);
            activeAvatarTexture = null;
        }

        if (canvasGroup != null)
            canvasGroup.alpha = Application.isPlaying ? 0f : 1f;
    }

    private void ShowEditorPreview()
    {
        if (Application.isPlaying || !showEditorPreview)
            return;

        if (usernameText != null)
            usernameText.text = FormatUsername(previewUsername);

        if (captionText != null)
            captionText.text = previewComment;

        if (avatarImage != null)
            avatarImage.enabled = false;

        if (canvasGroup != null)
        {
            canvasGroup.alpha = 1f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
        }
    }

    private static string FormatUsername(string username)
    {
        string clean = (username ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(clean))
            return "@visitante";

        return clean.StartsWith("@") ? clean : "@" + clean;
    }

    private void SetAvatar(string avatarUrl, int jobId)
    {
        if (avatarDownloadRoutine != null)
        {
            StopCoroutine(avatarDownloadRoutine);
            avatarDownloadRoutine = null;
        }

        if (avatarImage == null)
            return;

        avatarImage.texture = null;
        avatarImage.enabled = false;

        if (string.IsNullOrWhiteSpace(avatarUrl))
            return;

        avatarDownloadRoutine = StartCoroutine(DownloadAvatar(avatarUrl, jobId));
    }

    private IEnumerator DownloadAvatar(string avatarUrl, int jobId)
    {
        Texture2D texture = null;
        const int maxAttempts = 3;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using (UnityWebRequest request =
                   UnityWebRequest.Get(avatarUrl))
            {
                TikTokAvatarDownloadUtility.Configure(request, requestTimeoutSeconds);
                yield return request.SendWebRequest();

                if (activeJobId != jobId)
                    yield break;

                string decodeError = null;
                if (request.result == UnityWebRequest.Result.Success)
                    texture = TikTokAvatarDownloadUtility.DecodeTexture(
                        request.downloadHandler != null ? request.downloadHandler.data : null,
                        out decodeError);

                if (texture == null)
                {
                    Debug.LogWarning(
                        "[COMMENT OVERLAY] Avatar attempt " + attempt + "/" +
                        maxAttempts + " failed | HTTP=" + request.responseCode +
                        " | error=" + request.error +
                        " | decodeError=" + (decodeError ?? "n/a") +
                        " | " + TikTokAvatarDownloadUtility.DescribeResponse(request),
                        this
                    );
                }
            }

            if (texture != null)
                break;

            if (attempt < maxAttempts)
                yield return new WaitForSecondsRealtime(0.4f * attempt);
        }

        if (activeJobId != jobId)
        {
            if (texture != null)
                Destroy(texture);
            yield break;
        }

        if (texture != null && avatarImage != null)
        {
            if (activeAvatarTexture != null)
                Destroy(activeAvatarTexture);

            activeAvatarTexture = texture;
            avatarImage.texture = texture;
            avatarImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            avatarImage.enabled = true;
        }
        else
        {
            Debug.LogWarning(
                "[COMMENT OVERLAY] Avatar unavailable after " + maxAttempts +
                " attempts. download or WebP/image decoding failed.",
                this
            );
        }

        avatarDownloadRoutine = null;
    }

    private void OnDestroy()
    {
        if (avatarDownloadRoutine != null)
            StopCoroutine(avatarDownloadRoutine);

        if (activeAvatarTexture != null)
            Destroy(activeAvatarTexture);

        if (Instance == this)
            Instance = null;
    }
}

}
