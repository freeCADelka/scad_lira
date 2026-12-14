@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" exit /b 1
if not exist "..\..\bin" mkdir "..\..\bin"
set "BASE=..\..\src"
set "FILES=%BASE%\Model.cs %BASE%\Reader.cs %BASE%\Writer.cs %BASE%\Audit.cs Plan.cs Grid.cs Envelope.cs Structure.cs Output.cs AssemblyView.cs Desktop.cs"
set "FLAGS=/nologo /codepage:65001 /warn:4 /warnaserror+ /optimize+ /platform:x64 /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /resource:faceted.mesh,faceted.mesh"
"%CSC%" %FLAGS% /target:exe /main:SmartMesher.Command /out:..\..\bin\smart-mesher.exe %FILES%
if errorlevel 1 exit /b 1
"%CSC%" %FLAGS% /target:winexe /main:SmartMesher.Desk /out:..\..\bin\SmartMesher.exe %FILES%
if errorlevel 1 exit /b 1
if /I not "%~1"=="test" exit /b 0
"%CSC%" %FLAGS% /target:exe /main:SmartMesher.Tests /out:..\..\bin\MeshTests.exe %FILES% Tests.cs
if errorlevel 1 exit /b 1
..\..\bin\MeshTests.exe
exit /b %errorlevel%
