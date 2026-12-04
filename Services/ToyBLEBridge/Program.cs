using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

// ============================================================
// TOY BLE BRIDGE V2
// - Keeps the TCP server alive if Unity disconnects.
// - Cleans up BLE objects after a GATT write/connection error.
// - Reports unexpected BLE disconnects to Unity.
// - Unity's existing auto-reconnect flow sends CONNECT again.
// - Commands are forwarded in order, exactly once per received line.
//   The bridge does not filter, deduplicate, queue or replay commands.
// ============================================================

// ----------------------------
// Configuration (unchanged)
// ----------------------------
const string serviceUuid = "6e400001-b5a3-f393-e0a9-e50e24dcca9e";
const string rxUuid = "6e400003-b5a3-f393-e0a9-e50e24dcca9e";
const string txUuid = "6e400002-b5a3-f393-e0a9-e50e24dcca9e";

const int port = 8765;
const int scanTimeoutSeconds = 15;
const int tcpRestartDelayMs = 1000;

// ----------------------------
// BLE state
// ----------------------------
BluetoothLEDevice? device = null;
GattDeviceService? uartService = null;
GattCharacteristic? rx = null;
GattCharacteristic? tx = null;

bool bleReady = false;
bool shuttingDown = false;

// BLE operations are serialized, but incoming commands are never deduplicated.
SemaphoreSlim bleConnectLock = new(1, 1);
SemaphoreSlim bleWriteLock = new(1, 1);

// ----------------------------
// Unity TCP session state
// ----------------------------
StreamWriter? activeWriter = null;
SemaphoreSlim tcpWriteLock = new(1, 1);

// ----------------------------
// BLE notification line buffer
// ----------------------------
StringBuilder notificationBuffer = new();
object notificationLock = new();

// ============================================================
// UNITY TCP OUTPUT
// ============================================================

async Task<bool> WriteToUnityAsync(string message, StreamWriter? expectedWriter = null)
{
    await tcpWriteLock.WaitAsync();

    try
    {
        StreamWriter? writer = activeWriter;

        if (writer == null)
            return false;

        // A delayed BLE notification must not be written into a newer TCP session.
        if (expectedWriter != null && !ReferenceEquals(writer, expectedWriter))
            return false;

        await writer.WriteLineAsync(message);
        await writer.FlushAsync();
        return true;
    }
    catch (IOException ex)
    {
        Console.WriteLine("TCP OUTPUT ERROR: " + ex.Message);
        return false;
    }
    catch (ObjectDisposedException)
    {
        Console.WriteLine("TCP OUTPUT ERROR: Unity connection was already closed.");
        return false;
    }
    catch (Exception ex)
    {
        Console.WriteLine("TCP OUTPUT ERROR: " + ex.Message);
        return false;
    }
    finally
    {
        tcpWriteLock.Release();
    }
}

async Task SetActiveWriterAsync(StreamWriter writer)
{
    await tcpWriteLock.WaitAsync();
    try
    {
        activeWriter = writer;
    }
    finally
    {
        tcpWriteLock.Release();
    }
}

async Task ClearActiveWriterAsync(StreamWriter writer)
{
    await tcpWriteLock.WaitAsync();
    try
    {
        if (ReferenceEquals(activeWriter, writer))
            activeWriter = null;
    }
    finally
    {
        tcpWriteLock.Release();
    }
}

// ============================================================
// BLE DISCONNECT / CLEANUP
// ============================================================

void DisconnectBle(string reason, bool log = true)
{
    bleReady = false;

    GattCharacteristic? oldTx = tx;
    tx = null;
    rx = null;

    if (oldTx != null)
    {
        try
        {
            oldTx.ValueChanged -= OnTxValueChanged;
        }
        catch (Exception ex)
        {
            Console.WriteLine("BLE TX event cleanup warning: " + ex.Message);
        }
    }

    BluetoothLEDevice? oldDevice = device;
    device = null;

    if (oldDevice != null)
    {
        try
        {
            oldDevice.ConnectionStatusChanged -= OnDeviceConnectionStatusChanged;
        }
        catch (Exception ex)
        {
            Console.WriteLine("BLE connection event cleanup warning: " + ex.Message);
        }
    }

    try
    {
        uartService?.Dispose();
    }
    catch (Exception ex)
    {
        Console.WriteLine("BLE service cleanup warning: " + ex.Message);
    }
    finally
    {
        uartService = null;
    }

    try
    {
        oldDevice?.Dispose();
    }
    catch (Exception ex)
    {
        Console.WriteLine("BLE device cleanup warning: " + ex.Message);
    }

    lock (notificationLock)
    {
        notificationBuffer.Clear();
    }

    if (log)
        Console.WriteLine("BLE DISCONNECTED" + (string.IsNullOrWhiteSpace(reason) ? "" : " -> " + reason));
}

