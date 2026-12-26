@echo off
cd /d "%~dp0"
if not exist "portable\Lingua.exe" (
  echo Build the application first using BUILD_WINDOWS.bat.
  pause
  exit /b 1
)
start "" "portable\Lingua.exe"
