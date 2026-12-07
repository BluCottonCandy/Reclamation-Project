# #Reclamation Project - add a custom voice (a Piper .onnx model) to the game in one step.
#
#   python add_voice.py output\duck.onnx --name "Duck" --sex Male --accent American
#   python add_voice.py --list
#   python add_voice.py --remove Duck
#
# What it does:
#   1. checks the model loads and can speak (saves a test clip next to it so you can listen)
#   2. copies <model>.onnx + .onnx.json into tts-server/voices as custom-<name>
#   3. adds the voice to Resources/Prototypes/_ReclamationProject/TTS/custom-voices.yml
#      and its name to Resources/Locale/en-US/_ReclamationProject/tts-custom-voices.ftl
# Restart the voice server and the game server afterwards. It then shows in the
# character editor's voice tab, under the accent you gave.
#
# Only add voices you have permission to use (your own, or with the speaker's OK).
# The .onnx file is NOT committed to git: copy it into tts-server/voices on the live server too.

import argparse
import re
import shutil
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
SERVER = HERE.parent                      # Tools/reclamation/tts-server
REPO = SERVER.parents[2]                  # repo root
VOICES = SERVER / "voices"
YML = REPO / "Resources/Prototypes/_ReclamationProject/TTS/custom-voices.yml"
FTL = REPO / "Resources/Locale/en-US/_ReclamationProject/tts-custom-voices.ftl"

YML_HEADER = ("# #Reclamation Project - custom TTS voices, added with "
              "Tools/reclamation/tts-server/voice-maker/add_voice.py.\n"
              "# Each model file (custom-*.onnx) must be in tts-server/voices on the server; it is not in git.\n")
FTL_HEADER = "# #Reclamation Project - names of custom TTS voices (add_voice.py).\n"


def slug(name: str) -> str:
    s = re.sub(r"[^a-z0-9]+", "_", name.lower()).strip("_")
    if not s:
        sys.exit("the name needs at least one letter or number")
    return s


def ids_for(name: str):
    s = slug(name)
    proto_id = "RecCustom" + "".join(p.capitalize() for p in s.split("_"))
    return s, proto_id, f"custom-{s}", f"tts-voice-name-rec-custom-{s.replace('_', '-')}"


def read_blocks(path: Path) -> list[str]:
    """Split the custom yml into '- type: ttsVoice' blocks."""
    if not path.exists():
        return []
    text = path.read_text(encoding="utf-8")
    return [b.strip() for b in re.split(r"(?m)^(?=- type: ttsVoice)", text) if b.strip().startswith("- type")]


def write_files(blocks: list[str], names: dict[str, str]):
    YML.parent.mkdir(parents=True, exist_ok=True)
    FTL.parent.mkdir(parents=True, exist_ok=True)
    YML.write_text(YML_HEADER + "".join("\n" + b + "\n" for b in blocks), encoding="utf-8", newline="\r\n")
    FTL.write_text(FTL_HEADER + "".join(f"{k} = {v}\n" for k, v in names.items()), encoding="utf-8", newline="\r\n")


def read_names() -> dict[str, str]:
    names = {}
    if FTL.exists():
        for line in FTL.read_text(encoding="utf-8").splitlines():
            if "=" in line and not line.startswith("#"):
                k, v = line.split("=", 1)
                names[k.strip()] = v.strip()
    return names


def test_model(onnx: Path) -> Path:
    try:
        try:
            from piper_tts import PiperVoice
        except ImportError:
            from piper import PiperVoice
        import numpy as np
        import soundfile as sf
    except ImportError:
        sys.exit("Install the voice server packages first: pip install -r ..\\requirements.txt")
    voice = PiperVoice.load(str(onnx))
    if voice.config.num_speakers > 1:
        sys.exit("This model has several speakers. add_voice.py only handles single-voice models.")
    chunks = [c.audio_float_array for c in voice.synthesize("Hello there. This is my new voice for the wasteland.")]
    audio = np.concatenate(chunks)
    if audio.size < voice.config.sample_rate // 2 or float(np.max(np.abs(audio))) < 0.01:
        sys.exit("The model loaded but produced silence. It probably needs more training.")
    clip = onnx.with_name(onnx.stem + "-test.wav")
    sf.write(clip, audio, voice.config.sample_rate)
    return clip


