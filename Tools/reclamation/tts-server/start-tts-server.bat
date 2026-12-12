@echo off
REM #Reclamation Project - starts the local TTS voice server. Leave this window open while playing.
cd /d "%~dp0"
python reclamation_tts_server.py %*
pause
