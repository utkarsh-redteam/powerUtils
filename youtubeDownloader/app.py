"""Simple, elegant desktop UI for YouTube Downloader."""

from __future__ import annotations

import os
import subprocess
import sys
import threading
import tkinter as tk
from pathlib import Path
from tkinter import filedialog, messagebox

import customtkinter as ctk

from downloader import (
    FORMAT_PRESETS,
    DownloadProgress,
    VideoInfo,
    fetch_video_info,
    find_ffmpeg,
    find_yt_dlp,
    install_yt_dlp,
    is_valid_youtube_url,
    run_download,
)

# Color palette (sleek dark slate with crisp accents)
BG_APP = "#0B1120"
BG_CARD = "#111827"
BG_INPUT = "#1E293B"
BORDER_SUBTLE = "#263244"
TEXT_PRIMARY = "#F8FAFC"
TEXT_MUTED = "#94A3B8"
ACCENT_RED = "#EF4444"
ACCENT_RED_HOVER = "#DC2626"
ACCENT_BLUE = "#3B82F6"
STATUS_OK = "#22C55E"
STATUS_WARN = "#F59E0B"
STATUS_ERR = "#EF4444"


class YouTubeDownloaderApp(ctk.CTk):
    """Main application window."""

    def __init__(self) -> None:
        super().__init__()

        ctk.set_appearance_mode("dark")
        ctk.set_default_color_theme("blue")

        self.title("YT Downloader")
        self.geometry("680x590")
        self.minsize(600, 540)
        self.configure(fg_color=BG_APP)

        self.yt_dlp_cmd: list[str] | None = None
        self.ffmpeg_path: str | None = None
        self.is_downloading = False
        self.cancel_event = threading.Event()
        self._info_fetch_token = 0

        self.url_var = tk.StringVar()
        self.format_var = tk.StringVar(value="MP4 (Best Quality)")
        self.dest_var = tk.StringVar(value=str(Path.home() / "Downloads"))
        self.playlist_var = tk.BooleanVar(value=False)

        self._build_ui()
        self.after(100, self._initialize_dependencies)

    def _build_ui(self) -> None:
        container = ctk.CTkFrame(self, fg_color="transparent")
        container.pack(fill="both", expand=True, padx=24, pady=20)

        # Header
        header = ctk.CTkFrame(container, fg_color="transparent")
        header.pack(fill="x", pady=(0, 14))

        title_col = ctk.CTkFrame(header, fg_color="transparent")
        title_col.pack(side="left")

        ctk.CTkLabel(
            title_col,
            text="YouTube Downloader",
            font=ctk.CTkFont(size=22, weight="bold"),
            text_color=TEXT_PRIMARY,
        ).pack(anchor="w")

        ctk.CTkLabel(
            title_col,
            text="Paste a link, pick a format, and save anywhere",
            font=ctk.CTkFont(size=12),
            text_color=TEXT_MUTED,
        ).pack(anchor="w")

        # Status pills (yt-dlp & ffmpeg)
        badges_col = ctk.CTkFrame(header, fg_color="transparent")
        badges_col.pack(side="right", anchor="ne")

        self.ytdlp_badge = ctk.CTkLabel(
            badges_col,
            text="● Checking yt-dlp...",
            font=ctk.CTkFont(size=11, weight="bold"),
            text_color=STATUS_WARN,
            fg_color=BG_CARD,
            corner_radius=12,
            padx=10,
            pady=4,
        )
        self.ytdlp_badge.pack(side="left", padx=(0, 6))

        self.ffmpeg_badge = ctk.CTkLabel(
            badges_col,
            text="● Checking ffmpeg...",
            font=ctk.CTkFont(size=11, weight="bold"),
            text_color=STATUS_WARN,
            fg_color=BG_CARD,
            corner_radius=12,
            padx=10,
            pady=4,
        )
        self.ffmpeg_badge.pack(side="left")

        # Main Card
        card = ctk.CTkFrame(
            container,
            fg_color=BG_CARD,
            corner_radius=16,
            border_width=1,
            border_color=BORDER_SUBTLE,
        )
        card.pack(fill="both", expand=True)

        inner = ctk.CTkFrame(card, fg_color="transparent")
        inner.pack(fill="both", expand=True, padx=20, pady=18)

        # 1. URL Row
        ctk.CTkLabel(
            inner,
            text="YouTube Link",
            font=ctk.CTkFont(size=13, weight="bold"),
            text_color=TEXT_PRIMARY,
        ).pack(anchor="w", pady=(0, 6))

        url_row = ctk.CTkFrame(inner, fg_color="transparent")
        url_row.pack(fill="x", pady=(0, 10))

        self.url_entry = ctk.CTkEntry(
            url_row,
            textvariable=self.url_var,
            placeholder_text="https://www.youtube.com/watch?v=...",
            height=40,
            fg_color=BG_INPUT,
            border_color=BORDER_SUBTLE,
            text_color=TEXT_PRIMARY,
            font=ctk.CTkFont(size=13),
            corner_radius=10,
        )
        self.url_entry.pack(side="left", fill="x", expand=True, padx=(0, 8))
        self.url_entry.bind("<KeyRelease>", lambda _e: self._on_url_changed())

        ctk.CTkButton(
            url_row,
            text="Paste",
            width=72,
            height=40,
            fg_color=BG_INPUT,
            hover_color="#334155",
            border_width=1,
            border_color=BORDER_SUBTLE,
            corner_radius=10,
            command=self._paste_from_clipboard,
        ).pack(side="left", padx=(0, 6))

        ctk.CTkButton(
            url_row,
            text="Clear",
            width=68,
            height=40,
            fg_color=BG_INPUT,
            hover_color="#334155",
            border_width=1,
            border_color=BORDER_SUBTLE,
            corner_radius=10,
            command=self._clear_url,
        ).pack(side="left")

        # Video Preview Strip
        preview_box = ctk.CTkFrame(
            inner,
            fg_color=BG_INPUT,
            corner_radius=10,
            border_width=1,
            border_color=BORDER_SUBTLE,
        )
        preview_box.pack(fill="x", pady=(0, 14))

        self.preview_title = ctk.CTkLabel(
            preview_box,
            text="Paste a YouTube link to preview video details",
            font=ctk.CTkFont(size=12, weight="bold"),
            text_color=TEXT_MUTED,
            anchor="w",
        )
        self.preview_title.pack(fill="x", padx=12, pady=(8, 2))

        self.preview_meta = ctk.CTkLabel(
            preview_box,
            text="Ready",
            font=ctk.CTkFont(size=11),
            text_color=TEXT_MUTED,
            anchor="w",
        )
        self.preview_meta.pack(fill="x", padx=12, pady=(0, 8))

        # 2. Format & Options Row
        fmt_row = ctk.CTkFrame(inner, fg_color="transparent")
        fmt_row.pack(fill="x", pady=(0, 14))

        fmt_left = ctk.CTkFrame(fmt_row, fg_color="transparent")
        fmt_left.pack(side="left", fill="x", expand=True, padx=(0, 12))

        ctk.CTkLabel(
            fmt_left,
            text="Format & Quality",
            font=ctk.CTkFont(size=13, weight="bold"),
            text_color=TEXT_PRIMARY,
        ).pack(anchor="w", pady=(0, 6))

        self.format_menu = ctk.CTkOptionMenu(
            fmt_left,
            variable=self.format_var,
            values=list(FORMAT_PRESETS.keys()),
            height=38,
            fg_color=BG_INPUT,
            button_color="#334155",
            button_hover_color="#475569",
            dropdown_fg_color=BG_INPUT,
            text_color=TEXT_PRIMARY,
            corner_radius=10,
            font=ctk.CTkFont(size=13),
        )
        self.format_menu.pack(fill="x")

        fmt_right = ctk.CTkFrame(fmt_row, fg_color="transparent")
        fmt_right.pack(side="right", anchor="s", pady=(0, 4))

        self.playlist_switch = ctk.CTkSwitch(
            fmt_right,
            text="Allow playlist",
            variable=self.playlist_var,
            font=ctk.CTkFont(size=12),
            text_color=TEXT_MUTED,
        )
        self.playlist_switch.pack(anchor="e")

        # 3. Destination Folder Row
        ctk.CTkLabel(
            inner,
            text="Save To",
            font=ctk.CTkFont(size=13, weight="bold"),
            text_color=TEXT_PRIMARY,
        ).pack(anchor="w", pady=(0, 6))

        dest_row = ctk.CTkFrame(inner, fg_color="transparent")
        dest_row.pack(fill="x", pady=(0, 18))

        self.dest_entry = ctk.CTkEntry(
            dest_row,
            textvariable=self.dest_var,
            height=38,
            fg_color=BG_INPUT,
            border_color=BORDER_SUBTLE,
            text_color=TEXT_PRIMARY,
            font=ctk.CTkFont(size=12),
            corner_radius=10,
        )
        self.dest_entry.pack(side="left", fill="x", expand=True, padx=(0, 8))

        ctk.CTkButton(
            dest_row,
            text="Browse...",
            width=92,
            height=38,
            fg_color=BG_INPUT,
            hover_color="#334155",
            border_width=1,
            border_color=BORDER_SUBTLE,
            corner_radius=10,
            command=self._browse_destination,
        ).pack(side="left", padx=(0, 6))

        ctk.CTkButton(
            dest_row,
            text="Open",
            width=68,
            height=38,
            fg_color=BG_INPUT,
            hover_color="#334155",
            border_width=1,
            border_color=BORDER_SUBTLE,
            corner_radius=10,
            command=self._open_destination,
        ).pack(side="left")

        # 4. Download Button + Progress
        self.download_btn = ctk.CTkButton(
            inner,
            text="Download",
            height=44,
            font=ctk.CTkFont(size=14, weight="bold"),
            fg_color=ACCENT_RED,
            hover_color=ACCENT_RED_HOVER,
            corner_radius=10,
            command=self._on_download_clicked,
        )
        self.download_btn.pack(fill="x", pady=(0, 12))

        self.progress_bar = ctk.CTkProgressBar(
            inner,
            height=10,
            corner_radius=5,
            fg_color=BG_INPUT,
            progress_color=ACCENT_BLUE,
        )
        self.progress_bar.set(0)
        self.progress_bar.pack(fill="x", pady=(0, 8))

        self.status_label = ctk.CTkLabel(
            inner,
            text="Initializing...",
            font=ctk.CTkFont(size=12),
            text_color=TEXT_MUTED,
            anchor="w",
        )
        self.status_label.pack(fill="x")

    # ------------------------------------------------------------------
    # Startup dependency check & auto-install
    # ------------------------------------------------------------------
    def _initialize_dependencies(self) -> None:
        def worker() -> None:
            ffmpeg = find_ffmpeg()
            self.ffmpeg_path = ffmpeg
            self.after(0, lambda: self._update_ffmpeg_badge(ffmpeg is not None))

            existing = find_yt_dlp()
            if existing:
                self.yt_dlp_cmd = existing
                self.after(0, lambda: self._on_ytdlp_ready(installed_now=False))
                return

            self.after(
                0,
                lambda: self.status_label.configure(
                    text="yt-dlp not found. Installing automatically...",
                    text_color=STATUS_WARN,
                ),
            )
            try:
                cmd = install_yt_dlp(
                    status_callback=lambda msg: self.after(
                        0, lambda m=msg: self.status_label.configure(text=m)
                    )
                )
                self.yt_dlp_cmd = cmd
                self.after(0, lambda: self._on_ytdlp_ready(installed_now=True))
            except Exception as exc:
                self.after(0, lambda e=exc: self._on_ytdlp_failed(str(e)))

        threading.Thread(target=worker, daemon=True).start()

    def _update_ffmpeg_badge(self, available: bool) -> None:
        if available:
            self.ffmpeg_badge.configure(text="● ffmpeg ready", text_color=STATUS_OK)
        else:
            self.ffmpeg_badge.configure(text="● ffmpeg missing", text_color=STATUS_WARN)

    def _on_ytdlp_ready(self, installed_now: bool) -> None:
        self.ytdlp_badge.configure(text="● yt-dlp ready", text_color=STATUS_OK)
        msg = (
            "yt-dlp installed successfully! Ready to download."
            if installed_now
            else "Ready to download."
        )
        self.status_label.configure(text=msg, text_color=TEXT_MUTED)
        if is_valid_youtube_url(self.url_var.get()):
            self._trigger_info_fetch()

    def _on_ytdlp_failed(self, err: str) -> None:
        self.ytdlp_badge.configure(text="● yt-dlp error", text_color=STATUS_ERR)
        self.status_label.configure(text=f"Setup error: {err}", text_color=STATUS_ERR)

    # ------------------------------------------------------------------
    # URL & Video Preview
    # ------------------------------------------------------------------
    def _paste_from_clipboard(self) -> None:
        try:
            text = self.clipboard_get().strip()
        except tk.TclError:
            return
        if text:
            self.url_var.set(text)
            self._on_url_changed()

    def _clear_url(self) -> None:
        self.url_var.set("")
        self._info_fetch_token += 1
        self.preview_title.configure(
            text="Paste a YouTube link to preview video details",
            text_color=TEXT_MUTED,
        )
        self.preview_meta.configure(text="Ready", text_color=TEXT_MUTED)

    def _on_url_changed(self) -> None:
        url = self.url_var.get().strip()
        if not url:
            self._clear_url()
            return
        if is_valid_youtube_url(url) and self.yt_dlp_cmd:
            self._trigger_info_fetch()

    def _trigger_info_fetch(self) -> None:
        url = self.url_var.get().strip()
        if not is_valid_youtube_url(url) or not self.yt_dlp_cmd:
            return

        self._info_fetch_token += 1
        token = self._info_fetch_token
        self.preview_title.configure(text="Fetching video info...", text_color=TEXT_MUTED)
        self.preview_meta.configure(text="Please wait", text_color=TEXT_MUTED)

        cmd = self.yt_dlp_cmd

        def worker() -> None:
            try:
                info = fetch_video_info(cmd, url)
                self.after(0, lambda: self._apply_video_info(token, info))
            except Exception:
                self.after(0, lambda: self._apply_video_info_error(token))

        threading.Thread(target=worker, daemon=True).start()

    def _apply_video_info(self, token: int, info: VideoInfo) -> None:
        if token != self._info_fetch_token:
            return
        self.preview_title.configure(text=info.title, text_color=TEXT_PRIMARY)
        self.preview_meta.configure(
            text=f"{info.uploader}  •  {info.duration_str}",
            text_color=TEXT_MUTED,
        )

    def _apply_video_info_error(self, token: int) -> None:
        if token != self._info_fetch_token:
            return
        self.preview_title.configure(
            text="Could not preview video (you can still try downloading)",
            text_color=TEXT_MUTED,
        )
        self.preview_meta.configure(text="", text_color=TEXT_MUTED)

    # ------------------------------------------------------------------
    # Destination Browser
    # ------------------------------------------------------------------
    def _browse_destination(self) -> None:
        initial = self.dest_var.get().strip() or str(Path.home() / "Downloads")
        if not Path(initial).exists():
            initial = str(Path.home())
        selected = filedialog.askdirectory(initialdir=initial, title="Select Download Folder")
        if selected:
            self.dest_var.set(selected)

    def _open_destination(self) -> None:
        folder = Path(self.dest_var.get().strip() or str(Path.home() / "Downloads"))
        folder.mkdir(parents=True, exist_ok=True)
        if sys.platform == "win32":
            os.startfile(str(folder))
        elif sys.platform == "darwin":
            subprocess.Popen(["open", str(folder)])
        else:
            subprocess.Popen(["xdg-open", str(folder)])

    # ------------------------------------------------------------------
    # Download Lifecycle
    # ------------------------------------------------------------------
    def _on_download_clicked(self) -> None:
        if self.is_downloading:
            self.cancel_event.set()
            self.status_label.configure(text="Cancelling...", text_color=STATUS_WARN)
            return

        if not self.yt_dlp_cmd:
            messagebox.showwarning(
                "yt-dlp Not Ready",
                "yt-dlp is still being set up or failed to install.",
            )
            return

        url = self.url_var.get().strip()
        if not is_valid_youtube_url(url):
            messagebox.showerror(
                "Invalid URL",
                "Please paste a valid YouTube link (youtube.com or youtu.be).",
            )
            return

        dest = self.dest_var.get().strip()
        if not dest:
            messagebox.showerror("Invalid Destination", "Please select a destination folder.")
            return

        fmt = self.format_var.get()
        if ("MP3" in fmt or "M4A" in fmt or "WAV" in fmt or "MP4" in fmt) and not self.ffmpeg_path:
            # Refresh ffmpeg check just in case it was installed after launch
            self.ffmpeg_path = find_ffmpeg()
            self._update_ffmpeg_badge(self.ffmpeg_path is not None)

        self.is_downloading = True
        self.cancel_event.clear()
        self.progress_bar.set(0)
        self.download_btn.configure(
            text="Cancel Download",
            fg_color="#475569",
            hover_color="#334155",
        )
        self.status_label.configure(text="Starting download...", text_color=TEXT_PRIMARY)

        yt_cmd = self.yt_dlp_cmd
        allow_playlist = self.playlist_var.get()
        ffmpeg_loc = self.ffmpeg_path

        def worker() -> None:
            try:
                run_download(
                    yt_dlp_cmd=yt_cmd,
                    url=url,
                    output_dir=dest,
                    format_label=fmt,
                    allow_playlist=allow_playlist,
                    ffmpeg_path=ffmpeg_loc,
                    progress_callback=lambda p: self.after(0, lambda prog=p: self._on_progress(prog)),
                    log_callback=lambda line: self.after(0, lambda l=line: self._on_log_line(l)),
                    cancel_event=self.cancel_event,
                )
                self.after(0, self._on_download_complete)
            except InterruptedError:
                self.after(0, self._on_download_cancelled)
            except Exception as exc:
                self.after(0, lambda e=exc: self._on_download_error(str(e)))

        threading.Thread(target=worker, daemon=True).start()

    def _on_progress(self, progress: DownloadProgress) -> None:
        self.progress_bar.set(progress.percent / 100.0)
        parts = [f"Downloading {progress.percent:.1f}%"]
        if progress.speed:
            parts.append(progress.speed)
        if progress.eta:
            parts.append(f"ETA {progress.eta}")
        self.status_label.configure(text="  •  ".join(parts), text_color=TEXT_PRIMARY)

    def _on_log_line(self, line: str) -> None:
        if line.startswith("[ExtractAudio]") or line.startswith("[Merger]"):
            self.status_label.configure(text="Converting / merging media...", text_color=ACCENT_BLUE)

    def _reset_download_button(self) -> None:
        self.is_downloading = False
        self.download_btn.configure(
            text="Download",
            fg_color=ACCENT_RED,
            hover_color=ACCENT_RED_HOVER,
        )

    def _on_download_complete(self) -> None:
        self._reset_download_button()
        self.progress_bar.set(1.0)
        self.status_label.configure(
            text="Download complete! Saved to destination folder.",
            text_color=STATUS_OK,
        )

    def _on_download_cancelled(self) -> None:
        self._reset_download_button()
        self.progress_bar.set(0)
        self.status_label.configure(text="Download cancelled.", text_color=STATUS_WARN)

    def _on_download_error(self, err: str) -> None:
        self._reset_download_button()
        self.status_label.configure(text=f"Error: {err}", text_color=STATUS_ERR)


def main() -> None:
    app = YouTubeDownloaderApp()
    app.mainloop()


if __name__ == "__main__":
    main()
