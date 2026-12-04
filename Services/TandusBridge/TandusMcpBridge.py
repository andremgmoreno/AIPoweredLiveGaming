#!/usr/bin/env python3
"""Local-only Unity -> XiaoZhi MCP bridge for Tandus visor emotions.

The XiaoZhi Custom Theme URL is requested with hidden input. Its token stays
in this process and is never sent to Unity. The HTTP server binds to localhost.
"""

from __future__ import annotations

import getpass
import json
import os
import re
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.error import HTTPError, URLError
from urllib.parse import unquote
from urllib.request import Request, urlopen

MCP_URL = "https://xiaozhi.me/api/messaging/device/tools/call"
HOST = "127.0.0.1"
PORT = 8766

# Keep the upstream timeout shorter than Unity's local HTTP timeout.
REMOTE_TIMEOUT_SECONDS = 8
MAX_BODY_BYTES = 2048

ALLOWED_EMOTIONS = {
    "happy", "laughing", "funny", "loving", "embarrassed", "confident",
    "delicious", "sad", "crying", "sleepy", "silly", "angry",
    "surprised", "shocked", "thinking", "winking", "relaxed", "confused",
    "neutral", "cool", "kissy", "speaking",
}

# The ESP-HI 2.5.4 pack has no dedicated speaking asset.
DEVICE_EMOTION_ALIASES = {"speaking": "happy"}


def extract_token(custom_theme_url: str) -> str:
    match = re.search(r"[?&]token=([^&#]+)", custom_theme_url.strip())
    if not match:
        raise ValueError("A URL informada nao contem o parametro token=.")

    token = unquote(match.group(1)).strip()
    if not token:
        raise ValueError("O token extraido esta vazio.")

    return token


class SafeThreadingHTTPServer(ThreadingHTTPServer):
    # Worker threads must not prevent clean process shutdown.
    daemon_threads = True
    allow_reuse_address = True


class BridgeHandler(BaseHTTPRequestHandler):
    server_version = "TandusMcpBridge/1.3"
    sys_version = ""

    def log_message(self, fmt: str, *args) -> None:
        # Never log request headers, credentials, or full payloads.
        print("[TANDUS BRIDGE] " + (fmt % args))

    def _send_json(self, status: int, payload: dict) -> None:
        """Send JSON safely, even if Unity has already timed out and disconnected."""
        data = json.dumps(payload, ensure_ascii=False).encode("utf-8")

        try:
            self.send_response(status)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(data)))
            self.send_header("Cache-Control", "no-store")
            # No CORS headers: this endpoint is for the native Unity desktop app.
            self.end_headers()
            self.wfile.write(data)
            self.wfile.flush()
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError, OSError) as exc:
            print(f"[TANDUS BRIDGE] Client disconnected before response ({type(exc).__name__}).")

    def do_GET(self) -> None:
        if self.path == "/health":
            self._send_json(
                200,
                {"success": True, "bridge": "ready", "host": HOST, "port": PORT},
            )
            return

        self._send_json(404, {"success": False, "error": "not_found"})

    def do_POST(self) -> None:
        if self.path != "/emotion":
            self._send_json(404, {"success": False, "error": "not_found"})
            return

        # Reject browser-originated requests. Unity's native request has no Origin header.
        if self.headers.get("Origin"):
            self._send_json(403, {"success": False, "error": "browser_origin_not_allowed"})
            return

        try:
            length = int(self.headers.get("Content-Length", "0"))
        except (TypeError, ValueError):
            length = 0

        if length <= 0 or length > MAX_BODY_BYTES:
            self._send_json(400, {"success": False, "error": "invalid_content_length"})
            return

        try:
            raw = self.rfile.read(length)
            if len(raw) != length:
                self._send_json(400, {"success": False, "error": "incomplete_request_body"})
                return

            payload = json.loads(raw.decode("utf-8"))
            if not isinstance(payload, dict):
                raise ValueError("JSON body must be an object")

            emotion = str(payload.get("emotion", "")).strip().lower()
        except (UnicodeDecodeError, json.JSONDecodeError, AttributeError, ValueError, OSError) as exc:
            self._send_json(
                400,
                {"success": False, "error": "invalid_json", "details": str(exc)[:300]},
            )
            return

        if emotion not in ALLOWED_EMOTIONS:
            self._send_json(
                400,
                {
                    "success": False,
                    "error": "unsupported_emotion",
                    "allowed": sorted(ALLOWED_EMOTIONS),
                },
            )
            return

        token = self.server.xiaozhi_token  # type: ignore[attr-defined]
        device_emotion = DEVICE_EMOTION_ALIASES.get(emotion, emotion)

        mcp_payload = {
            "name": "self.display.set_emotion",
            "arguments": {"emotion": device_emotion},
        }
        body = json.dumps(mcp_payload, separators=(",", ":")).encode("utf-8")

        upstream_request = Request(
            MCP_URL,
            data=body,
            headers={
                "Authorization": f"Bearer {token}",
                "Content-Type": "application/json",
                "Accept": "application/json",
            },
            method="POST",
        )

        try:
            with urlopen(upstream_request, timeout=REMOTE_TIMEOUT_SECONDS) as response:
                remote_text = response.read(65536).decode("utf-8", errors="replace")
                remote = json.loads(remote_text)

        except HTTPError as exc:
            try:
                detail = exc.read(65536).decode("utf-8", errors="replace")
            except OSError:
                detail = "Could not read upstream error response."

            self._send_json(
                502,
                {
                    "success": False,
                    "error": "xiaozhi_http_error",
                    "upstream_status": exc.code,
                    "details": detail[:1000],
                },
            )
            return

        except (URLError, TimeoutError, OSError, json.JSONDecodeError) as exc:
            self._send_json(
                502,
                {
                    "success": False,
                    "error": "xiaozhi_request_failed",
                    "details": f"{type(exc).__name__}: {str(exc)[:400]}",
                },
            )
            return

        except Exception as exc:
            # A malformed/unexpected upstream response must not terminate the bridge.
            self._send_json(
                502,
                {
                    "success": False,
                    "error": "unexpected_upstream_error",
                    "details": f"{type(exc).__name__}: {str(exc)[:400]}",
                },
            )
            return

        if not isinstance(remote, dict):
            self._send_json(
                502,
                {"success": False, "error": "invalid_upstream_response"},
            )
            return

        if remote.get("success") is True and remote.get("data") is True:
            print(
                f"[TANDUS BRIDGE] Emotion confirmed: {emotion} "
                f"(device={device_emotion})"
            )
            self._send_json(
                200,
                {
                    "success": True,
                    "emotion": emotion,
                    "device_emotion": device_emotion,
                    "upstream": remote,
                },
            )
        else:
            self._send_json(
                502,
                {
                    "success": False,
                    "error": "xiaozhi_did_not_confirm_emotion",
                    "upstream": remote,
                },
            )


