@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" exit /b 1
if not exist "bin" mkdir "bin"
set "FLAGS=/nologo /codepage:65001 /warn:4 /warnaserror+ /optimize+ /platform:x64 /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll"
"%CSC%" %FLAGS% /target:exe /out:bin\scad-lira.exe src\Model.cs src\Reader.cs src\Writer.cs src\Audit.cs src\Program.cs
if errorlevel 1 exit /b 1
"%CSC%" %FLAGS% /target:winexe /define:DESKTOP /out:bin\ScadLira.exe src\*.cs
exit /b %errorlevel%
