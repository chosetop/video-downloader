from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from threading import Thread


binary = Path(__file__).resolve().parent / "build/视频下载器.app/Contents/MacOS/VideoDownloader"
with TemporaryDirectory(prefix="video-downloader-check-") as tmp:
    root = Path(tmp)
    source = root / "source"
    source.mkdir()
    subprocess.run([
        "ffmpeg", "-v", "error", "-f", "lavfi", "-i", "testsrc2=size=96x64:rate=12",
        "-f", "lavfi", "-i", "sine=frequency=440", "-t", "1", "-c:v", "libvpx-vp9",
        "-c:a", "libopus", source / "test.webm",
    ], check=True)

    subprocess.run([
        "ffmpeg", "-v", "error", "-i", source / "test.webm", "-an", "-c:v", "libx264",
        "-pix_fmt", "yuv420p", source / "silent.mp4",
    ], check=True)

    with ThreadingHTTPServer(("127.0.0.1", 0), partial(SimpleHTTPRequestHandler, directory=source)) as server:
        Thread(target=server.serve_forever, daemon=True).start()
        try:
            output = root / "output"
            url = f"http://127.0.0.1:{server.server_port}/test.webm"
            first = Path(subprocess.check_output(
                [binary, "--verify-download", f"分享视频 {url} a@a.NW 09/10 lcA:/ :6pm", output],
                text=True, timeout=60).strip())
            second = Path(subprocess.check_output(
                [binary, "--verify-download", url, output], text=True, timeout=60).strip())
            assert second.stem == f"{first.stem} (2)"
            assert set(output.iterdir()) == {first, second}

            metadata = subprocess.check_output([
                "ffprobe", "-v", "error", "-show_entries", "stream=codec_type,codec_name",
                "-of", "json", first,
            ])
            assert {(s["codec_type"], s["codec_name"]) for s in json.loads(metadata)["streams"]} == {
                ("video", "h264"), ("audio", "aac"),
            }
            # Silent videos are not necessarily X animations.
            url = url.replace("test.webm", "silent.mp4")
            silent = Path(subprocess.check_output(
                [binary, "--verify-download", url, output], text=True, timeout=60).strip())
            assert silent.suffix == ".mp4" and silent.read_bytes() == (source / "silent.mp4").read_bytes()
            unavailable = subprocess.run([binary, "--verify-download", url, output, "1080p"],
                                         capture_output=True, text=True, timeout=60)
            assert unavailable.returncode == 1 and "1080p" in unavailable.stderr
            assert set(output.iterdir()) == {first, second, silent}
        finally:
            server.shutdown()

print("Download, MP4 conversion, duplicate names, and staging cleanup passed.")
