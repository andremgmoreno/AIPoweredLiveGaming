# AI-Powered Live Gaming

A Unity live-stream game built around a simple idea: let the audience play, then let the characters react. Viewers can make Hangman guesses through TikTok LIVE chat, while local language-model and speech services provide responses and two robot integrations add a physical layer.

I built this project to explore the whole path from an incoming comment to a game decision and, when appropriate, a spoken or physical response. The important design choice is that an LLM does not own the game rules. Clear guesses are handled deterministically; only ambiguous chat during an active round can take the LLM fallback, and the result is validated before it reaches gameplay.

The public GitHub snapshot is source-focused: it keeps first-party runtime code, bridge source, and documentation, while leaving out scenes, prefabs, and raw imported art and audio. It is a code portfolio, not a playable clone of the Unity project.

<img src="Documentation/images/gameplay-demo-preview.png" alt="Gameplay preview" width="420" />

*Gameplay captured during a local Unity development session.*

## What happens during a stream

1. TikTokLiveUnity events enter through TikTokLiveBridge and TikTokBridge.
2. NaturalLanguageGameParser removes recent duplicates and uses GameIntentClassifier and GameIntentValidator for clear, deterministic cases.
3. Ambiguous messages during an active round can enter the bounded intent queue and use the local Ollama service. Parsed output is validated before routing to WordGame.
4. Live events and game responses feed the speech and robot paths. Toy and Tandus keep separate speech queues, voice settings, and playback coordination.
5. Kokoro generates audio through local HTTP endpoints. The hardware paths stay separate: Toy uses a Windows TCP-to-BLE bridge; Tandus movement uses its device HTTP interface, while visor emotions pass through a local Python bridge to XiaoZhi MCP.

The [architecture note](Documentation/architecture.md) maps these boundaries in more detail.

## Engineering choices

- **Rules before model calls.** The Hangman path tries deterministic classification and validation first, so ordinary guesses do not depend on an LLM response.
- **Shared transport, distinct roles.** AI consumers use the common Ollama provider path while Toy, Tandus, and Hangman keep separate prompts and response settings.
- **Separate speech outputs.** Both robots share Kokoro transport and WAV decoding, but retain their own queues, configuration, and playback behavior.
- **Local bridges for device protocols.** Unity communicates with the BLE and Tandus services through explicit local boundaries instead of embedding those device transports in game rules.

## Project map

| Area | What it contains |
| --- | --- |
| Assets/AIPoweredLiveGaming/Runtime/AI | Intent handling, shared LLM requests, provider integration, prompts, and AI orchestration |
| Assets/AIPoweredLiveGaming/Runtime/Game | Hangman state and game-facing components |
| Assets/AIPoweredLiveGaming/Runtime/Speech | Speech contracts, queues, engines, Kokoro provider, and playback coordination |
| Assets/AIPoweredLiveGaming/Runtime/LiveIntegration | TikTok event adapters and Live Garden integration |
| Assets/AIPoweredLiveGaming/Runtime/Robots | Robot coordinators and device-facing Unity components |
| Services/TandusBridge | Local Python bridge for Tandus emotion requests and XiaoZhi MCP |
| Services/ToyBLEBridge | Windows .NET bridge from loopback TCP to BLE UART |

## Running it locally

The full local Unity project targets **Unity 2022.3.62f3** and enables `Assets/Scenes/AIPoweredLiveGaming_CameraStudio.unity`. That scene and the imported presentation assets are omitted from the public source snapshot, so cloning the portfolio repository does not launch the game.

A full setup also needs local Ollama and Kokoro services. TikTok LIVE requires the external TikTokLiveUnity integration and a configured host. Toy movement needs Windows, .NET 8, and BLE hardware. Tandus movement and visor features need the corresponding device and bridge configuration. See [setup](Documentation/setup.md), [integrations](Documentation/integrations.md), and [hardware](Documentation/hardware.md).

`Startup/LocalSecrets.json` is machine-local and explicitly ignored. Start from `Startup/LocalSecrets.example.json`; keep real values out of screenshots, logs, and source control.

## Tests and verification

The supplied Unity Test Runner capture shows **19 EditMode tests passing**:

![Unity EditMode Test Runner showing 19 passing tests](Documentation/images/editmode-test-runner.png)

This is evidence from the project owner's Unity session, not a test run performed during this documentation update. A clean-clone build and live end-to-end run have not been verified here.

## Scope and licensing

This is a source-focused portfolio case study, not a pre-packaged build. The planned public scope is first-party runtime C# and bridge source, documentation, and the approved screenshots. Local credentials, generated Unity state, scenes, prefabs, raw imported art and audio, model weights, and firmware snapshots are excluded. Some external dependency versions and asset rights remain unresolved; see [third-party notices](Documentation/third-party-notices.md).

There is no root `LICENSE` file. The project does not grant reuse rights unless and until ownership and redistribution terms are confirmed.