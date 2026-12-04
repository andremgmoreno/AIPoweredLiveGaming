namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Sends the ESP-HI robot-dog preset actions through the local WebUI API.
/// This controller does not touch XiaoZhi, Ollama, Kokoro, Chatterbox or audio.
/// Attach it to a GameObject in the Unity scene and keep the Tandus on the same LAN.
/// </summary>
public sealed class TandusMovementController : MonoBehaviour
{
    // The ESP-HI WebUI exposes 12 preset actions.
    // Names are assigned only where the mapping is already known in this project.
    // Presets 01, 03 and 11 are intentionally left unidentified until tested
    // on the physical Tandus.
    public enum TandusAction
    {
        NotConfigured = 0,
        Preset01_Unidentified = 1,
        Bow = 2,
        Preset03_Unidentified = 3,
        Sway = 4,
        ForwardBackward = 5,
        LeftRight = 6,
        Handshake = 7,
        Poke = 8,
        Stretch = 9,
        ForwardJump = 10,
        Preset11_Unidentified = 11,
        TuckLegs = 12
    }

    public enum TandusDirection
    {
        Forward,
        Backward,
        TurnLeft,
        TurnRight,
        Stop
    }

    [Header("Tandus local WebUI")]
    [SerializeField] private string deviceBaseUrl = "http://192.168.15.25";
    [SerializeField, Min(1)] private int requestTimeoutSeconds = 5;
    [SerializeField, Min(0f)] private float delayBetweenActions = 0.35f;

    [Header("Safety")]
    [SerializeField] private bool logSuccessfulRequests = true;
    [SerializeField, Min(1)] private int maxQueueLength = 8;

    private readonly Queue<string> commandQueue = new Queue<string>();
    private bool queueRunning;

    public int PendingActions => commandQueue.Count;
    public bool IsSending => queueRunning;

    /// <summary>Enqueue one predefined ESP-HI movement.</summary>
    public void PlayAction(TandusAction action)
    {
        if (commandQueue.Count >= maxQueueLength)
        {
            Debug.LogWarning($"Tandus movement queue full. Dropping {action}.", this);
            return;
        }

        commandQueue.Enqueue($"{{\"action\":\"{(int)action}\"}}");
        Debug.Log($"Tandus movement queued: {action} (API action {(int)action}).", this);

        if (!queueRunning)
            StartCoroutine(ProcessQueue());
    }

    /// <summary>Send a basic movement using a strongly typed direction.</summary>
    public void MoveDirection(TandusDirection direction)
    {
        switch (direction)
        {
            case TandusDirection.Forward: MoveDirection("F"); break;
            case TandusDirection.Backward: MoveDirection("B"); break;
            case TandusDirection.TurnLeft: MoveDirection("L"); break;
            case TandusDirection.TurnRight: MoveDirection("R"); break;
            case TandusDirection.Stop: MoveDirection("S"); break;
        }
    }

    /// <summary>Send a directional movement: F, B, L, R or S (stop).</summary>
    public void MoveDirection(string direction)
    {
        if (string.IsNullOrWhiteSpace(direction))
        {
            Debug.LogWarning("Tandus direction is empty.", this);
            return;
        }

        string normalized = direction.Trim().ToUpperInvariant();
        if (normalized != "F" && normalized != "B" && normalized != "L" &&
            normalized != "R" && normalized != "S")
        {
            Debug.LogWarning($"Unsupported Tandus direction '{direction}'. Use F/B/L/R/S.", this);
            return;
        }

        if (commandQueue.Count >= maxQueueLength)
        {
            Debug.LogWarning($"Tandus movement queue full. Dropping direction {normalized}.", this);
            return;
        }

        commandQueue.Enqueue($"{{\"move\":\"{normalized}\"}}");
        if (!queueRunning)
            StartCoroutine(ProcessQueue());
    }

    /// <summary>
    /// Performs one short directional step and explicitly sends Stop.
    /// It waits for previously queued actions, so steps never overlap presets.
    /// </summary>
    public IEnumerator MoveDirectionFor(string direction, float duration)
    {
        if (string.IsNullOrWhiteSpace(direction))
            yield break;

        string normalized = direction.Trim().ToUpperInvariant();
        if (normalized != "F" && normalized != "B" &&
            normalized != "L" && normalized != "R")
        {
            Debug.LogWarning(
                $"Unsupported timed Tandus direction '{direction}'. Use F/B/L/R.",
                this);
            yield break;
        }

        while (queueRunning || commandQueue.Count > 0)
            yield return null;

        queueRunning = true;

        string moveJson = $"{{\"move\":\"{normalized}\"}}";
        yield return PostJson("/control", moveJson);

        if (duration > 0f)
            yield return new WaitForSecondsRealtime(duration);

        yield return PostJson("/control", "{\"move\":\"S\"}");

        if (delayBetweenActions > 0f)
            yield return new WaitForSecondsRealtime(delayBetweenActions);

        queueRunning = false;

        if (commandQueue.Count > 0)
            StartCoroutine(ProcessQueue());
    }

