@echo off
rem Builds MacBar.exe with the C# compiler that ships with Windows. Nothing to install.
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set MD=%WINDIR%\System32\WinMetadata
if "%OUT%"=="" set OUT=MacBar.exe
"%FW%\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /nowarn:1701,1702,1685,618 /out:"%OUT%" /win32manifest:src\app.manifest /win32icon:src\MacBar.ico ^
 /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:"%FW%\System.Xaml.dll" ^
 /r:"%FW%\WPF\UIAutomationTypes.dll" /r:"%FW%\WPF\UIAutomationProvider.dll" /r:"%FW%\System.Management.dll" /r:"%FW%\System.Windows.Forms.dll" ^
 /r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll" /r:"%FW%\System.Runtime.InteropServices.WindowsRuntime.dll" ^
 /r:"%MD%\Windows.Foundation.winmd" /r:"%MD%\Windows.Media.winmd" /r:"%MD%\Windows.Devices.winmd" /r:"%MD%\Windows.Networking.winmd" /r:"%MD%\Windows.Storage.winmd" ^
 /resource:src\tools\Display.xaml,Display.xaml ^
 src\*.cs src\tools\*.cs
if errorlevel 1 exit /b 1
echo Built %OUT%
