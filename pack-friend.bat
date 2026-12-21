@echo off
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0server\users.ps1" -Action add -Gui
if errorlevel 1 pause
