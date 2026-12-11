@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-Native.ps1"
echo.
echo Please read the result above; it is safe to retry after fixing errors.
pause
