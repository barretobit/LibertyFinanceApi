@echo off
rem Double-click to write a full backup of the production database into backups\ (see backup-database.ps1).

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0backup-database.ps1" %*
set backupExitCode=%errorlevel%
pause
exit /b %backupExitCode%
