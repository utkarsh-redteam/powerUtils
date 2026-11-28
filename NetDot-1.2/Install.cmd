@echo off
setlocal EnableExtensions
title NetDot installer
rem ---------------------------------------------------------------------------------------------
rem  Builds NetDot.exe from NetDot.cs with the C# compiler that ships inside Windows (.NET 4.x),
rem  installs it to %LOCALAPPDATA%\NetDot, adds it to startup and starts it. No admin rights needed.
rem  Run it again any time to rebuild after editing NetDot.cs.
rem ---------------------------------------------------------------------------------------------
set "APP=NetDot"
set "SRC=%~dp0NetDot.cs"
set "DEST=%LOCALAPPDATA%\%APP%"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%SRC%" (
  echo Can't find NetDot.cs next to this installer. Extract the whole zip first, then run Install.cmd again.
  goto :fail
)
if not exist "%CSC%" (
  echo Can't find the .NET Framework 4 C# compiler ^(csc.exe^) under %WINDIR%\Microsoft.NET.
  goto :fail
)

rem NetDot has to run as you, not as administrator, or later installs can't close or replace it.
whoami /groups | find "S-1-16-12288" >nul
if not errorlevel 1 goto :elevated

echo Closing NetDot if it is already running...
taskkill /im %APP%.exe /f >nul 2>&1
set /a waited=0
:waitexit
tasklist /fi "imagename eq %APP%.exe" 2>nul | find /i "%APP%.exe" >nul
if errorlevel 1 goto :build
set /a waited+=1
if %waited% geq 10 goto :stillrunning
ping -n 2 127.0.0.1 >nul
goto :waitexit

:build
if not exist "%DEST%" mkdir "%DEST%"
echo Building %APP%.exe ...
"%CSC%" /nologo /target:winexe /optimize+ /out:"%DEST%\%APP%.exe" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll "%SRC%"
if errorlevel 1 goto :blocked
rem Antivirus sometimes removes a new program a moment after it's written, so check again.
ping -n 3 127.0.0.1 >nul
if not exist "%DEST%\%APP%.exe" goto :blocked

echo Adding NetDot to startup...
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v %APP% /t REG_SZ /d "\"%DEST%\%APP%.exe\"" /f >nul
if errorlevel 1 echo Couldn't add the startup entry - use "Start with Windows" in NetDot's menu instead.

start "" "%DEST%\%APP%.exe"
echo.
echo Done. NetDot is running and will start with Windows.
echo If the dot isn't on the taskbar, click the ^^ arrow next to the clock and drag the dot onto the taskbar.
echo.
pause
exit /b 0

:blocked
echo.
echo NetDot.exe could not be created.
echo.
echo If the lines above say "Access is denied", or your antivirus just showed a warning about NetDot.exe,
echo the antivirus blocked it. That's a false alarm: NetDot is a brand-new, unsigned program, so the
echo antivirus has never seen it before. Its full source code is NetDot.cs, next to this installer.
echo.
echo To fix it, tell your antivirus to trust NetDot's folder, then run Install.cmd again:
echo     %DEST%\*
echo In AVG: Menu, Settings, General, Exceptions, Add exception - paste the line above.
echo.
echo If the lines above show other errors instead, NetDot.cs was changed or damaged - extract it again.
goto :fail

:stillrunning
echo.
echo NetDot is still running and this installer can't close it - it was probably started as administrator.
echo Right-click the dot next to the clock and choose "Exit NetDot", or end NetDot in Task Manager,
echo then run Install.cmd again.
goto :fail

:elevated
echo.
echo Please run Install.cmd by double-clicking it, not with "Run as administrator".
echo NetDot has to run as you, so it shows on your taskbar and later installs can replace it.
goto :fail

:fail
echo.
pause
exit /b 1
