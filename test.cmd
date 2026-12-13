@echo off
setlocal
cd /d "%~dp0"
call build.cmd
if errorlevel 1 exit /b 1
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /warn:4 /warnaserror+ /platform:x64 /main:TestSuite /out:bin\Tests.exe /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll src\*.cs tests\TestSuite.cs
if errorlevel 1 exit /b 1
bin\Tests.exe
exit /b %errorlevel%
