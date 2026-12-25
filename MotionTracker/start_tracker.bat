@echo off
echo ========================================================
echo Starting Motion Tracker Backend for Unity Motion Capture
echo ========================================================
cd /d "%~dp0"
if exist ".venv\Scripts\python.exe" (
    ".venv\Scripts\python.exe" app.py
) else (
    python app.py
)
pause
