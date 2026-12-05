@echo off
setlocal
title Fiesta Lab Control Center
if not exist "%~dp0FiestaLab_v04.ps1" (
  echo Placer ce lanceur dans le dossier contenant FiestaLab_v04.ps1.
  pause
  exit /b 1
)
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0FiestaLab_v04.ps1"
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" pause
exit /b %RC%