def cmd_list():
    names = read_names()
    blocks = read_blocks(YML)
    if not blocks:
        print("No custom voices yet.")
    for b in blocks:
        get = lambda key: (re.search(rf"(?m)^  {key}: (.+)$", b) or [None, "?"])[1].strip()
        model = get("speaker")
        ok = "ok" if (VOICES / f"{model}.onnx").exists() else "MODEL FILE MISSING"
        print(f"{get('id'):28} {names.get(get('name'), '?'):30} {get('sex'):7} {model}  [{ok}]")


def cmd_remove(name: str):
    s, proto_id, model, loc = ids_for(name)
    blocks = [b for b in read_blocks(YML) if not re.search(rf"(?m)^  id: {proto_id}\s*$", b)]
    names = read_names()
    names.pop(loc, None)
    write_files(blocks, names)
    for ext in (".onnx", ".onnx.json"):
        (VOICES / f"{model}{ext}").unlink(missing_ok=True)
    print(f"Removed {proto_id}. Characters that used it get an automatic voice instead.")


def cmd_add(args):
    onnx = args.model.resolve()
    if onnx.suffix != ".onnx" or not onnx.exists():
        sys.exit(f"{onnx} is not an .onnx file")
    config = onnx.with_name(onnx.name + ".json")
    if not config.exists():
        sys.exit(f"Missing {config.name} next to the model (training writes it).")

    s, proto_id, model, loc = ids_for(args.name)
    print(f"Testing {onnx.name}...")
    clip = test_model(onnx)
    print(f"  ok - listen to the test clip: {clip}")

    VOICES.mkdir(exist_ok=True)
    shutil.copyfile(onnx, VOICES / f"{model}.onnx")
    shutil.copyfile(config, VOICES / f"{model}.onnx.json")

    block = (f"- type: ttsVoice\n  id: {proto_id}\n  name: {loc}\n"
             f"  sex: {args.sex}\n  speaker: {model}")
    blocks = [b for b in read_blocks(YML) if not re.search(rf"(?m)^  id: {proto_id}\s*$", b)]
    blocks.append(block)
    names = read_names()
    names[loc] = f"{args.name} ({args.accent})"
    write_files(blocks, names)

    print(f"\nAdded '{args.name} ({args.accent})' as {proto_id}.")
    print(f"  model:  {VOICES / (model + '.onnx')}")
    print(f"  voice list: {YML.relative_to(REPO)}")
    print("Restart the voice server and the game server, then pick it in the character editor.")
    print("For the live server: commit the .yml/.ftl, and copy the two custom-*.onnx files into its tts-server/voices.")


def main():
    ap = argparse.ArgumentParser(description="Add a custom Piper voice to Reclamation's TTS")
    ap.add_argument("model", nargs="?", type=Path, help="the trained .onnx file")
    ap.add_argument("--name", help="name shown in the voice tab, e.g. Duck")
    ap.add_argument("--sex", choices=["Male", "Female", "Unsexed"], default="Unsexed")
    ap.add_argument("--accent", default="Custom", help="group button in the voice tab, e.g. American")
    ap.add_argument("--list", action="store_true", help="show custom voices")
    ap.add_argument("--remove", metavar="NAME", help="remove a custom voice by its name")
    args = ap.parse_args()

    if args.list:
        cmd_list()
    elif args.remove:
        cmd_remove(args.remove)
    elif args.model and args.name:
        cmd_add(args)
    else:
        ap.print_help()


if __name__ == "__main__":
    main()
