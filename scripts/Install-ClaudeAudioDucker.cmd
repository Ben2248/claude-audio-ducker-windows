@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-ClaudeAudioDucker.ps1" %*
exit /b %ERRORLEVEL%
