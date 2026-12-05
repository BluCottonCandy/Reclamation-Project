# Make your own TTS voice

Three steps: **record**, **train**, **add**. Only use voices you have permission for:
your own, or someone who said yes. No celebrity or game-character voices.

## 1. Record (about 30-60 minutes)
One time:
```
pip install sounddevice soundfile numpy
```
Then:
```
python record_voice.py duck
```
- It shows one sentence at a time. **Enter** = start, **Enter** = stop. **P** play back, **R** redo, **S** skip, **Q** quit.
- Clips go into `recordings\duck\`. Run the same command again to carry on later.
- Record **at least 300** sentences (the list has 326).
- Wrong microphone? `python record_voice.py duck --list-devices`, then add `--device <number>`.

Tips for a clear voice:
- Quiet room, no fan or music. Soft furnishings help (a closet full of clothes is great).
- Same distance from the mic every time (about a hand's width), same volume, same mood.
- Read naturally, the way your character would talk. Don't rush.

## 2. Train (a few hours, runs on its own)
Needs an NVIDIA graphics card (8 GB is enough) and **WSL**, Linux inside Windows.

One time, in PowerShell **as administrator**:
```
wsl --install -d Ubuntu
```
Restart the PC, open "Ubuntu" from the Start menu once and pick a Linux username and password.

Then train:
```
train_voice.bat duck male
```
(`male` starts from the Joe voice, `female` from Kathleen; both are free CC0 voices.)
- The first run downloads about 3 GB of tools and asks for your Linux password once.
- Training takes roughly **3-8 hours** on an RTX 4060 for 300 clips. Leave it running.
- You can stop with **Ctrl+C** and run the same command again to continue.
- When done you get `output\duck.onnx` and `output\duck.onnx.json`.
- Not great yet? Record more sentences and train again, or give more epochs:
  `train_voice.bat duck male 3000` (default 2000).

## 3. Add it to the game (1 minute)
```
python add_voice.py output\duck.onnx --name "Duck" --sex Male --accent American
```
- It tests the voice and saves a test clip next to the model so you can listen.
- It copies the model into `tts-server\voices\` and adds it to
  `Resources/Prototypes/_ReclamationProject/TTS/custom-voices.yml` (+ its name in the .ftl).
- Restart the game server. The voice shows in the character editor's voice tab under its accent.

Other commands:
```
python add_voice.py --list            (show custom voices and whether their model is there)
python add_voice.py --remove "Duck"   (take it out again)
```

## Voices from other people
Ask them for either their recordings folder (you train it) or a finished `.onnx` + `.onnx.json`,
plus a message saying you may use their voice on the server. Then run step 3.

## On the live server
The `.yml`/`.ftl` changes go in the PR as normal. The model files are **not** in git (too big):
copy `custom-<name>.onnx` and `custom-<name>.onnx.json` into the server's `tts-server\voices\` folder.
