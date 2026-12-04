# Integrations

This document records endpoints and behavior found in the checked-in source. It does not assert that external services or devices are currently reachable.

## Ollama and Qwen

Hangman intent classification, Toy presenter dialogue, Tandus personality/comment responses, and idle conversations use the shared `AIAndSpeechOrchestrator` → `AIServiceHost` → `AIService` → `OllamaLLMProvider` path to `localhost:11434/api/generate`. Consumer-specific prompts and generation settings remain in their existing components, with model and endpoint supplied on each common `AIRequest`. Hangman retains JSON response mode and its configured short output budget and timeout; speech uses free-text mode with its prior model parameters. The provider performs asynchronous UnityWebRequest calls and cancellation. Install and model artifact requirements are not pinned by the project.

Chat intent processing attempts deterministic rules and validation before using the LLM for ambiguous input. LLM output is parsed and validated before dispatch. Treat the model as an optional local service and verify fallback behavior on the target build.

## Kokoro text to speech

The speech engines depend on `IRobotSpeechOutput` rather than concrete TTS manager types. Both managers delegate asynchronous HTTP generation and PCM WAV decoding to `KokoroTtsProvider`; each still supplies its own serialized configuration and owns its robot-specific playback callbacks. `RobotTTSManager` routes Tandus audio to `http://127.0.0.1:7861/tts` and Toy audio to port `7862`; `Robot2TTSManager` targets the Tandus port and retains its fixed `pm_santa` voice. The launcher starts two Kokoro service processes with `KOKORO_PORT` set for each. The actual Kokoro server distribution and Python environment live outside this repository and must be identified and licensed separately.

## TikTok LIVE

`TikTokLiveBridge` subscribes to chat, join, like, follow, gift, connection, and exception events from TikTokLiveUnity. Follow events can be forwarded as join reactions. Gift streaks are processed on completion and remembered gift events are bounded to 256 entries. `TikTokBridge` forwards events into the game/robot pipeline; simulator components are also present.

The project manifest references the TikTokLiveUnity Git branch. The upstream project describes itself as unofficial and not associated with TikTok or ByteDance. Its behavior depends on upstream changes and TikTok’s service; it is not a stable official API. Configure the host username in the Unity Inspector. Do not include account credentials or private live identifiers in documentation or logs.

## Toy TCP/BLE

Unity `ToyBluetoothClient` connects to `127.0.0.1:8765`. The .NET bridge binds a `TcpListener` to loopback, accepts line-oriented commands, scans for the configured BLE UART service, and handles connect/write/disconnect status. The bridge serializes BLE operations and reports readiness/errors to Unity. It is Windows-specific and requires compatible BLE hardware/permissions.

## Tandus movement

`TandusMovementController` posts JSON actions to a configurable device base URL; its current serialized default is a private-network address. Configure the actual device address in the Unity Inspector for the local network. The controller queues movement actions and has a configurable request timeout and queue limit. Do not expose private network details in public screenshots or logs.

## Tandus visor emotion and XiaoZhi MCP

Unity sends allowed emotion names to the local Tandus MCP bridge on loopback. The Python bridge exposes a health endpoint, validates requests, rejects requests carrying an Origin header, and applies an upstream timeout before calling XiaoZhi MCP.

The launcher passes the path to the local ignored `Startup/LocalSecrets.json`; the bridge reads the Custom Theme URL from that file and uses it for upstream authorization. The example file contains placeholders only. Never copy the live URL into logs, screenshots, source files, or public documentation.

The project maintainer reports that the previously exposed credential has been rotated. The value remains local configuration and is intentionally not documented here.
## Known limits

- No live TikTok, Ollama, Kokoro, XiaoZhi, or physical-device integration test was performed during documentation work.
- Service versions and model distributions are not all locked by this repository.
- The local bridges do not provide a general authentication layer for other local processes.
