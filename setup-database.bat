@echo off
rem Double-click to run the sql\ scripts on the production database (see setup-database.ps1).
rem Password changed? Run from a terminal: setup-database.bat -NewPassword

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup-database.ps1" %*
set setupExitCode=%errorlevel%
pause
exit /b %setupExitCode%