    public IEnumerator MoveDirectionFor(TandusDirection direction, float duration)
    {
        string command;
        switch (direction)
        {
            case TandusDirection.Forward: command = "F"; break;
            case TandusDirection.Backward: command = "B"; break;
            case TandusDirection.TurnLeft: command = "L"; break;
            case TandusDirection.TurnRight: command = "R"; break;
            default: yield break;
        }

        yield return MoveDirectionFor(command, duration);
    }

    private IEnumerator ProcessQueue()
    {
        queueRunning = true;

        while (commandQueue.Count > 0)
        {
            string json = commandQueue.Dequeue();
            yield return PostJson("/control", json);

            if (delayBetweenActions > 0f)
                yield return new WaitForSecondsRealtime(delayBetweenActions);
        }

        queueRunning = false;
    }

    private IEnumerator PostJson(string endpoint, string json)
    {
        string url = deviceBaseUrl.TrimEnd('/') + endpoint;
        byte[] body = Encoding.UTF8.GetBytes(json);

        using (var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
        {
            request.uploadHandler = new UploadHandlerRaw(body);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = requestTimeoutSeconds;
            request.SetRequestHeader("Content-Type", "application/json; charset=utf-8");

            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError(
                    $"Tandus API request failed. URL={url}, HTTP={request.responseCode}, " +
                    $"Error={request.error}, Response={request.downloadHandler?.text}", this);
                yield break;
            }

            if (logSuccessfulRequests)
            {
                Debug.Log(
                    $"Tandus API OK. URL={url}, HTTP={request.responseCode}, " +
                    $"Response={request.downloadHandler?.text}", this);
            }
        }
    }

    // Test every preset from the Unity component's context menu.
    [ContextMenu("Test Movement/Preset 01 - Unidentified")]
    private void TestPreset01() => PlayAction(TandusAction.Preset01_Unidentified);

    [ContextMenu("Test Movement/Preset 02 - Bow")]
    private void TestPreset02() => PlayAction(TandusAction.Bow);

    [ContextMenu("Test Movement/Preset 03 - Unidentified")]
    private void TestPreset03() => PlayAction(TandusAction.Preset03_Unidentified);

    [ContextMenu("Test Movement/Preset 04 - Sway")]
    private void TestPreset04() => PlayAction(TandusAction.Sway);

    [ContextMenu("Test Movement/Preset 05 - Forward/Backward")]
    private void TestPreset05() => PlayAction(TandusAction.ForwardBackward);

    [ContextMenu("Test Movement/Preset 06 - Left/Right")]
    private void TestPreset06() => PlayAction(TandusAction.LeftRight);

    [ContextMenu("Test Movement/Preset 07 - Handshake")]
    private void TestPreset07() => PlayAction(TandusAction.Handshake);

    [ContextMenu("Test Movement/Preset 08 - Poke")]
    private void TestPreset08() => PlayAction(TandusAction.Poke);

    [ContextMenu("Test Movement/Preset 09 - Stretch")]
    private void TestPreset09() => PlayAction(TandusAction.Stretch);

    [ContextMenu("Test Movement/Preset 10 - Forward Jump")]
    private void TestPreset10() => PlayAction(TandusAction.ForwardJump);

    [ContextMenu("Test Movement/Preset 11 - Unidentified")]
    private void TestPreset11() => PlayAction(TandusAction.Preset11_Unidentified);

    [ContextMenu("Test Movement/Preset 12 - Tuck Legs (legacy mapping)")]
    private void TestPreset12() => PlayAction(TandusAction.TuckLegs);

    [ContextMenu("Test Movement/Direction - Forward")]
    private void TestForward() => MoveDirection(TandusDirection.Forward);

    [ContextMenu("Test Movement/Direction - Backward")]
    private void TestBackward() => MoveDirection(TandusDirection.Backward);

    [ContextMenu("Test Movement/Direction - Turn Left")]
    private void TestTurnLeft() => MoveDirection(TandusDirection.TurnLeft);

    [ContextMenu("Test Movement/Direction - Turn Right")]
    private void TestTurnRight() => MoveDirection(TandusDirection.TurnRight);

    [ContextMenu("Test Movement/Direction - Stop")]
    private void TestStop() => MoveDirection(TandusDirection.Stop);
}

}
