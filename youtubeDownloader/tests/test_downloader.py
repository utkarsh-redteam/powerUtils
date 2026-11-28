"""Unit tests for downloader backend."""

from __future__ import annotations

from pathlib import Path
from unittest.mock import MagicMock, patch

import pytest

import downloader


@pytest.mark.parametrize(
    ("url", "expected"),
    [
        ("https://www.youtube.com/watch?v=dQw4w9WgXcQ", True),
        ("https://youtu.be/dQw4w9WgXcQ", True),
        ("https://music.youtube.com/watch?v=abc123", True),
        ("http://youtube.com/shorts/xyz", True),
        ("https://vimeo.com/123456", False),
        ("not-a-url", False),
        ("", False),
        ("ftp://youtube.com/watch?v=1", False),
    ],
)
def test_is_valid_youtube_url(url: str, expected: bool) -> None:
    assert downloader.is_valid_youtube_url(url) is expected


def test_format_duration() -> None:
    assert downloader.format_duration(None) == "Unknown"
    assert downloader.format_duration(65) == "1:05"
    assert downloader.format_duration(3661) == "1:01:01"


def test_parse_progress_line() -> None:
    line = "[download]  42.5% of ~ 15.20MiB at  3.10MiB/s ETA 00:03"
    progress = downloader.parse_progress_line(line)
    assert progress is not None
    assert progress.percent == pytest.approx(42.5)
    assert progress.size == "15.20MiB"
    assert progress.speed == "3.10MiB/s"
    assert progress.eta == "00:03"

    assert downloader.parse_progress_line("[Merger] Merging formats into out.mp4") is None


def test_build_yt_dlp_command_mp3_and_mp4(tmp_path: Path) -> None:
    mp3_cmd = downloader.build_yt_dlp_command(
        yt_dlp_cmd=["yt-dlp"],
        url="https://youtu.be/abc",
        output_dir=tmp_path,
        format_label="MP3 (320 kbps)",
        allow_playlist=False,
        ffmpeg_path="C:/ffmpeg/ffmpeg.exe",
    )
    assert mp3_cmd[0] == "yt-dlp"
    assert "--no-playlist" in mp3_cmd
    assert "--audio-format" in mp3_cmd
    assert "mp3" in mp3_cmd
    assert "--ffmpeg-location" in mp3_cmd

    mp4_cmd = downloader.build_yt_dlp_command(
        yt_dlp_cmd=["yt-dlp"],
        url="https://youtu.be/abc",
        output_dir=tmp_path,
        format_label="MP4 (1080p)",
        allow_playlist=True,
    )
    assert "--no-playlist" not in mp4_cmd
    assert "--merge-output-format" in mp4_cmd
    assert "mp4" in mp4_cmd


def test_build_yt_dlp_command_invalid_format(tmp_path: Path) -> None:
    with pytest.raises(ValueError, match="Unsupported format preset"):
        downloader.build_yt_dlp_command(
            yt_dlp_cmd=["yt-dlp"],
            url="https://youtu.be/abc",
            output_dir=tmp_path,
            format_label="FLAC (Invalid)",
        )


def test_install_yt_dlp_returns_existing() -> None:
    with patch.object(downloader, "find_yt_dlp", return_value=["yt-dlp"]):
        assert downloader.install_yt_dlp() == ["yt-dlp"]


def test_install_yt_dlp_uses_uv_when_missing() -> None:
    mock_proc = MagicMock(returncode=0)
    with (
        patch.object(downloader, "find_yt_dlp", side_effect=[None, ["yt-dlp"]]),
        patch.object(downloader.shutil, "which", return_value="uv"),
        patch.object(downloader.subprocess, "run", return_value=mock_proc) as run_mock,
    ):
        result = downloader.install_yt_dlp()
        assert result == ["yt-dlp"]
        run_mock.assert_called_once()
