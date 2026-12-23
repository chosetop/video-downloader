"""Assemble one network-free interface used by WKWebView and WebView2."""
from base64 import b64encode
from hashlib import sha256
import json
import shutil
from pathlib import Path
import sys


root = Path(__file__).resolve().parent


def read(name):
    return (root / name).read_text(encoding="utf-8")


def assemble(*, macos=False, windows=False, assets=None):
    def embed(name, mime):
        source = root / name
        if assets is None:
            return f"data:{mime};base64," + b64encode(source.read_bytes()).decode("ascii")
        if macos:
            shutil.copyfile(source, assets / source.name)
        return source.name

    resources = {key: embed(f"../Resources/PiCode-{key}.png", "image/png") for key in ("dark", "light")}
    resources.update({key: embed(key + ".webp", "image/webp") for key in ("cat", "bay")})
    fonts = [("Sans", "dm-sans"), ("Bubble", "fredoka"), ("Round", "nunito")]
    style = "\n".join("@font-face{font-family:" + name + ";font-weight:100 1000;font-display:swap;src:url(" +
                      embed(file + ".woff2", "font/woff2") + ") format('woff2')}" for name, file in fonts)
    style += "\n".join(read(file + ".css") for file in ("base", "post", "glass", "layout"))
    if macos or windows:
        style += "\n" + read("desktop.css")
    if windows:
        style += "\n" + read("windows.css")
    script = "'use strict';\nconst ASSET=" + json.dumps(resources) + ", I=" + read("icons.json").strip() + ";\n"
    if windows:
        script += read("windows.js") + "\n"
    script += read("landscape.js") + "\n" + read("app.js")
    signature = b64encode(sha256(script.encode()).digest()).decode()
    html = read("window.html").replace("@@SCRIPT_HASH@@", signature).replace("@@CSS@@", style).replace("@@JS@@", script)
    html = html.replace("@@NOTICES@@", read("Notices.txt").replace("--", "—"))
    if assets is not None:
        html = html.replace("img-src data:; font-src data:", "img-src 'self' data:; font-src 'self'")
    return html


if __name__ == "__main__":
    target = Path(sys.argv[1])
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(assemble(macos="--macos" in sys.argv[2:], windows="--windows" in sys.argv[2:],
                                assets=target.parent if "--local-assets" in sys.argv[2:] else None).encode("utf-8"))
