# #Reclamation Project - local voice server for the in-game TTS (text-to-speech) system.
#
# The game server (Content.Server/_NC/TTS/TTSManager.cs) sends each chat line here and
# plays the audio we return to the players who are close enough to hear it.
#
# It speaks the same small JSON API the old Corvax TTS used, so no game code had to
# change to talk to it:
#   POST /tts   {"api_token": "...", "text": "<speak>...</speak>", "speaker": "<voice>"}
#   ->          {"results": [{"audio": "<base64 ogg vorbis>"}], "original_sha1": "..."}
#
# "speaker" is the `speaker:` field of a ttsVoice prototype:
#   en_US-joe-medium            a single-voice Piper model
#   en_GB-vctk-medium#p239      one speaker inside a multi-voice Piper model
#
# Voices are Piper models (https://github.com/OHF-Voice/piper1-gpl) kept in ./voices.
# Get them with download_voices.py. Runs on the CPU; no graphics card needed.
#
# Usage:  python reclamation_tts_server.py [--port 5050] [--voices ./voices] [--token ""]

import argparse
import base64
import hashlib
import io
import json
import re
import sys
import threading
import time
from collections import OrderedDict
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

import numpy as np
import soundfile as sf
try:  # piper-tts 1.9+ renamed the package
    from piper_tts import PiperVoice, SynthesisConfig
except ImportError:
    from piper import PiperVoice, SynthesisConfig

TAG_RE = re.compile(r"<[^>]+>")

# Corvax wraps text in SSML. Piper does not read SSML, so we turn the few tags the
# game sends into Piper settings instead.
WHISPER_RE = re.compile(r'pitch="(low|x-low)"')

# Talking speed. 1.0 = the voice's natural pace, 0.8 = 20% slower, 1.2 = 20% faster.
# Change it with --speed. (The game marks every line "fast"; we ignore that, it sounded rushed.)
SPEED = 1.0

# Clarity. Piper adds a little randomness so voices don't sound robotic; the defaults
# (0.667 / 0.8) can sound mumbly or wobbly. Lower = cleaner, steadier speech.
NOISE = 0.45      # voice texture randomness (--noise)
NOISE_W = 0.6     # timing/rhythm randomness (--noise-w)
OGG_QUALITY = 0.2 # Vorbis compression: 0 = best quality/biggest, 1 = smallest (--ogg-compression)
WHISPER_VOLUME = 0.55
MAX_TEXT = 400


class VoiceBank:
    """Loads Piper models on first use and keeps them in memory."""

    def __init__(self, folder: Path):
        self.folder = folder
        self._models: dict[str, PiperVoice] = {}
        self._lock = threading.Lock()

    def available(self) -> list[str]:
        return sorted(p.name[: -len(".onnx")] for p in self.folder.glob("*.onnx"))

    def get(self, model: str) -> PiperVoice:
        with self._lock:
            voice = self._models.get(model)
            if voice is None:
                path = self.folder / f"{model}.onnx"
                if not path.is_file():
                    raise KeyError(f"voice model '{model}' is not in {self.folder}")
                started = time.perf_counter()
                voice = PiperVoice.load(str(path))
                self._models[model] = voice
                log(f"loaded {model} in {time.perf_counter() - started:.1f}s")
            return voice


class Cache:
    """Remembers recent lines so repeated phrases are instant."""

    def __init__(self, size: int):
        self.size = size
        self._data: OrderedDict[str, bytes] = OrderedDict()
        self._lock = threading.Lock()

    def get(self, key: str):
        with self._lock:
            value = self._data.get(key)
            if value is not None:
                self._data.move_to_end(key)
            return value

    def put(self, key: str, value: bytes):
        with self._lock:
            self._data[key] = value
            self._data.move_to_end(key)
            while len(self._data) > self.size:
                self._data.popitem(last=False)


def log(msg: str):
    print(time.strftime("[%H:%M:%S] ") + msg, flush=True)


CLARITY = True      # speech EQ + loudness levelling (--no-clarity turns it off)
TARGET_RMS_DB = -17.0  # every line comes out about this loud, so quiet voices aren't drowned out


