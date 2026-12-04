namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public class ToyBluetoothClient : MonoBehaviour
{
    public static ToyBluetoothClient Instance { get; private set; }

    [Header("Bridge Connection")]
    [SerializeField] private string host = "127.0.0.1";
    [SerializeField] private int port = 8765;
    [SerializeField] private bool connectOnStart = true;

    [Header("Automatic BLE Recovery")]
    [SerializeField] private bool autoReconnect = true;
    [SerializeField, Min(1)] private int inPlaceBleReconnectAttempts = 2;
    [SerializeField, Min(1f)] private float reconnectWaitForToySeconds = 5f;
    [SerializeField, Min(0.5f)] private float reconnectInitialDelaySeconds = 1f;
    [SerializeField, Min(1f)] private float reconnectMaxDelaySeconds = 8f;
    [SerializeField, Min(500)] private int reconnectSendLockTimeoutMs = 2000;

    private TcpClient client;
    private NetworkStream networkStream;
    private StreamReader reader;
    private StreamWriter writer;

    private readonly ConcurrentQueue<string> incoming =
        new ConcurrentQueue<string>();

    private readonly SemaphoreSlim sendLock =
        new SemaphoreSlim(1, 1);

    private readonly object pendingAckLock = new object();
    private readonly Dictionary<string, Queue<TaskCompletionSource<bool>>> pendingSendAcks =
        new Dictionary<string, Queue<TaskCompletionSource<bool>>>();

    private CancellationTokenSource cancellation;

    private volatile bool bridgeConnected;
    private volatile bool toyConnected;
    private volatile bool isClosing;
    private volatile bool applicationQuitting;

    private readonly SemaphoreSlim connectionLock = new SemaphoreSlim(1, 1);
    private bool reconnectLoopRunning;

    public bool IsBridgeConnected => bridgeConnected;
    public bool IsToyConnected => toyConnected;

    public event Action<bool> OnToyConnectionChanged;
    public event Action<string> OnMessageReceived;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private async void Start()
    {
        if (connectOnStart)
            await ConnectBridgeAsync();
    }

    public async Task ConnectBridgeAsync()
    {
        if (bridgeConnected && toyConnected)
            return;

        // The recovery loop already owns connection attempts. Do not start a
        // second CONNECT sequence when F1 is pressed during automatic recovery.
        if (reconnectLoopRunning)
            return;

        await connectionLock.WaitAsync();
        bool connected = false;
        try
        {
            if (bridgeConnected)
            {
                // The local TCP bridge is alive, but the micro:bit may not be.
                connected = await SendRawCommandWithResultAsync("CONNECT", reconnectSendLockTimeoutMs);
            }
            else
            {
                connected = await OpenBridgeSessionAsync();
            }
        }
        finally
        {
            connectionLock.Release();
        }

        if (!connected && autoReconnect && !applicationQuitting)
        {
            StartAutomaticReconnect(forceTcpReconnect: !bridgeConnected);
        }
        else if (connected && !toyConnected && autoReconnect && !applicationQuitting)
        {
            // Give the first CONNECT command time to produce CONNECTED before
            // asking the bridge to reconnect again.
            bool ready = await WaitForToyReadyAsync(Mathf.Max(1f, reconnectWaitForToySeconds));
            if (!ready && !applicationQuitting)
                StartAutomaticReconnect(forceTcpReconnect: false);
        }
    }

    private async Task<bool> OpenBridgeSessionAsync()
    {
        try
        {
            DisposeConnectionResources(notifyDisconnected: false);
            isClosing = false;

            cancellation = new CancellationTokenSource();
            client = new TcpClient();
            await client.ConnectAsync(host, port);

            networkStream = client.GetStream();

            reader = new StreamReader(
                networkStream,
                Encoding.UTF8,
                false,
                1024,
                true
            );

            writer = new StreamWriter(
                networkStream,
                new UTF8Encoding(false),
                1024,
                true
            )
            {
                AutoFlush = true
            };

            Task<string> readyTask = reader.ReadLineAsync();
            Task readyTimeout = Task.Delay(5000);
            if (await Task.WhenAny(readyTask, readyTimeout) != readyTask)
                throw new TimeoutException("Bridge READY handshake timed out.");

            string ready = await readyTask;
            if (ready != "READY")
                throw new Exception("Unexpected Bridge response: " + (ready ?? "<connection closed>"));

            bridgeConnected = true;
            Debug.Log("[TOY BLE] Bridge connected.");

            _ = ReadResponsesAsync(reader, cancellation.Token);

            // CONNECT is the bridge's existing command for connecting/reconnecting
            // the micro:bit. The CONNECTED response updates toyConnected in Update().
            bool connectWritten = await SendRawCommandWithResultAsync(
                "CONNECT",
                reconnectSendLockTimeoutMs);

            if (!connectWritten)
                Debug.LogWarning("[TOY BLE] CONNECT could not be written to the bridge.");

            return connectWritten;
        }
        catch (Exception ex)
        {
            Debug.LogError("[TOY BLE] Bridge connection error: " + ex.Message);
            DisposeConnectionResources(notifyDisconnected: false);
            return false;
        }
    }

    private async Task ReadResponsesAsync(StreamReader activeReader, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested &&
                   bridgeConnected && activeReader != null)
            {
                string line = await activeReader.ReadLineAsync();

                if (line == null)
                    break;

                incoming.Enqueue(line);
            }
        }
        catch (ObjectDisposedException)
        {
            // Expected when the connection is being closed.
        }
        catch (IOException ex)
        {
            if (!token.IsCancellationRequested)
                incoming.Enqueue("ERROR " + ex.Message);
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
                incoming.Enqueue("ERROR " + ex.Message);
        }
        finally
        {
            if (!token.IsCancellationRequested && !isClosing)
                incoming.Enqueue("BRIDGE_DISCONNECTED");
        }
    }

    /// <summary>
    /// Backwards-compatible send API for existing callers that do not need
    /// to know whether the command reached the bridge.
    /// </summary>
    public async Task SendCommandAsync(string command)
    {
        await SendCommandWithResultAsync(command);
    }

    /// <summary>
    /// Sends a command and reports whether it was written to the TCP bridge.
    /// A bounded semaphore wait prevents a congested writer from holding callers
    /// indefinitely. This confirms delivery to the bridge, not execution by the Toy.
    /// </summary>
    public async Task<bool> SendCommandWithResultAsync(string command, int lockTimeoutMs = 2000)
    {
        if (string.IsNullOrWhiteSpace(command))
            return false;

        if (!bridgeConnected || !toyConnected)
        {
            Debug.LogWarning("[TOY BLE] SEND FAILED (not connected): " + command);
            return false;
        }

        return await SendRawCommandWithResultAsync(command, lockTimeoutMs);
    }

    /// <summary>
    /// Sends a command and waits for the bridge's explicit "SENT <command>"
    /// acknowledgement. This means the bridge has processed the TCP line and
    /// written the command to its serial side; it does not mean the movement
    /// itself has completed.
    /// </summary>
    public async Task<bool> SendCommandAndWaitForBridgeAckAsync(
        string command,
        int lockTimeoutMs = 2000,
        int acknowledgementTimeoutMs = 4000)
    {
        if (string.IsNullOrWhiteSpace(command) || !bridgeConnected || !toyConnected)
        {
            Debug.LogWarning("[TOY BLE] ACK SEND FAILED (not connected): " + command);
            return false;
        }

        var acknowledgement = new TaskCompletionSource<bool>();
        lock (pendingAckLock)
        {
            if (!pendingSendAcks.TryGetValue(command, out Queue<TaskCompletionSource<bool>> queue))
            {
                queue = new Queue<TaskCompletionSource<bool>>();
                pendingSendAcks.Add(command, queue);
            }
            queue.Enqueue(acknowledgement);
        }

        bool written = await SendRawCommandWithResultAsync(command, lockTimeoutMs);
        if (!written)
        {
            RemovePendingAcknowledgement(command, acknowledgement);
            return false;
        }

        Task timeoutTask = Task.Delay(Mathf.Max(250, acknowledgementTimeoutMs));
        Task completedTask = await Task.WhenAny(acknowledgement.Task, timeoutTask);
        if (completedTask != acknowledgement.Task)
        {
            RemovePendingAcknowledgement(command, acknowledgement);
            Debug.LogWarning("[TOY BLE] BRIDGE ACK TIMEOUT: SENT " + command);
            return false;
        }

        return await acknowledgement.Task;
    }

    private void TryResolvePendingAcknowledgement(string message)
    {
        const string prefix = "SENT ";
        if (string.IsNullOrEmpty(message) || !message.StartsWith(prefix, StringComparison.Ordinal))
            return;

        string command = message.Substring(prefix.Length).Trim();
        TaskCompletionSource<bool> acknowledgement = null;

        lock (pendingAckLock)
        {
            if (pendingSendAcks.TryGetValue(command, out Queue<TaskCompletionSource<bool>> queue) &&
                queue.Count > 0)
            {
                acknowledgement = queue.Dequeue();
                if (queue.Count == 0)
                    pendingSendAcks.Remove(command);
            }
        }

        acknowledgement?.TrySetResult(true);
    }

    private void RemovePendingAcknowledgement(
        string command,
        TaskCompletionSource<bool> target)
    {
        lock (pendingAckLock)
        {
            if (!pendingSendAcks.TryGetValue(command, out Queue<TaskCompletionSource<bool>> queue))
                return;

            int count = queue.Count;
            for (int i = 0; i < count; i++)
            {
                TaskCompletionSource<bool> item = queue.Dequeue();
                if (!ReferenceEquals(item, target))
                    queue.Enqueue(item);
            }

            if (queue.Count == 0)
                pendingSendAcks.Remove(command);
        }
    }

    private void ResolveAllPendingAcknowledgements(bool result)
    {
        List<TaskCompletionSource<bool>> waiting = new List<TaskCompletionSource<bool>>();
        lock (pendingAckLock)
        {
            foreach (Queue<TaskCompletionSource<bool>> queue in pendingSendAcks.Values)
            {
                while (queue.Count > 0)
                    waiting.Add(queue.Dequeue());
            }
            pendingSendAcks.Clear();
        }

        foreach (TaskCompletionSource<bool> acknowledgement in waiting)
            acknowledgement.TrySetResult(result);
    }

    private async Task SendRawCommandAsync(string command)
    {
        await SendRawCommandWithResultAsync(command, 5000);
    }

    private async Task<bool> SendRawCommandWithResultAsync(string command, int lockTimeoutMs)
    {
        if (string.IsNullOrWhiteSpace(command) || !bridgeConnected || writer == null)
        {
            Debug.LogWarning("[TOY BLE] SEND FAILED (bridge unavailable): " + command);
            return false;
        }

        bool lockAcquired = false;
        try
        {
            lockAcquired = await sendLock.WaitAsync(Mathf.Max(100, lockTimeoutMs));
            if (!lockAcquired)
            {
                Debug.LogWarning("[TOY BLE] SEND FAILED (writer busy timeout): " + command);
                return false;
            }

            StreamWriter activeWriter = writer;
            if (!bridgeConnected || activeWriter == null)
            {
                Debug.LogWarning("[TOY BLE] SEND FAILED (connection closed before write): " + command);
                return false;
            }

            Debug.Log("[TOY BLE] SENDING: " + command);
            await activeWriter.WriteLineAsync(command);
            Debug.Log("[TOY BLE] SENT: " + command);
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError("[TOY BLE] SEND FAILED for " + command + ": " + ex.Message);
            incoming.Enqueue("ERROR TCP WRITE " + command + " | " + ex.Message);
            return false;
        }
        finally
        {
            if (lockAcquired)
                sendLock.Release();
        }
    }

    // Movement / expression commands

    public void LookAtTandus() => _ = SendCommandAsync("LOOK_TANDUS");
    public void LookAtAudience() => _ = SendCommandAsync("LOOK_AUDIENCE");
    public void Happy() => _ = SendCommandAsync("HAPPY");
    public void Sad() => _ = SendCommandAsync("SAD");
    public void Surprised() => _ = SendCommandAsync("SURPRISED");
    public void Thinking() => _ = SendCommandAsync("THINKING");
    public void Love() => _ = SendCommandAsync("LOVE");
    public void Celebrate() => _ = SendCommandAsync("CELEBRATE");
    public void Idle() => _ = SendCommandAsync("IDLE");

    [ContextMenu("Toy / Ping")]
    public void TestPing() => _ = SendCommandAsync("PING");

    private void Update()
    {
        while (incoming.TryDequeue(out string message))
        {
            TryResolvePendingAcknowledgement(message);
            Debug.Log("[TOY BLE] RECEIVED: " + message);

            if (message.StartsWith("CONNECTED ", StringComparison.Ordinal))
            {
                bool wasConnected = toyConnected;
                toyConnected = true;

                if (!wasConnected)
                {
                    Debug.Log("[TOY BLE] TOY READY.");
                    OnToyConnectionChanged?.Invoke(true);
                }
            }
            else if (message == "DISCONNECTED")
            {
                HandleToyDisconnected("Bridge reported BLE device disconnected.");
                if (autoReconnect && !applicationQuitting)
                    StartAutomaticReconnect(forceTcpReconnect: false);
            }
            else if (message == "BRIDGE_DISCONNECTED")
            {
                HandleBridgeDisconnected("TCP bridge connection closed.");
                if (autoReconnect && !applicationQuitting)
                    StartAutomaticReconnect(forceTcpReconnect: true);
            }
            else if (IsBleWriteError(message))
            {
                HandleToyDisconnected("BLE write failed; automatic BLE recovery started.");
                if (autoReconnect && !applicationQuitting)
                    StartAutomaticReconnect(forceTcpReconnect: false);
            }
            else if (IsTcpTransportError(message))
            {
                HandleBridgeDisconnected("TCP transport write failed.");
                if (autoReconnect && !applicationQuitting)
                    StartAutomaticReconnect(forceTcpReconnect: true);
            }
            else if (message.StartsWith("ERROR", StringComparison.Ordinal))
            {
                Debug.LogError("[TOY BLE] " + message);
            }

            OnMessageReceived?.Invoke(message);
        }
    }

    private static bool IsBleWriteError(string message)
    {
        if (string.IsNullOrEmpty(message))
            return false;

        return message.IndexOf("BLE write", StringComparison.OrdinalIgnoreCase) >= 0 ||
               message.IndexOf("GATT", StringComparison.OrdinalIgnoreCase) >= 0 ||
               message.IndexOf("Not connected; send CONNECT first", StringComparison.OrdinalIgnoreCase) >= 0 ||
               message.IndexOf("Bluetooth UART service not found", StringComparison.OrdinalIgnoreCase) >= 0 ||
               message.IndexOf("UART service not found", StringComparison.OrdinalIgnoreCase) >= 0 ||
               (message.IndexOf("BLE", StringComparison.OrdinalIgnoreCase) >= 0 &&
                message.IndexOf("Unreachable", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static bool IsTcpTransportError(string message)
    {
        if (string.IsNullOrEmpty(message))
            return false;

        return message.StartsWith("ERROR TCP WRITE", StringComparison.Ordinal) ||
               message.StartsWith("ERROR SEND ", StringComparison.Ordinal) ||
               message.IndexOf("BRIDGE_DISCONNECTED", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void HandleToyDisconnected(string reason)
    {
        bool wasConnected = toyConnected;
        toyConnected = false;

        // Any command awaiting a bridge acknowledgement belongs to the old BLE
        // session. Resolve it immediately instead of making the movement queue wait.
        ResolveAllPendingAcknowledgements(false);

        if (wasConnected)
            OnToyConnectionChanged?.Invoke(false);

        Debug.LogWarning("[TOY BLE] " + reason);
    }

    private void HandleBridgeDisconnected(string reason)
    {
        bool wasReady = bridgeConnected || toyConnected;
        bridgeConnected = false;
        toyConnected = false;
        ResolveAllPendingAcknowledgements(false);

        if (wasReady)
            OnToyConnectionChanged?.Invoke(false);

        Debug.LogWarning("[TOY BLE] " + reason);
        DisposeConnectionResources(notifyDisconnected: false);
    }

    private void StartAutomaticReconnect(bool forceTcpReconnect)
    {
        if (!autoReconnect || applicationQuitting)
            return;

        if (reconnectLoopRunning)
            return;

        reconnectLoopRunning = true;
        _ = AutomaticReconnectLoopAsync(forceTcpReconnect);
    }

    private async Task AutomaticReconnectLoopAsync(bool forceTcpReconnect)
    {
        int attempt = 0;
        float delaySeconds = Mathf.Max(0.5f, reconnectInitialDelaySeconds);

        try
        {
            while (!applicationQuitting && autoReconnect && !toyConnected)
            {
                attempt++;
                bool requireTcpReconnect = forceTcpReconnect || !bridgeConnected ||
                                           attempt > Mathf.Max(0, inPlaceBleReconnectAttempts);
                forceTcpReconnect = false;

                try
                {
                    if (requireTcpReconnect)
                    {
                        Debug.LogWarning("[TOY BLE] Reconnect attempt " + attempt +
                                         ": rebuilding local bridge connection.");

                        await connectionLock.WaitAsync();
                        try
                        {
                            if (!toyConnected)
                                await OpenBridgeSessionAsync();
                        }
                        finally
                        {
                            connectionLock.Release();
                        }
                    }
                    else
                    {
                        Debug.LogWarning("[TOY BLE] Reconnect attempt " + attempt +
                                         ": asking the existing bridge to reconnect the micro:bit.");

                        if (bridgeConnected)
                        {
                            bool written = await SendRawCommandWithResultAsync(
                                "CONNECT",
                                reconnectSendLockTimeoutMs);

                            if (!written)
                                forceTcpReconnect = true;
                        }
                        else
                        {
                            forceTcpReconnect = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[TOY BLE] Reconnect attempt " + attempt +
                                     " failed: " + ex.Message);
                    forceTcpReconnect = true;
                }

                if (await WaitForToyReadyAsync(Mathf.Max(1f, reconnectWaitForToySeconds)))
                {
                    Debug.Log("[TOY BLE] Automatic reconnection completed. Toy is ready again.");
                    return;
                }

                delaySeconds = Mathf.Min(
                    Mathf.Max(delaySeconds * 1.7f, reconnectInitialDelaySeconds),
                    Mathf.Max(reconnectInitialDelaySeconds, reconnectMaxDelaySeconds));

                await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
            }
        }
        finally
        {
            reconnectLoopRunning = false;
        }
    }

    private async Task<bool> WaitForToyReadyAsync(float timeoutSeconds)
    {
        float elapsed = 0f;
        while (!applicationQuitting && elapsed < timeoutSeconds)
        {
            if (toyConnected && bridgeConnected)
                return true;

            await Task.Delay(200);
            elapsed += 0.2f;
        }

        return toyConnected && bridgeConnected;
    }

    private void DisposeConnectionResources(bool notifyDisconnected)
    {
        bool wasReady = bridgeConnected || toyConnected;

        isClosing = true;
        bridgeConnected = false;
        toyConnected = false;
        ResolveAllPendingAcknowledgements(false);

        try { cancellation?.Cancel(); } catch { }
        try { reader?.Dispose(); } catch { }
        try { writer?.Dispose(); } catch { }
        try { networkStream?.Dispose(); } catch { }
        try { client?.Close(); } catch { }

        reader = null;
        writer = null;
        networkStream = null;
        client = null;

        if (notifyDisconnected && wasReady)
            OnToyConnectionChanged?.Invoke(false);
    }

    private void CloseConnection()
    {
        DisposeConnectionResources(notifyDisconnected: true);
    }

    private void OnDestroy()
    {
        applicationQuitting = true;

        if (Instance == this)
            Instance = null;

        CloseConnection();
        cancellation?.Dispose();
        cancellation = null;
    }

    private void OnApplicationQuit()
    {
        applicationQuitting = true;
        CloseConnection();
    }
}

}
