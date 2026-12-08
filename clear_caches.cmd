@echo off
rem Double-clickable wrapper for clear_caches.ps1: shows what the build caches cost, then deletes
rem them. Pass -Force (or "-Force -IncludeBuildOutputs") to skip the prompt.
setlocal

set "SCRIPT=%~dp0clear_caches.ps1"

where pwsh >nul 2>nul
if %ERRORLEVEL% equ 0 (
    pwsh -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" %*
) else (
    powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" %*
)

set "RC=%ERRORLEVEL%"

rem A double-click closes this console the moment the script ends, taking the report with it - so
rem hold it open when no switch was passed. Never wait otherwise (a caller piping output, or a job),
rem and `timeout` also gives up immediately when stdin is redirected.
if "%~1"=="" (
    timeout /t 20 >nul 2>nul
)

exit /b %RC%