// ============================================================
// BLE NOTIFICATIONS
// ============================================================

void OnTxValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
{
    // Event handlers must not let exceptions escape into the WinRT event pump.
    _ = ProcessTxNotificationAsync(sender, args);
}

async Task ProcessTxNotificationAsync(
    GattCharacteristic sender,
    GattValueChangedEventArgs args)
{
    try
    {
        // Ignore late notifications from an old/disposed connection.
        if (!ReferenceEquals(sender, tx) || !bleReady)
            return;

        using var reader = DataReader.FromBuffer(args.CharacteristicValue);
        string chunk = reader.ReadString(reader.UnconsumedBufferLength);
        List<string> completeLines = new();

        lock (notificationLock)
        {
            notificationBuffer.Append(chunk);

            while (true)
            {
                string current = notificationBuffer.ToString();
                int newlineIndex = current.IndexOf('\n');

                if (newlineIndex < 0)
                    break;

                string line = current
                    .Substring(0, newlineIndex)
                    .Trim('\r', ' ', '\t');

                notificationBuffer.Remove(0, newlineIndex + 1);

                if (!string.IsNullOrWhiteSpace(line))
                    completeLines.Add(line);
            }

            // Defensive bound in case the device sends an incomplete line forever.
            if (notificationBuffer.Length > 4096)
            {
                Console.WriteLine("BLE notification buffer exceeded 4096 chars; clearing incomplete data.");
                notificationBuffer.Clear();
            }
        }

        foreach (string line in completeLines)
        {
            Console.WriteLine("TOY -> " + line);
            await WriteToUnityAsync(line);
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine("BLE NOTIFICATION ERROR: " + ex.Message);
    }
}

// ============================================================
// UNEXPECTED BLE DISCONNECT
// ============================================================

void OnDeviceConnectionStatusChanged(BluetoothLEDevice sender, object args)
{
    try
    {
        if (!ReferenceEquals(sender, device))
            return;

        if (sender.ConnectionStatus == BluetoothConnectionStatus.Disconnected)
            _ = HandleUnexpectedBleDisconnectAsync(sender);
    }
    catch (Exception ex)
    {
        Console.WriteLine("BLE CONNECTION STATUS ERROR: " + ex.Message);
    }
}

async Task HandleUnexpectedBleDisconnectAsync(BluetoothLEDevice disconnectedDevice)
{
    try
    {
        // Guard against an event raised by an old connection after a new one exists.
        if (!ReferenceEquals(disconnectedDevice, device))
            return;

        Console.WriteLine("BLE LINK LOST. Notifying Unity so its existing reconnect routine can run.");
        DisconnectBle("device connection status changed to Disconnected");
        await WriteToUnityAsync("DISCONNECTED");
    }
    catch (Exception ex)
    {
        Console.WriteLine("BLE DISCONNECT HANDLING ERROR: " + ex.Message);
    }
}

// ============================================================
// BLE DISCOVERY AND CONNECTION
// ============================================================

async Task<string> ConnectAsync()
{
    await bleConnectLock.WaitAsync();
    BluetoothLEAdvertisementWatcher? watcher = null;
    bool connectedSuccessfully = false;

    try
    {
        if (bleReady && device != null && uartService != null && rx != null && tx != null)
            return $"CONNECTED {device.Name}";

        DisconnectBle("starting BLE connection", log: false);

        Console.WriteLine("BLE SCAN STARTED...");
        Console.WriteLine("Looking for micro:bit UART service...");

        Guid serviceGuid = Guid.Parse(serviceUuid);
        var addressSource = new TaskCompletionSource<ulong>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        watcher = new BluetoothLEAdvertisementWatcher
        {
            ScanningMode = BluetoothLEScanningMode.Active
        };

        watcher.Received += (sender, eventArgs) =>
        {
            string name = eventArgs.Advertisement.LocalName ?? "";
            bool nameMatches = name.Contains("micro:bit", StringComparison.OrdinalIgnoreCase);
            bool serviceMatches = eventArgs.Advertisement.ServiceUuids.Contains(serviceGuid);

            if (nameMatches || serviceMatches)
            {
                Console.WriteLine(
                    $"BLE DEVICE FOUND -> {name} | {eventArgs.BluetoothAddress}");
                addressSource.TrySetResult(eventArgs.BluetoothAddress);
            }
        };

        watcher.Start();

        Task completed = await Task.WhenAny(
            addressSource.Task,
            Task.Delay(TimeSpan.FromSeconds(scanTimeoutSeconds)));

        if (completed != addressSource.Task)
            return "ERROR No micro:bit found during BLE scan";

        ulong address = await addressSource.Task;
        Console.WriteLine("BLE ADDRESS FOUND -> " + address);

        device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
        if (device == null)
            return "ERROR Could not open Bluetooth device";

        Console.WriteLine("BLE DEVICE OPENED -> " + device.Name);

        var serviceResult = await device.GetGattServicesForUuidAsync(
            serviceGuid,
            BluetoothCacheMode.Uncached);

        if (serviceResult.Status != GattCommunicationStatus.Success ||
            serviceResult.Services.Count == 0)
        {
            return "ERROR Bluetooth UART service not found";
        }

        uartService = serviceResult.Services[0];
        var allCharacteristics = await uartService.GetCharacteristicsAsync(
            BluetoothCacheMode.Uncached);

        Console.WriteLine("========== UART CHARACTERISTICS ==========");
        foreach (var characteristic in allCharacteristics.Characteristics)
        {
            Console.WriteLine($"UUID: {characteristic.Uuid}");
            Console.WriteLine($"PROPERTIES: {characteristic.CharacteristicProperties}");
            Console.WriteLine("------------------------------------------");
        }
        Console.WriteLine("==========================================");
        Console.WriteLine("UART SERVICE FOUND");

        // RX: PC -> micro:bit (UUID preserved from the existing bridge).
        var rxResult = await uartService.GetCharacteristicsForUuidAsync(
            Guid.Parse(rxUuid),
            BluetoothCacheMode.Uncached);

        if (rxResult.Status != GattCommunicationStatus.Success ||
            rxResult.Characteristics.Count == 0)
        {
            return "ERROR UART RX characteristic not found";
        }

        rx = rxResult.Characteristics[0];
        bool supportsWrite = rx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write);
        bool supportsWriteWithoutResponse = rx.CharacteristicProperties.HasFlag(
            GattCharacteristicProperties.WriteWithoutResponse);

        Console.WriteLine("UART RX PROPERTIES: " + rx.CharacteristicProperties);
        Console.WriteLine("WRITE: " + supportsWrite);
        Console.WriteLine("WRITE WITHOUT RESPONSE: " + supportsWriteWithoutResponse);

        if (!supportsWrite && !supportsWriteWithoutResponse)
            return "ERROR UART RX does not support writing";

        // TX: micro:bit -> PC (UUID preserved from the existing bridge).
        var txResult = await uartService.GetCharacteristicsForUuidAsync(
            Guid.Parse(txUuid),
            BluetoothCacheMode.Uncached);

        if (txResult.Status != GattCommunicationStatus.Success ||
            txResult.Characteristics.Count == 0)
        {
            return "ERROR UART TX characteristic not found";
        }

        tx = txResult.Characteristics[0];
        bool supportsNotify = tx.CharacteristicProperties.HasFlag(
            GattCharacteristicProperties.Notify);
        bool supportsIndicate = tx.CharacteristicProperties.HasFlag(
            GattCharacteristicProperties.Indicate);

        if (!supportsNotify && !supportsIndicate)
            return "ERROR UART TX does not support notifications";

        tx.ValueChanged += OnTxValueChanged;

        var cccdResult = await tx.WriteClientCharacteristicConfigurationDescriptorAsync(
            supportsNotify
                ? GattClientCharacteristicConfigurationDescriptorValue.Notify
                : GattClientCharacteristicConfigurationDescriptorValue.Indicate);

        if (cccdResult != GattCommunicationStatus.Success)
            return "ERROR Could not enable UART notifications: " + cccdResult;

        // Watch for an idle BLE link drop as well as write failures.
        device.ConnectionStatusChanged += OnDeviceConnectionStatusChanged;

        bleReady = true;
        connectedSuccessfully = true;

        Console.WriteLine("UART TX NOTIFICATIONS ENABLED");
        Console.WriteLine("TOY BLE CONNECTION READY");
        return $"CONNECTED {device.Name}";
    }
    catch (Exception ex)
    {
        Console.WriteLine("BLE CONNECTION ERROR: " + ex);
        return "ERROR BLE connection: " + ex.Message.Replace('\r', ' ').Replace('\n', ' ');
    }
    finally
    {
        try
        {
            watcher?.Stop();
        }
        catch (Exception ex)
        {
            Console.WriteLine("BLE scanner cleanup warning: " + ex.Message);
        }

        if (!connectedSuccessfully)
            DisconnectBle("connection attempt failed", log: false);

        bleConnectLock.Release();
    }
}

