"""Optional live regression. Pass a public X animated GIF post as the first argument."""
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

binary = Path(__file__).resolve().parent / "build/视频下载器.app/Contents/MacOS/VideoDownloader"
if len(sys.argv) != 2:
    raise SystemExit('Usage: python3 check-gif.py "https://x.com/…/status/…/video/1"')

with TemporaryDirectory(prefix="x-gif-check-") as tmp:
    output = Path(tmp).resolve()
    saved = []
    for quality in ("最高可用", "1080p"):
        path = Path(subprocess.check_output(
            [binary, "--verify-download", sys.argv[1], output, quality], text=True, timeout=180).strip())
        assert path.suffix == ".gif" and 0 < path.stat().st_size < 5_000_000
        data = path.read_bytes()
        assert data.startswith(b"GIF89a") and b"NETSCAPE2.0\x03\x01\x00\x00" in data
        stream = json.loads(subprocess.check_output([
            "ffprobe", "-v", "error", "-count_frames", "-show_entries", "stream=codec_name,nb_read_frames",
            "-of", "json", path,
        ]))["streams"][0]
        assert stream["codec_name"] == "gif" and int(stream["nb_read_frames"]) > 1
        saved.append(path)
    assert saved[1].stem == saved[0].stem + " (2)"
    assert set(output.iterdir()) == set(saved)
    print("Looping GIF, size limit, frame decoding, quality override and duplicate naming passed.")
