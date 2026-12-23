@echo off
if exist "%~dp0PartsDesk.exe" (
  start "" "%~dp0PartsDesk.exe" --demo
) else (
  start "" "%~dp0out\PartsDesk.exe" --demo
)
