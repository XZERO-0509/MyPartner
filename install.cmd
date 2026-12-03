@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0packaging\Install-MyPartner.ps1" %*
set "EXITCODE=%ERRORLEVEL%"
if not "%EXITCODE%"=="0" (
  echo.
  echo [MyPartner Installer] Failed with exit code %EXITCODE%.
  echo "%*" | findstr /I /C:"-NoPause" >nul || pause
  exit /b %EXITCODE%
)
exit /b 0