// ============================================================
// SEND COMMAND TO TOY
// ============================================================

async Task<string> SendAsync(string command)
{
    command = (command ?? "").Trim();

    if (command.Length == 0)
        return "ERROR Empty command";

    byte[] bytes = Encoding.UTF8.GetBytes(command + "\n");

    // Keep the existing BLE UART payload limit unchanged.
    if (bytes.Length > 20)
        return "ERROR Command exceeds 19 UTF-8 bytes";

    await bleWriteLock.WaitAsync();

    try
    {
        GattCharacteristic? currentRx = rx;
        if (!bleReady || currentRx == null)
            return "ERROR Not connected; send CONNECT first";

        using var writer = new DataWriter();
        writer.WriteBytes(bytes);

        GattWriteOption option = currentRx.CharacteristicProperties.HasFlag(
            GattCharacteristicProperties.WriteWithoutResponse)
            ? GattWriteOption.WriteWithoutResponse
            : GattWriteOption.WriteWithResponse;

        GattCommunicationStatus result = await currentRx.WriteValueAsync(
            writer.DetachBuffer(),
            option);

        if (result == GattCommunicationStatus.Success)
        {
            Console.WriteLine("UNITY -> TOY: " + command);
            return "SENT " + command;
        }

        string error = "ERROR BLE write " + result;
        Console.WriteLine(error + " -> invalidating BLE connection");
        DisconnectBle("GATT write returned " + result);
        return error;
    }
    catch (Exception ex)
    {
        string error = "ERROR BLE write: " + ex.Message.Replace('\r', ' ').Replace('\n', ' ');
        Console.WriteLine(error + " -> invalidating BLE connection");
        DisconnectBle("GATT write exception: " + ex.Message);
        return error;
    }
    finally
    {
        bleWriteLock.Release();
    }
}