def main() -> int:
    print("Tandus MCP Bridge v1.3")
    print("Este servidor fica acessivel somente neste computador (127.0.0.1).")

    # The launcher sets this variable inside the Tandus terminal's own
    # PowerShell runner immediately before starting Python. This avoids relying
    # on Windows Terminal inheriting the parent launcher's environment.
    secrets_file = os.environ.pop("AI_POWERED_LIVE_GAMING_SECRETS_FILE", os.environ.pop("TOYTANDO_SECRETS_FILE", "")).strip()
    custom_theme_url = ""

    if secrets_file:
        try:
            with open(secrets_file, "r", encoding="utf-8") as handle:
                local_secrets = json.load(handle)
            if isinstance(local_secrets, dict):
                custom_theme_url = str(
                    local_secrets.get("tandusCustomThemeUrl", "")
                ).strip()
            local_secrets = None
        except (OSError, json.JSONDecodeError, UnicodeDecodeError):
            print("ERRO: configuracao local de credenciais nao pode ser lida; valores omitidos.")
            return 2
    else:
        # Compatibility path until the owner completes credential rotation.
        custom_theme_url = os.environ.pop("TANDUS_CUSTOM_THEME_URL", "").strip()
    if not custom_theme_url:
        print("ERRO: URL do Custom Theme nao recebida do launcher.")
        print("Abra Start-AIPoweredLiveGaming.ps1 e preencha $TandusCustomThemeUrl com a URL completa (incluindo token=...).")
        print("A bridge foi encerrada sem solicitar entrada manual.")
        return 2

    try:
        print("Custom Theme URL recebida do launcher; valor oculto.")
        token = extract_token(custom_theme_url)
        print("Credencial carregada via launcher.")
    except ValueError as exc:
        print(f"Erro na configuracao do Tandus: {exc}")
        return 1
    finally:
        # Clear the URL variable as soon as token extraction has completed.
        custom_theme_url = ""

    server = SafeThreadingHTTPServer((HOST, PORT), BridgeHandler)
    server.xiaozhi_token = token  # type: ignore[attr-defined]
    token = ""

    print(f"Bridge pronto: http://{HOST}:{PORT}")
    print('Unity endpoint: POST http://127.0.0.1:8765/emotion  {"emotion":"happy"}')
    print("Health check:   http://127.0.0.1:8765/health")
    print("Timeout XiaoZhi: 8 segundos.")
    print("Deixe esta janela aberta enquanto o Unity estiver usando o visor.")
    print("Pressione Ctrl+C para encerrar.\n")

    try:
        server.serve_forever(poll_interval=0.25)
    except KeyboardInterrupt:
        print("\nEncerrando Tandus MCP Bridge...")
    finally:
        server.xiaozhi_token = ""  # type: ignore[attr-defined]
        server.server_close()

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
