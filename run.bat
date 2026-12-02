@echo off
setlocal
title Nesia Downloader - Debug Console
cd /d "%~dp0"

rem 1. Hentikan sisa proses lama di latar belakang sebelum mulai
taskkill /F /IM NesiaDownloader.exe /T >nul 2>&1

set "DOTNET_ROOT=%USERPROFILE%\.dotnet"
set "PATH=%USERPROFILE%\.dotnet;%LOCALAPPDATA%\Microsoft\dotnet;%LOCALAPPDATA%\Microsoft\WindowsApps;C:\Program Files\dotnet;%PATH%"

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0launcher.ps1"

rem 2. Hentikan kembali semua proses saat konsol ditutup
taskkill /F /IM NesiaDownloader.exe /T >nul 2>&1
