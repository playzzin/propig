"""Private stdin/stdout adapter for the desktop voice panel. No tool execution."""

import base64
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import time

BASE = Path(os.environ["LOCALAPPDATA"]) / "Geuttun" / "OpenJarvis"
STATE = BASE / "state"
URL = "http://127.0.0.1:18319"
MODEL = "geuttun-qwen3"
os.environ.update(
    OPENJARVIS_HOME=str(STATE),
    OPENJARVIS_CONFIG=str(STATE / "config.toml"),
    HF_HUB_OFFLINE="1",
    HF_HUB_DISABLE_TELEMETRY="1",
    NO_PROXY="localhost,127.0.0.1",
    no_proxy="localhost,127.0.0.1",
    DO_NOT_TRACK="1",
)
from openjarvis.engine.openai_compat_engines import LlamaCppEngine
from openjarvis.core.types import Message, Role
from faster_whisper import WhisperModel
import numpy as np


def local_engine():
    token = (STATE / "local.key").read_text(encoding="utf8").strip()
    if len(token) != 64:
        raise RuntimeError("configuration")
    with socket.socket() as sock:
        sock.settimeout(0.3)
        cold = sock.connect_ex(("127.0.0.1", 18319)) != 0
    if cold:
        subprocess.Popen([
            str(BASE / "llama" / "llama-server.exe"),
            "-m", "models/Qwen3-4B-Q4_K_M.gguf", "--alias", MODEL,
            "--host", "127.0.0.1", "--port", "18319",
            "--api-key-file", "state/local.key", "--no-webui", "--no-ui-mcp-proxy",
            "--reasoning", "off", "-c", "4096", "-t", "7", "-tb", "12",
            "-np", "1", "-ngl", "0", "--log-disable",
        ], cwd=BASE, creationflags=subprocess.CREATE_NO_WINDOW, stdin=subprocess.DEVNULL,
           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    engine = LlamaCppEngine(host=URL, api_key=token, timeout=18)
    for _ in range(60):
        if engine.health() and MODEL in engine.list_models():
            return engine
        time.sleep(0.25)
    engine.close()
    raise RuntimeError("offline")


class LocalSession:
    def __init__(self):
        self.engine = local_engine()
        self.speech = WhisperModel(
            str(BASE / "models" / "speech"), device="cpu", compute_type="int8",
            local_files_only=True, cpu_threads=6,
        )
        self.history = []
        self.last = 0.0

    def transcribe(self, value):
        data = base64.b64decode(value, validate=True)
        if not 12800 <= len(data) <= 384000 or len(data) % 2:
            return ""
        samples = np.frombuffer(data, dtype="<i2").astype(np.float32) / 32768
        if np.max(np.abs(samples)) < 0.008:
            return ""
        parts, _ = self.speech.transcribe(
            samples, language="ko", temperature=0.0, beam_size=3,
            condition_on_previous_text=False, without_timestamps=True, vad_filter=True,
            vad_parameters={"min_silence_duration_ms": 400, "min_speech_duration_ms": 180},
        )
        return " ".join(p.text.strip() for p in parts
                        if p.no_speech_prob < 0.65 and p.avg_logprob > -1.1)[:360].strip()

    def handle(self, request):
        # A new turn never receives stale context, command history or screen contents.
        if time.monotonic() - self.last > 45 or request.get("reset"):
            self.history.clear()
        if request.get("clear"):
            self.history.clear()
            return {"state": "cleared"}
        text = self.transcribe(request["pcm"]) if "pcm" in request else request.get("text", "")
        if not isinstance(text, str) or not text.strip() or len(text) > 360:
            return {"state": "unclear"}
        prompt = ("너는 사용자의 PC에서만 대화하는 한국어 비서 자비스야. "
                  "자연스럽고 정확한 존댓말로 두 문장 이내로 답해. 인사나 자기소개는 묻는 경우만 해. "
                  "기기나 화면을 볼 수 없고 명령을 실행할 수 없어. 실제로 실행했다고 말하지 마. "
                  "화면 조작을 요청하면 '스카이다이브 시작'이라고 말하도록 안내해. "
                  "현재 PC 시각은 " + time.strftime("%Y년 %m월 %d일 %H시 %M분") + "이야. /no_think")
        user = Message(role=Role.USER, content=text.strip())
        result = self.engine.generate(
            [Message(role=Role.SYSTEM, content=prompt), *self.history, user],
            model=MODEL, temperature=0.15, max_tokens=145,
        )
        reply = result["content"].strip()
        if not reply or "<think>" in reply or result.get("finish_reason") == "length":
            return {"state": "incomplete"}
        self.history = (self.history + [user, Message(role=Role.ASSISTANT, content=reply)])[-6:]
        self.last = time.monotonic()
        return {"state": "ok", "heard": text, "answer": reply[:440]}


def write(value):
    print(json.dumps(value, ensure_ascii=False), flush=True)


def main():
    session = LocalSession()
    write({"state": "ready"})
    try:
        for line in sys.stdin:
            try:
                if len(line) > 530000:
                    raise ValueError()
                write(session.handle(json.loads(line)))
            except Exception:
                write({"state": "failed"})
            finally:
                line = ""
    finally:
        session.engine.close()


if __name__ == "__main__":
    main()