def _bell(freq, centre, octaves):
    """Smooth bump around `centre` Hz, `octaves` wide (for EQ curves)."""
    return np.exp(-0.5 * (np.log2(np.maximum(freq, 1.0) / centre) / octaves) ** 2)


def enhance(audio: np.ndarray, rate: int) -> np.ndarray:
    """Make synthesized speech easier to understand in a noisy game:
    - cut rumble below ~80 Hz and a little "boxy" mud around 300 Hz
    - lift the 2-5 kHz presence range where consonants (s, t, k, p) live
    - level every line to the same loudness, then soft-limit the peaks
    """
    n = audio.size
    if n < rate // 10:
        return audio

    # EQ in the frequency domain (zero-padded so nothing wraps around).
    size = 1 << int(np.ceil(np.log2(n + rate // 5)))
    spectrum = np.fft.rfft(audio, size)
    freq = np.fft.rfftfreq(size, 1.0 / rate)
    gain_db = (
        -24.0 * (1.0 - np.clip((freq - 40.0) / 80.0, 0.0, 1.0))   # high-pass, 40-120 Hz ramp
        - 2.5 * _bell(freq, 300.0, 0.7)                              # less mud
        + 4.0 * _bell(freq, 3500.0, 0.9)                             # presence
        + 1.5 * _bell(freq, 7000.0, 0.6)                             # a bit of air
    )
    out = np.fft.irfft(spectrum * 10.0 ** (gain_db / 20.0), size)[:n]

    # Loudness: measure only the parts that are speech, not the pauses.
    frame = max(1, rate // 50)  # 20 ms
    usable = (n // frame) * frame
    frames = out[:usable].reshape(-1, frame)
    rms = np.sqrt(np.mean(frames ** 2, axis=1) + 1e-12)
    loud = rms[rms > rms.max() * 0.1]
    level = float(np.sqrt(np.mean(loud ** 2))) if loud.size else float(rms.max())
    gain = np.clip(10.0 ** (TARGET_RMS_DB / 20.0) / max(level, 1e-6), 0.25, 6.0)
    out = out * gain

    # Soft limiter: leaves normal speech alone, rounds off peaks above 0.6 so nothing
    # goes over 0.85 (about -1.4 dB); leaves room for the OGG encoder, so no crackle.
    knee, ceiling = 0.6, 0.85
    over = np.abs(out) > knee
    out[over] = np.sign(out[over]) * (knee + (ceiling - knee) * np.tanh((np.abs(out[over]) - knee) / (ceiling - knee)))

    fade = min(n // 4, rate // 200)  # 5 ms fades: no clicks at the edges
    ramp = np.linspace(0.0, 1.0, fade)
    out[:fade] *= ramp
    out[-fade:] *= ramp[::-1]
    return out.astype(np.float32)


def synthesize(bank: VoiceBank, speaker: str, ssml: str) -> bytes:
    model, _, speaker_name = speaker.partition("#")
    voice = bank.get(model)

    length = 1.0 / max(0.3, SPEED)  # Piper's length_scale: bigger = slower
    volume = WHISPER_VOLUME if WHISPER_RE.search(ssml) else 1.0
    text = TAG_RE.sub("", ssml).strip()[:MAX_TEXT]
    if not text:
        raise ValueError("empty text")

    speaker_id = None
    if speaker_name:
        id_map = voice.config.speaker_id_map or {}
        if speaker_name not in id_map:
            raise KeyError(f"speaker '{speaker_name}' is not in model '{model}'")
        speaker_id = id_map[speaker_name]

    config = SynthesisConfig(speaker_id=speaker_id, length_scale=length,
                             noise_scale=NOISE, noise_w_scale=NOISE_W)
    parts = [chunk.audio_float_array for chunk in voice.synthesize(text, syn_config=config)]
    if not parts:
        raise ValueError("no audio produced")

    audio = np.concatenate(parts)
    if CLARITY:
        audio = enhance(audio, voice.config.sample_rate)
    audio = audio * volume  # whisper is quieter (after levelling, so it stays quieter)
    buf = io.BytesIO()
    sf.write(buf, audio, voice.config.sample_rate, format="OGG", subtype="VORBIS",
             compression_level=OGG_QUALITY)
    return buf.getvalue()


def make_handler(bank: VoiceBank, cache: Cache, token: str):
    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *_):  # keep the console quiet; we log our own lines
            pass

        def _send(self, code: int, payload: dict):
            body = json.dumps(payload).encode()
            self.send_response(code)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def _read_body(self) -> bytes:
            # The game's HttpClient (PostAsJsonAsync) sends the body "chunked", with no
            # Content-Length, so both kinds have to be read.
            if "chunked" in self.headers.get("Transfer-Encoding", "").lower():
                body = b""
                while True:
                    size = int(self.rfile.readline().split(b";")[0].strip() or b"0", 16)
                    if size == 0:
                        self.rfile.readline()  # blank line after the last chunk
                        return body
                    body += self.rfile.read(size)
                    self.rfile.readline()  # CRLF after each chunk
                    if len(body) > 1_000_000:
                        raise ValueError("body too large")
            return self.rfile.read(int(self.headers.get("Content-Length", "0")))

        def do_GET(self):
            # Health check: open http://127.0.0.1:5050/ in a browser.
            self._send(200, {"ok": True, "voices": bank.available()})

        def do_POST(self):
            try:
                req = json.loads(self._read_body() or b"{}")
            except Exception:
                self._send(400, {"error": "bad json"})
                return

            if token and req.get("api_token") != token:
                self._send(403, {"error": "bad token"})
                return

            text = str(req.get("text", ""))
            speaker = str(req.get("speaker", ""))
            key = hashlib.sha1(f"{speaker}\n{text}".encode()).hexdigest()

            audio = cache.get(key)
            if audio is None:
                started = time.perf_counter()
                try:
                    audio = synthesize(bank, speaker, text)
                except (KeyError, ValueError) as e:
                    log(f"refused: {e}")
                    self._send(422, {"error": str(e)})
                    return
                except Exception as e:  # never let one bad line kill the server
                    log(f"error for {speaker}: {e!r}")
                    self._send(500, {"error": "synthesis failed"})
                    return
                cache.put(key, audio)
                log(f"{speaker}: {len(audio) // 1024} KB in {time.perf_counter() - started:.2f}s")

            self._send(200, {
                "results": [{"audio": base64.b64encode(audio).decode()}],
                "original_sha1": key,
            })

    return Handler


def main():
    global SPEED, NOISE, NOISE_W, OGG_QUALITY, CLARITY
    here = Path(__file__).resolve().parent
    ap = argparse.ArgumentParser(description="Reclamation TTS voice server")
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--port", type=int, default=5050)
    ap.add_argument("--voices", type=Path, default=here / "voices")
    ap.add_argument("--token", default="", help="must match the game's tts.api_token (blank = no check)")
    ap.add_argument("--cache", type=int, default=500, help="how many recent lines to remember")
    ap.add_argument("--preload", action="store_true", help="load every voice model at start")
    ap.add_argument("--speed", type=float, default=1.0, help="talking speed: 1.0 normal, 0.8 slower, 1.2 faster")
    ap.add_argument("--noise", type=float, default=NOISE, help="voice randomness, lower = clearer (Piper default 0.667)")
    ap.add_argument("--noise-w", type=float, default=NOISE_W, help="rhythm randomness, lower = steadier (Piper default 0.8)")
    ap.add_argument("--no-clarity", action="store_true", help="turn off the speech EQ and loudness levelling")
    ap.add_argument("--ogg-compression", type=float, default=OGG_QUALITY, help="0 = best audio, 1 = smallest files")
    args = ap.parse_args()

    SPEED, NOISE, NOISE_W, OGG_QUALITY = args.speed, args.noise, args.noise_w, args.ogg_compression
    CLARITY = not args.no_clarity

    bank = VoiceBank(args.voices)
    found = bank.available()
    if not found:
        log(f"No voice models in {args.voices}. Run download_voices.py first.")
        sys.exit(1)
    log(f"voice models: {', '.join(found)}")
    if args.preload:
        for model in found:
            bank.get(model)

    server = ThreadingHTTPServer((args.host, args.port), make_handler(bank, Cache(args.cache), args.token))
    log(f"listening on http://{args.host}:{args.port}/tts  (Ctrl+C to stop)")
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
