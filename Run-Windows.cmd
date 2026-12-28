@echo off
setlocal
pushd "%~dp0"
if not exist "bin\Windows\JarvisHUD.exe" (
    echo Build the app first with Start-Windows.cmd
    popd
    exit /b 1
)
if exist ".local-ai\ollama\ollama.exe" (
    set "OLLAMA_HOST=127.0.0.1:11434"
    set "OLLAMA_NO_CLOUD=1"
    set "OLLAMA_MODELS=%CD%\.local-ai\ollama-models"
    curl.exe -fs --noproxy "*" --max-time 2 http://127.0.0.1:11434/api/version >nul
    if errorlevel 1 powershell.exe -NoProfile -Command "Start-Process -WindowStyle Hidden -FilePath '.\.local-ai\ollama\ollama.exe' -ArgumentList 'serve'"
)
start "" "%CD%\bin\Windows\JarvisHUD.exe"
popd
exit /b 0
