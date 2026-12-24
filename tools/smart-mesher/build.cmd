@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" exit /b 1
if not defined SM_BIN set "SM_BIN=..\..\bin"
if not exist "%SM_BIN%" mkdir "%SM_BIN%"
set "BASE=..\..\src"
set "FILES=%BASE%\Model.cs %BASE%\Reader.cs %BASE%\Writer.cs %BASE%\Audit.cs Plan.cs Paving.cs Wings.cs Bend.cs CornerBlocks.cs CrossField.cs Reroute.cs SupportStudy.cs Grading.cs PlanCases.cs Benchmark.cs BenchmarkForm.cs StudyCheck.cs Sections.cs Signed.cs WallGrid.cs WallVolume.cs Recovery.cs StudyForm.cs Footprints.cs FaceAudit.cs Adaptive.cs Transfer.cs OriginalLoads.cs Pressure.cs ContactTransfer.cs SupportMoments.cs SpanRepair.cs Regularize.cs Collar.cs Transition.cs AdaptiveForm.cs MomentTrend.cs Axes.cs Corners.cs PatchFit.cs Grid.cs Local.cs Comparison.cs RepairImpact.cs ImpactForm.cs Study.cs Perimeter.cs SlopeSearch.cs EdgeRun.cs Junctions.cs Priority.cs Choice.cs Series.cs SeriesForm.cs Ui.cs CompareForm.cs Envelope.cs Polygon.cs Structure.cs Output.cs AssemblyView.cs Desktop.cs"
set "FLAGS=/nologo /codepage:65001 /warn:4 /warnaserror+ /optimize+ /platform:x64 /r:System.Core.dll /r:Microsoft.CSharp.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /resource:ru.tsv,ru.tsv /resource:repair-values.csv,repair-values.csv /resource:beams-values.tsv,beams-values.tsv /resource:local.mesh,local.mesh /resource:faces.mesh,faces.mesh /resource:beams.lira.txt,beams.lira.txt"
"%CSC%" %FLAGS% /target:exe /main:SmartMesher.Command /out:"%SM_BIN%\smart-mesher.exe" %FILES%
if errorlevel 1 exit /b 1
"%CSC%" %FLAGS% /target:winexe /main:SmartMesher.Desk /out:"%SM_BIN%\SmartMesher.exe" %FILES%
if errorlevel 1 exit /b 1
if /I not "%~1"=="test" exit /b 0
"%CSC%" %FLAGS% /target:exe /main:SmartMesher.Tests /out:"%SM_BIN%\MeshTests.exe" %FILES% Tests.cs
if errorlevel 1 exit /b 1
"%SM_BIN%\MeshTests.exe"
exit /b %errorlevel%
