"""Embedded in the optional Windows remote. One pinned receiver, no discovery or server."""
import json
import re
import sys
import threading
import time
from pathlib import Path


def send_video(tv, video_id):
    from pychromecast.controllers.youtube import YOUTUBE_NAMESPACE
    from pychromecast.config import APP_YOUTUBE
    from pychromecast.quick_play import quick_play

    # Android TV can advertise YouTube before its Cast receiver can accept an ID.
    # Starting the receiver does not itself establish that playback has started.
    if YOUTUBE_NAMESPACE not in tv.socket_client.app_namespaces:
        tv.start_app(APP_YOUTUBE, timeout=7)
    deadline = time.monotonic() + 6
    while YOUTUBE_NAMESPACE not in tv.socket_client.app_namespaces:
        if time.monotonic() >= deadline:
            raise TimeoutError()
        time.sleep(.15)
    quick_play(tv, "youtube", {"media_id": video_id}, timeout=6)


def read_media(tv, selected):
    # A long-lived Cast socket can hold the idle record from the previous app.
    # Read a new media response before displaying a title or claiming a match.
    app = tv.app_display_name
    if app not in {"YouTube", "YouTube Music", "Netflix"}:
        return {}
    if "urn:x-cast:com.google.cast.media" not in tv.socket_client.app_namespaces:
        return {"app": app}
    complete = threading.Event()
    status = {}

    def receive(ok, data):
        if ok and isinstance(data, dict) and data.get("status"):
            status.update(data["status"][0])
        complete.set()

    tv.media_controller.update_status(callback_function=receive)
    if not complete.wait(2) or tv.app_display_name != app:
        return {}
    state = status.get("playerState")
    if state not in {"PLAYING", "PAUSED", "BUFFERING"}:
        return {"app": app}
    media = status.get("media") or {}
    title = (media.get("metadata") or {}).get("title")
    return {"app": app, "state": state, "title": str(title or "")[:180],
            "matched": bool(selected and state == "PLAYING" and media.get("contentId") == selected)}


def command(tv, request, paired, reading, play=send_video, selected=None):
    if request != "status" and not re.fullmatch(r"[A-Za-z0-9_-]{11}", request):
        raise ValueError()
    if not paired(tv):
        raise RuntimeError()
    # Existing local adapter rejects standby, non-master audio and wrong hardware.
    reading(tv)
    if request != "status":
        play(tv, request)
        return {"sent": True}
    return read_media(tv, selected)


def serve():
    # -I prevents user site packages / PYTHONPATH from choosing the TV driver.
    sys.path.insert(0, str(Path.cwd()))
    from cast_audio import watch_tv, validated, current

    connection = device = selected = None
    try:
        for line in sys.stdin:
            try:
                if device is None:
                    connection = watch_tv()
                    device = connection.__enter__()
                    time.sleep(.35)
                request = line.rstrip("\r\n")
                if request != "status":
                    selected = None
                result = command(device, request, validated, current, selected=selected)
                if request == "status":
                    # Host stays in the native process, never in the search browser or dashboard file.
                    result["host"] = device.cast_info.host
                if result.get("sent"):
                    selected = request
            except Exception:
                result = None
                if device is not None:
                    connection.__exit__(None, None, None)
                device = None
            print(json.dumps(result, ensure_ascii=True), flush=True)
    finally:
        if device is not None:
            connection.__exit__(None, None, None)


if __name__ == "__main__":
    serve()
