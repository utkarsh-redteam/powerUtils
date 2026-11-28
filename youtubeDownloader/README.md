# YouTube Downloader

A simple, elegant desktop YouTube downloader built with Python and `customtkinter`.

## Features

- **Automatic `yt-dlp` setup**: Checks for `yt-dlp` on startup and installs it automatically if missing (via `uv`, `pip`, or standalone `yt-dlp.exe` on Windows).
- **Live video preview**: Fetches title, channel, and duration when you paste a YouTube link.
- **Format & quality presets**:
  - `MP4 (Best Quality)`, `MP4 (1080p)`, `MP4 (720p)`, `MP4 (480p)`
  - `MP3 (320 kbps)`, `MP3 (192 kbps)`
  - `M4A (Best Audio)`, `WAV (Lossless Audio)`, `WEBM (Best Quality)`
- **Destination picker**: Browse for any folder or open your current save folder directly.
- **Live progress & cancellation**: Real-time percentage, speed, and ETA with cancel support.

## Quick Start

Double-click `run.bat` on Windows, or run:

```powershell
.venv\Scripts\python.exe app.py
```

## Running Tests

```powershell
.venv\Scripts\python.exe -m pytest -v
```
