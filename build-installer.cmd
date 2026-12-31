@echo off
rem Builds SimpleTools.exe and then dist\SimpleTools-Setup-<version>.exe with Inno Setup 6.
cd /d "%~dp0"
call "%~dp0build.cmd" || exit /b 1
set "ISCC=%~dp0tools\InnoSetup\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" (
  echo Inno Setup 6 was not found. Install it with: winget install JRSoftware.InnoSetup
  exit /b 1
)
"%ISCC%" /Q installer\SimpleTools.iss || exit /b 1
echo Created the installer in dist\
