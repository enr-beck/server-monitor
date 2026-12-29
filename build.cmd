@echo off
rem Builds ServerTray.exe with the C# compiler included in Windows.
rem Usage: build.cmd [version], e.g. build.cmd 1.0.0
setlocal
cd /d "%~dp0"
set "VERSION=%~1"
if "%VERSION%"=="" set "VERSION=0.0.0"
if not exist obj mkdir obj
> obj\Version.cs echo [assembly: System.Reflection.AssemblyVersion("%VERSION%")]
>> obj\Version.cs echo [assembly: System.Reflection.AssemblyFileVersion("%VERSION%")]
>> obj\Version.cs echo [assembly: System.Reflection.AssemblyInformationalVersion("%VERSION%")]
>> obj\Version.cs echo [assembly: System.Reflection.AssemblyTitle("ServerTray")]
>> obj\Version.cs echo [assembly: System.Reflection.AssemblyProduct("ServerTray")]
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu /win32manifest:src\app.manifest /out:ServerTray.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll src\Monitor.cs src\App.cs obj\Version.cs
if errorlevel 1 (echo Build failed. If ServerTray is running, quit it first. & exit /b 1)
echo ServerTray.exe %VERSION% has been built.
