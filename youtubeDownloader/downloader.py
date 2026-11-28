"""Backend logic for YouTube downloading and automatic yt-dlp setup."""

from __future__ import annotations

import json
import os
import re
import shutil
import subprocess
import sys
import threading
import urllib.request
from dataclasses import dataclass
from pathlib import Path
from typing import Callable
from urllib.parse import urlparse

APP_DIR = Path(__file__).resolve().parent
LOCAL_BIN_DIR = APP_DIR / "bin"

YT_DLP_WINDOWS_RELEASE_URL = (
    "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe"
)

YOUTUBE_HOSTS = {
    "youtube.com",
    "www.youtube.com",
    "m.youtube.com",
    "music.youtube.com",
    "youtu.be",
    "www.youtu.be",
    "youtube-nocookie.com",
    "www.youtube-nocookie.com",
}

FORMAT_PRESETS: dict[str, list[str]] = {
    "MP4 (Best Quality)": [
        "-f",
        "bv*[ext=mp4]+ba[ext=m4a]/b[ext=mp4]/bv*+ba/b",
        "--merge-output-format",
        "mp4",
    ],
    "MP4 (1080p)": [
        "-f",
        "bv*[height<=1080][ext=mp4]+ba[ext=m4a]/b[height<=1080][ext=mp4]/bv*[height<=1080]+ba/b[height<=1080]",
        "--merge-output-format",
        "mp4",
    ],
    "MP4 (720p)": [
        "-f",
        "bv*[height<=720][ext=mp4]+ba[ext=m4a]/b[height<=720][ext=mp4]/bv*[height<=720]+ba/b[height<=720]",
        "--merge-output-format",
        "mp4",
    ],
    "MP4 (480p)": [
        "-f",
        "bv*[height<=480][ext=mp4]+ba[ext=m4a]/b[height<=480][ext=mp4]/bv*[height<=480]+ba/b[height<=480]",
        "--merge-output-format",
        "mp4",
    ],
    "MP3 (320 kbps)": [
        "-x",
        "--audio-format",
        "mp3",
        "--audio-quality",
        "0",
    ],
    "MP3 (192 kbps)": [
        "-x",
        "--audio-format",
        "mp3",
        "--audio-quality",
        "5",
    ],
    "M4A (Best Audio)": [
        "-x",
        "--audio-format",
        "m4a",
        "--audio-quality",
        "0",
    ],
    "WAV (Lossless Audio)": [
        "-x",
        "--audio-format",
        "wav",
    ],
    "WEBM (Best Quality)": [
        "-f",
        "bv*+ba/b",
        "--merge-output-format",
        "webm",
    ],
}

_PROGRESS_RE = re.compile(
    r"\[download\]\s+(?P<percent>\d+(?:\.\d+)?)%"
    r"(?:\s+of\s+~?\s*(?P<size>\S+))?"
    r"(?:\s+at\s+(?P<speed>\S+))?"
    r"(?:\s+ETA\s+(?P<eta>\S+))?"
)


@dataclass(frozen=True)
class DownloadProgress:
    """Parsed progress snapshot from yt-dlp output."""

    percent: float
    speed: str = ""
    eta: str = ""
    size: str = ""


@dataclass(frozen=True)
class VideoInfo:
    """Basic metadata for a YouTube video or playlist."""

    title: str
    uploader: str
    duration_str: str
    is_playlist: bool = False


def _subprocess_flags() -> dict:
    """Return platform-specific subprocess kwargs to hide console windows on Windows."""
    if sys.platform == "win32":
        return {"creationflags": subprocess.CREATE_NO_WINDOW}
    return {}


def is_valid_youtube_url(url: str) -> bool:
    """Return True if the string looks like an HTTP(S) YouTube URL."""
    cleaned = url.strip()
    if not cleaned:
        return False
    try:
        parsed = urlparse(cleaned)
    except ValueError:
        return False
    if parsed.scheme not in {"http", "https"}:
        return False
    host = (parsed.hostname or "").lower()
    return host in YOUTUBE_HOSTS


