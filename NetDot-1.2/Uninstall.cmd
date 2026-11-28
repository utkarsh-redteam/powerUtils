@echo off
setlocal EnableExtensions
title NetDot uninstaller
set "APP=NetDot"
set "DEST=%LOCALAPPDATA%\%APP%"

echo Removing NetDot...
taskkill /im %APP%.exe /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v %APP% /f >nul 2>&1
reg delete "HKCU\Software\%APP%" /f >nul 2>&1
ping -n 2 127.0.0.1 >nul
if exist "%DEST%" rmdir /s /q "%DEST%"

echo Done. NetDot is stopped, removed from startup and deleted.
echo If you added an antivirus exception for NetDot, you can remove it now: %DEST%\*
echo.
pause
