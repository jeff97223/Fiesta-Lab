@echo off
setlocal
set "PY=%USERPROFILE%\anaconda3\python.exe"
if not exist "%PY%" (
  echo Python Anaconda introuvable : %PY%
  pause
  exit /b 1
)
if not exist "%~dp0control_center_v02.py" (
  echo Placer control_center_v02.py dans le meme dossier que ce lanceur.
  pause
  exit /b 1
)
"%PY%" "%~dp0control_center_v02.py"
if errorlevel 1 pause
