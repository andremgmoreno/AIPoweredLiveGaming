# Third-party notices and licensing status

This inventory is based on the Unity manifest, checked-in files, local package cache, and upstream project license pages consulted during publication preparation. It is not a legal determination. A project-level `LICENSE` has intentionally **not** been created. Confirm first-party ownership and all redistribution rights before selecting one.

## First-party material

The Unity scripts, scenes, bridge source, startup tooling, and project-specific documentation appear to be application-specific project material. The workspace does not establish authorship/assignment for every contribution. Confirm ownership and permission from all contributors before licensing or public distribution.

## Dependencies and external services

| Item | Evidence and status | Distribution action |
|---|---|---|
| Unity 2022.3.62f3 and Unity packages | Version and packages are recorded in `ProjectSettings/ProjectVersion.txt` and `Packages/manifest.json`. Unity package terms vary by package and Unity’s applicable terms. | Keep package manifest and lock file. Review applicable Unity package terms; do not vendor PackageCache. |
| `com.netpyoung.webp` 0.3.22 | Git dependency. Upstream repository identifies an MIT license; its README also identifies bundled libwebp code as BSD. [Pinned package license](https://github.com/netpyoung/unity.webp/blob/0.3.22/LICENSE.md), [upstream repository](https://github.com/netpyoung/unity.webp). | Preserve upstream notices and verify native/plugin components at the pinned revision before redistributing binaries. |
| TikTokLiveUnity | Git dependency in the manifest. The package source/cache contains third-party code and a compiler-services notice; upstream repository includes `LICENSE.md` and third-party notices. Upstream states the library is unofficial and unaffiliated with TikTok/ByteDance. [Upstream project](https://github.com/frankvHoof93/TikTokLiveSharp). | Verify the exact license and third-party notices for the resolved lockfile commit. Keep it as a package dependency rather than copying cache output. Review TikTok platform terms separately. |
| XiaoZhi ESP32 firmware | The local development copy contains a firmware tree with a root MIT license and many managed components with their own license files. That firmware tree is excluded from the public source showcase. The project uses XiaoZhi MCP remotely; it does not need to redistribute firmware to document the Unity bridge. | Prefer a link to upstream firmware. If the tree/archive is retained, preserve all notices and audit component-level terms before distribution. |
| Kokoro code/server | The Unity project calls external local HTTP servers; server source/runtime is not pinned or bundled as a dependency here. Upstream Kokoro source is Apache-2.0. [Upstream license](https://github.com/hexgrad/kokoro/blob/main/LICENSE). | Identify the exact local Kokoro distribution, model, voice assets, and runtime dependencies. The server package may include additional components with different licenses; do not redistribute an unidentified installation. |
| Qwen model | Source config selects `qwen3.5:4b-q4_K_M-cpu` through Ollama. The official Qwen3.5-4B model page lists Apache-2.0, but the exact Ollama tag/quantization provenance must be checked. [Official model page](https://huggingface.co/Qwen/Qwen3.5-4B). | Do not include weights. Document the exact model artifact and its license once the Ollama tag is matched to a source model/revision. Review Ollama’s own terms separately. |
| Fonts | Liberation Sans OFL text is present. Montserrat and Cinzel font assets also exist, but their exact source/license notices were not verified in this project. | Retain the Liberation Sans notice. Verify each other font’s license/attribution before redistributing. |
| EmojiOne | An attribution note exists in TextMesh Pro assets and directs users to review EmojiOne terms. | Verify the exact asset/version license and preserve required attribution before public distribution. |
| Project art, sprites, audio, imported files | Asset ownership/author metadata is incomplete from this inspection. | Create a per-asset attribution/rights list. Exclude content whose redistribution rights cannot be verified. |

## Review checklist

- Confirm rights for all first-party code and obtain contributor permission where needed.
- Check licenses at the exact package commit/version in `packages-lock.json`, not only the upstream default branch.
- Preserve upstream license/notice files for all redistributed source and binaries.
- Review XiaoZhi managed components individually if firmware is included.
- Identify exact Kokoro runtime, model/voice assets, Qwen quantization, and Ollama distribution.
- Verify fonts, emojis, illustrations, sprites, music, sound effects, and all other imported assets.
- Only after those checks, select a project license and add a root `LICENSE` file.
