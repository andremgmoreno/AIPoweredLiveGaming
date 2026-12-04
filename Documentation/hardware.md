# Hardware

## Tobbie / Toy

The Toy integration uses `ToyBluetoothClient` in Unity and the separate `ToyBLEBridge` Windows process. Unity connects to the bridge over TCP loopback on port 8765. The bridge scans for a BLE device advertising the UART service UUID configured in `Services/ToyBLEBridge/Program.cs`, resolves its GATT characteristics, forwards command writes, and relays notifications/status to Unity.

Requirements verified from source:

- Windows host with .NET 8 SDK/runtime compatible with the bridge target.
- Bluetooth LE adapter and OS permissions sufficient for scanning and GATT access.
- Device firmware that exposes the UART service/characteristics expected by the bridge and understands the application command protocol.
- Unity and the bridge running on the same machine.

The exact Tobbie model, firmware revision, setup/pairing procedure, and command firmware source were not verified in this Unity repository. Confirm those before publishing a supported-hardware claim.

## Tandus

The source has two distinct Tandus paths:

- `TandusMovementController` posts movement actions to a configurable HTTP device base URL. The current source contains a private-network default that must be replaced locally in the Inspector; do not publish screenshots containing a personal address.
- `TandusVisorController`/the local Python bridge forward visor emotion requests to XiaoZhi MCP. The bridge requires a locally supplied XiaoZhi Custom Theme URL/credential and calls the XiaoZhi tools endpoint.

The exact Tandus board/hardware revision, firmware/API version, network setup, and XiaoZhi account/device provisioning are not established in the source. Verify them with the hardware owner before claiming compatibility.

## Safe bring-up order

1. Verify the device model, firmware, power, and local network configuration from the device’s own documentation.
2. Start the relevant local bridge and confirm its health/readiness output.
3. Connect Unity and verify the transport before sending movement or emotion commands.
4. Keep manual stop controls available when testing physical movement.

These are operational recommendations; no hardware test was performed for this documentation task.