// ============================================================
// COMMAND ROUTER
// ============================================================

async Task<string> ProcessUnityCommandAsync(string command)
{
    command = (command ?? "").Trim();

    if (command.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
        return await ConnectAsync();

    if (command.Equals("DISCONNECT", StringComparison.OrdinalIgnoreCase))
    {
        DisconnectBle("requested by Unity");
        return "DISCONNECTED";
    }

    // Do not deduplicate or coalesce commands. Each received TCP line is
    // forwarded once and in order. A failed/uncertain BLE write is NOT replayed.
    return await SendAsync(command);
}

// ============================================================
// ONE UNITY TCP SESSION
// ============================================================

async Task HandleUnityClientAsync(TcpClient client)
{
    using (client)
    {
        client.NoDelay = true;

        Stream? stream = null;
        StreamReader? reader = null;
        StreamWriter? writer = null;

        try
        {
            stream = client.GetStream();
            reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true);
            writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, true)
            {
                AutoFlush = true
            };

            await SetActiveWriterAsync(writer);
            Console.WriteLine("UNITY CONNECTED");
            await WriteToUnityAsync("READY", writer);

            while (!shuttingDown && client.Connected)
            {
                string? line;

                try
                {
                    line = await reader.ReadLineAsync();
                }
                catch (IOException ex)
                {
                    Console.WriteLine("UNITY TCP READ ERROR: " + ex.Message);
                    break;
                }
                catch (SocketException ex)
                {
                    Console.WriteLine("UNITY TCP SOCKET ERROR: " + ex.Message);
                    break;
                }

                if (line == null)
                    break;

                string command = line.Trim();
                if (command.Length == 0)
                    continue;

                try
                {
                    string response = await ProcessUnityCommandAsync(command);
                    Console.WriteLine("BRIDGE -> UNITY: " + response);

                    bool delivered = await WriteToUnityAsync(response, writer);
                    if (!delivered)
                    {
                        Console.WriteLine("UNITY TCP session could not receive the response; closing this session.");
                        break;
                    }
                }
                catch (Exception ex)
                {
                    string error = "ERROR " + ex.Message.Replace('\r', ' ').Replace('\n', ' ');
                    Console.WriteLine("COMMAND ERROR: " + ex);

                    if (!await WriteToUnityAsync(error, writer))
                        break;
                }
            }
        }
        catch (IOException ex)
        {
            Console.WriteLine("UNITY SESSION IO ERROR: " + ex.Message);
        }
        catch (SocketException ex)
        {
            Console.WriteLine("UNITY SESSION SOCKET ERROR: " + ex.Message);
        }
        catch (ObjectDisposedException)
        {
            Console.WriteLine("UNITY TCP SESSION CLOSED.");
        }
        catch (Exception ex)
        {
            Console.WriteLine("UNITY SESSION ERROR: " + ex);
        }
        finally
        {
            if (writer != null)
                await ClearActiveWriterAsync(writer);

            try { reader?.Dispose(); } catch { }
            try { writer?.Dispose(); } catch { }
            try { stream?.Dispose(); } catch { }

            Console.WriteLine("UNITY DISCONNECTED. Bridge service remains available.");
        }
    }
}

