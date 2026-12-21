@echo off
rem Builds ..\biubiu-gpn.exe and ..\biubiu-manager.exe with the C# compiler that ships with Windows. Close both first.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File pack.ps1
if errorlevel 1 (
  echo BUILD FAILED
  if not "%1"=="nopause" pause
  exit /b 1
)
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /target:winexe /win32icon:app.ico /resource:app.ico,app.ico /resource:secret.key,secret.key /resource:obj\core.txt,core.txt /resource:obj\sing-box.exe.gz,sing-box.exe.gz /resource:obj\libcronet.dll.gz,libcronet.dll.gz /win32manifest:app.manifest /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /out:..\biubiu-gpn.exe *.cs
if errorlevel 1 (echo BUILD FAILED) else (echo OK: biubiu-gpn.exe)
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /target:winexe /win32icon:app.ico /resource:app.ico,app.ico /resource:secret.key,secret.key /win32manifest:manager\app.manifest /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /out:..\biubiu-manager.exe manager\*.cs Config.cs Core.cs Vault.cs
if errorlevel 1 (echo BUILD FAILED: manager) else (echo OK: biubiu-manager.exe)
if not "%1"=="nopause" pause
