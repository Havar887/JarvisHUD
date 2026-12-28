@echo off
setlocal
pushd "%~dp0"
if exist "bin\Windows\JarvisHUD.exe" (
    tasklist /FI "IMAGENAME eq JarvisHUD.exe" /NH | findstr /i /b /l "JarvisHUD.exe" >nul
    if not errorlevel 1 (
        echo JarvisHUD is running. Reopening without rebuilding.
        goto launch
    )
)
if exist ".local-ai\dotnet\dotnet.exe" (
    set "DOTNET_ROOT=%CD%\.local-ai\dotnet"
    set "DOTNET_CLI_HOME=%CD%\.local-ai\home"
    set "PATH=%CD%\.local-ai\dotnet;%PATH%"
)
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
where dotnet >nul 2>nul
if errorlevel 1 goto sdk
dotnet --list-sdks | findstr /b /l "10." >nul
if errorlevel 1 goto sdk
echo Testing JarvisHUD...
dotnet run --project tests\CoreChecks.csproj -c Release
if errorlevel 1 goto fail
echo Building JarvisHUD for Windows x64...
dotnet publish JarvisHUD.csproj -c Release -r win-x64 --self-contained true -o "bin\Windows"
if errorlevel 1 goto fail
:launch
call Run-Windows.cmd
if errorlevel 1 goto fail
popd
exit /b 0
:sdk
echo Please install Microsoft .NET 10 SDK x64, then reopen this file.
echo https://dotnet.microsoft.com/download/dotnet/10.0
goto stop
:fail
echo Build failed. Check the first error above and your NuGet connection.
:stop
popd
pause
exit /b 1
