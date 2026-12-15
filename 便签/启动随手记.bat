@echo off
setlocal
cd /d "%~dp0"
where pyw.exe >nul 2>&1
if not errorlevel 1 (
    start "" pyw.exe -3 "%~dp0floating_notes.py"
    exit /b 0
)
where pythonw.exe >nul 2>&1
if not errorlevel 1 (
    start "" pythonw.exe "%~dp0floating_notes.py"
    exit /b 0
)
where py.exe >nul 2>&1
if not errorlevel 1 (
    py.exe -3 "%~dp0floating_notes.py"
    exit /b %errorlevel%
)
where python.exe >nul 2>&1
if not errorlevel 1 (
    python.exe "%~dp0floating_notes.py"
    exit /b %errorlevel%
)
echo Python 3 was not found. Please install Python 3, then retry.
pause
