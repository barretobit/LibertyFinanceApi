@echo off
rem Double-click to publish the API to MonsterASP.NET.
rem The first run asks for the Web Deploy password and saves it encrypted (see deploy.ps1).
rem Password changed? Run from a terminal: deploy.bat -NewPassword

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0deploy.ps1" %*
set deployExitCode=%errorlevel%
pause
exit /b %deployExitCode%
