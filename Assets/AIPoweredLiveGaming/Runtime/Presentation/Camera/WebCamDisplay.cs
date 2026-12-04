namespace AIPoweredLiveGaming
{
using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using System.Linq;

[RequireComponent(typeof(RawImage))]
public class WebCamDisplay : MonoBehaviour
{
    public string deviceName = "DroidCam Video";
    public int requestedWidth = 1920;
    public int requestedHeight = 1080;
    public int requestedFPS = 30;

    private RawImage rawImage;
    private WebCamTexture webcam;

    /// <summary>
    /// Read-only access to the same WebCamTexture shown in the RawImage.
    /// A tracking component can read its frames without opening a second camera.
    /// </summary>
    public WebCamTexture WebcamTexture => webcam;

    /// <summary>
    /// True after the camera has started and returned a usable image size.
    /// </summary>
    public bool IsCameraReady =>
        webcam != null &&
        webcam.isPlaying &&
        webcam.width > 16 &&
        webcam.height > 16;

    void Start()
    {
        rawImage = GetComponent<RawImage>();
        StartCoroutine(StartCamera());
    }

    IEnumerator StartCamera()
    {
        var devices = WebCamTexture.devices;

        var device = devices.FirstOrDefault(
            d => d.name == deviceName
        );

        if (string.IsNullOrEmpty(device.name))
        {
            Debug.LogError("DroidCam não encontrada!");
            yield break;
        }

        webcam = new WebCamTexture(
            device.name,
            requestedWidth,
            requestedHeight,
            requestedFPS
        );

        rawImage.texture = webcam;
        webcam.Play();

        while (!webcam.didUpdateThisFrame)
            yield return null;

        Debug.Log(
            $"DROIDCAM STARTED: {webcam.width}x{webcam.height}"
        );
    }

    void OnDisable()
    {
        if (webcam != null && webcam.isPlaying)
            webcam.Stop();
    }
}

}