def format_duration(seconds: int | float | None) -> str:
    """Format seconds into HH:MM:SS or MM:SS."""
    if seconds is None:
        return "Unknown"
    total = max(0, int(seconds))
    hours, rem = divmod(total, 3600)
    minutes, secs = divmod(rem, 60)
    if hours:
        return f"{hours}:{minutes:02d}:{secs:02d}"
    return f"{minutes}:{secs:02d}"


def find_yt_dlp() -> list[str] | None:
    """Locate an existing yt-dlp executable or Python module."""
    exe_on_path = shutil.which("yt-dlp")
    if exe_on_path:
        return [exe_on_path]

    local_name = "yt-dlp.exe" if sys.platform == "win32" else "yt-dlp"
    local_exe = LOCAL_BIN_DIR / local_name
    if local_exe.is_file():
        return [str(local_exe)]

    try:
        proc = subprocess.run(
            [sys.executable, "-m", "yt_dlp", "--version"],
            capture_output=True,
            text=True,
            timeout=10,
            **_subprocess_flags(),
        )
        if proc.returncode == 0:
            return [sys.executable, "-m", "yt_dlp"]
    except (OSError, subprocess.SubprocessError):
        pass

    return None


def find_ffmpeg() -> str | None:
    """Locate ffmpeg on PATH or in local bin/."""
    exe_on_path = shutil.which("ffmpeg")
    if exe_on_path:
        return exe_on_path

    local_name = "ffmpeg.exe" if sys.platform == "win32" else "ffmpeg"
    local_exe = LOCAL_BIN_DIR / local_name
    if local_exe.is_file():
        return str(local_exe)

    return None


def install_yt_dlp(
    status_callback: Callable[[str], None] | None = None,
) -> list[str]:
    """Ensure yt-dlp is installed, installing it automatically if missing."""
    existing = find_yt_dlp()
    if existing:
        return existing

    if status_callback:
        status_callback("yt-dlp not found. Installing automatically...")

    # 1. Try uv pip install into current environment if uv is available
    uv_exe = shutil.which("uv")
    if uv_exe:
        try:
            proc = subprocess.run(
                [uv_exe, "pip", "install", "--python", sys.executable, "yt-dlp"],
                capture_output=True,
                text=True,
                timeout=120,
                **_subprocess_flags(),
            )
            if proc.returncode == 0:
                found = find_yt_dlp()
                if found:
                    return found
        except (OSError, subprocess.SubprocessError):
            pass

    # 2. Try pip install in current Python environment
    try:
        proc = subprocess.run(
            [sys.executable, "-m", "pip", "install", "--upgrade", "yt-dlp"],
            capture_output=True,
            text=True,
            timeout=120,
            **_subprocess_flags(),
        )
        if proc.returncode == 0:
            found = find_yt_dlp()
            if found:
                return found
    except (OSError, subprocess.SubprocessError):
        pass

    # 3. Fallback on Windows: download standalone yt-dlp.exe into bin/
    if sys.platform == "win32":
        if status_callback:
            status_callback("Downloading standalone yt-dlp.exe...")
        LOCAL_BIN_DIR.mkdir(parents=True, exist_ok=True)
        target = LOCAL_BIN_DIR / "yt-dlp.exe"
        urllib.request.urlretrieve(YT_DLP_WINDOWS_RELEASE_URL, target)
        if target.is_file():
            return [str(target)]

    raise RuntimeError(
        "Could not automatically install yt-dlp. "
        "Please install it manually with: pip install yt-dlp"
    )


def parse_progress_line(line: str) -> DownloadProgress | None:
    """Parse a yt-dlp progress line into a DownloadProgress object."""
    match = _PROGRESS_RE.search(line)
    if not match:
        return None
    percent = float(match.group("percent"))
    return DownloadProgress(
        percent=max(0.0, min(100.0, percent)),
        size=(match.group("size") or "").strip(),
        speed=(match.group("speed") or "").strip(),
        eta=(match.group("eta") or "").strip(),
    )


