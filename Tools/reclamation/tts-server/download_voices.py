# #Reclamation Project - downloads the Piper voice models the TTS voice list uses.
# Every voice here has a free licence (public domain, CC0 or CC BY 4.0).
# Files go into ./voices next to this script. About 460 MB in total.
#
# Usage: python download_voices.py

import shutil
import subprocess
import sys
import urllib.request
from pathlib import Path

BASE = "https://huggingface.co/rhasspy/piper-voices/resolve/main/"

# model name -> folder on the piper-voices repo
MODELS = {
    "en_GB-vctk-medium": "en/en_GB/vctk/medium",        # 109 voices, CC BY 4.0
    "en_US-joe-medium": "en/en_US/joe/medium",          # male, CC0
    "en_US-john-medium": "en/en_US/john/medium",        # male, public domain
    "en_US-norman-medium": "en/en_US/norman/medium",    # male, public domain
    "en_US-bryce-medium": "en/en_US/bryce/medium",      # male, public domain
    "en_US-kristin-medium": "en/en_US/kristin/medium",  # female, public domain
    "en_US-kathleen-medium": "en/en_US/kathleen/medium",  # female, CC0
}


def fetch(url: str, dest: Path):
    tmp = dest.with_suffix(dest.suffix + ".part")
    # curl (built into Windows 10+) is much faster than urllib for these big files.
    if shutil.which("curl"):
        subprocess.run(["curl", "-fL", "--retry", "3", "-o", str(tmp), url], check=True)
        tmp.replace(dest)
        return
    with urllib.request.urlopen(url, timeout=60) as r, open(tmp, "wb") as f:
        total = int(r.headers.get("Content-Length", 0))
        done = 0
        while chunk := r.read(1 << 20):
            f.write(chunk)
            done += len(chunk)
            if total:
                print(f"\r  {dest.name}: {done * 100 // total}%", end="", flush=True)
    tmp.replace(dest)
    print()


def main():
    out = Path(__file__).resolve().parent / "voices"
    out.mkdir(exist_ok=True)
    for name, folder in MODELS.items():
        for ext in (".onnx.json", ".onnx", ""):
            if ext == "":
                # licence / model card, kept next to the model
                dest = out / f"{name}.MODEL_CARD.txt"
                url = BASE + folder + "/MODEL_CARD"
            else:
                dest = out / f"{name}{ext}"
                url = BASE + folder + f"/{name}{ext}"
            if dest.exists():
                continue
            print(f"downloading {dest.name}")
            try:
                fetch(url, dest)
            except Exception as e:
                print(f"  failed: {e}")
                sys.exit(1)
    print(f"done - voices are in {out}")


if __name__ == "__main__":
    main()
