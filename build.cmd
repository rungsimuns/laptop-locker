@echo off
rem Builds LaptopLocker.exe with the C# compiler bundled with .NET Framework 4.x (no SDK needed).
setlocal
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /target:winexe /win32icon:icon.ico ^
  /out:LaptopLocker.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll LaptopLocker.cs
if errorlevel 1 (echo Build failed.& exit /b 1)
echo Built %~dp0LaptopLocker.exe
