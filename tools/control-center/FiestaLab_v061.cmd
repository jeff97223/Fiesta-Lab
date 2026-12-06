@echo off
setlocal
title Fiesta Lab Control Center
set "FIESTA_ROOT=%~dp0"
set "FIESTA_PS_SHA=46fccc1c4df948fe25d34953679ea4a804638d2edaad1dd86d21613db0b95510"
set "FIESTA_PY_SHA=5b850712eb20a142b577f2f620ae379ac91f37c29143fe58d2242ee3341098d3"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -Command "$ErrorActionPreference='Stop'; try { $p=Join-Path $env:FIESTA_ROOT 'FiestaLab_v061.ps1'; $b=Join-Path $env:FIESTA_ROOT 'control_center_v061.py'; if ((Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -ne $env:FIESTA_PS_SHA -or (Get-FileHash -LiteralPath $b -Algorithm SHA256).Hash -ne $env:FIESTA_PY_SHA) { throw 'Empreinte incorrecte : telecharger les fichiers originaux de la version v0.6.1. Aucun deblocage.' }; Unblock-File -LiteralPath $p; Write-Host 'Fichiers v0.6.1 verifies.'; & $p } catch { Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }"
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" pause
exit /b %RC%
