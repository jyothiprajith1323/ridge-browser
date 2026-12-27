@echo off
rem Sets Ridge up for the assistants on this computer. Opens with a double click.
pushd "%~dp0" || exit /b 1
if exist integrations\setup\setup.ts goto run
popd
pushd "%~dp0..\.."
:run
where node >nul 2>nul
if errorlevel 1 (
  echo Node.js 22.18 or later is needed.
) else (
  node integrations\setup\setup.ts %*
)
popd
pause
