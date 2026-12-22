@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-AutoRunW.ps1" %*
rem Exit code 1 means the script never ran properly, so keep the window open to show why.
if %errorlevel%==1 pause
