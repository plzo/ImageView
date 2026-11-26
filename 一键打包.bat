@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoLogo -NoProfile -File "%~dp0scripts\package.ps1" %*
set "result=%ERRORLEVEL%"
if not "%result%"=="0" (
  echo.
  echo Packaging failed. Read the error above.
) else (
  echo.
  echo Open the release folder for the portable application and ZIP.
)
pause
exit /b %result%