// ============================================================
// TCP SERVER SERVICE
// ============================================================

async Task RunTcpServerAsync()
{
    while (!shuttingDown)
    {
        TcpListener? listener = null;

        try
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();

            Console.WriteLine("==========================================");
            Console.WriteLine("TOY BLE BRIDGE V2");
            Console.WriteLine("==========================================");
            Console.WriteLine($"Listening at 127.0.0.1:{port}");
            Console.WriteLine("BLE discovery enabled.");
            Console.WriteLine("Waiting for Unity...");
            Console.WriteLine("==========================================");

            while (!shuttingDown)
            {
                TcpClient client = await listener.AcceptTcpClientAsync();
                await HandleUnityClientAsync(client);
            }
        }
        catch (SocketException ex)
        {
            if (!shuttingDown)
                Console.WriteLine("TCP SERVER SOCKET ERROR: " + ex.Message);
        }
        catch (ObjectDisposedException)
        {
            if (!shuttingDown)
                Console.WriteLine("TCP listener was closed unexpectedly; restarting service.");
        }
        catch (Exception ex)
        {
            if (!shuttingDown)
                Console.WriteLine("TCP SERVER ERROR: " + ex);
        }
        finally
        {
            try { listener?.Stop(); } catch { }
        }

        if (!shuttingDown)
        {
            Console.WriteLine($"Restarting TCP listener in {tcpRestartDelayMs} ms...");
            await Task.Delay(tcpRestartDelayMs);
        }
    }
}

// ============================================================
// MAIN
// ============================================================

Console.CancelKeyPress += (sender, eventArgs) =>
{
    eventArgs.Cancel = true;
    shuttingDown = true;
    Console.WriteLine("Shutdown requested. Closing Toy BLE Bridge V2...");
};

try
{
    await RunTcpServerAsync();
}
catch (Exception ex)
{
    Console.WriteLine("FATAL BRIDGE ERROR: " + ex);
}
finally
{
    shuttingDown = true;
    DisconnectBle("bridge shutdown");
    Console.WriteLine("TOY BLE BRIDGE V2 STOPPED.");
}
