@echo off
setlocal
call "%~dp0scripts\project-env.cmd"
if errorlevel 1 exit /b 1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\check-game.ps1" %*
exit /b %errorlevel%
