#!/usr/bin/env bash
# #Reclamation Project - fine-tune a Piper voice on your recordings. Runs inside WSL (Ubuntu)
# with an NVIDIA graphics card. Started by train_voice.bat; see VOICE_MAKER.md.
#
#   cd voice-maker && bash train_voice.sh <recordings folder> <voice name> <male|female> [epochs]
#
# It starts from a finished free voice (Joe for male, Kathleen for female; both CC0), so it
# only has to learn how YOU sound. Result: <voice name>.onnx + .onnx.json in voice-maker/output.
set -euo pipefail

DATA="${1:?recordings folder}"
NAME="${2:?voice name}"
BASE="${3:?male or female}"
EPOCHS="${4:-2000}"
BATCH="${BATCH:-12}"   # 12 fits an 8 GB card; use 24-32 on 16-24 GB cards

HERE="$(pwd)"   # train_voice.bat runs this from the voice-maker folder
WORK="$HOME/piper-train"
OUT="$HERE/output"
RUN="$WORK/runs/$NAME"
CKPTS="https://huggingface.co/datasets/rhasspy/piper-checkpoints/resolve/main/en/en_US"

case "$BASE" in
  male)   BASE_URL="$CKPTS/joe/medium/epoch=1999-step=92000.ckpt"; BASE_FILE="joe.ckpt" ;;
  female) BASE_URL="$CKPTS/kathleen/medium/epoch=1999-step=128000.ckpt"; BASE_FILE="kathleen.ckpt" ;;
  *) echo "third argument must be male or female"; exit 1 ;;
esac

[ -f "$DATA/metadata.csv" ] || { echo "No metadata.csv in $DATA - record with record_voice.py first"; exit 1; }
CLIPS=$(wc -l < "$DATA/metadata.csv")
echo "== Voice '$NAME' from $CLIPS clips, $EPOCHS epochs, starting from $BASE_FILE"
[ "$CLIPS" -ge 100 ] || echo "!! Only $CLIPS clips. It will train, but 300+ sounds much better."

# 1. One-time setup: build tools, Piper's training code, PyTorch with CUDA.
if [ ! -f "$WORK/.ready" ]; then
  echo "== First-time setup (downloads about 3 GB, needs your Linux password once)"
  sudo apt-get update
  sudo apt-get install -y build-essential cmake ninja-build python3-venv python3-dev git espeak-ng rsync curl
  mkdir -p "$WORK"
  [ -d "$WORK/piper1-gpl" ] || git clone https://github.com/OHF-voice/piper1-gpl.git "$WORK/piper1-gpl"
  cd "$WORK/piper1-gpl"
  python3 -m venv .venv
  .venv/bin/pip install --upgrade pip
  .venv/bin/pip install -e '.[train]'
  ./build_monotonic_align.sh
  .venv/bin/python setup.py build_ext --inplace
  touch "$WORK/.ready"
fi
cd "$WORK/piper1-gpl"
PY="$WORK/piper1-gpl/.venv/bin/python"
"$PY" -c "import torch; assert torch.cuda.is_available(), 'PyTorch cannot see your NVIDIA card. Update the Windows NVIDIA driver, then: wsl --shutdown'"

# 2. Base voice to start from.
mkdir -p "$WORK/base"
[ -f "$WORK/base/$BASE_FILE" ] || curl -fL --retry 3 -o "$WORK/base/$BASE_FILE" "$BASE_URL"

# 3. Train. Copy the recordings into Linux first: reading from the Windows drive is slow.
mkdir -p "$RUN"
rsync -a --delete "$DATA/" "$RUN/data/"
echo "== Training. This takes hours (roughly 3-8 on an RTX 4060 for 300 clips)."
echo "   Safe to stop with Ctrl+C; run the same command again to continue."
RESUME=()
LAST=$(ls -t "$RUN"/lightning_logs/version_*/checkpoints/last.ckpt 2>/dev/null | head -1 || true)
if [ -n "$LAST" ]; then
  echo "   Continuing from $LAST"
  RESUME=(--ckpt_path "$LAST")
else
  RESUME=(--model.warmstart_ckpt "$WORK/base/$BASE_FILE")
fi

"$PY" -m piper_tts.train fit \
  --data.voice_name "$NAME" \
  --data.csv_path "$RUN/data/metadata.csv" \
  --data.audio_dir "$RUN/data/wavs" \
  --model.sample_rate 22050 \
  --data.espeak_voice en-us \
  --data.cache_dir "$RUN/cache" \
  --data.config_path "$RUN/config.json" \
  --data.batch_size "$BATCH" \
  --trainer.max_epochs "$EPOCHS" \
  --trainer.default_root_dir "$RUN" \
  "${RESUME[@]}"

# 4. Export the finished voice.
LAST=$(ls -t "$RUN"/lightning_logs/version_*/checkpoints/last.ckpt | head -1)
mkdir -p "$OUT"
"$PY" -m piper_tts.train.export_onnx --checkpoint "$LAST" --output-file "$OUT/$NAME.onnx"
cp "$RUN/config.json" "$OUT/$NAME.onnx.json"
echo
echo "== Done: $OUT/$NAME.onnx"
echo "   Next (in Windows):  python add_voice.py output\\$NAME.onnx --name \"Your Name\" --sex Male --accent American"
