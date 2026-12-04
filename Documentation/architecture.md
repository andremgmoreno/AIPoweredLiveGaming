# Architecture

This page follows the current source connections in the Unity project. It describes intended runtime paths; it does not mean TikTok, Ollama, Kokoro, XiaoZhi, or the physical devices were connected during this documentation update.

## Runtime map

```mermaid
flowchart LR
    TikTok[TikTokLiveUnity] --> LiveBridge[TikTokLiveBridge]
    LiveBridge --> Bridge[TikTokBridge]
    Bridge -->|chat| Parser[NaturalLanguageGameParser]
    Parser --> Rules[GameIntentClassifier and GameIntentValidator]
    Rules -->|clear intent| Game[WordGame]
    Rules -->|ambiguous during active round| Queue[GameIntentQueue]
    Queue --> IntentClient[GameIntentLLMClient]
    IntentClient --> AIOrchestrator[AIAndSpeechOrchestrator]
    AIClients[Role-specific AI clients] --> AIOrchestrator
    AIOrchestrator --> AIService[AIServiceHost and AIService]
    AIService --> Registry[LLMProviderRegistry]
    Registry --> OllamaProvider[OllamaLLMProvider]
    OllamaProvider --> Ollama[Local Ollama with configured Qwen model]

    Bridge --> Events[RobotEventProcessor]
    Events --> ToySpeech[RobotSpeechEngine]
    Events --> TandusSpeech[Robot2SpeechEngine]
    Game --> SpeechOrchestrator[SpeechOrchestrationService]
    SpeechOrchestrator --> ToySpeech
    SpeechOrchestrator --> TandusSpeech
    ToySpeech --> ToyOutput[RobotTTSManager]
    TandusSpeech --> TandusOutput[Robot2TTSManager]
    ToyOutput --> Kokoro[KokoroTtsProvider]
    TandusOutput --> Kokoro
    Kokoro --> Voice[RobotVoiceManager and Unity AudioSources]

    ToySpeech --> ToyMovement[ToyMovementCoordinator]
    ToyMovement --> ToyClient[ToyBluetoothClient]
    ToyClient --> BLEBridge[ToyBLEBridge on Windows]
    BLEBridge --> Tobbie[Tobbie BLE UART]

    Game --> TandusCoordinator[TandusGameCoordinator]
    TandusCoordinator --> TandusMovement[TandusMovementController]
    TandusMovement --> TandusDevice[Tandus device HTTP interface]
    TandusCoordinator --> Visor[TandusVisorController]
    Visor --> PythonBridge[Local TandusMcpBridge.py]
    PythonBridge --> XiaoZhi[XiaoZhi MCP service]
    Bridge --> Garden[LiveGardenManager]
```

## Chat to game

TikTokLiveBridge adapts chat and social events from TikTokLiveUnity. TikTokBridge forwards chat to NaturalLanguageGameParser and sends other normalized events into RobotEventProcessor. Simulator components can use the same bridge-facing paths.

NaturalLanguageGameParser owns the Unity-facing orchestration: duplicate suppression, round-aware routing, and delivery to the game or the optional intent service. GameIntentClassifier contains deterministic recognition rules. GameIntentValidator checks a candidate against a plain GameStateSnapshot rather than reading WordGame directly.

Clear guesses and supported commands follow the deterministic path. Uncertain messages are considered for LLM classification only while a round is active and when the configured queue/fallback conditions allow it. The returned intent is parsed and validated before it can change game state. The secret answer is not part of the LLM context.

## Shared AI transport, separate prompt profiles

Game intent classification and the Toy and Tandus dialogue consumers use the shared AI request/provider path. AIAndSpeechOrchestrator coordinates the application-facing requests; AIServiceHost and AIService dispatch through LLMProviderRegistry to OllamaLLMProvider.

The provider uses asynchronous Unity web requests and supports request timeouts and cancellation. Consumers keep their own prompt text, model settings, response mode, and context. Hangman classification uses its structured response path; character dialogue remains free text. This shares networking without blending the Toy, Tandus, and game personalities.

## Speech generation and playback

RobotSpeechEngine and Robot2SpeechEngine keep the robots' separate speech queues and scheduling policies. SpeechOrchestrationService routes requests to the appropriate engine. Each TTS manager retains its robot-specific settings and playback callbacks, while KokoroTtsProvider shares HTTP generation and WAV decoding.

RobotVoiceManager coordinates Unity AudioSources. Audio generation and playback remain distinct stages: a clip is generated first, then the matching robot's playback path handles it. Queue ordering, priorities, and voice configuration remain per robot.

## External boundaries

| Capability | Unity component | External boundary |
| --- | --- | --- |
| Live audience events | TikTokLiveBridge and TikTokBridge | TikTokLiveUnity package and TikTok LIVE |
| Language-model responses | AIService and OllamaLLMProvider | Local Ollama HTTP API; model selection is configured by consumers |
| Speech audio | KokoroTtsProvider and robot TTS managers | Local Kokoro HTTP services |
| Toy movement | ToyBluetoothClient | Loopback TCP to the Windows ToyBLEBridge, then BLE UART |
| Tandus movement | TandusMovementController | Configured Tandus device HTTP interface |
| Tandus visor emotion | TandusVisorController | Loopback HTTP to TandusMcpBridge.py, then XiaoZhi MCP |
| Gift-driven environment | LiveGardenManager | TikTok gift events routed through the live bridge |

Unity coordinates game state and requests. The Python and .NET bridges own their transport-side work; firmware and device behavior sit outside the Unity project.

## Scene and runtime limits

In the full local project, the enabled build scene is `Assets/Scenes/AIPoweredLiveGaming_CameraStudio.unity`; `HangmanScene` is present but disabled in build settings. The public source snapshot omits both scenes and imported presentation assets, so the diagrams describe architecture rather than a playable clone.

The local services are separate installations, and model/server versions are not all pinned by the Unity project. A clean-clone build and a live hardware/TikTok integration run still need to be verified on a configured machine.