@echo off
setlocal
title Fiesta Lab Control Center
set "FIESTA_ROOT=%~dp0"
set "FIESTA_PS_SHA=b6fefb0c24bd180236a8750d8fbea7b57820bd002fbd137d20b8672963afb145"
set "FIESTA_PY_SHA=c1e3decf7bbe1088f765b0d2fa6a3cbb15d96eed3c9bf95f57ef4b54d6e321c7"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -Command "$ErrorActionPreference='Stop'; try { $p=Join-Path $env:FIESTA_ROOT 'FiestaLab_v09.ps1'; $b=Join-Path $env:FIESTA_ROOT 'control_center_v09.py'; if ((Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -ne $env:FIESTA_PS_SHA -or (Get-FileHash -LiteralPath $b -Algorithm SHA256).Hash -ne $env:FIESTA_PY_SHA) { throw 'Empreinte incorrecte : telecharger les fichiers originaux de la version v0.9. Aucun deblocage.' }; Unblock-File -LiteralPath $p; Write-Host 'Fichiers v0.9 verifies.'; & $p } catch { Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }"
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" pause
exit /b %RC%
