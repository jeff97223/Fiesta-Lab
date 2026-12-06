@echo off
setlocal
title Fiesta Lab Control Center
set "FIESTA_ROOT=%~dp0"
set "FIESTA_PS_SHA=97b5f0b009bd5a864808b3bdc38532d0de34ee80138a6c6fbfcf72a81969cf3e"
set "FIESTA_PY_SHA=4333e385349471e7c8d3ff26221ca6b14380cb68f3a7931755cf9e6b566e6226"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -Command "$ErrorActionPreference='Stop'; try { $p=Join-Path $env:FIESTA_ROOT 'FiestaLab_v05.ps1'; $b=Join-Path $env:FIESTA_ROOT 'control_center_v05.py'; if ((Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -ne $env:FIESTA_PS_SHA -or (Get-FileHash -LiteralPath $b -Algorithm SHA256).Hash -ne $env:FIESTA_PY_SHA) { throw 'Empreinte incorrecte : telecharger les fichiers originaux de la version v0.5. Aucun deblocage.' }; Unblock-File -LiteralPath $p; Write-Host 'Fichiers v0.5 verifies.'; & $p } catch { Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }"
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" pause
exit /b %RC%
