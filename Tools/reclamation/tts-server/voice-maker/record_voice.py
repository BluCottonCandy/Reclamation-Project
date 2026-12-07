# #Reclamation Project - record your own voice for a custom TTS voice. Console only.
#
# Shows one sentence at a time from sentences.txt. Keys:
#   Enter = start recording / stop recording
#   P     = play back the last take        R = redo the last take
#   S     = skip this sentence             Q = save and quit (you can come back later)
#
# Clips are saved as 22050 Hz mono WAV in <out>/wavs, and <out>/metadata.csv lists
# "file|sentence" - the format train_voice.sh expects. Running it again carries on
# where you stopped. Aim for at least 300 clips (about 20-30 minutes of talking).
#
# Usage:
#   python record_voice.py my-voice                 (records into ./recordings/my-voice)
#   python record_voice.py my-voice --list-devices  (show microphones)
#   python record_voice.py my-voice --device 3      (use microphone number 3)
#
# Needs: pip install sounddevice soundfile numpy

import argparse
import csv
import msvcrt
import sys
import time
from pathlib import Path

import numpy as np
import sounddevice as sd
import soundfile as sf

RATE = 22050
HERE = Path(__file__).resolve().parent


def load_sentences(path: Path) -> list[str]:
    lines = path.read_text(encoding="utf-8").splitlines()
    return [l.strip() for l in lines if l.strip() and not l.lstrip().startswith("#")]


def load_done(meta: Path) -> dict[str, str]:
    """sentence text -> wav file name, for clips already recorded."""
    done = {}
    if meta.exists():
        with open(meta, encoding="utf-8", newline="") as f:
            for row in csv.reader(f, delimiter="|"):
                if len(row) >= 2:
                    done[row[1]] = row[0]
    return done


def save_meta(meta: Path, done: dict[str, str]):
    tmp = meta.with_suffix(".tmp")
    with open(tmp, "w", encoding="utf-8", newline="") as f:
        for text, wav in sorted(done.items(), key=lambda kv: kv[1]):
            f.write(f"{wav}|{text}\n")
    tmp.replace(meta)


def key() -> str:
    ch = msvcrt.getwch()
    if ch in ("\x00", "\xe0"):  # arrow keys etc: ignore
        msvcrt.getwch()
        return ""
    return "\r" if ch in ("\r", "\n") else ch.lower()


def record(device) -> np.ndarray:
    chunks = []
    stream = sd.InputStream(samplerate=RATE, channels=1, dtype="float32", device=device,
                            callback=lambda data, *_: chunks.append(data.copy()))
    with stream:
        started = time.time()
        while True:
            print(f"\r  ● recording... {time.time() - started:4.1f}s  (Enter to stop) ", end="", flush=True)
            if msvcrt.kbhit() and key() == "\r":
                break
            time.sleep(0.05)
    print()
    return np.concatenate(chunks)[:, 0] if chunks else np.zeros(0, dtype="float32")


def clean(audio: np.ndarray) -> tuple[np.ndarray, str | None]:
    """Trim silence at both ends (keep a short pad), check the level, normalise."""
    if audio.size == 0:
        return audio, "nothing was recorded"
    peak = float(np.max(np.abs(audio)))
    if peak >= 0.99:
        return audio, "too loud (clipping) - move back from the mic or turn the mic gain down"
    if peak < 0.05:
        return audio, "too quiet - move closer to the mic or turn the mic gain up"

    level = np.convolve(np.abs(audio), np.ones(512) / 512, mode="same")
    voiced = np.where(level > peak * 0.06)[0]
    if voiced.size == 0:
        return audio, "could not find any speech"
    pad = int(0.15 * RATE)
    audio = audio[max(0, voiced[0] - pad): voiced[-1] + pad]
    if audio.size < RATE * 0.6:
        return audio, "too short - did it cut off?"
    return audio * (0.9 / peak), None


def main():
    ap = argparse.ArgumentParser(description="Record sentences for a custom TTS voice")
    ap.add_argument("name", help="a short name for the voice, e.g. duck")
    ap.add_argument("--out", type=Path, default=HERE / "recordings")
    ap.add_argument("--sentences", type=Path, default=HERE / "sentences.txt")
    ap.add_argument("--device", type=int, default=None, help="microphone number (see --list-devices)")
    ap.add_argument("--list-devices", action="store_true")
    args = ap.parse_args()

    if args.list_devices:
        for i, d in enumerate(sd.query_devices()):
            if d["max_input_channels"] > 0:
                print(f"{i:3}  {d['name']}")
        return

    out = args.out / args.name
    wavs = out / "wavs"
    wavs.mkdir(parents=True, exist_ok=True)
    meta = out / "metadata.csv"

    sentences = load_sentences(args.sentences)
    done = load_done(meta)
    todo = [s for s in sentences if s not in done]

    mic = sd.query_devices(args.device, "input")["name"]
    print(f"\nRecording voice '{args.name}' with: {mic}")
    print(f"{len(done)} done, {len(todo)} to go. Saving to {out}")
    print("Tips: quiet room, same distance from the mic every time, natural pace.\n")

    next_id = max([int(Path(w).stem.split("_")[-1]) for w in done.values()] + [0]) + 1
    i = 0
    while i < len(todo):
        text = todo[i]
        print(f"[{len(done) + 1}/{len(sentences)}]  {text}")
        print("  Enter = record   S = skip   Q = quit")
        k = key()
        if k == "q":
            break
        if k == "s":
            i += 1
            continue
        if k != "\r":
            continue

        audio, problem = clean(record(args.device))
        if problem:
            print(f"  ✗ {problem}. Let's try that one again.\n")
            continue

        wav_name = f"{args.name}_{next_id:04}.wav"
        sf.write(wavs / wav_name, audio, RATE, subtype="PCM_16")
        print(f"  ✓ saved ({audio.size / RATE:.1f}s).  P = play back   R = redo   any other key = next")
        k = key()
        if k == "p":
            sd.play(audio, RATE)
            sd.wait()
            print("  R = redo   any other key = keep it")
            k = key()
        if k == "r":
            (wavs / wav_name).unlink(missing_ok=True)
            print()
            continue

        done[text] = wav_name
        next_id += 1
        save_meta(meta, done)
        i += 1
        print()

    save_meta(meta, done)
    total = sum(sf.info(wavs / w).duration for w in done.values() if (wavs / w).exists())
    print(f"\n{len(done)} clips, {total / 60:.1f} minutes of audio in {out}")
    if len(done) < 300:
        print("For a good voice, record at least 300 clips. Run this again any time to continue.")
    else:
        print("That's enough to train. Next step: train_voice.bat (see VOICE_MAKER.md).")


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        sys.exit(0)
