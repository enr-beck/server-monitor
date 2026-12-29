@echo off
rem Builds ServerTray.exe with the C# compiler included in Windows.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu /win32manifest:src\app.manifest /out:ServerTray.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll src\Monitor.cs src\App.cs
if errorlevel 1 (echo Build failed. If ServerTray is running, quit it first. & exit /b 1)
echo ServerTray.exe has been built.
