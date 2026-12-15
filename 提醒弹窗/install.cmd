@echo off
setlocal
set "DEST=%LOCALAPPDATA%\TinyReminderDesk"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo The built-in .NET Framework compiler was not found.
  echo Enable .NET Framework 4.x or build TinyReminder.cs with a compatible C# compiler.
  pause
  exit /b 1
)
if not exist "%DEST%" mkdir "%DEST%"
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /out:"%DEST%\TinyReminder.new.exe" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:System.Runtime.Serialization.dll "%~dp0TinyReminder.cs"
if errorlevel 1 (
  echo Build failed. The old app has not been replaced.
  pause
  exit /b 1
)
taskkill /IM TinyReminderDesk.exe >nul 2>nul
move /Y "%DEST%\TinyReminder.new.exe" "%DEST%\TinyReminderDesk.exe" >nul
if errorlevel 1 (
  echo Could not replace the executable. Exit the old app from its tray menu and retry.
  pause
  exit /b 1
)
copy /Y "%~dp0uninstall.cmd" "%DEST%\uninstall.cmd" >nul
start "" "%DEST%\TinyReminderDesk.exe" --install
exit /b 0
