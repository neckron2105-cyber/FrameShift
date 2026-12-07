@echo off
if exist "%~dp0dist\app\FrameShift.exe" (
    start "" "%~dp0dist\app\FrameShift.exe" %*
) else (
    start "" "%~dp0dist\FrameShift.exe" %*
)
