@echo off
setlocal
pushd "%~dp0"
echo Optional Russian voice input. Download size: about 550 MB.
echo Vosk enables background microphone access the next time JarvisHUD starts.
echo Close JarvisHUD before continuing.
choice /C YN /M "Install Whisper and Vosk"
if errorlevel 2 exit /b 0
powershell.exe -NoProfile -File "%~dp0Install-Voice.ps1"
if errorlevel 1 (
    echo Installation failed. See INSTALL.md for manual setup.
    pause
    exit /b 1
)
echo Ready. Start JarvisHUD.exe and press F8.
pause
