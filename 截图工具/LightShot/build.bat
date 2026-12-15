@echo off
cd /d "%~dp0"
set "FX=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
"%FX%\csc.exe" /nologo /target:winexe /optimize+ /platform:anycpu /out:LightShot.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll LightShot.cs
if errorlevel 1 (pause & exit /b 1)
start "" "%~dp0LightShot.exe"
