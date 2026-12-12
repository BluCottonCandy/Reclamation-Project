@echo off
REM #Reclamation Project - train a custom TTS voice inside WSL. See VOICE_MAKER.md.
REM Usage: train_voice.bat <voice name> <male|female> [epochs]
REM Example: train_voice.bat duck male
if "%~2"=="" (
  echo Usage: train_voice.bat ^<voice name^> ^<male^|female^> [epochs]
  echo The recordings must be in recordings\^<voice name^> ^(made with record_voice.py^).
  pause
  exit /b 1
)
cd /d "%~dp0"
REM "%~dp0." (with the dot) stops the trailing backslash from escaping the quote.
for /f "usebackq delims=" %%P in (`wsl wslpath -a "%~dp0."`) do set HERE=%%P
REM tr strips Windows line endings in case git converted the script.
wsl bash -lc "cd '%HERE%' && bash <(tr -d '\r' < train_voice.sh) '%HERE%/recordings/%~1' '%~1' '%~2' %3"
pause
