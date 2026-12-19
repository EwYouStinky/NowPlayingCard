@echo off
setlocal
cd /d "%~dp0"

set HAVE=0
dotnet --list-sdks 2>nul | findstr /r "^[0-9]" >nul && set HAVE=1
if "%HAVE%"=="0" (
  echo No .NET SDK found on this PC.
  where winget >nul 2>nul
  if errorlevel 1 (
    echo Install the .NET 8 SDK from https://aka.ms/dotnet/download then run build.bat again.
    pause
    exit /b 1
  )
  echo Installing the .NET 8 SDK with winget...
  winget install --id Microsoft.DotNet.SDK.8 -e --accept-package-agreements --accept-source-agreements
  echo.
  echo If the install worked, close this window and double-click build.bat again.
  pause
  exit /b
)

if exist out rmdir /s /q out
echo Building Now Playing Card (the first build downloads packages, about a minute)...
dotnet publish NowPlayingCard.csproj -c Release -o out
if not exist "out\NowPlayingCard.exe" (
  echo.
  echo Build failed. Copy the messages above and send them to Claude.
  pause
  exit /b 1
)
echo.
echo Done. Your app: %~dp0out\NowPlayingCard.exe
start "" explorer "%~dp0out"
pause
