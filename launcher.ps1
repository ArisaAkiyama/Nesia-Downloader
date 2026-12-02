[Console]::Title = "Nesia Downloader - Debug Console"
Clear-Host

Write-Host "========================================================" -ForegroundColor Cyan
Write-Host "               Nesia Downloader Debug Console" -ForegroundColor Cyan
Write-Host "========================================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "  Direktori Proyek: $PSScriptRoot"
Write-Host "  Berkas Proyek   : NesiaDownloader.csproj"
Write-Host "  Mode            : Live Debug (dotnet run)"
Write-Host ""
Write-Host "  [1/2] Membersihkan proses latar belakang..." -ForegroundColor Gray
Stop-Process -Name "NesiaDownloader" -Force -ErrorAction SilentlyContinue

$dotnetCandidates = @("$env:USERPROFILE\.dotnet", "$env:LOCALAPPDATA\Microsoft\dotnet", "C:\Program Files\dotnet")
foreach ($dotnetDir in $dotnetCandidates) {
    if (Test-Path (Join-Path $dotnetDir "dotnet.exe")) {
        $env:PATH = "$dotnetDir;$env:PATH"
        $env:DOTNET_ROOT = $dotnetDir
        break
    }
}

Write-Host "  [2/2] Menjalankan aplikasi langsung dari proyek..." -ForegroundColor Green
Write-Host ""
Write-Host "  PENTING:" -ForegroundColor Yellow
Write-Host "  - Semua log, status, dan pesan galat (error) dicetak di sini." -ForegroundColor Yellow
Write-Host "  - Jika jendela ini ditutup (klik X), aplikasi dan semua proses" -ForegroundColor Yellow
Write-Host "    di latar belakang otomatis BERHENTI seketika." -ForegroundColor Yellow
Write-Host "========================================================" -ForegroundColor Cyan
Write-Host ""

$projPath = Join-Path $PSScriptRoot "NesiaDownloader.csproj"

try {
    # Jalankan dotnet run langsung di konsol ini dan oper ID proses konsol ($PID) sebagai parent-pid
    & dotnet run --project "$projPath" -- --parent-pid $PID
    if ($LASTEXITCODE -ne 0) {
        Write-Host ""
        Write-Host "[PERINGATAN] Aplikasi berhenti dengan kode keluar (Exit Code): $LASTEXITCODE" -ForegroundColor Red
        Write-Host "Jika jendela aplikasi tidak sempat muncul, penyebab utamanya adalah pemblokiran berkas DLL" -ForegroundColor Yellow
        Write-Host "oleh Windows Smart App Control / Code Integrity (0x800711C7)." -ForegroundColor Yellow
        Write-Host "Solusi: Tambahkan folder proyek ini ke Exclusion Windows Security, atau aktifkan Developer Mode." -ForegroundColor Cyan
    }
}
catch {
    Write-Host "[ERROR] $($_.Exception.Message)" -ForegroundColor Red
}
finally {
    # Pastikan aplikasi Nesia Downloader dihentikan saat konsol selesai
    Stop-Process -Name "NesiaDownloader" -Force -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "========================================================" -ForegroundColor Cyan
Write-Host "Aplikasi telah selesai / berhenti." -ForegroundColor Cyan
Write-Host "========================================================" -ForegroundColor Cyan
Write-Host "Tekan sembarang tombol untuk menutup..."
$null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown")
