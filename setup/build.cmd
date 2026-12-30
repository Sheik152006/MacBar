@echo off
rem Builds dist\MacBar.exe and the installer dist\MacBar-Setup.exe. MacBar can keep running meanwhile.
setlocal
cd /d "%~dp0.."
if not exist dist mkdir dist
set OUT=dist\MacBar.exe
call .\build.cmd
if errorlevel 1 exit /b 1
copy /y MacBar.exe.config dist\ >nul
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%FW%\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /out:dist\MacBar-Setup.exe /win32manifest:src\app.manifest /win32icon:src\MacBar.ico ^
 /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:"%FW%\System.Xaml.dll" /r:"%FW%\Microsoft.CSharp.dll" ^
 /resource:dist\MacBar.exe,MacBar.exe /resource:MacBar.exe.config,MacBar.exe.config setup\Setup.cs
if errorlevel 1 exit /b 1
echo Built dist\MacBar-Setup.exe
