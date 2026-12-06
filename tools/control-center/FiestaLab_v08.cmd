@echo off
setlocal
title Fiesta Lab Control Center
set "FIESTA_ROOT=%~dp0"
set "FIESTA_PS_SHA=4c6a4ccd9170f66ac873598693e9bbfd986a785440f088865a740a3aaa9324a9"
set "FIESTA_PY_SHA=1dbafd5b1a16ce242df45e48bbaea2622cde3f0633a5530d35b8931b0b3bd90a"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -Command "$ErrorActionPreference='Stop'; try { $p=Join-Path $env:FIESTA_ROOT 'FiestaLab_v08.ps1'; $b=Join-Path $env:FIESTA_ROOT 'control_center_v08.py'; if ((Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -ne $env:FIESTA_PS_SHA -or (Get-FileHash -LiteralPath $b -Algorithm SHA256).Hash -ne $env:FIESTA_PY_SHA) { throw 'Empreinte incorrecte : telecharger les fichiers originaux de la version v0.8. Aucun deblocage.' }; Unblock-File -LiteralPath $p; Write-Host 'Fichiers v0.8 verifies.'; & $p } catch { Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }"
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" pause
exit /b %RC%
