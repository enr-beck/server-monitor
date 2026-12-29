@echo off
rem Baut ServerTray.exe mit dem in Windows enthaltenen C#-Compiler.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu /win32manifest:src\app.manifest /out:ServerTray.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll src\Monitor.cs src\App.cs
if errorlevel 1 (echo Fehler beim Bauen. & exit /b 1)
echo ServerTray.exe wurde gebaut.
