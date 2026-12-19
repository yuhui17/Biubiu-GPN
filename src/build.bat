@echo off
rem Builds ..\biubiu-gpn.exe with the C# compiler that ships with Windows. Close the app first.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /target:winexe /win32icon:app.ico /resource:app.ico,app.ico /win32manifest:app.manifest /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /out:..\biubiu-gpn.exe *.cs
if errorlevel 1 (echo BUILD FAILED) else (echo OK: biubiu-gpn.exe)
if not "%1"=="nopause" pause
