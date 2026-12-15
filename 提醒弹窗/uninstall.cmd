@echo off
setlocal
set "DEST=%LOCALAPPDATA%\TinyReminderDesk"
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v TinyReminderDesk /f >nul 2>nul
taskkill /IM TinyReminderDesk.exe >nul 2>nul
del /Q "%DEST%\TinyReminderDesk.exe" >nul 2>nul
del /Q "%DEST%\uninstall.cmd" >nul 2>nul
echo TinyReminder has been removed. Your reminder data was kept in:
echo %DEST%\reminders.xml
pause
