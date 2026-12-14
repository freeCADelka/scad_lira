@echo off
setlocal
cd /d "%~dp0..\.."
if /I "%~1"=="test" (
    call test.cmd
) else (
    call build.cmd
)
exit /b %errorlevel%
