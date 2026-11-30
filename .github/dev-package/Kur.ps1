# Postacı Dev'i bu bilgisayara kurar ya da günceller ("Dev paketi" iş akışının ürettiği zip'ten).
# Zip'i açtığın klasörde:
#   powershell -ExecutionPolicy Bypass -File .\Kur.ps1
# Windows'ta Geliştirici modu açık olmalı; yönetici yetkisi gerekmez. Uygulama imzasızdır: paket bir klasöre
# kopyalanıp oradan kaydedilir (Visual Studio'nun yaptığı gibi), o klasör silinmemeli.
# Kaldırmak için:
#   Get-AppxPackage ordaolmayanadam.Postaci.Dev | Remove-AppxPackage; Remove-Item -Recurse "$env:LOCALAPPDATA\PostaciDev"

$ErrorActionPreference = 'Stop'
$kaynak = Join-Path $PSScriptRoot 'Uygulama'
$hedef = Join-Path $env:LOCALAPPDATA 'PostaciDev'
$paketAdi = 'ordaolmayanadam.Postaci.Dev'

if (-not (Test-Path (Join-Path $kaynak 'AppxManifest.xml'))) {
    throw "Uygulama klasörü bulunamadı. Kur.ps1'i zip'in açıldığı klasörden çalıştır."
}

$kilit = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' -ErrorAction SilentlyContinue
if (-not $kilit -or $kilit.AllowDevelopmentWithoutDevLicense -ne 1) {
    Write-Host 'Geliştirici modu kapalı. Ayarlar > Sistem > Geliştiriciler için > Geliştirici modu seçeneğini açıp yeniden dene.' -ForegroundColor Yellow
    exit 1
}

$calisan = Get-Process -Name Postaci -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($hedef, [StringComparison]::OrdinalIgnoreCase) }
if ($calisan) {
    Write-Host 'Postacı Dev açık. Bildirim alanındaki simgesinden çıkıp yeniden dene.' -ForegroundColor Yellow
    exit 1
}

$mevcut = Get-AppxPackage -Name $paketAdi
# Windows registers a build again only as a higher version (each package carries its build number).
$yeniSurum = [version]([xml](Get-Content (Join-Path $kaynak 'AppxManifest.xml') -Raw -Encoding UTF8)).Package.Identity.Version
if ($mevcut -and [version]$mevcut.Version -ge $yeniSurum) {
    Write-Host "Postacı Dev $($mevcut.Version) zaten kurulu; bu paket $yeniSurum. Daha yeni bir paket indir." -ForegroundColor Yellow
    exit 0
}
if ($mevcut -and $mevcut.InstallLocation -and -not $mevcut.InstallLocation.TrimEnd('\').Equals($hedef, [StringComparison]::OrdinalIgnoreCase)) {
    Write-Host "Postacı Dev başka bir yerden kurulmuş ($($mevcut.InstallLocation))." -ForegroundColor Yellow
    Write-Host 'Önce onu kaldır (ayarları ve oturumu da silinir), sonra yeniden dene:'
    Write-Host "  Get-AppxPackage $paketAdi | Remove-AppxPackage"
    exit 1
}

# Windows App Runtime: Store'dan Postacı kuruluysa zaten vardır; daha yenisi varsa Windows bunu atlar.
foreach ($bagimlilik in Get-ChildItem (Join-Path $PSScriptRoot 'Bagimliliklar') -Filter *.msix -ErrorAction SilentlyContinue) {
    try {
        Add-AppxPackage -Path $bagimlilik.FullName
        Write-Host "Bağımlılık: $($bagimlilik.Name)"
    }
    catch {
        Write-Host "Bağımlılık atlandı ($($bagimlilik.Name)): $($_.Exception.Message)" -ForegroundColor DarkGray
    }
}

if (Test-Path $hedef) { Remove-Item -Recurse -Force $hedef }
Copy-Item -Recurse $kaynak $hedef
Add-AppxPackage -Register (Join-Path $hedef 'AppxManifest.xml')

if ($mevcut) { Write-Host 'Postacı Dev güncellendi.' -ForegroundColor Green }
else { Write-Host 'Postacı Dev kuruldu; Başlat menüsünden açabilirsin.' -ForegroundColor Green }
