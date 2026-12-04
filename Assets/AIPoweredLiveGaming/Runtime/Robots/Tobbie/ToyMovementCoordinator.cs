namespace AIPoweredLiveGaming
{
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Routes game/show events to the Tobbie-II firmware.
/// Physical movements are serialized: Unity sends the next movement only after
/// the firmware reports LOOK_DONE or MOVEMENT_DONE.
/// </summary>
public class ToyMovementCoordinator : MonoBehaviour
{
    public static ToyMovementCoordinator Instance { get; private set; }

    public bool IsManualControlActive => manualControlActive;
    public bool IsManualControlPending => manualModePending || manualExitPending;
    public event Action<bool> OnManualControlStateChanged;

    [SerializeField] private bool logCommands = true;

    private ToyBluetoothClient toy;
    private struct MovementRequest
    {
        public string Command;
        public Action OnCompleted;
        public int SendAttempts;

        public MovementRequest(string command, Action onCompleted, int sendAttempts = 0)
        {
            Command = command;
            OnCompleted = onCompleted;
            SendAttempts = sendAttempts;
        }
    }

    private readonly Queue<MovementRequest> movementQueue = new Queue<MovementRequest>();

    private bool commandInFlight;
    private bool commandSendPending;
    private string activeMovementCommand;
    private Action activeMovementCompleted;
    private int activeMovementSendAttempts;
    private int activeMovementGeneration;
    private float movementCompletionDeadline;
    private bool facingTandus;

    [Header("Movement Queue Recovery")]
    [SerializeField] private int maxMovementSendAttempts = 3;
    [SerializeField] private int movementSendLockTimeoutMs = 2000;
    [SerializeField] private float movementRetryDelaySeconds = 0.4f;
    [SerializeField] private float movementCompletionTimeoutSeconds = 10f;
    private bool homeHeadingReady;
    private bool homeCaptureRequested;
    private float homeCaptureResponseDeadline;

    private bool manualControlActive;
    private bool manualModePending;
    private bool manualModeRequestStarted;
    private bool manualExitPending;
    private string manualControlMode;
    private string lastManualAction;
    private float manualModeResponseDeadline;
    private float manualExitDeadline;
    private float manualReconnectWaitDeadline;
    private float manualLastKeepAliveTime;

    [Header("Manual Control Safety")]
    [SerializeField] private float manualModeResponseTimeoutSeconds = 3f;
    [SerializeField] private float manualExitTimeoutSeconds = 2.8f;
    [SerializeField] private float manualHeartbeatTimeoutSeconds = 5f;
    [SerializeField] private float manualReconnectWaitTimeoutSeconds = 30f;

    private const string HomeCapturedPrefix = "HOME_HEADING_CAPTURED:";
    private const string LookDonePrefix = "LOOK_DONE:";
    private const string MovementDonePrefix = "MOVEMENT_DONE:";
    private const int MaxQueuedMovements = 16;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("[TOY MOVEMENT] Duplicate coordinator destroyed.");
            Destroy(this);
            return;
        }

        Instance = this;
        ResolveToy();
    }

    private void Start()
    {
        ResolveToy();

        if (toy == null)
        {
            Debug.LogWarning("[TOY MOVEMENT] ToyBluetoothClient not found.");
            return;
        }

        toy.OnToyConnectionChanged += HandleToyConnectionChanged;
        toy.OnMessageReceived += HandleToyMessage;

        Debug.Log("[TOY MOVEMENT] Coordinator v9.8 queued F1 priority + BLE recovery synchronization ready.");

        // Handle BLE connections established before this component subscribed.
        if (toy.IsBridgeConnected && toy.IsToyConnected)
            BeginAutomaticHomeCapture();
    }

    private void Update()
    {
        // A firmware completion event is the normal way to release the queue.
        // This watchdog is only a fallback for a lost LOOK_DONE/MOVEMENT_DONE.
        float now = Time.realtimeSinceStartup;

        // Do not let a stale keyboard/manual session suppress game movements forever.
        if (manualModePending && manualReconnectWaitDeadline > 0f &&
            now >= manualReconnectWaitDeadline && !manualModeRequestStarted)
        {
            Debug.LogWarning("[TOY MANUAL] Reconnection wait expired. F1 request cleared; game control remains available.");
            ClearManualControlState();
            TrySendNextMovement();
        }

        if (manualModePending && manualModeResponseDeadline > 0f && now >= manualModeResponseDeadline)
        {
            Debug.LogWarning("[TOY MANUAL] MANUAL_READY timed out. Manual mode was not confirmed; unlocking game control.");
            ClearManualControlState();
            TrySendNextMovement();
        }

        if (manualControlActive && !manualExitPending && manualLastKeepAliveTime > 0f &&
            now - manualLastKeepAliveTime >= Mathf.Max(0.8f, manualHeartbeatTimeoutSeconds))
        {
            Debug.LogWarning("[TOY MANUAL] Keyboard heartbeat expired. Sending a safe manual exit.");
            ExitManualControl();
        }

        if (manualExitPending && manualExitDeadline > 0f && now >= manualExitDeadline)
        {
            Debug.LogWarning("[TOY MANUAL] MANUAL_DONE was not received after exit. Firmware watchdog should have stopped manual motors; unlocking game queue.");
            ClearManualControlState();
            TrySendNextMovement();
        }

        if (commandInFlight && !commandSendPending && movementCompletionDeadline > 0f &&
            now >= movementCompletionDeadline)
        {
            HandleMovementCompletionTimeout();
        }

        if (homeCaptureRequested && homeCaptureResponseDeadline > 0f &&
            now >= homeCaptureResponseDeadline)
        {
            homeCaptureRequested = false;
            homeCaptureResponseDeadline = 0f;
            Debug.LogWarning("[TOY MOVEMENT] SET_HOME timed out without HOME_HEADING_CAPTURED; retrying.");
            CancelInvoke(nameof(RetryHomeCapture));
            Invoke(nameof(RetryHomeCapture), 1f);
        }
    }

    private void ResolveToy()
    {
        if (toy == null)
        {
            toy = ToyBluetoothClient.Instance;
            if (toy == null)
                toy = FindObjectOfType<ToyBluetoothClient>();
        }
    }

    private bool CanConnect()
    {
        ResolveToy();

        if (toy == null || !toy.IsBridgeConnected || !toy.IsToyConnected)
        {
            if (logCommands)
                Debug.LogWarning("[TOY MOVEMENT] Command unavailable: Toy not connected.");
            return false;
        }

        return true;
    }

    private void HandleToyConnectionChanged(bool connected)
    {
        if (!connected)
        {
            homeHeadingReady = false;
            homeCaptureRequested = false;
            homeCaptureResponseDeadline = 0f;
            facingTandus = false;
            commandInFlight = false;
            commandSendPending = false;
            activeMovementCommand = null;
            activeMovementCompleted = null;
            activeMovementSendAttempts = 0;
            movementCompletionDeadline = 0f;
            activeMovementGeneration++;
            movementQueue.Clear();
            ClearManualControlState();
            CancelInvoke(nameof(RetryHomeCapture));
            CancelInvoke(nameof(RetryMovementQueue));

            if (logCommands)
                Debug.LogWarning("[TOY MOVEMENT] Toy disconnected. Movement queue cleared; home reference invalidated.");
            return;
        }

        BeginAutomaticHomeCapture();
    }

    private void BeginAutomaticHomeCapture()
    {
        if (homeHeadingReady || homeCaptureRequested || !CanConnect())
            return;

        homeCaptureRequested = true;
        homeCaptureResponseDeadline = 0f;
        facingTandus = false;

        if (logCommands)
            Debug.Log("[TOY MOVEMENT] Capturing audience/home heading automatically...");

        _ = SendHomeCaptureAsync();
    }

    private async Task SendHomeCaptureAsync()
    {
        bool sent = false;
        try
        {
            ResolveToy();
            if (toy != null)
                sent = await toy.SendCommandAndWaitForBridgeAckAsync("SET_HOME", movementSendLockTimeoutMs, 4000);
        }
        catch (Exception ex)
        {
            Debug.LogError("[TOY MOVEMENT] SET_HOME send exception: " + ex.Message);
        }

        if (this == null || !homeCaptureRequested)
            return;

        if (!sent)
        {
            homeCaptureRequested = false;
            homeCaptureResponseDeadline = 0f;
            Debug.LogWarning("[TOY MOVEMENT] SET_HOME was not written to the bridge; retrying.");
            CancelInvoke(nameof(RetryHomeCapture));
            Invoke(nameof(RetryHomeCapture), Mathf.Max(0.2f, movementRetryDelaySeconds));
            return;
        }

        homeCaptureResponseDeadline = Time.realtimeSinceStartup + 7f;
        if (logCommands)
            Debug.Log("[TOY MOVEMENT] SET_HOME bridge ACK received; waiting for HOME_HEADING_CAPTURED.");
    }

    private void HandleToyMessage(string message)
    {
        if (string.IsNullOrEmpty(message))
            return;

        if (message.StartsWith(HomeCapturedPrefix, StringComparison.Ordinal))
        {
            homeHeadingReady = true;
            homeCaptureRequested = false;
            homeCaptureResponseDeadline = 0f;
            CancelInvoke(nameof(RetryHomeCapture));
            facingTandus = false;

            if (logCommands)
                Debug.Log("[TOY MOVEMENT] Home heading confirmed: " +
                          message.Substring(HomeCapturedPrefix.Length) +
                          " degrees. Movement queue released.");

            TrySendNextMovement();
            return;
        }

        if (message == "BUSY" && homeCaptureRequested)
        {
            homeCaptureRequested = false;
            homeCaptureResponseDeadline = 0f;
            if (logCommands)
                Debug.LogWarning("[TOY MOVEMENT] SET_HOME returned BUSY. Retrying shortly.");

            CancelInvoke(nameof(RetryHomeCapture));
            Invoke(nameof(RetryHomeCapture), 1.0f);
            return;
        }

        if (message.StartsWith("MANUAL_READY:", StringComparison.Ordinal))
        {
            string readyMode = message.Substring("MANUAL_READY:".Length).Trim().ToUpperInvariant();
            if (manualModePending && string.Equals(readyMode, manualControlMode, StringComparison.Ordinal))
            {
                manualModePending = false;
                manualModeRequestStarted = false;
                manualControlActive = true;
                manualModeResponseDeadline = 0f;
                manualReconnectWaitDeadline = 0f;
                manualLastKeepAliveTime = Time.realtimeSinceStartup;
                NotifyManualControlStateChanged(true);
                if (logCommands)
                    Debug.Log("[TOY MANUAL] Firmware confirmed manual mode: " + readyMode);
            }
            else if (logCommands)
            {
                Debug.LogWarning("[TOY MANUAL] Ignoring unexpected MANUAL_READY: " + readyMode +
                                 " (pending=" + manualModePending + ", requested=" + manualControlMode + ").");
            }
            return;
        }

        if (message == "MANUAL_DONE")
        {
            ClearManualControlState();
            if (logCommands)
                Debug.Log("[TOY MANUAL] Manual control session ended.");
            TrySendNextMovement();
            return;
        }

        if (message == "MANUAL_WATCHDOG_STOP")
        {
            ClearManualControlState();
            if (logCommands)
                Debug.LogWarning("[TOY MANUAL] Firmware watchdog stopped motors and released manual mode.");
            TrySendNextMovement();
            return;
        }

        // Connection loss is handled by ToyBluetoothClient.OnToyConnectionChanged.
        // Do not process its mirrored text message here: a delayed DISCONNECTED
        // line could otherwise cancel a fresh F1 request made during reconnect.

        if (message.StartsWith(LookDonePrefix, StringComparison.Ordinal))
        {
            string completed = FirstTokenAfterPrefix(message, LookDonePrefix);
            if (completed == "LOOK_TANDUS")
                facingTandus = true;
            else if (completed == "LOOK_AUDIENCE")
                facingTandus = false;

            CompleteActiveMovement(completed);
            return;
        }

        if (message.StartsWith(MovementDonePrefix, StringComparison.Ordinal))
        {
            string completed = FirstTokenAfterPrefix(message, MovementDonePrefix);
            CompleteActiveMovement(completed);
            return;
        }

        if ((message == "BUSY" || message.StartsWith("BUSY:", StringComparison.Ordinal)) &&
            manualModePending && manualModeRequestStarted)
        {
            Debug.LogWarning("[TOY MANUAL] Firmware returned BUSY while entering manual mode. Manual request cancelled.");
            ClearManualControlState();
            return;
        }

        if (message == "BUSY" || message.StartsWith("BUSY:", StringComparison.Ordinal))
        {
            RetryActiveMovement(message);
        }
    }

    private static string FirstTokenAfterPrefix(string message, string prefix)
    {
        string value = message.Substring(prefix.Length);
        int separator = value.IndexOf(':');
        return separator >= 0 ? value.Substring(0, separator) : value;
    }

    private void CompleteActiveMovement(string completedCommand)
    {
        if (!commandInFlight || string.IsNullOrEmpty(activeMovementCommand))
        {
            if (logCommands)
                Debug.LogWarning("[TOY MOVEMENT] Completion without an active command: " + completedCommand);
            return;
        }

        if (!string.Equals(activeMovementCommand, completedCommand, StringComparison.Ordinal))
        {
            if (logCommands)
                Debug.LogWarning("[TOY MOVEMENT] Unexpected completion. Active=" +
                                 activeMovementCommand + " received=" + completedCommand);
            return;
        }

        if (logCommands)
            Debug.Log("[TOY MOVEMENT] COMPLETE <- " + completedCommand);

        Action completedCallback = activeMovementCompleted;
        ClearActiveMovementState();

        // Run per-movement completion work only after the firmware confirms
        // that this exact physical movement has finished.
        if (completedCallback != null)
        {
            try
            {
                completedCallback.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        TrySendNextMovement();
    }

    private void RetryActiveMovement(string response)
    {
        if (!commandInFlight || string.IsNullOrEmpty(activeMovementCommand))
            return;

        string retryCommand = activeMovementCommand;
        Action retryCallback = activeMovementCompleted;
        int retryAttempts = activeMovementSendAttempts;
        ClearActiveMovementState();

        // F1 has priority once requested. A BUSY response means this active move
        // did not start, so do not put it back ahead of the manual request.
        if (manualModePending)
        {
            if (logCommands)
                Debug.LogWarning("[TOY MANUAL] Active movement returned BUSY; handing control to the pending F1 request.");

            InvokeMovementCallback(retryCallback, retryCommand);
            TrySendNextMovement();
            return;
        }

        EnqueueAtFront(new MovementRequest(retryCommand, retryCallback, retryAttempts));

        if (logCommands)
            Debug.LogWarning("[TOY MOVEMENT] Firmware BUSY; retrying " + retryCommand + " (" + response + ").");

        CancelInvoke(nameof(RetryMovementQueue));
        Invoke(nameof(RetryMovementQueue), Mathf.Max(0.1f, movementRetryDelaySeconds));
    }

    private void RetryHomeCapture()
    {
        BeginAutomaticHomeCapture();
    }

    private void RetryMovementQueue()
    {
        TrySendNextMovement();
    }

    private void EnqueueAtFront(MovementRequest request)
    {
        var rebuilt = new Queue<MovementRequest>();
        rebuilt.Enqueue(request);
        while (movementQueue.Count > 0)
            rebuilt.Enqueue(movementQueue.Dequeue());
        while (rebuilt.Count > 0)
            movementQueue.Enqueue(rebuilt.Dequeue());
    }

    private void EnqueueMovement(string command, Action onCompleted = null)
    {
        if (manualControlActive || manualModePending || manualExitPending)
        {
            if (logCommands)
                Debug.Log("[TOY MOVEMENT] Suppressed game movement while manual control is active/requested: " + command);

            // Some result movements carry a cleanup callback (for example restoring
            // the Toy's eyes after a letter). Run cleanup if manual mode pre-empts it.
            InvokeMovementCallback(onCompleted, command);
            return;
        }

        if (movementQueue.Count >= MaxQueuedMovements)
        {
            MovementRequest dropped = movementQueue.Dequeue();
            if (logCommands)
                Debug.LogWarning("[TOY MOVEMENT] Queue full; dropping oldest pending command: " + dropped.Command);
            InvokeMovementCallback(dropped.OnCompleted, dropped.Command);
        }

        movementQueue.Enqueue(new MovementRequest(command, onCompleted));
        if (logCommands)
            Debug.Log("[TOY MOVEMENT] QUEUED -> " + command + " (pending=" + movementQueue.Count + ")");

        TrySendNextMovement();
    }

    private void TrySendNextMovement()
    {
        if (commandInFlight || commandSendPending)
            return;

        ResolveToy();
        if (toy == null || !toy.IsBridgeConnected || !toy.IsToyConnected)
            return;

        // A manual request has priority over queued live reactions. Wait for the
        // already-running physical movement to finish, then enter manual mode.
        if (manualModePending)
        {
            if (!manualModeRequestStarted && homeHeadingReady)
                BeginManualModeRequest(manualControlMode);
            return;
        }

        if (manualControlActive || manualExitPending || !homeHeadingReady || movementQueue.Count == 0)
            return;

        MovementRequest nextMovement = movementQueue.Dequeue();
        activeMovementCommand = nextMovement.Command;
        activeMovementCompleted = nextMovement.OnCompleted;
        activeMovementSendAttempts = nextMovement.SendAttempts;
        commandInFlight = true;
        commandSendPending = true;
        movementCompletionDeadline = 0f;
        int generation = ++activeMovementGeneration;

        if (logCommands)
            Debug.Log("[TOY MOVEMENT] DISPATCH -> " + activeMovementCommand +
                      " (send attempt " + (activeMovementSendAttempts + 1) + ")");

        _ = SendActiveMovementAsync(activeMovementCommand, generation);
    }

    private async Task SendActiveMovementAsync(string command, int generation)
    {
        bool sent = false;
        try
        {
            ResolveToy();
            if (toy != null)
                sent = await toy.SendCommandAndWaitForBridgeAckAsync(command, movementSendLockTimeoutMs, 4000);
        }
        catch (Exception ex)
        {
            Debug.LogError("[TOY MOVEMENT] Send exception for " + command + ": " + ex.Message);
        }

        // Ignore an old send task if the movement completed, timed out, or the
        // connection changed while the async write was pending.
        if (this == null || generation != activeMovementGeneration ||
            !commandInFlight || activeMovementCommand != command)
            return;

        commandSendPending = false;

        if (!sent)
        {
            HandleMovementSendFailure(command);
            return;
        }

        movementCompletionDeadline = Time.realtimeSinceStartup +
            Mathf.Max(3f, movementCompletionTimeoutSeconds);

        if (logCommands)
            Debug.Log("[TOY MOVEMENT] BRIDGE ACK OK -> " + command +
                      "; waiting for firmware completion (timeout=" +
                      Mathf.Max(3f, movementCompletionTimeoutSeconds).ToString("0.0") + "s).");
    }

    private void HandleMovementSendFailure(string command)
    {
        Action callback = activeMovementCompleted;
        int nextAttempt = activeMovementSendAttempts + 1;
        ClearActiveMovementState();

        if (manualModePending)
        {
            if (logCommands)
                Debug.LogWarning("[TOY MANUAL] Movement send failed while F1 was waiting; proceeding to manual mode.");

            InvokeMovementCallback(callback, command);
            TrySendNextMovement();
            return;
        }

        if (nextAttempt < Mathf.Max(1, maxMovementSendAttempts))
        {
            EnqueueAtFront(new MovementRequest(command, callback, nextAttempt));
            if (logCommands)
                Debug.LogWarning("[TOY MOVEMENT] Bridge write failed; retry " +
                                 (nextAttempt + 1) + "/" + maxMovementSendAttempts +
                                 " for " + command + ".");

            CancelInvoke(nameof(RetryMovementQueue));
            Invoke(nameof(RetryMovementQueue), Mathf.Max(0.1f, movementRetryDelaySeconds));
            return;
        }

        Debug.LogError("[TOY MOVEMENT] Dropping " + command +
                       " after " + maxMovementSendAttempts + " failed bridge writes. Queue released.");
        InvokeMovementCallback(callback, command);
        TrySendNextMovement();
    }

    private void HandleMovementCompletionTimeout()
    {
        string timedOutCommand = activeMovementCommand;
        Action callback = activeMovementCompleted;

        if (string.IsNullOrEmpty(timedOutCommand))
            return;

        if (timedOutCommand == "LOOK_TANDUS")
            facingTandus = true;
        else if (timedOutCommand == "LOOK_AUDIENCE")
            facingTandus = false;

        ClearActiveMovementState();
        Debug.LogWarning("[TOY MOVEMENT] TIMEOUT <- " + timedOutCommand +
                         ". No LOOK_DONE/MOVEMENT_DONE received; releasing the queue without replaying the movement.");

        // Keep the visor from being left on a letter if its result movement
        // never reports completion. Do not resend the physical movement here.
        InvokeMovementCallback(callback, timedOutCommand);
        TrySendNextMovement();
    }

    private void ClearActiveMovementState()
    {
        commandInFlight = false;
        commandSendPending = false;
        activeMovementCommand = null;
        activeMovementCompleted = null;
        activeMovementSendAttempts = 0;
        movementCompletionDeadline = 0f;
        activeMovementGeneration++;
    }

    private void InvokeMovementCallback(Action callback, string command)
    {
        if (callback == null)
            return;

        try
        {
            callback.Invoke();
        }
        catch (Exception ex)
        {
            Debug.LogError("[TOY MOVEMENT] Completion callback failed for " + command + ": " + ex.Message);
        }
    }

    private void SendMovement(string command, Action onCompleted = null)
    {
        if (command == "LOOK_TANDUS")
        {
            RequestFacing(true);
            return;
        }
        if (command == "LOOK_AUDIENCE")
        {
            RequestFacing(false);
            return;
        }

        EnqueueMovement(command, onCompleted);
    }

    private void RequestFacing(bool towardTandus)
    {
        string requestedCommand = towardTandus ? "LOOK_TANDUS" : "LOOK_AUDIENCE";

        // Coalesce pending facing requests; the active firmware command is never interrupted.
        RemoveQueuedFacingCommands();

        bool projectedFacing = facingTandus;
        if (commandInFlight && activeMovementCommand == "LOOK_TANDUS")
            projectedFacing = true;
        else if (commandInFlight && activeMovementCommand == "LOOK_AUDIENCE")
            projectedFacing = false;

        if (projectedFacing == towardTandus)
        {
            TrySendNextMovement();
            return;
        }

        EnqueueMovement(requestedCommand);
    }

    private void RemoveQueuedFacingCommands()
    {
        int count = movementQueue.Count;
        for (int i = 0; i < count; i++)
        {
            MovementRequest queued = movementQueue.Dequeue();
            if (queued.Command != "LOOK_TANDUS" && queued.Command != "LOOK_AUDIENCE")
                movementQueue.Enqueue(queued);
        }
    }

    // ==========================================
    // MANUAL KEYBOARD CONTROL API
    // ==========================================
    public bool SetManualControlMode(string mode)
    {
        mode = (mode ?? string.Empty).Trim().ToUpperInvariant();
        if (mode != "ROTATE" && mode != "DRIVE")
        {
            Debug.LogWarning("[TOY MANUAL] Unsupported manual mode: " + mode);
            return false;
        }

        ResolveToy();
        if (toy == null)
        {
            Debug.LogWarning("[TOY MANUAL] ToyBluetoothClient is unavailable; F1 request rejected.");
            return false;
        }

        if (manualExitPending)
        {
            Debug.LogWarning("[TOY MANUAL] Manual exit is still pending. Wait for MANUAL_DONE or the exit watchdog.");
            return false;
        }

        if (manualControlActive)
            return string.Equals(manualControlMode, mode, StringComparison.Ordinal);

        if (manualModePending)
            return string.Equals(manualControlMode, mode, StringComparison.Ordinal);

        manualControlActive = false;
        manualModePending = true;
        manualModeRequestStarted = false;
        manualExitPending = false;
        manualControlMode = mode;
        lastManualAction = null;
        manualLastKeepAliveTime = 0f;
        manualModeResponseDeadline = 0f;
        manualExitDeadline = 0f;
        bool toyReadyNow = toy.IsBridgeConnected && toy.IsToyConnected;
        manualReconnectWaitDeadline = toyReadyNow
            ? 0f
            : Time.realtimeSinceStartup + Mathf.Max(5f, manualReconnectWaitTimeoutSeconds);

        // Manual mode is user-driven and should not be rejected just because a
        // live movement is active. Let the active movement finish, then suspend
        // the automatic queue and request MANUAL_MODE.
        int dropped = DiscardQueuedMovementsForManualMode();

        if (!toyReadyNow)
        {
            Debug.LogWarning("[TOY MANUAL] F1 queued until BLE reconnects and HOME heading is restored.");
            _ = toy.ConnectBridgeAsync();
            return true;
        }

        if (commandInFlight || commandSendPending)
        {
            if (logCommands)
                Debug.Log("[TOY MANUAL] F1 queued; waiting for active movement " +
                          (activeMovementCommand ?? "<sending>") +
                          " to finish. Discarded pending automatic moves=" + dropped + ".");
        }
        else
        {
            if (logCommands)
                Debug.Log("[TOY MANUAL] F1 accepted; entering manual mode now. Discarded pending automatic moves=" + dropped + ".");
            TrySendNextMovement();
        }

        return true;
    }

    private int DiscardQueuedMovementsForManualMode()
    {
        int dropped = movementQueue.Count;
        while (movementQueue.Count > 0)
        {
            MovementRequest request = movementQueue.Dequeue();
            InvokeMovementCallback(request.OnCompleted, request.Command);
        }

        if (dropped > 0 && logCommands)
            Debug.Log("[TOY MANUAL] Cleared " + dropped + " pending automatic movements to prioritize F1.");

        return dropped;
    }

    private void BeginManualModeRequest(string mode)
    {
        if (!manualModePending || manualModeRequestStarted ||
            commandInFlight || commandSendPending ||
            string.IsNullOrEmpty(mode))
            return;

        if (!CanConnect())
        {
            ClearManualControlState();
            return;
        }

        manualModeRequestStarted = true;
        manualReconnectWaitDeadline = 0f;
        manualModeResponseDeadline = Time.realtimeSinceStartup +
            Mathf.Max(1f, manualModeResponseTimeoutSeconds);

        if (logCommands)
            Debug.Log("[TOY MANUAL] Requesting mode: " + mode + "; waiting for MANUAL_READY.");

        _ = SendManualModeRequestAsync(mode);
    }

    private async Task SendManualModeRequestAsync(string mode)
    {
        bool sent = false;
        try
        {
            if (toy != null)
                sent = await toy.SendCommandAndWaitForBridgeAckAsync(
                    "MANUAL_MODE:" + mode, movementSendLockTimeoutMs, 2500);
        }
        catch (Exception ex)
        {
            Debug.LogError("[TOY MANUAL] Manual mode send failed: " + ex.Message);
        }

        if (this == null || !manualModePending || manualControlMode != mode)
            return;

        if (!sent)
        {
            Debug.LogWarning("[TOY MANUAL] MANUAL_MODE was not acknowledged by the bridge.");
            ClearManualControlState();
            TrySendNextMovement();
        }
    }

    public void SendManualAction(string action)
    {
        if (!manualControlActive || manualExitPending || !CanConnect()) return;
        action = (action ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(action)) return;
        if (lastManualAction == action) return;

        lastManualAction = action;
        _ = toy.SendCommandAsync("MANUAL:" + action);
        if (logCommands && action != "KEEPALIVE")
            Debug.Log("[TOY MANUAL] " + action);
    }

    public void SendManualKeepAlive()
    {
        if (!manualControlActive || manualExitPending || !CanConnect()) return;
        manualLastKeepAliveTime = Time.realtimeSinceStartup;
        _ = toy.SendCommandAsync("MANUAL:KEEPALIVE");
    }

    public void ExitManualControl()
    {
        if (manualExitPending)
            return;

        if (manualModePending && !manualModeRequestStarted && !manualControlActive)
        {
            if (logCommands)
                Debug.Log("[TOY MANUAL] Pending F1 request cancelled before MANUAL_MODE was sent.");
            ClearManualControlState();
            TrySendNextMovement();
            return;
        }

        if (!manualControlActive && !manualModePending)
            return;

        if (!CanConnect())
        {
            ClearManualControlState();
            TrySendNextMovement();
            return;
        }

        // Stop sending joystick/keepalive updates immediately. Send STOP then EXIT
        // in order; the firmware watchdog is the final safety net if the reply is lost.
        manualModePending = false;
        manualModeRequestStarted = false;
        manualExitPending = true;
        manualModeResponseDeadline = 0f;
        manualExitDeadline = Time.realtimeSinceStartup + Mathf.Max(1.5f, manualExitTimeoutSeconds);
        lastManualAction = null;
        manualLastKeepAliveTime = 0f;

        if (logCommands)
            Debug.Log("[TOY MANUAL] Exit requested; sending STOP + MANUAL_EXIT and waiting for firmware confirmation.");

        _ = SendManualExitSequenceAsync();
    }

    private async Task SendManualExitSequenceAsync()
    {
        try
        {
            if (toy == null) ResolveToy();
            if (toy == null) return;

            bool stopSent = await toy.SendCommandAndWaitForBridgeAckAsync(
                "MANUAL:STOP", movementSendLockTimeoutMs, 2000);
            if (!stopSent)
                Debug.LogWarning("[TOY MANUAL] STOP bridge acknowledgement missing during exit.");

            bool exitSent = await toy.SendCommandAndWaitForBridgeAckAsync(
                "MANUAL_EXIT", movementSendLockTimeoutMs, 2000);
            if (!exitSent)
                Debug.LogWarning("[TOY MANUAL] MANUAL_EXIT bridge acknowledgement missing; waiting for firmware watchdog.");
        }
        catch (Exception ex)
        {
            Debug.LogError("[TOY MANUAL] Exit sequence failed: " + ex.Message);
        }
    }

    private void ClearManualControlState()
    {
        bool wasActiveOrPending = manualControlActive || manualModePending || manualExitPending;
        manualControlActive = false;
        manualModePending = false;
        manualModeRequestStarted = false;
        manualExitPending = false;
        manualControlMode = null;
        lastManualAction = null;
        manualModeResponseDeadline = 0f;
        manualExitDeadline = 0f;
        manualReconnectWaitDeadline = 0f;
        manualLastKeepAliveTime = 0f;

        if (wasActiveOrPending)
            NotifyManualControlStateChanged(false);
    }

    private void NotifyManualControlStateChanged(bool active)
    {
        try
        {
            OnManualControlStateChanged?.Invoke(active);
        }
        catch (Exception ex)
        {
            Debug.LogError("[TOY MANUAL] State-change listener failed: " + ex.Message);
        }
    }

    public void OnNewRound() => RequestFacing(false);

    /// <summary>
    /// One short ATTENTION gesture when Toy's real audio playback begins.
    /// Firmware v9.7 implements this as a brief right-left turn.
    /// </summary>
    public void OnToySpeechStarted()
    {
        if (manualControlActive)
        {
            if (logCommands)
                Debug.Log("[TOY MOVEMENT] Speech gesture skipped while manual control is active.");
            return;
        }

        SendMovement("ATTENTION");
    }

    public void CalibrateCompass()
    {
        if (!CanConnect()) return;
        if (commandInFlight || movementQueue.Count > 0)
        {
            if (logCommands)
                Debug.LogWarning("[TOY MOVEMENT] Calibration blocked while movements are pending.");
            return;
        }

        if (logCommands) Debug.Log("[TOY MOVEMENT] SEND -> CALIBRATE_COMPASS");
        _ = toy.SendCommandAsync("CALIBRATE_COMPASS");
    }

    public void SetHomeHeading()
    {
        if (!CanConnect()) return;

        homeHeadingReady = false;
        homeCaptureRequested = true;
        homeCaptureResponseDeadline = 0f;
        facingTandus = false;

        if (logCommands) Debug.Log("[TOY MOVEMENT] SEND -> SET_HOME");
        _ = SendHomeCaptureAsync();
    }

    public void RestoreHomeHeading() => SendMovement("RESTORE_HOME");

    public void ReadHeading()
    {
        if (!CanConnect()) return;
        if (commandInFlight || movementQueue.Count > 0)
        {
            if (logCommands)
                Debug.LogWarning("[TOY MOVEMENT] READ_HEADING blocked while movements are pending.");
            return;
        }

        if (logCommands) Debug.Log("[TOY MOVEMENT] SEND -> READ_HEADING");
        _ = toy.SendCommandAsync("READ_HEADING");
    }

    public void OnLetterReceived() => SendMovement("ATTENTION");

    // Use the firmware's built-in two-beat DANCE as one continuous movement.
    // SHAKE_HEAD is also a single firmware command that performs two head shakes.
    // The visor letter remains visible until the complete movement is confirmed.
    public void OnCorrectLetter() => EnqueueMovement("DANCE", RestoreToyFace);
    public void OnWrongLetter() => EnqueueMovement("SHAKE_HEAD", RestoreToyFace);

    private void RestoreToyFace()
    {
        if (!CanConnect()) return;

        if (logCommands)
            Debug.Log("[TOY DISPLAY] Letter result movement finished; restoring Toy face.");

        _ = toy.SendCommandAsync("EYES");
    }
    public void OnCorrectWord() => SendMovement("WIN_MOVE");
    public void OnWrongWord() => SendMovement("STEP_BACKWARD");
    public void OnVictory() => SendMovement("WIN_MOVE");
    public void OnDefeat() => SendMovement("LOSE_MOVE");
    public void OnGift() => SendMovement("GIFT_MOVE");
    public void OnIdle() => RequestFacing(false);

    public void LookAtTandus() => RequestFacing(true);
    public void LookAtAudience() => RequestFacing(false);

    public void StepForward() => SendMovement("STEP_FORWARD");
    public void StepBackward() => SendMovement("STEP_BACKWARD");
    public void Vibrate() => SendMovement("VIBRATE");
    public void ShakeHead() => SendMovement("SHAKE_HEAD");
    public void Dance() => SendMovement("DANCE");

    // Compatibility with existing callers; visor expressions are unchanged.
    public void Happy() { }
    public void Sad() { }
    public void Surprised() { }
    public void Thinking() { }
    public void Love() { }
    public void Celebrate() { }
    public void Idle() => OnIdle();

    public void ShowGameLetter(char letter)
    {
        if (!CanConnect()) return;

        string command = "SHOW_LETTER:" + char.ToUpperInvariant(letter);
        if (logCommands) Debug.Log("[TOY DISPLAY] Show game letter -> " + letter);
        _ = toy.SendCommandAsync(command);
    }

    public void OnTandusGameReactionFinished()
    {
        if (!CanConnect()) return;
        if (logCommands)
            Debug.Log("[TOY DISPLAY] Tandus game reaction finished; restoring eyes.");
        _ = toy.SendCommandAsync("EYES");
    }

    public void OnTandusSpeechFinished() => OnTandusGameReactionFinished();

    [ContextMenu("Toy Compass/1 - Calibrate Compass")]
    private void ContextCalibrateCompass() => CalibrateCompass();

    [ContextMenu("Toy Compass/2 - Set Home (facing camera)")]
    private void ContextSetHomeHeading() => SetHomeHeading();

    [ContextMenu("Toy Compass/3 - Restore Home")]
    private void ContextRestoreHomeHeading() => RestoreHomeHeading();

    [ContextMenu("Toy Compass/4 - Read Heading")]
    private void ContextReadHeading() => ReadHeading();

    [ContextMenu("Toy Movement/Test 01 - Correct Letter (forward/return)")]
    private void TestCorrectLetter() => OnCorrectLetter();

    [ContextMenu("Toy Movement/Test 02 - Wrong Letter (head shake)")]
    private void TestWrongLetter() => OnWrongLetter();

    [ContextMenu("Toy Movement/Test 03 - Gift (one dance beat)")]
    private void TestGift() => OnGift();

    [ContextMenu("Toy Movement/Test 04 - Victory (two dance beats)")]
    private void TestVictory() => OnVictory();

    [ContextMenu("Toy Movement/Test 05 - Defeat (shake + retreat/return)")]
    private void TestDefeat() => OnDefeat();

    private void OnDestroy()
    {
        CancelInvoke();
        if (toy != null)
        {
            toy.OnToyConnectionChanged -= HandleToyConnectionChanged;
            toy.OnMessageReceived -= HandleToyMessage;
        }

        if (Instance == this)
            Instance = null;
    }
}

}
