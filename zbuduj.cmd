@echo off
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /codepage:65001 /target:winexe /out:Tasma.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll Tasma.cs
if errorlevel 1 (echo BLAD - przyslij zrzut tego okna) else (echo Gotowe - uruchom Tasma.exe)
pause
