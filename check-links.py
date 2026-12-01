"""Regression checks for pasted video links and share-sheet text; no network access."""
from pathlib import Path
import subprocess


binary = Path(__file__).resolve().parent / "build/视频下载器.app/Contents/MacOS/VideoDownloader"
douyin = "https://v.douyin.com/iDCSOSNko90/"
valid = [
    (douyin, douyin),
    (f"{douyin} a@a.NW 09/10 lcA:/ :6pm", douyin),
    (r"https\://v.douyin.com/iDCSOSNko90/ a@a.NW 09/10 lcA:/ :6pm", douyin),
    (f"6.28 复制打开抖音，看看这个视频！{douyin} 复制此链接", douyin),
    (f"标题😀\n\t{douyin}\n分享文字", douyin),
    (f"「{douyin}」", douyin),
    (f"（{douyin}），看看", douyin),
    (f"({douyin}).", douyin),
    (f"[{douyin}]", douyin),
    (f"{douyin}。复制打开抖音", douyin),
    (f'"{douyin}"', douyin),
    (f" {douyin} \n", douyin),
    ("https://www.bilibili.com/video/BV1abc/?p=2&t=30", "https://www.bilibili.com/video/BV1abc/?p=2&t=30"),
    ("https://www.youtube.com/watch?v=abc123&t=30s", "https://www.youtube.com/watch?v=abc123&t=30s"),
    ("http://127.0.0.1:1234/test.webm", "http://127.0.0.1:1234/test.webm"),
    ("https://example.com/video_(1).mp4", "https://example.com/video_(1).mp4"),
    ("(https://example.com/video_(1))", "https://example.com/video_(1)"),
    ("https://example.com/?next=a:b&token=a%2Fb%3D#chapter", "https://example.com/?next=a:b&token=a%2Fb%3D#chapter"),
    (f"{douyin} https://example.com/other", douyin),
]
invalid = ["", " \n\t", "没有链接 a@a.NW 09/10 lcA:/ :6pm", "https://", "https:///video",
           "ftp://example.com/video", "file:///tmp/video.mp4", "javascript:alert(1)",
           "https://user:password@example.com/video", "https://user@example.com/video"]
for text, expected in valid:
    actual = subprocess.check_output([binary, "--verify-link", text], text=True, timeout=10).strip()
    assert actual == expected, (text, actual, expected)
for text in invalid:
    result = subprocess.run([binary, "--verify-link", text], capture_output=True, text=True, timeout=10)
    assert result.returncode == 1 and not result.stdout, (text, result)
print(f"Link extraction: {len(valid)} valid and {len(invalid)} invalid inputs passed.")
