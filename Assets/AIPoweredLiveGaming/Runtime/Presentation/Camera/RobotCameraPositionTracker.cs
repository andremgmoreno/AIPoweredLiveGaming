namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Camera-template tracker for the physical Toy and Tandus robots.
/// The template search is 2D. All three speech-wave Images follow the current
/// tracked robot center in BOTH X and Y, using the shared root Canvas coordinate
/// system. Their individual 2D offsets from the robot are preserved.
///
/// The calibration boxes mark the selected templates. Separate live boxes show
/// the last matched positions. Wave positions are applied in LateUpdate from
/// the current tracked point, not from a fixed initial robot position.
/// Recalibration uses F7. Runtime layout settings are available with F8.
///
/// This component is visual-only. It does not change robot movement, speech,
/// or Live Garden. F9 toggles the OBSCamDisplay RawImage alpha.
/// </summary>
[DisallowMultipleComponent]
public sealed class RobotCameraPositionTracker : MonoBehaviour
{
    private enum CalibrationState
    {
        WaitingForCamera,
        SelectTandus,
        SelectToy,
        Tracking
    }

    [Header("Camera source")]
    [SerializeField] private WebCamDisplay cameraDisplay;

    [Header("Speech-wave UI images")]
    [SerializeField] private Image tandusWaveImage;
    [SerializeField] private Image toyWaveLeftImage;
    [SerializeField] private Image toyWaveRightImage;

    [Header("Tracking")]
    [Tooltip("How often the camera frame is searched. 0.10 = ten searches per second.")]
    [SerializeField, Range(0.05f, 0.5f)] private float trackingInterval = 0.10f;
    [Tooltip("Horizontal search radius around the last known position, as a fraction of camera width.")]
    [SerializeField, Range(0.05f, 0.45f)] private float horizontalSearchRadius = 0.18f;
    [Tooltip("Vertical search allowance to tolerate head/body bobbing. Waves follow both detected X and Y positions.")]
    [SerializeField, Range(0.01f, 0.25f)] private float verticalSearchRadius = 0.08f;
    [Tooltip("Pixel interval between candidate positions. Lower is more precise but uses more CPU.")]
    [SerializeField, Range(2, 12)] private int searchStepPixels = 5;
    [Tooltip("Maximum average RGB difference accepted as a match. Lower is stricter; higher tolerates appearance changes but can match the background.")]
    [SerializeField, Range(0.05f, 0.65f)] private float maximumMatchError = 0.38f;
    [Tooltip("Smooths wave movement so small tracking variations do not make the effect jitter.")]
    [SerializeField, Min(0f)] private float positionSmoothTime = 0.18f;
    [Tooltip("Temporal filter applied to accepted camera detections. Lower values reduce shaking; higher values follow sudden movement faster.")]
    [SerializeField, Range(0.05f, 1f)] private float detectionSmoothing = 0.28f;
    [Tooltip("Blend factor for slowly adapting the image template when a strong match is found.")]
    [SerializeField, Range(0f, 0.1f)] private float templateAdaptation = 0.015f;
    [Tooltip("Load the last calibration from PlayerPrefs when available.")]
    [SerializeField] private bool reuseSavedCalibration = true;
    [Tooltip("Show calibration instructions and tracking rectangles in Game view. Turn off after validating the tracker so no debug overlay appears in the stream.")]
    [SerializeField] private bool showDebugOverlay = true;

    [Header("Wave layout relative to tracked robot (screen pixels)")]
    [Tooltip("Tandus wave horizontal offset from the detected robot center. Keep 0 to center it above Tandus.")]
    [SerializeField] private float tandusOffsetXFromTrackPixels = 0f;
    [Tooltip("Tandus wave vertical offset from the detected robot center. Positive moves up. Default places it above Tandus.")]
    [SerializeField] private float tandusOffsetYFromTrackPixels = 70f;
    [Tooltip("Toy left wave horizontal offset from the detected robot center. Negative places it to the left.")]
    [SerializeField] private float toyLeftOffsetXFromTrackPixels = -70f;
    [Tooltip("Toy left wave vertical offset from the detected robot center. Positive moves up.")]
    [SerializeField] private float toyLeftOffsetYFromTrackPixels = 30f;
    [Tooltip("Toy right wave horizontal offset from the detected robot center. Positive places it to the right.")]
    [SerializeField] private float toyRightOffsetXFromTrackPixels = 70f;
    [Tooltip("Toy right wave vertical offset from the detected robot center. Positive moves up.")]
    [SerializeField] private float toyRightOffsetYFromTrackPixels = 30f;
    [Tooltip("Write Canvas-coordinate diagnostics once per second to the Console.")]
    [SerializeField] private bool logWaveFollowDiagnostics = true;

    private const int SampleGrid = 14;
    private const int CalibrationStorageVersion = 2;
    private const float TrustedMatchErrorCap = 0.24f;
    private const string PreferencesPrefix = "AIPoweredLiveGaming.RobotCameraPositionTracker.";
    private const string LegacyPreferencesPrefix = "Toytando.RobotCameraPositionTracker.";

    private WebCamTexture webcam;
    private RawImage cameraRawImage;
    private RectTransform rootCanvasRect;
    private Color32[] cameraPixels;
    private RobotTemplateTrack tandusTrack = new RobotTemplateTrack();
    private RobotTemplateTrack toyTrack = new RobotTemplateTrack();

    private CalibrationState calibrationState = CalibrationState.WaitingForCamera;
    private bool initialized;
    private float nextTrackingTime;
    private bool dragActive;
    private Vector2 dragStartScreen;
    private Vector2 dragCurrentScreen;
    private Rect tandusCalibrationRect;
    private Rect toyCalibrationRect;
    private string savedTandusTemplate;
    private string savedToyTemplate;
    private bool initialReacquisitionPending;
    private bool legacyCalibrationNeedsUpgrade;

    // Capture the detected robot center and the corresponding initial wave position.
    // Later movement follows the direct X/Y delta in shared Canvas coordinates.
    // No axis inversion is applied: Canvas +X is right and Canvas +Y is up.
    private Vector2 tandusBaselineTrackCanvas;
    private Vector2 toyBaselineTrackCanvas;
    private Vector2 tandusBaselineWaveCanvas;
    private Vector2 toyLeftBaselineWaveCanvas;
    private Vector2 toyRightBaselineWaveCanvas;
    private float tandusCanvasZ;
    private float toyLeftCanvasZ;
    private float toyRightCanvasZ;

    private Vector2 tandusWaveVelocity;
    private Vector2 toyLeftWaveVelocity;
    private Vector2 toyRightWaveVelocity;

    private Vector2 lastTandusTrackCanvas;
    private Vector2 lastTandusTargetCanvas;
    private Vector2 lastTandusImageCanvas;
    private Vector2 lastToyTrackCanvas;
    private Vector2 lastToyLeftTargetCanvas;
    private Vector2 lastToyLeftImageCanvas;
    private Vector2 lastToyRightTargetCanvas;
    private Vector2 lastToyRightImageCanvas;
    private float nextWaveDiagnosticTime;

    // Latest detections are applied in LateUpdate, after the speech animator
    // and ordinary Update callbacks have run.
    private bool latestTandusFound;
    private bool latestToyFound;
    private float latestTandusX;
    private float latestTandusY;
    private float latestToyX;
    private float latestToyY;
    private bool hasSmoothedTandusPosition;
    private bool hasSmoothedToyPosition;
    private bool lastTandusFound;
    private bool lastToyFound;
    private bool hasLoggedTrackingState;
    private bool cameraDisplayVisible = true;

    private string statusMessage = "Aguardando a câmera...";
    private GUIStyle overlayStyle;

    // Runtime settings panel for standalone builds (no Unity Inspector required).
    // F8 opens/closes this panel; F7 remains reserved for recalibration.
    private const KeyCode WaveSettingsHotkey = KeyCode.F8;
    private const float RuntimeOffsetSliderMin = -200f;
    private const float RuntimeOffsetSliderMax = 200f;
    private const int WaveSettingsWindowId = 4317;
    private const string WaveSettingsKeyPrefix = PreferencesPrefix + "WaveLayout.";
    private bool waveSettingsVisible;
    private bool waveSettingsDirty;
    private Rect waveSettingsWindowRect;
    private Vector2 waveSettingsScrollPosition;
    private GUIStyle waveSettingsHeaderStyle;

