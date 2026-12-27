@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>&1
if errorlevel 1 (
  echo Install .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0
  pause
  exit /b 1
)
powershell -NoProfile -File UnityData\PREPARE_SCHEMA.ps1
if errorlevel 1 goto fail
dotnet run --project Lingua.Tests\Lingua.Tests.csproj -c Release
if errorlevel 1 goto fail
dotnet publish Lingua.Studio\Lingua.Studio.csproj -c Release -r win-x64 --self-contained true -o portable
if errorlevel 1 goto fail
dotnet publish Lingua.PatchRunner\Lingua.PatchRunner.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o portable\PatchRunner
if errorlevel 1 goto fail
dotnet run --project Lingua.Tests\Lingua.Tests.csproj -c Release -- --make-smoke-installer "%CD%\portable\PatchRunner\LinguaPatchRunner.exe" "%CD%\portable\PatchRunner\smoke-test.exe"
if errorlevel 1 goto fail
start "" /wait "%CD%\portable\PatchRunner\smoke-test.exe" --validate-only
if errorlevel 1 goto fail
del "%CD%\portable\PatchRunner\smoke-test.exe"
echo.
if not exist portable\licenses mkdir portable\licenses
copy /Y licenses\runtime\*.txt portable\licenses\ >nul
powershell -NoProfile -File OfflineEngine\BUILD_RUNTIME.ps1 -Destination portable/OfflineEngine
if errorlevel 1 goto fail
echo Build ready: portable\Lingua.exe
pause
exit /b 0
:fail
echo Build failed. See the errors above.
pause
exit /b 1
