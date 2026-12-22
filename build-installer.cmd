@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0packaging\Build-Installer.ps1" %*
set "EXITCODE=%ERRORLEVEL%"
if not "%EXITCODE%"=="0" (
  echo.
  echo [MyPartner Release Builder] Failed with exit code %EXITCODE%.
  exit /b %EXITCODE%
)
exit /b 0
