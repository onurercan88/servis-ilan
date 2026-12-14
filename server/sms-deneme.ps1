# Bilgisayardan tek bir gerçek doğrulama SMS'i gönderir (Verimor) ve gelen kodu doğrular.
# Depo kökünden:  .\server\sms-deneme.ps1
# Girilen bilgiler yalnızca bu çalıştırmada ortam değişkeni olarak kullanılır; dosyaya ve komut geçmişine yazılmaz.
$ErrorActionPreference = 'Stop'
$adres = 'http://localhost:5290'
$proje = Join-Path $PSScriptRoot 'ServisIlan.Api'
$gunluk = Join-Path $env:TEMP 'sms-deneme-sunucu.log'

function Send-Json($yol, $govde) {
    try {
        $yanit = Invoke-WebRequest -UseBasicParsing -Method Post -Uri "$adres$yol" -ContentType 'application/json' -Body ($govde | ConvertTo-Json)
        return [int]$yanit.StatusCode
    }
    catch {
        if (-not $_.Exception.Response) { throw }
        return [int]$_.Exception.Response.StatusCode
    }
}

docker start servis-ilan-pg | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'servis-ilan-pg veritabanı başlatılamadı: Docker açık mı? (server\README.md, "Yerelde çalıştırma")' }

Write-Host 'Sunucu derleniyor...'
dotnet build $proje --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız.' }

$kullanici = Read-Host 'Verimor API kullanıcı adı'
$sifre = Read-Host 'Verimor API şifresi' -AsSecureString
$sifreDuz = (New-Object System.Net.NetworkCredential('', $sifre)).Password

# Verimor'dan onaylı başlıklar sorulur: kullanıcı adı ya da şifre yanlışsa burada anlaşılır, SMS hakkı harcanmaz.
$basliklar = $null
try {
    $sorgu = 'username={0}&password={1}' -f [uri]::EscapeDataString($kullanici), [uri]::EscapeDataString($sifreDuz)
    $yanit = Invoke-RestMethod -Uri "https://sms.verimor.com.tr/v2/headers?$sorgu" -TimeoutSec 15
    $basliklar = @($yanit | Where-Object { $_ })
}
catch {
    $hata = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 0 }
    Write-Host "Başlık listesi alınamadı (HTTP $hata). $($_.ErrorDetails.Message)"
    if ($hata -eq 401 -or $hata -eq 403) { return }
}

if ($null -ne $basliklar -and $basliklar.Count -eq 0) {
    Write-Host 'Hesabınızda onaylı gönderici başlığı yok; onaylanmadan SMS gönderilemez.'
    Write-Host 'Başvuru: Verimor paneli > SMS > Başlık Yönetimi.'
    return
}
if ($basliklar.Count -eq 1) {
    $baslik = [string]$basliklar[0]
    Write-Host "Onaylı başlığınız kullanılacak: $baslik"
}
else {
    if ($basliklar) { Write-Host "Onaylı başlıklarınız: $($basliklar -join ', ')" }
    $baslik = Read-Host 'Gönderici başlığı'
}
$telefon = Read-Host 'SMS gidecek telefon (5XXXXXXXXX)'

# Denemenin kendi veritabanı vardır: geliştirme ya da test kayıtları SMS sınırını doldurup gerçek gönderimi engellemesin.
$gelistirme = Get-Content (Join-Path $proje 'appsettings.Development.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$baglanti = $gelistirme.ConnectionStrings.Default -replace 'Database=[^;]+', 'Database=servis_sms_deneme'

$ayarlar = @{
    ASPNETCORE_ENVIRONMENT      = 'Development'
    ASPNETCORE_URLS             = $adres
    Logging__LogLevel__Default  = 'Warning'
    ConnectionStrings__Default  = $baglanti
    Auth__FixedOtpCode          = ' '   # tek boşluk sabit kodu kapatır (boş değer değişkeni siler)
    Sms__Provider               = 'verimor'
    Sms__Verimor__Username      = $kullanici
    Sms__Verimor__Password      = $sifreDuz
    Sms__Verimor__SourceAddr    = $baslik
    Sms__HourlyLimit            = '5'
    Sms__DailyLimit             = '10'
}

$sunucu = $null
$onceki = @{}
try {
    foreach ($ad in $ayarlar.Keys) {
        $onceki[$ad] = [Environment]::GetEnvironmentVariable($ad)
        [Environment]::SetEnvironmentVariable($ad, $ayarlar[$ad])
    }

    [Console]::OutputEncoding = [Text.Encoding]::UTF8   # sunucu günlüğündeki Türkçe harfler bozulmasın
    $sunucu = Start-Process dotnet -ArgumentList 'bin/Debug/net10.0/ServisIlan.Api.dll' -WorkingDirectory $proje -NoNewWindow -PassThru -RedirectStandardOutput $gunluk

    $hazir = $false
    foreach ($deneme in 1..60) {
        Start-Sleep -Seconds 1
        if ($sunucu.HasExited) {
            Get-Content $gunluk -Encoding UTF8 -Tail 20
            throw 'Sunucu açılamadı; yukarıdaki hataya bakın (5290 portu dolu olabilir).'
        }
        try { Invoke-WebRequest -UseBasicParsing -Uri "$adres/healthz" | Out-Null; $hazir = $true; break } catch { }
    }
    if (-not $hazir) { throw 'Sunucu 60 saniyede hazır olmadı.' }

    $durum = Send-Json '/api/auth/otp' @{ phone = $telefon }
    if ($durum -ne 204) {
        Start-Sleep -Seconds 1   # günlük dosyaya yazılsın
        $sebep = Select-String -Path $gunluk -Encoding UTF8 -Pattern 'SmsSendException: (.+)$' | Select-Object -Last 1
        Write-Host ''
        Write-Host "SMS gönderilemedi (HTTP $durum)."
        if ($sebep) { Write-Host "Sebep: $($sebep.Matches[0].Groups[1].Value)" }
        elseif ($durum -eq 429) { Write-Host 'Çok sık denendi; bir süre bekleyip yeniden çalıştırın.' }
        else { Get-Content $gunluk -Encoding UTF8 -Tail 20 }
        return
    }

    Write-Host ''
    Write-Host 'Verimor mesajı kabul etti. Telefonunuza bakın.'
    $kod = Read-Host 'Gelen kod (gelmediyse boş bırakıp Enter)'
    if (-not $kod) {
        Write-Host 'Kod gelmediyse Verimor panelindeki gönderim raporuna bakın.'
        return
    }

    $durum = Send-Json '/api/auth/login' @{ phone = $telefon; code = $kod }
    if ($durum -eq 404 -or $durum -eq 200) { Write-Host 'BAŞARILI: kod doğru, gerçek SMS uçtan uca çalışıyor.' }
    else { Write-Host "Kod kabul edilmedi (HTTP $durum): yanlış yazılmış ya da süresi (5 dk) dolmuş olabilir." }
}
finally {
    if ($sunucu -and -not $sunucu.HasExited) {
        Stop-Process -Id $sunucu.Id -Force
        $null = $sunucu.WaitForExit(5000)
    }
    Remove-Item $gunluk -ErrorAction SilentlyContinue
    foreach ($ad in $onceki.Keys) { [Environment]::SetEnvironmentVariable($ad, $onceki[$ad]) }
}
