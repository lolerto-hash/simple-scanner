@echo off
cd /d "%~dp0"
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /target:winexe /optimize+ /win32icon:app.ico /r:Microsoft.CSharp.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:Scanner.exe Scanner.cs
if errorlevel 1 (echo Build failed & pause & exit /b 1)
echo Done: Scanner.exe
