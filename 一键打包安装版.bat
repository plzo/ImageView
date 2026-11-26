@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoLogo -NoProfile -File "%~dp0scripts\package-installer.ps1" %*
set "result=%ERRORLEVEL%"
echo.
if not "%result%"=="0" (
  echo Installer packaging failed. Read the error above.
) else (
  echo Open release\installer for the Setup executable.
  echo The existing portable edition has not been changed.
)
pause
exit /b %result%
