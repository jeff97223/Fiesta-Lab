@echo off
setlocal
title Fiesta Lab Control Center
set "FIESTA_ROOT=%~dp0"
set "FIESTA_PS_SHA=067243f95a2b62a01a0de6dedd21ea93c23174e6854a9a6fecda71c86299ad2a"
set "FIESTA_PY_SHA=56de1399223499d3683cd6f1dc1c3ac96b2746f46efe35ecccd52f4ee04808f8"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -Command "$ErrorActionPreference='Stop'; try { $p=Join-Path $env:FIESTA_ROOT 'FiestaLab_v06.ps1'; $b=Join-Path $env:FIESTA_ROOT 'control_center_v06.py'; if ((Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -ne $env:FIESTA_PS_SHA -or (Get-FileHash -LiteralPath $b -Algorithm SHA256).Hash -ne $env:FIESTA_PY_SHA) { throw 'Empreinte incorrecte : telecharger les fichiers originaux de la version v0.6. Aucun deblocage.' }; Unblock-File -LiteralPath $p; Write-Host 'Fichiers v0.6 verifies.'; & $p } catch { Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }"
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" pause
exit /b %RC%
