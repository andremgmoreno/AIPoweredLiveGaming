# Setup

This document describes the full local development project. The public GitHub portfolio snapshot omits scenes, prefabs, and imported presentation assets; it is not a playable clone.

## Verified project requirements

- Unity Editor **2022.3.62f3** (from `ProjectSettings/ProjectVersion.txt`).
- Windows for the included `ToyBLEBridge`, which targets `net8.0-windows10.0.19041.0` and uses Windows BLE APIs.
- .NET 8 SDK to build the BLE bridge from `Services/ToyBLEBridge/ToyBLEBridge.csproj`.
- Python 3 for `Services/TandusBridge/TandusMcpBridge.py`.
- Separate local Ollama and Kokoro services for LLM and speech features. Their installed versions and model files are not pinned by this Unity project.

## Open the Unity project

1. Open the project folder with Unity 2022.3.62f3.
2. Allow Package Manager to resolve the manifest and lock file.
3. In the full local project, the enabled build scene is `Assets/Scenes/AIPoweredLiveGaming_CameraStudio.unity`; `HangmanScene` is disabled in the build settings. The scene files are not included in the public source snapshot.
4. For development without TikTok LIVE, use the scene’s simulator components. Live behavior still depends on the configured TikTok host and the external library.

## Local services used by the source

| Service | Address in source | Purpose |
|---|---|---|
| Ollama | `http://localhost:11434/api/generate` | Qwen-backed game intent and robot response generation |
| Kokoro for Tandus | `http://127.0.0.1:7861/tts` | Tandus speech audio |
| Kokoro for Toy | `http://127.0.0.1:7862/tts` | Toy speech audio |
| Tandus MCP bridge | `127.0.0.1:8766` | Local emotion endpoint and health check |
| Toy BLE bridge | `127.0.0.1:8765` | Unity-to-Windows-BLE TCP command channel |

The launcher expects a Kokoro installation outside this repository and starts two service instances using ports 7861 and 7862. Its current external paths and service versions are machine-specific and are not portable defaults.

## Local credentials

Copy `Startup/LocalSecrets.example.json` to `Startup/LocalSecrets.json` on the machine that runs the bridge. The root `.gitignore` explicitly excludes the local file; the example contains placeholders only.

The launcher passes the local configuration path to TandusMcpBridge.py, which reads the XiaoZhi Custom Theme URL for the upstream MCP request. Keep real values in the local file only. Do not paste them into source, command history, screenshots, or logs.

`LocalSecrets.json` is plain local configuration, not an encrypted vault. Protect it with the Windows account's file permissions. The maintainer reports that the previously exposed credential was rotated; this documentation does not verify the credential itself.
## BLE bridge

The launcher searches for the first-party `ToyBLEBridge.csproj`, builds it with `dotnet`, and starts the bridge if the build succeeds. The bridge binds its TCP listener to loopback and scans for the configured UART BLE service. See [hardware.md](hardware.md) for device assumptions and [integrations.md](integrations.md) for the wire-level summary.

## What is not verified

This project has not been validated from a clean clone. Exact Kokoro distribution/version, Ollama version, model artifact/quantization provenance, device firmware, TikTok account configuration, and physical hardware availability must be confirmed on the target machine.