def build_yt_dlp_command(
    yt_dlp_cmd: list[str],
    url: str,
    output_dir: str | Path,
    format_label: str,
    allow_playlist: bool = False,
    ffmpeg_path: str | None = None,
) -> list[str]:
    """Build the full yt-dlp CLI command for the requested format."""
    if format_label not in FORMAT_PRESETS:
        raise ValueError(f"Unsupported format preset: {format_label}")

    out_dir = Path(output_dir)
    output_template = str(out_dir / "%(title)s.%(ext)s")

    cmd = [
        *yt_dlp_cmd,
        "--newline",
        "--progress",
        "--no-warnings",
        "-o",
        output_template,
    ]
    if not allow_playlist:
        cmd.append("--no-playlist")
    if ffmpeg_path:
        cmd.extend(["--ffmpeg-location", ffmpeg_path])

    cmd.extend(FORMAT_PRESETS[format_label])
    cmd.append(url.strip())
    return cmd


def fetch_video_info(yt_dlp_cmd: list[str], url: str) -> VideoInfo:
    """Fetch video metadata without downloading media."""
    cmd = [
        *yt_dlp_cmd,
        "--dump-single-json",
        "--no-playlist",
        "--skip-download",
        "--no-warnings",
        url.strip(),
    ]
    proc = subprocess.run(
        cmd,
        capture_output=True,
        text=True,
        timeout=30,
        **_subprocess_flags(),
    )
    if proc.returncode != 0:
        err = (proc.stderr or proc.stdout or "Failed to fetch video info").strip()
        raise RuntimeError(err.splitlines()[-1])

    data = json.loads(proc.stdout)
    is_playlist = data.get("_type") == "playlist"
    title = data.get("title") or "Untitled Video"
    uploader = data.get("uploader") or data.get("channel") or "Unknown Channel"
    duration_str = (
        f"{len(data.get('entries', []))} items"
        if is_playlist
        else format_duration(data.get("duration"))
    )
    return VideoInfo(
        title=title,
        uploader=uploader,
        duration_str=duration_str,
        is_playlist=is_playlist,
    )


def run_download(
    yt_dlp_cmd: list[str],
    url: str,
    output_dir: str | Path,
    format_label: str,
    allow_playlist: bool = False,
    ffmpeg_path: str | None = None,
    progress_callback: Callable[[DownloadProgress], None] | None = None,
    log_callback: Callable[[str], None] | None = None,
    cancel_event: threading.Event | None = None,
) -> None:
    """Execute yt-dlp download and stream progress updates."""
    out_path = Path(output_dir)
    out_path.mkdir(parents=True, exist_ok=True)

    cmd = build_yt_dlp_command(
        yt_dlp_cmd=yt_dlp_cmd,
        url=url,
        output_dir=out_path,
        format_label=format_label,
        allow_playlist=allow_playlist,
        ffmpeg_path=ffmpeg_path,
    )

    proc = subprocess.Popen(
        cmd,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        bufsize=1,
        **_subprocess_flags(),
    )

    last_lines: list[str] = []
    assert proc.stdout is not None
    for raw_line in proc.stdout:
        if cancel_event and cancel_event.is_set():
            proc.terminate()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()
            raise InterruptedError("Download cancelled by user.")

        line = raw_line.strip()
        if not line:
            continue

        last_lines.append(line)
        if len(last_lines) > 20:
            last_lines.pop(0)

        progress = parse_progress_line(line)
        if progress and progress_callback:
            progress_callback(progress)
        elif log_callback:
            log_callback(line)

    return_code = proc.wait()
    if cancel_event and cancel_event.is_set():
        raise InterruptedError("Download cancelled by user.")

    if return_code != 0:
        detail = last_lines[-1] if last_lines else f"yt-dlp exited with code {return_code}"
        raise RuntimeError(detail)
