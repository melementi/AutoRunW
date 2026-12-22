@echo off
rem Opened from inside the zip, Windows unpacks only this file.
if not exist "%~dp0Install-AutoRunW.ps1" (
  echo Right-click the zip, choose Extract All, then run Install-AutoRunW.bat from the extracted folder.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-AutoRunW.ps1" %*
rem 0 = installed, 3 = the script showed the problem and waited. Anything else means it never ran properly.
if %errorlevel%==0 exit /b 0
if %errorlevel%==3 exit /b 3
pause
exit /b 1
