@ECHO OFF
REM Kaynak kodu, logoyu ve WinDivert dosyalarini tek bir "sqbey elitclub.exe" yapar
PUSHD "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /platform:x64 /target:winexe "/out:..\sqbey elitclub.exe" /win32icon:sqbey.ico /resource:logo.png /resource:WinDivert.dll /resource:WinDivert64.sys /resource:LICENSE-windivert.txt sqbey.cs arayuz.cs
POPD
