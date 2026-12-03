@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /win32icon:app.ico /r:System.Management.dll /out:MonitorBrightness.exe MonitorBrightness.cs
if errorlevel 1 (pause) else (echo Done: MonitorBrightness.exe & timeout /t 3)