    private IEnumerator Start()
    {
        MigrateLegacyPreferences();
        LoadWaveLayoutSettings();
        if (cameraDisplay == null)
            cameraDisplay = FindObjectOfType<WebCamDisplay>();

        if (cameraDisplay == null)
        {
            statusMessage = "ERRO: WebCamDisplay não encontrado.";
            Debug.LogError("RobotCameraPositionTracker: assign the WebCamDisplay component.", this);
            yield break;
        }

        if (tandusWaveImage == null || toyWaveLeftImage == null || toyWaveRightImage == null)
        {
            statusMessage = "ERRO: associe as três Images das ondas no Inspector.";
            Debug.LogError(
                "RobotCameraPositionTracker: assign TandusWaveImage, ToyWaveLeftImage and ToyWaveRightImage.",
                this
            );
            yield break;
        }

        cameraRawImage = cameraDisplay.GetComponent<RawImage>();
        if (cameraRawImage == null)
        {
            statusMessage = "ERRO: RawImage da câmera não encontrado.";
            Debug.LogError("RobotCameraPositionTracker: WebCamDisplay needs a RawImage on the same GameObject.", this);
            yield break;
        }

        cameraDisplayVisible = cameraRawImage.color.a > 0.5f;

        if (!InitializeSharedCanvasSpace())
            yield break;

        while (!cameraDisplay.IsCameraReady)
            yield return null;

        webcam = cameraDisplay.WebcamTexture;
        while (webcam == null || !webcam.didUpdateThisFrame)
            yield return null;

        EnsurePixelBuffer();
        ReadCameraPixels();

        if (reuseSavedCalibration && TryLoadSavedCalibration())
        {
            bool tandusReady = tandusTrack.Restore(
                tandusCalibrationRect, savedTandusTemplate, webcam.width, webcam.height);
            bool toyReady = toyTrack.Restore(
                toyCalibrationRect, savedToyTemplate, webcam.width, webcam.height);

            if (tandusReady && toyReady)
            {
                // Do not assume the robots are still at the saved screen coordinates.
                // Reacquire each saved visual template across the current camera frame,
                // then capture the wave baselines from the newly found positions.
                tandusTrack.RequestGlobalReacquisition();
                toyTrack.RequestGlobalReacquisition();
                initialReacquisitionPending = true;

                initialized = true;
                calibrationState = CalibrationState.Tracking;
                statusMessage = "Calibração visual carregada. Localizando os robôs...";
                Debug.Log("RobotCameraPositionTracker: saved visual templates loaded; full-frame reacquisition pending.", this);
                yield break;
            }

            Debug.LogWarning("RobotCameraPositionTracker: saved visual templates were invalid. Starting a new calibration.", this);
        }

        BeginCalibration(false);
        if (legacyCalibrationNeedsUpgrade)
        {
            statusMessage =
                "ATUALIZAÇÃO DA CALIBRAÇÃO: selecione Tandus e Toy mais uma vez. " +
                "Agora a aparência dos robôs também será salva para os próximos inícios.";
        }
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F9))
            ToggleOBSCamDisplayAlpha();

        if (Input.GetKeyDown(KeyCode.F8))
        {
            if (waveSettingsVisible)
                CloseWaveSettingsPanel(saveChanges: true);
            else
                OpenWaveSettingsPanel();
        }

        if (Input.GetKeyDown(KeyCode.F7) && cameraDisplay != null && cameraDisplay.IsCameraReady)
        {
            // Close the runtime panel before calibration so it cannot cover
            // the drag-selection area in the Game view.
            if (waveSettingsVisible)
                CloseWaveSettingsPanel(saveChanges: true);
            BeginCalibration(true);
        }

        if (calibrationState == CalibrationState.SelectTandus ||
            calibrationState == CalibrationState.SelectToy)
        {
            HandleCalibrationMouse();
            return;
        }

        if (!initialized || webcam == null || !webcam.isPlaying)
            return;

        if (Time.unscaledTime < nextTrackingTime || !webcam.didUpdateThisFrame)
            return;

        nextTrackingTime = Time.unscaledTime + trackingInterval;
        EnsurePixelBuffer();
        ReadCameraPixels();

        bool tandusFound = tandusTrack.FindCurrentPosition(
            cameraPixels, webcam.width, webcam.height,
            horizontalSearchRadius, verticalSearchRadius,
            searchStepPixels, maximumMatchError, templateAdaptation
        );

        bool toyFound = toyTrack.FindCurrentPosition(
            cameraPixels, webcam.width, webcam.height,
            horizontalSearchRadius, verticalSearchRadius,
            searchStepPixels, maximumMatchError, templateAdaptation
        );

        latestTandusFound = tandusFound;
        latestToyFound = toyFound;

        // Filter accepted detections before they reach the speech-wave UI.
        // This suppresses frame-to-frame template-matching jitter while keeping
        // the underlying tracker coordinates and calibration untouched.
        if (tandusFound)
        {
            Vector2 detected = new Vector2(tandusTrack.CenterXNormalized, tandusTrack.CenterYNormalized);
            Vector2 filtered = hasSmoothedTandusPosition
                ? Vector2.Lerp(new Vector2(latestTandusX, latestTandusY), detected, detectionSmoothing)
                : detected;
            latestTandusX = filtered.x;
            latestTandusY = filtered.y;
            hasSmoothedTandusPosition = true;
        }
        if (toyFound)
        {
            Vector2 detected = new Vector2(toyTrack.CenterXNormalized, toyTrack.CenterYNormalized);
            Vector2 filtered = hasSmoothedToyPosition
                ? Vector2.Lerp(new Vector2(latestToyX, latestToyY), detected, detectionSmoothing)
                : detected;
            latestToyX = filtered.x;
            latestToyY = filtered.y;
            hasSmoothedToyPosition = true;
        }

        if (initialReacquisitionPending && tandusFound && toyFound)
        {
            // The first successful frame seeds the filter directly, avoiding
            // a slow slide from default (0,0) after loading saved calibration.
            latestTandusX = tandusTrack.CenterXNormalized;
            latestTandusY = tandusTrack.CenterYNormalized;
            latestToyX = toyTrack.CenterXNormalized;
            latestToyY = toyTrack.CenterYNormalized;
            hasSmoothedTandusPosition = true;
            hasSmoothedToyPosition = true;
            CaptureWavePositionBaselines();
            initialReacquisitionPending = false;
            Debug.Log(
                "RobotCameraPositionTracker: saved templates reacquired in the current camera frame; wave baselines refreshed.",
                this);
        }

        statusMessage =
            $"Tandus: {(tandusFound ? "OK" : "PERDIDO")} ({tandusTrack.LastMatchError:0.00})   |   " +
            $"Toy: {(toyFound ? "OK" : "PERDIDO")} ({toyTrack.LastMatchError:0.00})\n" +
            "Busca local estável + recuperação automática. F7: recalibrar | F8: ajustar ondas | F9: mostrar/ocultar câmera.";

        if (!hasLoggedTrackingState || tandusFound != lastTandusFound || toyFound != lastToyFound)
        {
            Debug.Log(
                $"RobotCameraPositionTracker: Tandus={(tandusFound ? "FOUND" : "LOST")} " +
                $"score={tandusTrack.LastMatchError:0.000}; Toy={(toyFound ? "FOUND" : "LOST")} " +
                $"score={toyTrack.LastMatchError:0.000}.", this);
            lastTandusFound = tandusFound;
            lastToyFound = toyFound;
            hasLoggedTrackingState = true;
        }
    }

    private void ToggleOBSCamDisplayAlpha()
    {
        if (cameraRawImage == null && cameraDisplay != null)
            cameraRawImage = cameraDisplay.GetComponent<RawImage>();

        if (cameraRawImage == null)
        {
            Debug.LogWarning("RobotCameraPositionTracker: OBSCamDisplay RawImage not found; F9 ignored.", this);
            return;
        }

        cameraDisplayVisible = !cameraDisplayVisible;

        Color imageColor = cameraRawImage.color;
        imageColor.a = cameraDisplayVisible ? 1f : 0f;
        cameraRawImage.color = imageColor;

        Debug.Log(
            $"RobotCameraPositionTracker: OBSCamDisplay alpha = {(cameraDisplayVisible ? 255 : 0)}.",
            this);
    }

    private void BeginCalibration(bool clearSaved)
    {
        initialized = false;
        initialReacquisitionPending = false;
        dragActive = false;
        hasLoggedTrackingState = false;
        lastTandusFound = false;
        lastToyFound = false;
        latestTandusFound = false;
        latestToyFound = false;
        hasSmoothedTandusPosition = false;
        hasSmoothedToyPosition = false;
        latestTandusX = latestTandusY = 0f;
        latestToyX = latestToyY = 0f;
        tandusWaveVelocity = Vector2.zero;
        toyLeftWaveVelocity = Vector2.zero;
        toyRightWaveVelocity = Vector2.zero;
        tandusTrack.Reset();
        toyTrack.Reset();

        if (clearSaved)
        {
            PlayerPrefs.DeleteKey(PreferencesPrefix + "TandusRect");
        PlayerPrefs.DeleteKey(LegacyPreferencesPrefix + "TandusRect");
            PlayerPrefs.DeleteKey(PreferencesPrefix + "ToyRect");
        PlayerPrefs.DeleteKey(LegacyPreferencesPrefix + "ToyRect");
            PlayerPrefs.DeleteKey(PreferencesPrefix + "TandusTemplate");
        PlayerPrefs.DeleteKey(LegacyPreferencesPrefix + "TandusTemplate");
            PlayerPrefs.DeleteKey(PreferencesPrefix + "ToyTemplate");
        PlayerPrefs.DeleteKey(LegacyPreferencesPrefix + "ToyTemplate");
            PlayerPrefs.DeleteKey(PreferencesPrefix + "CalibrationVersion");
        PlayerPrefs.DeleteKey(LegacyPreferencesPrefix + "CalibrationVersion");
            PlayerPrefs.Save();
        }

        calibrationState = CalibrationState.SelectTandus;
        statusMessage = "CALIBRAÇÃO 1/2: selecione uma área PEQUENA e ESTÁVEL do TANDUS (evite visor e fundo).";
        Debug.Log("RobotCameraPositionTracker: drag-select Tandus, then Toy, in the Game view.", this);
    }

    private void HandleCalibrationMouse()
    {
        if (Input.GetMouseButtonDown(0))
        {
            Vector2 pointer = Input.mousePosition;
            if (RectTransformUtility.RectangleContainsScreenPoint(
                cameraRawImage.rectTransform, pointer, GetCanvasCamera()))
            {
                dragActive = true;
                dragStartScreen = pointer;
                dragCurrentScreen = pointer;
            }
        }

        if (dragActive && Input.GetMouseButton(0))
            dragCurrentScreen = Input.mousePosition;

        if (dragActive && Input.GetMouseButtonUp(0))
        {
            dragCurrentScreen = Input.mousePosition;
            dragActive = false;

            if (!TryCreateTextureRectFromScreenDrag(dragStartScreen, dragCurrentScreen, out Rect selectedRect))
            {
                statusMessage = "Área muito pequena ou fora da câmera. Tente novamente.";
                return;
            }

            EnsurePixelBuffer();
            ReadCameraPixels();

            if (calibrationState == CalibrationState.SelectTandus)
            {
                tandusCalibrationRect = selectedRect;
                if (!tandusTrack.Capture(tandusCalibrationRect, cameraPixels, webcam.width, webcam.height))
                {
                    statusMessage = "Não consegui capturar o Tandus. Selecione uma área um pouco maior, mas ainda só no robô.";
                    return;
                }

                calibrationState = CalibrationState.SelectToy;
                statusMessage = "CALIBRAÇÃO 2/2: selecione uma área PEQUENA e ESTÁVEL do TOY (evite tela, LEDs e fundo).";
                Debug.Log("RobotCameraPositionTracker: Tandus template captured. Select Toy next.", this);
            }
            else if (calibrationState == CalibrationState.SelectToy)
            {
                toyCalibrationRect = selectedRect;
                if (!toyTrack.Capture(toyCalibrationRect, cameraPixels, webcam.width, webcam.height))
                {
                    statusMessage = "Não consegui capturar o Toy. Selecione uma área um pouco maior, mas ainda só no robô.";
                    return;
                }

                SaveCalibration();
                CaptureWavePositionBaselines();
                initialReacquisitionPending = false;
                initialized = true;
                calibrationState = CalibrationState.Tracking;
                statusMessage = "Calibração concluída. Verificando correspondência dos dois robôs...";
                Debug.Log("RobotCameraPositionTracker: calibration complete. 2D template search is active; wave images follow the detected robot center in X and Y.", this);
            }
        }
    }

    private bool TryCreateTextureRectFromScreenDrag(Vector2 startScreen, Vector2 endScreen, out Rect textureRect)
    {
        textureRect = default(Rect);
        if (!TryScreenToTextureNormalized(startScreen, out Vector2 startUv) ||
            !TryScreenToTextureNormalized(endScreen, out Vector2 endUv))
            return false;

        float minX = Mathf.Clamp01(Mathf.Min(startUv.x, endUv.x));
        float maxX = Mathf.Clamp01(Mathf.Max(startUv.x, endUv.x));
        float minY = Mathf.Clamp01(Mathf.Min(startUv.y, endUv.y));
        float maxY = Mathf.Clamp01(Mathf.Max(startUv.y, endUv.y));

        if (maxX - minX < 0.015f || maxY - minY < 0.015f)
            return false;

        textureRect = Rect.MinMaxRect(minX, minY, maxX, maxY);
        return true;
    }

    private bool TryScreenToTextureNormalized(Vector2 screenPoint, out Vector2 uv)
    {
        uv = Vector2.zero;
        if (cameraRawImage == null)
            return false;

        RectTransform rectTransform = cameraRawImage.rectTransform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
            rectTransform, screenPoint, GetCanvasCamera(), out Vector2 localPoint))
            return false;

        Rect rect = rectTransform.rect;
        if (rect.width <= 0f || rect.height <= 0f)
            return false;

        float displayX = Mathf.InverseLerp(rect.xMin, rect.xMax, localPoint.x);
        float displayY = Mathf.InverseLerp(rect.yMin, rect.yMax, localPoint.y);
        Rect uvRect = cameraRawImage.uvRect;

        uv = new Vector2(
            uvRect.x + displayX * uvRect.width,
            uvRect.y + displayY * uvRect.height
        );

        return true;
    }

    private bool InitializeSharedCanvasSpace()
    {
        Canvas cameraCanvas = cameraRawImage.GetComponentInParent<Canvas>();
        if (cameraCanvas == null || cameraCanvas.rootCanvas == null)
        {
            statusMessage = "ERRO: a câmera precisa estar dentro de um Canvas.";
            Debug.LogError("RobotCameraPositionTracker: camera RawImage has no parent Canvas.", this);
            return false;
        }

        Canvas rootCanvas = cameraCanvas.rootCanvas;
        rootCanvasRect = rootCanvas.transform as RectTransform;
        if (rootCanvasRect == null)
        {
            statusMessage = "ERRO: o Canvas raiz não possui RectTransform.";
            Debug.LogError("RobotCameraPositionTracker: root Canvas has no RectTransform.", this);
            return false;
        }

        if (!IsImageOnSameRootCanvas(tandusWaveImage, rootCanvas) ||
            !IsImageOnSameRootCanvas(toyWaveLeftImage, rootCanvas) ||
            !IsImageOnSameRootCanvas(toyWaveRightImage, rootCanvas))
        {
            statusMessage = "ERRO: câmera e ondas precisam estar no mesmo Canvas raiz.";
            Debug.LogError(
                "RobotCameraPositionTracker: camera RawImage and all three wave Images must belong to the same root Canvas.",
                this);
            return false;
        }

        Debug.Log(
            $"RobotCameraPositionTracker: shared Canvas space ready. rootCanvas={rootCanvas.name}, " +
            $"rect={rootCanvasRect.rect.size}, renderMode={rootCanvas.renderMode}.", this);
        return true;
    }

    private static bool IsImageOnSameRootCanvas(Image image, Canvas expectedRootCanvas)
    {
        if (image == null)
            return false;

        Canvas imageCanvas = image.GetComponentInParent<Canvas>();
        return imageCanvas != null && imageCanvas.rootCanvas == expectedRootCanvas;
    }

    private void CaptureWavePositionBaselines()
    {
        CaptureWaveBaseline(tandusWaveImage, tandusTrack.CenterXNormalized, tandusTrack.CenterYNormalized,
            out tandusBaselineTrackCanvas, out tandusBaselineWaveCanvas, out tandusCanvasZ, "Tandus");
        CaptureWaveBaseline(toyWaveLeftImage, toyTrack.CenterXNormalized, toyTrack.CenterYNormalized,
            out toyBaselineTrackCanvas, out toyLeftBaselineWaveCanvas, out toyLeftCanvasZ, "Toy left");
        CaptureWaveBaseline(toyWaveRightImage, toyTrack.CenterXNormalized, toyTrack.CenterYNormalized,
            out _, out toyRightBaselineWaveCanvas, out toyRightCanvasZ, "Toy right");

        tandusWaveVelocity = Vector2.zero;
        toyLeftWaveVelocity = Vector2.zero;
        toyRightWaveVelocity = Vector2.zero;
        lastTandusTrackCanvas = Vector2.zero;
        lastTandusTargetCanvas = Vector2.zero;
        lastTandusImageCanvas = Vector2.zero;
        lastToyTrackCanvas = Vector2.zero;
        lastToyLeftTargetCanvas = Vector2.zero;
        lastToyLeftImageCanvas = Vector2.zero;
        lastToyRightTargetCanvas = Vector2.zero;
        lastToyRightImageCanvas = Vector2.zero;

        Debug.Log(
            "RobotCameraPositionTracker: 2D track baselines captured. " +
            $"TandusTrack=({tandusBaselineTrackCanvas.x:0.0},{tandusBaselineTrackCanvas.y:0.0}) " +
            $"TandusWave=({tandusBaselineWaveCanvas.x:0.0},{tandusBaselineWaveCanvas.y:0.0}); " +
            $"ToyTrack=({toyBaselineTrackCanvas.x:0.0},{toyBaselineTrackCanvas.y:0.0}) " +
            $"ToyLeft=({toyLeftBaselineWaveCanvas.x:0.0},{toyLeftBaselineWaveCanvas.y:0.0}) " +
            $"ToyRight=({toyRightBaselineWaveCanvas.x:0.0},{toyRightBaselineWaveCanvas.y:0.0}); " +
            "axisMode=direct (no inversion); wave anchors use track center + configured layout offsets (old Image positions ignored).", this);
    }

    private void CaptureWaveBaseline(Image image, float textureNormalizedX, float textureNormalizedY,
        out Vector2 baselineTrackCanvas, out Vector2 baselineWaveCanvas, out float canvasZ, string label)
    {
        baselineTrackCanvas = Vector2.zero;
        baselineWaveCanvas = Vector2.zero;
        canvasZ = 0f;
        if (image == null || rootCanvasRect == null)
            return;

        if (!TryGetCameraCanvasPoint(textureNormalizedX, textureNormalizedY, out baselineTrackCanvas))
        {
            Debug.LogError($"RobotCameraPositionTracker: could not map the live camera point for {label} into root Canvas space.", image);
            return;
        }

        // Deliberately do NOT preserve the Image's old scene position.
        // The detected robot center is the anchor for every frame; the desired
        // visual placement is defined only by the explicit per-image offsets.
        baselineWaveCanvas = baselineTrackCanvas;
        Vector3 imageCanvas3 = rootCanvasRect.InverseTransformPoint(image.rectTransform.position);
        canvasZ = imageCanvas3.z;
    }

    private void LateUpdate()
    {
        if (!initialized || initialReacquisitionPending || rootCanvasRect == null)
            return;

        float deltaTime = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
        if (latestTandusFound)
        {
            MoveWaveImageWithCanvasPoint(tandusWaveImage, latestTandusX, latestTandusY,
                tandusBaselineTrackCanvas, tandusBaselineWaveCanvas,
                PixelsToCanvasOffset(tandusOffsetXFromTrackPixels, tandusOffsetYFromTrackPixels),
                tandusCanvasZ, ref tandusWaveVelocity, deltaTime,
                out lastTandusTrackCanvas, out lastTandusTargetCanvas, out lastTandusImageCanvas);
        }

        if (latestToyFound)
        {
            MoveWaveImageWithCanvasPoint(toyWaveLeftImage, latestToyX, latestToyY,
                toyBaselineTrackCanvas, toyLeftBaselineWaveCanvas,
                PixelsToCanvasOffset(toyLeftOffsetXFromTrackPixels, toyLeftOffsetYFromTrackPixels),
                toyLeftCanvasZ, ref toyLeftWaveVelocity, deltaTime,
                out lastToyTrackCanvas, out lastToyLeftTargetCanvas, out lastToyLeftImageCanvas);

            MoveWaveImageWithCanvasPoint(toyWaveRightImage, latestToyX, latestToyY,
                toyBaselineTrackCanvas, toyRightBaselineWaveCanvas,
                PixelsToCanvasOffset(toyRightOffsetXFromTrackPixels, toyRightOffsetYFromTrackPixels),
                toyRightCanvasZ, ref toyRightWaveVelocity, deltaTime,
                out _, out lastToyRightTargetCanvas, out lastToyRightImageCanvas);
        }

        if (logWaveFollowDiagnostics && Time.unscaledTime >= nextWaveDiagnosticTime)
        {
            nextWaveDiagnosticTime = Time.unscaledTime + 1f;
            LogDetailedWaveDiagnostics();
        }
    }


    /// <summary>
    /// Emits a complete one-second diagnostic snapshot so we can distinguish:
    /// (1) camera/template tracking, (2) camera-to-Canvas coordinate mapping,
    /// (3) target calculation, and (4) the actual RectTransform position.
    /// This method is diagnostic-only and does not modify scene objects.
    /// </summary>
    private void LogDetailedWaveDiagnostics()
    {
        if (rootCanvasRect == null)
            return;

        Debug.Log(
            "[WAVE DEBUG CONFIG] " +
            $"camera={(webcam != null ? webcam.width + "x" + webcam.height : "null")} " +
            $"screen={Screen.width}x{Screen.height} " +
            $"canvas={rootCanvasRect.name} size={FormatVector(rootCanvasRect.rect.size)} " +
            "axisMode=direct (no inversion) " +
            "positionMode=track-center-plus-layout-offset " +
            $"TandusOffsetPx=({tandusOffsetXFromTrackPixels:0.0},{tandusOffsetYFromTrackPixels:0.0}) " +
            $"ToyLeftOffsetPx=({toyLeftOffsetXFromTrackPixels:0.0},{toyLeftOffsetYFromTrackPixels:0.0}) " +
            $"ToyRightOffsetPx=({toyRightOffsetXFromTrackPixels:0.0},{toyRightOffsetYFromTrackPixels:0.0}) " +
            $"smooth={positionSmoothTime:0.000} detectionFilter={detectionSmoothing:0.00}", this);

        Vector2 tandusInspectorOffset = PixelsToCanvasOffset(
            tandusOffsetXFromTrackPixels, tandusOffsetYFromTrackPixels);
        Vector2 toyLeftInspectorOffset = PixelsToCanvasOffset(
            toyLeftOffsetXFromTrackPixels, toyLeftOffsetYFromTrackPixels);
        Vector2 toyRightInspectorOffset = PixelsToCanvasOffset(
            toyRightOffsetXFromTrackPixels, toyRightOffsetYFromTrackPixels);

        LogOneWaveDiagnostic(
            "TANDUS", tandusWaveImage, latestTandusFound, tandusTrack.LastMatchError,
            latestTandusX, latestTandusY, tandusTrack.CurrentNormalizedRect,
            tandusBaselineTrackCanvas, tandusBaselineWaveCanvas,
            lastTandusTrackCanvas, lastTandusTargetCanvas, lastTandusImageCanvas,
            tandusInspectorOffset, tandusCanvasZ);

        LogOneWaveDiagnostic(
            "TOY_LEFT", toyWaveLeftImage, latestToyFound, toyTrack.LastMatchError,
            latestToyX, latestToyY, toyTrack.CurrentNormalizedRect,
            toyBaselineTrackCanvas, toyLeftBaselineWaveCanvas,
            lastToyTrackCanvas, lastToyLeftTargetCanvas, lastToyLeftImageCanvas,
            toyLeftInspectorOffset, toyLeftCanvasZ);

        LogOneWaveDiagnostic(
            "TOY_RIGHT", toyWaveRightImage, latestToyFound, toyTrack.LastMatchError,
            latestToyX, latestToyY, toyTrack.CurrentNormalizedRect,
            toyBaselineTrackCanvas, toyRightBaselineWaveCanvas,
            lastToyTrackCanvas, lastToyRightTargetCanvas, lastToyRightImageCanvas,
            toyRightInspectorOffset, toyRightCanvasZ);
    }

    private void LogOneWaveDiagnostic(
        string label,
        Image image,
        bool found,
        float matchScore,
        float textureX,
        float textureY,
        Rect trackedTextureRect,
        Vector2 baselineTrackCanvas,
        Vector2 baselineWaveCanvas,
        Vector2 currentTrackCanvas,
        Vector2 calculatedTargetCanvas,
        Vector2 lastAppliedCanvas,
        Vector2 inspectorOffsetCanvas,
        float canvasZ)
    {
        if (image == null)
        {
            Debug.LogError($"[WAVE DEBUG {label}] Image reference is NULL.", this);
            return;
        }

        RectTransform imageRect = image.rectTransform;
        Vector3 actualCanvas3 = rootCanvasRect.InverseTransformPoint(imageRect.position);
        Vector2 actualCanvas = new Vector2(actualCanvas3.x, actualCanvas3.y);
        Vector2 actualScreen = RectTransformUtility.WorldToScreenPoint(
            GetCanvasCamera(rootCanvasRect), imageRect.position);

        Vector2 trackScreen = CanvasPointToScreen(currentTrackCanvas, canvasZ);
        Vector2 targetScreen = CanvasPointToScreen(calculatedTargetCanvas, canvasZ);
        Vector2 baselineDelta = currentTrackCanvas - baselineTrackCanvas;
        Vector2 appliedDelta = baselineDelta;

        Vector2 initialVisualOffset = baselineWaveCanvas - baselineTrackCanvas;
        Vector2 expectedTarget = baselineWaveCanvas + appliedDelta + inspectorOffsetCanvas;
        Vector2 targetError = actualCanvas - calculatedTargetCanvas;

        int texturePixelX = webcam != null ? Mathf.RoundToInt(textureX * (webcam.width - 1)) : -1;
        int texturePixelY = webcam != null ? Mathf.RoundToInt(textureY * (webcam.height - 1)) : -1;

        string spriteName = image.sprite != null ? image.sprite.name : "none";
        string parentName = imageRect.parent != null ? imageRect.parent.name : "none";
        string actualState =
            $"active={image.gameObject.activeInHierarchy} enabled={image.enabled} sprite={spriteName} " +
            $"parent={parentName} anchorMin={FormatVector(imageRect.anchorMin)} anchorMax={FormatVector(imageRect.anchorMax)} " +
            $"pivot={FormatVector(imageRect.pivot)} anchored={FormatVector(imageRect.anchoredPosition)} " +
            $"local={FormatVector(imageRect.localPosition)} world={FormatVector(imageRect.position)} " +
            $"actualCanvas={FormatVector(actualCanvas)} actualScreen={FormatVector(actualScreen)}";

        Debug.Log(
            $"[WAVE DEBUG {label}] found={found} score={matchScore:0.000} " +
            $"textureUV=({textureX:0.0000},{textureY:0.0000}) texturePx=({texturePixelX},{texturePixelY}) " +
            $"trackRectUV=({trackedTextureRect.xMin:0.0000},{trackedTextureRect.yMin:0.0000}," +
            $"{trackedTextureRect.width:0.0000},{trackedTextureRect.height:0.0000}) " +
            $"trackCanvas={FormatVector(currentTrackCanvas)} trackScreen={FormatVector(trackScreen)} " +
            $"baselineTrack={FormatVector(baselineTrackCanvas)} rawDelta={FormatVector(baselineDelta)} " +
            $"appliedDelta={FormatVector(appliedDelta)} axisMode=direct " +
            $"legacySceneOffset={FormatVector(initialVisualOffset)} layoutOffsetCanvas={FormatVector(inspectorOffsetCanvas)} " +
            $"expectedTarget={FormatVector(expectedTarget)} calculatedTarget={FormatVector(calculatedTargetCanvas)} " +
            $"targetScreen={FormatVector(targetScreen)} lastApplied={FormatVector(lastAppliedCanvas)} " +
            $"actualMinusTarget={FormatVector(targetError)} {actualState}", this);
    }

    private Vector2 CanvasPointToScreen(Vector2 canvasPoint, float canvasZ)
    {
        if (rootCanvasRect == null)
            return Vector2.zero;

        Vector3 worldPoint = rootCanvasRect.TransformPoint(
            new Vector3(canvasPoint.x, canvasPoint.y, canvasZ));
        return RectTransformUtility.WorldToScreenPoint(
            GetCanvasCamera(rootCanvasRect), worldPoint);
    }

    private static string FormatVector(Vector2 value)
    {
        return $"({value.x:0.0},{value.y:0.0})";
    }

    private static string FormatVector(Vector3 value)
    {
        return $"({value.x:0.0},{value.y:0.0},{value.z:0.0})";
    }

    private Vector2 PixelsToCanvasOffset(float xPixels, float yPixels)
    {
        if (rootCanvasRect == null || Screen.width <= 0 || Screen.height <= 0)
            return Vector2.zero;

        Rect canvasRect = rootCanvasRect.rect;
        return new Vector2(xPixels * canvasRect.width / Screen.width,
            yPixels * canvasRect.height / Screen.height);
    }

    private void MoveWaveImageWithCanvasPoint(Image image, float textureNormalizedX, float textureNormalizedY,
        Vector2 baselineTrackCanvas, Vector2 baselineWaveCanvas, Vector2 inspectorOffsetCanvas, float canvasZ,
        ref Vector2 velocity, float deltaTime, out Vector2 trackedCanvasPoint,
        out Vector2 targetCanvasPoint, out Vector2 actualCanvasPoint)
    {
        trackedCanvasPoint = Vector2.zero;
        targetCanvasPoint = Vector2.zero;
        actualCanvasPoint = Vector2.zero;
        if (image == null || rootCanvasRect == null)
            return;

        if (!TryGetCameraCanvasPoint(textureNormalizedX, textureNormalizedY, out trackedCanvasPoint))
            return;

        // Follow the live X/Y displacement directly in shared Canvas space.
        // Do not invert either axis: the conversion from camera RawImage to
        // root Canvas has already established the correct screen orientation.
        Vector2 trackedDelta = trackedCanvasPoint - baselineTrackCanvas;
        targetCanvasPoint = baselineWaveCanvas + trackedDelta + inspectorOffsetCanvas;

        RectTransform imageRect = image.rectTransform;
        Vector3 currentCanvas3 = rootCanvasRect.InverseTransformPoint(imageRect.position);
        Vector2 currentCanvasPoint = new Vector2(currentCanvas3.x, currentCanvas3.y);

        Vector2 nextCanvasPoint;
        if (positionSmoothTime <= 0f)
        {
            nextCanvasPoint = targetCanvasPoint;
            velocity = Vector2.zero;
        }
        else
        {
            nextCanvasPoint = Vector2.SmoothDamp(currentCanvasPoint, targetCanvasPoint,
                ref velocity, positionSmoothTime, Mathf.Infinity, deltaTime);
        }

        imageRect.position = rootCanvasRect.TransformPoint(new Vector3(nextCanvasPoint.x, nextCanvasPoint.y, canvasZ));
        actualCanvasPoint = nextCanvasPoint;
    }

    private bool TryGetCameraCanvasPoint(float textureNormalizedX, float textureNormalizedY, out Vector2 canvasPoint)
    {
        canvasPoint = Vector2.zero;
        if (cameraRawImage == null || rootCanvasRect == null)
            return false;

        Rect uvRect = cameraRawImage.uvRect;
        if (Mathf.Abs(uvRect.width) < 0.0001f || Mathf.Abs(uvRect.height) < 0.0001f)
            return false;

        float displayX = Mathf.Clamp01((textureNormalizedX - uvRect.x) / uvRect.width);
        float displayY = Mathf.Clamp01((textureNormalizedY - uvRect.y) / uvRect.height);
        Rect cameraRect = cameraRawImage.rectTransform.rect;
        Vector3 cameraLocalPoint = new Vector3(
            Mathf.Lerp(cameraRect.xMin, cameraRect.xMax, displayX),
            Mathf.Lerp(cameraRect.yMin, cameraRect.yMax, displayY), 0f);
        Vector3 cameraWorldPoint = cameraRawImage.rectTransform.TransformPoint(cameraLocalPoint);
        Vector3 canvasLocalPoint = rootCanvasRect.InverseTransformPoint(cameraWorldPoint);
        canvasPoint = new Vector2(canvasLocalPoint.x, canvasLocalPoint.y);
        return true;
    }

    private bool TryLoadSavedCalibration()
    {
        string tandusValue = PlayerPrefs.GetString(PreferencesPrefix + "TandusRect", string.Empty);
        string toyValue = PlayerPrefs.GetString(PreferencesPrefix + "ToyRect", string.Empty);

        bool rectsValid =
            TryParseRect(tandusValue, out tandusCalibrationRect) &&
            TryParseRect(toyValue, out toyCalibrationRect);

        if (!rectsValid)
            return false;

        int savedVersion = PlayerPrefs.GetInt(PreferencesPrefix + "CalibrationVersion", 0);
        savedTandusTemplate = PlayerPrefs.GetString(PreferencesPrefix + "TandusTemplate", string.Empty);
        savedToyTemplate = PlayerPrefs.GetString(PreferencesPrefix + "ToyTemplate", string.Empty);

        if (savedVersion != CalibrationStorageVersion ||
            string.IsNullOrEmpty(savedTandusTemplate) ||
            string.IsNullOrEmpty(savedToyTemplate))
        {
            legacyCalibrationNeedsUpgrade = true;
            Debug.LogWarning(
                "RobotCameraPositionTracker: older calibration contains only screen rectangles, not visual templates. " +
                "A one-time recalibration is required to save the robots' appearance.", this);
            return false;
        }

        return true;
    }

    private void SaveCalibration()
    {
        string tandusTemplate = tandusTrack.ExportTemplate();
        string toyTemplate = toyTrack.ExportTemplate();

        if (string.IsNullOrEmpty(tandusTemplate) || string.IsNullOrEmpty(toyTemplate))
        {
            Debug.LogError("RobotCameraPositionTracker: could not serialize both visual templates; calibration was not saved.", this);
            return;
        }

        PlayerPrefs.SetString(PreferencesPrefix + "TandusRect", FormatRect(tandusCalibrationRect));
        PlayerPrefs.SetString(PreferencesPrefix + "ToyRect", FormatRect(toyCalibrationRect));
        PlayerPrefs.SetString(PreferencesPrefix + "TandusTemplate", tandusTemplate);
        PlayerPrefs.SetString(PreferencesPrefix + "ToyTemplate", toyTemplate);
        PlayerPrefs.SetInt(PreferencesPrefix + "CalibrationVersion", CalibrationStorageVersion);
        PlayerPrefs.Save();

        legacyCalibrationNeedsUpgrade = false;
        Debug.Log("RobotCameraPositionTracker: robot visual templates and calibration saved to PlayerPrefs.", this);
    }

    private static string FormatRect(Rect rect)
    {
        CultureInfo culture = CultureInfo.InvariantCulture;
        return rect.x.ToString("R", culture) + "," +
               rect.y.ToString("R", culture) + "," +
               rect.width.ToString("R", culture) + "," +
               rect.height.ToString("R", culture);
    }

    private static bool TryParseRect(string value, out Rect rect)
    {
        rect = default(Rect);
        if (string.IsNullOrWhiteSpace(value))
            return false;

        string[] parts = value.Split(',');
        if (parts.Length != 4)
            return false;

        CultureInfo culture = CultureInfo.InvariantCulture;
        if (!float.TryParse(parts[0], NumberStyles.Float, culture, out float x) ||
            !float.TryParse(parts[1], NumberStyles.Float, culture, out float y) ||
            !float.TryParse(parts[2], NumberStyles.Float, culture, out float width) ||
            !float.TryParse(parts[3], NumberStyles.Float, culture, out float height))
            return false;

        rect = new Rect(x, y, width, height);
        return width > 0f && height > 0f;
    }

    private void EnsurePixelBuffer()
    {
        if (webcam == null)
            webcam = cameraDisplay != null ? cameraDisplay.WebcamTexture : null;

        if (webcam == null)
            return;

        int requiredLength = webcam.width * webcam.height;
        if (requiredLength > 0 && (cameraPixels == null || cameraPixels.Length != requiredLength))
            cameraPixels = new Color32[requiredLength];
    }

    private void ReadCameraPixels()
    {
        if (webcam == null || cameraPixels == null)
            return;

        webcam.GetPixels32(cameraPixels);
    }

    private Camera GetCanvasCamera()
    {
        return cameraRawImage != null
            ? GetCanvasCamera(cameraRawImage.rectTransform)
            : null;
    }

    private static Camera GetCanvasCamera(RectTransform rectTransform)
    {
        Canvas canvas = rectTransform != null
            ? rectTransform.GetComponentInParent<Canvas>()
            : null;

        if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay)
            return null;

        return canvas.worldCamera != null ? canvas.worldCamera : Camera.main;
    }

    private void OnGUI()
    {
        if (calibrationState == CalibrationState.WaitingForCamera)
            return;

        if (showDebugOverlay)
        {
            if (overlayStyle == null)
            {
                overlayStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = Mathf.Clamp(Screen.width / 55, 12, 20),
                    wordWrap = true
                };
            }

            GUI.color = new Color(0f, 0f, 0f, 0.72f);
            GUI.Box(new Rect(10f, 10f, Mathf.Min(Screen.width - 20f, 720f), 66f), GUIContent.none);
            GUI.color = Color.white;
            GUI.Label(new Rect(20f, 13f, Mathf.Min(Screen.width - 40f, 700f), 60f), statusMessage, overlayStyle);

            if (calibrationState == CalibrationState.Tracking)
            {
                // Faint outlines show the original selected templates; brighter
                // outlines show the current matched position and therefore move.
                DrawTextureRectOutline(tandusCalibrationRect, new Color(0.2f, 0.8f, 1f, 0.35f));
                DrawTextureRectOutline(toyCalibrationRect, new Color(1f, 0.58f, 0.12f, 0.35f));

                if (tandusTrack.IsCaptured)
                    DrawTextureRectOutline(tandusTrack.CurrentNormalizedRect, Color.cyan);
                if (toyTrack.IsCaptured)
                    DrawTextureRectOutline(toyTrack.CurrentNormalizedRect, new Color(1f, 0.58f, 0.12f, 1f));
            }
        }

        // Keep the active drag outline visible even if the debug overlay was hidden.
        if (dragActive)
        {
            DrawScreenRectOutline(Rect.MinMaxRect(
                Mathf.Min(dragStartScreen.x, dragCurrentScreen.x),
                Mathf.Min(dragStartScreen.y, dragCurrentScreen.y),
                Mathf.Max(dragStartScreen.x, dragCurrentScreen.x),
                Mathf.Max(dragStartScreen.y, dragCurrentScreen.y)
            ), Color.yellow);
        }

        // Available in standalone builds. Does not depend on showDebugOverlay.
        if (waveSettingsVisible)
        {
            float width = Mathf.Min(480f, Mathf.Max(260f, Screen.width - 20f));
            float height = Mathf.Min(440f, Mathf.Max(300f, Screen.height - 20f));
            if (waveSettingsWindowRect.width <= 0f || waveSettingsWindowRect.height <= 0f)
                waveSettingsWindowRect = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
            waveSettingsWindowRect.width = width;
            waveSettingsWindowRect.height = height;
            waveSettingsWindowRect.x = Mathf.Clamp(waveSettingsWindowRect.x, 5f, Mathf.Max(5f, Screen.width - width - 5f));
            waveSettingsWindowRect.y = Mathf.Clamp(waveSettingsWindowRect.y, 5f, Mathf.Max(5f, Screen.height - height - 5f));
            waveSettingsWindowRect = GUI.Window(WaveSettingsWindowId, waveSettingsWindowRect,
                DrawWaveSettingsWindow, "AI-Powered Live Gaming | CONFIGURAÇÃO DAS ONDAS (F8)");
        }
    }

    private void OpenWaveSettingsPanel()
    {
        float width = Mathf.Min(480f, Mathf.Max(260f, Screen.width - 20f));
        float height = Mathf.Min(440f, Mathf.Max(300f, Screen.height - 20f));
        waveSettingsWindowRect = new Rect(
            (Screen.width - width) * 0.5f,
            (Screen.height - height) * 0.5f,
            width,
            height);
        waveSettingsVisible = true;
    }

    private void CloseWaveSettingsPanel(bool saveChanges)
    {
        if (saveChanges && waveSettingsDirty)
            SaveWaveLayoutSettings();
        waveSettingsVisible = false;
    }

    private void DrawWaveSettingsWindow(int windowId)
    {
        float labelWidth = Mathf.Clamp(waveSettingsWindowRect.width * 0.38f, 88f, 150f);
        float sliderWidth = Mathf.Max(72f, waveSettingsWindowRect.width - labelWidth - 92f);

        waveSettingsScrollPosition = GUILayout.BeginScrollView(waveSettingsScrollPosition);
        GUILayout.Label("Ajuste as ondas durante o jogo. As mudanças aparecem imediatamente.");
        GUILayout.Label("X: esquerda/direita    Y: cima/baixo    F7: recalibrar tracking");
        GUILayout.Space(8f);

        DrawWaveSettingsSection("TANDUS");
        DrawRuntimeOffsetSlider("Horizontal X", ref tandusOffsetXFromTrackPixels, labelWidth, sliderWidth);
        DrawRuntimeOffsetSlider("Vertical Y", ref tandusOffsetYFromTrackPixels, labelWidth, sliderWidth);

        GUILayout.Space(8f);
        DrawWaveSettingsSection("TOY — ONDA ESQUERDA");
        DrawRuntimeOffsetSlider("Horizontal X", ref toyLeftOffsetXFromTrackPixels, labelWidth, sliderWidth);
        DrawRuntimeOffsetSlider("Vertical Y", ref toyLeftOffsetYFromTrackPixels, labelWidth, sliderWidth);

        GUILayout.Space(8f);
        DrawWaveSettingsSection("TOY — ONDA DIREITA");
        DrawRuntimeOffsetSlider("Horizontal X", ref toyRightOffsetXFromTrackPixels, labelWidth, sliderWidth);
        DrawRuntimeOffsetSlider("Vertical Y", ref toyRightOffsetYFromTrackPixels, labelWidth, sliderWidth);

        GUILayout.Space(6f);
        bool nextShowDebug = GUILayout.Toggle(showDebugOverlay, "Mostrar caixas e status do tracking");
        if (nextShowDebug != showDebugOverlay)
        {
            showDebugOverlay = nextShowDebug;
            waveSettingsDirty = true;
        }

        GUILayout.Space(8f);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("SALVAR", GUILayout.Height(32f)))
            SaveWaveLayoutSettings();
        if (GUILayout.Button("PADRÃO", GUILayout.Height(32f)))
        {
            // Defaults match the working layout shown in the Inspector.
            tandusOffsetXFromTrackPixels = 0f;
            tandusOffsetYFromTrackPixels = 40f;
            toyLeftOffsetXFromTrackPixels = -50f;
            toyLeftOffsetYFromTrackPixels = 30f;
            toyRightOffsetXFromTrackPixels = 50f;
            toyRightOffsetYFromTrackPixels = 30f;
            waveSettingsDirty = true;
        }
        if (GUILayout.Button("FECHAR", GUILayout.Height(32f)))
            CloseWaveSettingsPanel(saveChanges: true);
        GUILayout.EndHorizontal();

        if (waveSettingsDirty)
            GUILayout.Label("Alterações não salvas — pressione SALVAR ou FECHAR.");
        else
            GUILayout.Label("Configurações salvas neste computador.");

        GUILayout.EndScrollView();
        GUI.DragWindow(new Rect(0f, 0f, waveSettingsWindowRect.width, 24f));
    }

    private void DrawWaveSettingsSection(string title)
    {
        if (waveSettingsHeaderStyle == null)
        {
            waveSettingsHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontStyle = FontStyle.Bold,
                fontSize = Mathf.Clamp(Screen.width / 45, 11, 18)
            };
        }
        GUILayout.Label(title, waveSettingsHeaderStyle);
    }

    private void DrawRuntimeOffsetSlider(string label, ref float value, float labelWidth, float sliderWidth)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(labelWidth));
        float nextValue = GUILayout.HorizontalSlider(value, RuntimeOffsetSliderMin, RuntimeOffsetSliderMax,
            GUILayout.Width(sliderWidth));
        nextValue = Mathf.Round(nextValue);
        GUILayout.Label($"{nextValue:0}px", GUILayout.Width(42f));
        GUILayout.EndHorizontal();

        if (!Mathf.Approximately(value, nextValue))
        {
            value = nextValue;
            waveSettingsDirty = true;
        }
    }

    private void MigrateLegacyPreferences()
    {
        bool migrated = false;
        string[] stringKeys = { "TandusRect", "ToyRect", "TandusTemplate", "ToyTemplate" };
        for (int i = 0; i < stringKeys.Length; i++)
        {
            string currentKey = PreferencesPrefix + stringKeys[i];
            string legacyKey = LegacyPreferencesPrefix + stringKeys[i];
            if (!PlayerPrefs.HasKey(currentKey) && PlayerPrefs.HasKey(legacyKey))
            { PlayerPrefs.SetString(currentKey, PlayerPrefs.GetString(legacyKey)); migrated = true; }
        }
        string[] intKeys = { "CalibrationVersion", "ShowDebugOverlay" };
        for (int i = 0; i < intKeys.Length; i++)
        {
            string currentKey = PreferencesPrefix + intKeys[i];
            string legacyKey = LegacyPreferencesPrefix + intKeys[i];
            if (!PlayerPrefs.HasKey(currentKey) && PlayerPrefs.HasKey(legacyKey))
            { PlayerPrefs.SetInt(currentKey, PlayerPrefs.GetInt(legacyKey)); migrated = true; }
        }
        string[] floatKeys = { "TandusX", "TandusY", "ToyLeftX", "ToyLeftY", "ToyRightX", "ToyRightY" };
        for (int i = 0; i < floatKeys.Length; i++)
        {
            string currentKey = WaveSettingsKeyPrefix + floatKeys[i];
            string legacyKey = LegacyPreferencesPrefix + "WaveLayout." + floatKeys[i];
            if (!PlayerPrefs.HasKey(currentKey) && PlayerPrefs.HasKey(legacyKey))
            { PlayerPrefs.SetFloat(currentKey, PlayerPrefs.GetFloat(legacyKey)); migrated = true; }
        }
        if (migrated) PlayerPrefs.Save();
    }

    private void LoadWaveLayoutSettings()
    {
        tandusOffsetXFromTrackPixels = PlayerPrefs.GetFloat(WaveSettingsKeyPrefix + "TandusX", tandusOffsetXFromTrackPixels);
        tandusOffsetYFromTrackPixels = PlayerPrefs.GetFloat(WaveSettingsKeyPrefix + "TandusY", tandusOffsetYFromTrackPixels);
        toyLeftOffsetXFromTrackPixels = PlayerPrefs.GetFloat(WaveSettingsKeyPrefix + "ToyLeftX", toyLeftOffsetXFromTrackPixels);
        toyLeftOffsetYFromTrackPixels = PlayerPrefs.GetFloat(WaveSettingsKeyPrefix + "ToyLeftY", toyLeftOffsetYFromTrackPixels);
        toyRightOffsetXFromTrackPixels = PlayerPrefs.GetFloat(WaveSettingsKeyPrefix + "ToyRightX", toyRightOffsetXFromTrackPixels);
        toyRightOffsetYFromTrackPixels = PlayerPrefs.GetFloat(WaveSettingsKeyPrefix + "ToyRightY", toyRightOffsetYFromTrackPixels);
        showDebugOverlay = PlayerPrefs.GetInt(WaveSettingsKeyPrefix + "ShowDebugOverlay", showDebugOverlay ? 1 : 0) == 1;
        waveSettingsDirty = false;
    }

    private void SaveWaveLayoutSettings()
    {
        PlayerPrefs.SetFloat(WaveSettingsKeyPrefix + "TandusX", tandusOffsetXFromTrackPixels);
        PlayerPrefs.SetFloat(WaveSettingsKeyPrefix + "TandusY", tandusOffsetYFromTrackPixels);
        PlayerPrefs.SetFloat(WaveSettingsKeyPrefix + "ToyLeftX", toyLeftOffsetXFromTrackPixels);
        PlayerPrefs.SetFloat(WaveSettingsKeyPrefix + "ToyLeftY", toyLeftOffsetYFromTrackPixels);
        PlayerPrefs.SetFloat(WaveSettingsKeyPrefix + "ToyRightX", toyRightOffsetXFromTrackPixels);
        PlayerPrefs.SetFloat(WaveSettingsKeyPrefix + "ToyRightY", toyRightOffsetYFromTrackPixels);
        PlayerPrefs.SetInt(WaveSettingsKeyPrefix + "ShowDebugOverlay", showDebugOverlay ? 1 : 0);
        PlayerPrefs.Save();
        waveSettingsDirty = false;
        Debug.Log("RobotCameraPositionTracker: runtime wave layout settings saved to PlayerPrefs.", this);
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        if (pauseStatus && waveSettingsDirty)
            SaveWaveLayoutSettings();
    }

    private void OnApplicationQuit()
    {
        if (waveSettingsDirty)
            SaveWaveLayoutSettings();
    }

    private void DrawTextureRectOutline(Rect textureRect, Color color)
    {
        if (cameraRawImage == null)
            return;

        Rect uv = cameraRawImage.uvRect;
        if (Mathf.Abs(uv.width) < 0.0001f || Mathf.Abs(uv.height) < 0.0001f)
            return;

        float displayX1 = (textureRect.xMin - uv.x) / uv.width;
        float displayX2 = (textureRect.xMax - uv.x) / uv.width;
        float displayY1 = (textureRect.yMin - uv.y) / uv.height;
        float displayY2 = (textureRect.yMax - uv.y) / uv.height;

        Rect r = cameraRawImage.rectTransform.rect;
        Vector3 bottomLeftWorld = cameraRawImage.rectTransform.TransformPoint(new Vector3(
            Mathf.Lerp(r.xMin, r.xMax, displayX1), Mathf.Lerp(r.yMin, r.yMax, displayY1), 0f));
        Vector3 topRightWorld = cameraRawImage.rectTransform.TransformPoint(new Vector3(
            Mathf.Lerp(r.xMin, r.xMax, displayX2), Mathf.Lerp(r.yMin, r.yMax, displayY2), 0f));

        Vector2 bottomLeft = RectTransformUtility.WorldToScreenPoint(GetCanvasCamera(), bottomLeftWorld);
        Vector2 topRight = RectTransformUtility.WorldToScreenPoint(GetCanvasCamera(), topRightWorld);
        DrawScreenRectOutline(Rect.MinMaxRect(
            Mathf.Min(bottomLeft.x, topRight.x),
            Mathf.Min(bottomLeft.y, topRight.y),
            Mathf.Max(bottomLeft.x, topRight.x),
            Mathf.Max(bottomLeft.y, topRight.y)
        ), color);
    }

    private static void DrawScreenRectOutline(Rect screenRectBottomLeft, Color color)
    {
        Rect guiRect = new Rect(
            screenRectBottomLeft.xMin,
            Screen.height - screenRectBottomLeft.yMax,
            screenRectBottomLeft.width,
            screenRectBottomLeft.height
        );

        const float thickness = 3f;
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(new Rect(guiRect.xMin, guiRect.yMin, guiRect.width, thickness), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(guiRect.xMin, guiRect.yMax - thickness, guiRect.width, thickness), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(guiRect.xMin, guiRect.yMin, thickness, guiRect.height), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(guiRect.xMax - thickness, guiRect.yMin, thickness, guiRect.height), Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private sealed class RobotTemplateTrack
    {
        private const float SampleInsetFraction = 0.12f;
        private const int GlobalSearchEveryMisses = 4;
        private const float MaximumLocalRadiusX = 0.22f;
        private const float MaximumLocalRadiusY = 0.16f;
        private const float VelocitySmoothing = 0.45f;

        private int patchWidth;
        private int patchHeight;
        private int centerX;
        private int centerY;
        private int lastFrameWidth;
        private int lastFrameHeight;
        private int[] sampleOffsetX;
        private int[] sampleOffsetY;
        private Color32[] templateSamples;
        private Color32[] referenceSamples;
        private Color32[] candidateSamples;
        private int consecutiveMisses;
        private bool forceGlobalSearch;
        private Vector2 pixelVelocity;

        public float CenterXNormalized { get; private set; }
        public float CenterYNormalized { get; private set; }
        public float LastMatchError { get; private set; } = 1f;
        public bool IsCaptured => templateSamples != null &&
                                  templateSamples.Length == SampleGrid * SampleGrid &&
                                  referenceSamples != null &&
                                  referenceSamples.Length == SampleGrid * SampleGrid;

        public Rect CurrentNormalizedRect
        {
            get
            {
                if (!IsCaptured || lastFrameWidth <= 0 || lastFrameHeight <= 0)
                    return default(Rect);

                return Rect.MinMaxRect(
                    (centerX - patchWidth * 0.5f) / lastFrameWidth,
                    (centerY - patchHeight * 0.5f) / lastFrameHeight,
                    (centerX + patchWidth * 0.5f) / lastFrameWidth,
                    (centerY + patchHeight * 0.5f) / lastFrameHeight);
            }
        }

        public bool Capture(Rect normalizedRect, Color32[] pixels, int frameWidth, int frameHeight)
        {
            if (pixels == null || frameWidth <= 0 || frameHeight <= 0)
                return false;

            patchWidth = Mathf.RoundToInt(normalizedRect.width * frameWidth);
            patchHeight = Mathf.RoundToInt(normalizedRect.height * frameHeight);
            if (patchWidth < 12 || patchHeight < 12)
                return false;

            lastFrameWidth = frameWidth;
            lastFrameHeight = frameHeight;
            centerX = Mathf.RoundToInt(normalizedRect.center.x * (frameWidth - 1));
            centerY = Mathf.RoundToInt(normalizedRect.center.y * (frameHeight - 1));

            BuildSampleOffsets();
            templateSamples = new Color32[SampleGrid * SampleGrid];
            referenceSamples = new Color32[SampleGrid * SampleGrid];
            candidateSamples = new Color32[SampleGrid * SampleGrid];

            if (!SamplePatch(pixels, frameWidth, frameHeight, centerX, centerY, templateSamples))
            {
                Reset();
                return false;
            }

            Array.Copy(templateSamples, referenceSamples, templateSamples.Length);
            CenterXNormalized = centerX / (float)(frameWidth - 1);
            CenterYNormalized = centerY / (float)(frameHeight - 1);
            consecutiveMisses = 0;
            forceGlobalSearch = false;
            pixelVelocity = Vector2.zero;
            LastMatchError = 0f;
            return true;
        }

        public bool Restore(Rect normalizedRect, string serializedTemplate, int frameWidth, int frameHeight)
        {
            if (frameWidth <= 0 || frameHeight <= 0 || string.IsNullOrEmpty(serializedTemplate))
                return false;

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(serializedTemplate);
            }
            catch (FormatException)
            {
                return false;
            }

            int sampleCount = SampleGrid * SampleGrid;
            if (bytes.Length != sampleCount * 3)
                return false;

            patchWidth = Mathf.RoundToInt(normalizedRect.width * frameWidth);
            patchHeight = Mathf.RoundToInt(normalizedRect.height * frameHeight);
            if (patchWidth < 12 || patchHeight < 12)
                return false;

            lastFrameWidth = frameWidth;
            lastFrameHeight = frameHeight;
            centerX = Mathf.RoundToInt(normalizedRect.center.x * (frameWidth - 1));
            centerY = Mathf.RoundToInt(normalizedRect.center.y * (frameHeight - 1));

            BuildSampleOffsets();
            templateSamples = new Color32[sampleCount];
            referenceSamples = new Color32[sampleCount];
            candidateSamples = new Color32[sampleCount];

            for (int i = 0; i < sampleCount; i++)
            {
                int b = i * 3;
                Color32 color = new Color32(bytes[b], bytes[b + 1], bytes[b + 2], 255);
                templateSamples[i] = color;
                referenceSamples[i] = color;
            }

            CenterXNormalized = centerX / (float)(frameWidth - 1);
            CenterYNormalized = centerY / (float)(frameHeight - 1);
            consecutiveMisses = 0;
            forceGlobalSearch = true;
            pixelVelocity = Vector2.zero;
            LastMatchError = 1f;
            return true;
        }

        public void RequestGlobalReacquisition()
        {
            if (IsCaptured)
                forceGlobalSearch = true;
        }

        public string ExportTemplate()
        {
            if (!IsCaptured)
                return string.Empty;

            byte[] bytes = new byte[templateSamples.Length * 3];
            for (int i = 0; i < referenceSamples.Length; i++)
            {
                int b = i * 3;
                bytes[b] = referenceSamples[i].r;
                bytes[b + 1] = referenceSamples[i].g;
                bytes[b + 2] = referenceSamples[i].b;
            }

            return Convert.ToBase64String(bytes);
        }

        public bool FindCurrentPosition(
            Color32[] pixels,
            int frameWidth,
            int frameHeight,
            float searchRadiusXNormalized,
            float searchRadiusYNormalized,
            int stepPixels,
            float maxError,
            float adaptation)
        {
            if (!IsCaptured || pixels == null ||
                frameWidth <= patchWidth || frameHeight <= patchHeight)
            {
                LastMatchError = 1f;
                return false;
            }

            bool globalSearch = forceGlobalSearch ||
                (consecutiveMisses >= 3 && consecutiveMisses % GlobalSearchEveryMisses == 3);
            forceGlobalSearch = false;

            // Predict a modest amount of movement from the previous successful detections.
            // Velocity is deliberately damped because these robots are usually stationary.
            int predictedX = Mathf.Clamp(Mathf.RoundToInt(centerX + pixelVelocity.x),
                patchWidth / 2, frameWidth - patchWidth / 2 - 1);
            int predictedY = Mathf.Clamp(Mathf.RoundToInt(centerY + pixelVelocity.y),
                patchHeight / 2, frameHeight - patchHeight / 2 - 1);

            int radiusX;
            int radiusY;
            int minX;
            int maxX;
            int minY;
            int maxY;
            int step;

            if (globalSearch)
            {
                minX = patchWidth / 2;
                maxX = frameWidth - patchWidth / 2 - 1;
                minY = patchHeight / 2;
                maxY = frameHeight - patchHeight / 2 - 1;
                radiusX = frameWidth;
                radiusY = frameHeight;
                step = Mathf.Max(6, Mathf.Max(2, stepPixels) * 2);
            }
            else
            {
                // Expand the local window after misses, rather than repeatedly searching
                // the same tiny area around a stale position.
                float missExpansion = 1f + Mathf.Min(consecutiveMisses, 5) * 0.45f;
                float requestedX = Mathf.Max(searchRadiusXNormalized, 0.075f) * missExpansion;
                float requestedY = Mathf.Max(searchRadiusYNormalized, 0.05f) * missExpansion;
                radiusX = Mathf.Max(12, Mathf.RoundToInt(frameWidth *
                    Mathf.Min(requestedX, MaximumLocalRadiusX)));
                radiusY = Mathf.Max(10, Mathf.RoundToInt(frameHeight *
                    Mathf.Min(requestedY, MaximumLocalRadiusY)));

                minX = Mathf.Max(patchWidth / 2, predictedX - radiusX);
                maxX = Mathf.Min(frameWidth - patchWidth / 2 - 1, predictedX + radiusX);
                minY = Mathf.Max(patchHeight / 2, predictedY - radiusY);
                maxY = Mathf.Min(frameHeight - patchHeight / 2 - 1, predictedY + radiusY);
                step = Mathf.Max(2, stepPixels);
            }

            if (candidateSamples == null || candidateSamples.Length != SampleGrid * SampleGrid)
                candidateSamples = new Color32[SampleGrid * SampleGrid];

            float bestScore = float.MaxValue;
            int bestX = centerX;
            int bestY = centerY;
            SearchCandidates(pixels, frameWidth, frameHeight,
                minX, maxX, minY, maxY, step,
                predictedX, predictedY, radiusX, radiusY, globalSearch,
                ref bestScore, ref bestX, ref bestY);

            // A coarse full-frame scan is followed by a fine scan around its best candidate.
            // This improves reacquisition without making every frame expensive.
            if (globalSearch && bestScore < float.MaxValue)
            {
                int refineRadius = Mathf.Max(8, step);
                SearchCandidates(pixels, frameWidth, frameHeight,
                    Mathf.Max(patchWidth / 2, bestX - refineRadius),
                    Mathf.Min(frameWidth - patchWidth / 2 - 1, bestX + refineRadius),
                    Mathf.Max(patchHeight / 2, bestY - refineRadius),
                    Mathf.Min(frameHeight - patchHeight / 2 - 1, bestY + refineRadius),
                    Mathf.Max(2, step / 2), predictedX, predictedY,
                    frameWidth, frameHeight, true,
                    ref bestScore, ref bestX, ref bestY);
            }

            LastMatchError = bestScore == float.MaxValue ? 1f : bestScore;
            float trustedThreshold = Mathf.Min(maxError, TrustedMatchErrorCap);
            if (bestScore > trustedThreshold)
            {
                consecutiveMisses++;
                // Keep the last valid center and velocity; do not move the waves to a guess.
                return false;
            }

            Vector2 previousCenter = new Vector2(centerX, centerY);
            Vector2 detectedCenter = new Vector2(bestX, bestY);
            Vector2 measuredVelocity = detectedCenter - previousCenter;
            pixelVelocity = Vector2.Lerp(pixelVelocity, measuredVelocity, VelocitySmoothing);
            pixelVelocity = Vector2.ClampMagnitude(pixelVelocity, Mathf.Min(frameWidth, frameHeight) * 0.08f);

            consecutiveMisses = 0;
            centerX = bestX;
            centerY = bestY;
            CenterXNormalized = centerX / (float)(frameWidth - 1);
            CenterYNormalized = centerY / (float)(frameHeight - 1);
            lastFrameWidth = frameWidth;
            lastFrameHeight = frameHeight;

            // Only adapt after a particularly strong match. The immutable reference remains
            // the identity anchor, so adaptation cannot gradually absorb the background.
            float adaptationThreshold = trustedThreshold * 0.55f;
            if (adaptation > 0f && bestScore < adaptationThreshold &&
                SamplePatch(pixels, frameWidth, frameHeight, centerX, centerY, candidateSamples))
            {
                for (int i = 0; i < templateSamples.Length; i++)
                {
                    Color32 oldColor = templateSamples[i];
                    Color32 newColor = candidateSamples[i];
                    templateSamples[i] = new Color32(
                        (byte)Mathf.RoundToInt(Mathf.Lerp(oldColor.r, newColor.r, adaptation)),
                        (byte)Mathf.RoundToInt(Mathf.Lerp(oldColor.g, newColor.g, adaptation)),
                        (byte)Mathf.RoundToInt(Mathf.Lerp(oldColor.b, newColor.b, adaptation)),
                        255);
                }
            }

            return true;
        }

        private void SearchCandidates(
            Color32[] pixels, int frameWidth, int frameHeight,
            int minX, int maxX, int minY, int maxY, int step,
            int referenceX, int referenceY, int radiusX, int radiusY, bool globalSearch,
            ref float bestScore, ref int bestX, ref int bestY)
        {
            for (int candidateY = minY; candidateY <= maxY; candidateY += step)
            {
                for (int candidateX = minX; candidateX <= maxX; candidateX += step)
                {
                    if (!SamplePatch(pixels, frameWidth, frameHeight,
                        candidateX, candidateY, candidateSamples))
                        continue;

                    float referenceScore = CompareSamples(referenceSamples, candidateSamples);
                    float adaptiveScore = CompareSamples(templateSamples, candidateSamples);
                    float dx = Mathf.Abs(candidateX - referenceX) / (float)Mathf.Max(1, radiusX);
                    float dy = Mathf.Abs(candidateY - referenceY) / (float)Mathf.Max(1, radiusY);
                    float movementPenalty = globalSearch
                        ? (dx + dy * 0.55f) * 0.0025f
                        : (dx + dy * 0.55f) * 0.035f;
                    float score = referenceScore * 0.75f + adaptiveScore * 0.25f + movementPenalty;

                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestX = candidateX;
                        bestY = candidateY;
                    }
                }
            }
        }

        public void Reset()
        {
            patchWidth = 0;
            patchHeight = 0;
            lastFrameWidth = 0;
            lastFrameHeight = 0;
            centerX = 0;
            centerY = 0;
            sampleOffsetX = null;
            sampleOffsetY = null;
            templateSamples = null;
            referenceSamples = null;
            candidateSamples = null;
            consecutiveMisses = 0;
            forceGlobalSearch = false;
            pixelVelocity = Vector2.zero;
            CenterXNormalized = 0f;
            CenterYNormalized = 0f;
            LastMatchError = 1f;
        }

        private void BuildSampleOffsets()
        {
            sampleOffsetX = new int[SampleGrid * SampleGrid];
            sampleOffsetY = new int[SampleGrid * SampleGrid];

            int index = 0;
            for (int gy = 0; gy < SampleGrid; gy++)
            {
                for (int gx = 0; gx < SampleGrid; gx++)
                {
                    // Ignore a narrow outer margin to reduce dependence on the
                    // background around the selected body part.
                    float nx = ((gx + 0.5f) / SampleGrid - 0.5f) * (1f - SampleInsetFraction * 2f);
                    float ny = ((gy + 0.5f) / SampleGrid - 0.5f) * (1f - SampleInsetFraction * 2f);
                    sampleOffsetX[index] = Mathf.RoundToInt(nx * patchWidth);
                    sampleOffsetY[index] = Mathf.RoundToInt(ny * patchHeight);
                    index++;
                }
            }
        }

        private bool SamplePatch(
            Color32[] pixels,
            int frameWidth,
            int frameHeight,
            int candidateCenterX,
            int candidateCenterY,
            Color32[] destination)
        {
            int xMin = candidateCenterX - patchWidth / 2;
            int yMin = candidateCenterY - patchHeight / 2;
            if (xMin < 0 || yMin < 0 ||
                xMin + patchWidth >= frameWidth || yMin + patchHeight >= frameHeight)
                return false;

            for (int i = 0; i < destination.Length; i++)
            {
                int x = Mathf.Clamp(candidateCenterX + sampleOffsetX[i], 0, frameWidth - 1);
                int y = Mathf.Clamp(candidateCenterY + sampleOffsetY[i], 0, frameHeight - 1);
                destination[i] = pixels[y * frameWidth + x];
            }

            return true;
        }

        private static float CompareSamples(Color32[] a, Color32[] b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length == 0)
                return 1f;

            // Compare both local contrast and colour. Subtracting the average
            // channel shift makes the match less sensitive to camera exposure
            // drift while retaining a penalty for overall colour mismatch.
            float meanR = 0f;
            float meanG = 0f;
            float meanB = 0f;
            for (int i = 0; i < a.Length; i++)
            {
                meanR += (int)b[i].r - a[i].r;
                meanG += (int)b[i].g - a[i].g;
                meanB += (int)b[i].b - a[i].b;
            }

            float invCount = 1f / a.Length;
            meanR *= invCount;
            meanG *= invCount;
            meanB *= invCount;

            float structuralError = 0f;
            for (int i = 0; i < a.Length; i++)
            {
                structuralError += Mathf.Abs(((int)b[i].r - a[i].r) - meanR);
                structuralError += Mathf.Abs(((int)b[i].g - a[i].g) - meanG);
                structuralError += Mathf.Abs(((int)b[i].b - a[i].b) - meanB);
            }

            structuralError /= (a.Length * 3f * 255f);
            float colourShift = (Mathf.Abs(meanR) + Mathf.Abs(meanG) + Mathf.Abs(meanB)) /
                                (3f * 255f);

            return structuralError * 0.75f + colourShift * 0.25f;
        }
    }
}

}
