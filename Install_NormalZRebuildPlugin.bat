@echo off
chcp 65001 >nul
setlocal EnableExtensions

set "SCRIPT_DIR=%~dp0"
set "INSTALL_PS1=%SCRIPT_DIR%Install_NormalZRebuildPlugin.ps1"

if not exist "%INSTALL_PS1%" (
  echo Install_NormalZRebuildPlugin.ps1 was not found.
  echo Please keep the BAT and PS1 files in the same folder.
  pause
  exit /B 1
)

"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%INSTALL_PS1%"
exit /B %ERRORLEVEL%
