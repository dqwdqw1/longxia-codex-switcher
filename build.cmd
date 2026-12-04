@echo off
REM 双击此脚本即可使用 Windows 自带编译器一键生成 CodexSwitcher.exe 与发布压缩包
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
if errorlevel 1 pause
