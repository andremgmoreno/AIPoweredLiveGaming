namespace AIPoweredLiveGaming
{

using UnityEngine;

public class CameraDeviceDetector : MonoBehaviour
{
    void Start()
    {
        Debug.Log("=== CAMERAS DETECTED ===");

        WebCamDevice[] devices = WebCamTexture.devices;

        if (devices.Length == 0)
        {
            Debug.LogWarning("No cameras detected by Unity.");
            return;
        }

        foreach (WebCamDevice device in devices)
        {
            Debug.Log("Camera found: " + device.name);
        }

        Debug.Log("Total cameras: " + devices.Length);
    }
}

}
