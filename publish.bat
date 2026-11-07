@echo off
setlocal
title Nesia Downloader - Build Single File Release
cd /d "%~dp0"

echo ========================================================
echo        Nesia Downloader - Single File Publisher
echo ========================================================
echo.
echo [1/3] Membangun berkas Release Single-File (win-x64)...
dotnet publish NesiaDownloader.csproj -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -o "%~dp0dist"

if %ERRORLEVEL% NEQ 0 (
    echo.
    echo [ERROR] Proses publish gagal! Periksa error di atas.
    pause
    exit /b %ERRORLEVEL%
)

rem Salin assets, tools, dan wwwroot ke folder output dist
if exist "%~dp0Assets\app.ico" copy /Y "%~dp0Assets\app.ico" "%~dp0dist\" >nul 2>&1

if not exist "%~dp0dist\tools" mkdir "%~dp0dist\tools"
xcopy /Y /E /I "%~dp0tools" "%~dp0dist\tools" >nul 2>&1

if not exist "%~dp0dist\wwwroot" mkdir "%~dp0dist\wwwroot"
xcopy /Y /E /I "%~dp0wwwroot" "%~dp0dist\wwwroot" >nul 2>&1

echo.
echo [2/3] Menerapkan tanda tangan digital (Authenticode)...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Select-Object -First 1; if ($cert) { Set-AuthenticodeSignature -FilePath '%~dp0dist\NesiaDownloader.exe' -Certificate $cert | Out-Null; Write-Host '  Tanda tangan digital berhasil diterapkan.' -ForegroundColor Green } else { Write-Host '  Sertifikat lokal tidak ditemukan, dilewati.' -ForegroundColor Gray }"

echo.
echo [3/3] Selesai! Berkas siap dijalankan atau didistribusikan:
echo       Folder: %~dp0dist\
echo       Berkas: NesiaDownloader.exe
echo ========================================================
echo.

set /p BUILD_INSTALLER="Apakah Anda ingin membuat Installer Setup (.exe)? (Y/N) [Default: N]: "
if /i "%BUILD_INSTALLER%"=="Y" (
    echo.
    echo Menjalankan skrip pembuatan installer...
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Installer\build-installer.ps1"
)

explorer "%~dp0dist"
pause
