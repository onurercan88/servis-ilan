# Servisçiler Burada sunucusu

.NET 10, ASP.NET Core, EF Core 10 + PostgreSQL 17. Mimari ve kurallar için `ARCHITECTURE.md`; mobil uygulama sözleşmesi kökteki `README.md`.

## Durum: neyin denendiği, neyin denenmediği

Bu bölüm bilerek en başta. Aşağıdaki her şey için "denendi" yalnızca burada yazan koşulda geçerlidir.

| Konu | Durum |
| --- | --- |
| Sunucu testleri (xunit, gerçek PostgreSQL 17) | Denendi: 1151 test, hepsi geçti (yerel makine, Windows; GitHub CI, Linux; 13 Aralık 2026) |
| Dart sözleşme testi (`test/contract`, 55 test) | Denendi: yerel sunucuya karşı ve CI'da (`.github/workflows/server.yml`) 55/55 geçti |
| OTP kötüye kullanım korumaları (gerçek eşiklerle, canlı sunucu) | Denendi: 21 kontrolün 21'i geçti (aşağıda "Canlı deneme") |
| `docker compose config` (sözdizimi, zorunlu değişkenler) | Denendi |
| Production yapılandırma doğrulaması (açılışta seçenek denetimi) | Denendi: compose ortam değişkenleriyle seçenekler doğrulamadan geçti; veritabanı olmadığı için sonrasında durdu |
| Docker imajı derlemesi ve Production ayarlarıyla açılış | Denendi: CI'ın `docker` işinde imaj derlendi, kapsayıcı root olmayan kullanıcıyla açıldı ve sağlık denetiminden geçti |
| `docker compose up` ve Caddy | Denendi: CI'ın `docker` işinde `localhost` için, Caddy'nin kendi sertifikasıyla. Gerçek alan adı ve Let's Encrypt **denenmedi** |
| Gerçek Verimor SMS gönderimi | **Denenmedi** (onay 14 Aralık 2026'da geldi; gönderici sahte HTTP yanıtlarıyla test edildi). Denemek için aşağıda "Bilgisayardan gerçek SMS denemesi" |
| Gerçek cihaz (iOS/Android) ile sunucu | **Denenmedi** |
| `yedek.sh` ve geri yükleme | Denendi: CI'ın `docker` işinde, hacimler silinip yedekten geri yüklenerek |
| VPS kurulum adımları, cron | **Denenmedi**, belgelenmiştir; ilk kurulumda adım adım doğrulayın |
| Operatör öneki listesi (`Sms:AllowedPrefixes`) | Mekanizma var ve testli; gerçek Türkiye GSM önek listesi doğrulanmadı, varsayılan boş |

## Yerelde çalıştırma

```
# 1) PostgreSQL. Parola, ServisIlan.Api/appsettings.Development.json içindeki ConnectionStrings:Default parolasıyla AYNI olmalı
#    (README'ye yazılmaz; geliştirme parolası yalnızca o dosyada ve testlerdedir).
docker run -d --name servis-ilan-pg -p 54329:5432 \
  -e POSTGRES_PASSWORD='<appsettings.Development.json parolası>' -e POSTGRES_DB=servis_ilan postgres:17-alpine

# 2) Sunucu (Development: açılışta veritabanını kurar; sabit kod 123456, SMS gönderilmez)
cd server
dotnet run --project ServisIlan.Api --urls http://localhost:5290

# 3) Testler (PostgreSQL gerekir: localhost:54329 ya da TEST_DB_CONNECTION; her sınıf kendi test_<guid> veritabanını açıp siler)
dotnet build ServisIlan.slnx
dotnet test ServisIlan.slnx
```

`TEST_DB_CONNECTION` yalnızca sunucu bağlantısıdır (`Host=...;Port=...;Username=...;Password=...`), `Database` alanı yok sayılır.

Geliştirme için `ASPNETCORE_ENVIRONMENT=Development` ile `appsettings.Development.json` okunur (sabit kod `123456`, yönetici `5000000000`, SMS sağlayıcı `console`).
Sabit kod doluyken hiçbir SMS üretilmez; kapatılırsa (`Auth__FixedOtpCode=' '`, tek boşluk) `console` sağlayıcısı kodu günlüğe yazar: `[GELİŞTİRME SMS] ... kodu: NNNNNN`. Üretimde bu değerlerin hiçbiri kullanılamaz: sıkı doğrulama açılışta uygulamayı durdurur (aşağıda).

## Demo veri (yalnızca geliştirme)

`Seed:Demo=true` ile açılışta (migration'dan sonra) uygulamanın `lib/repositories/mock/mock_seed.dart` verisiyle aynı hesap ve ilanlar yüklenir:
12 hesap, 20 ilan (16 onaylı, 3 onay bekleyen, 1 reddedilmiş + bildirimi), bildirimler ve bir favori. Tekrar çalıştırmak güvenlidir: sabit kimliklerle eşleşir,
varolan hesapları değiştirmez, onaylı ilanların tarihini "şimdi"ye göre ileri sarar.

| Telefon | Rol |
| --- | --- |
| 5000000000 | Yönetici ("Servisçiler Burada Yönetimi"); `Admin:Phones` ile eşleşmelidir |
| 5000000001 | Firma |
| 5000000002 | Şoför |
| 5000000003 | Hostes |
| 5000000004 | Moderatör (Zeynep Aksoy) |

Kod `Auth:FixedOtpCode` (geliştirmede `123456`). **`Seed:Demo` Production ve Staging'de açılışta hata verir** (`Seed:Demo yalnızca Development ve Testing ortamında açılabilir`);
sabit kod da aynı kuralla yalnızca Development/Testing'de çalışır. İkisi de testle korunur (`Features/Demo`, `Demo/DemoSeedTests.cs`).

## Dart sözleşme testini yerel sunucuya karşı çalıştırma

Sözleşme testi tek IP'den onlarca hesap açtığı için sınırlar gevşetilmelidir (gerçek değerlerle test 429 alır; bu hata değildir):

```
Seed__Demo=true
Auth__FixedOtpCode=123456
Admin__Phones__0=5000000000
RateLimit__Enabled=false
Abuse__Quotas__RegisterPerNetworkPerDay=100000
Abuse__Quotas__UploadPerNetworkPerDay=100000
Abuse__Quotas__UploadBytesPerNetworkPerDay=2000000000
Abuse__Quotas__UploadPerDay=100000
Abuse__Quotas__AnonymousUploadPerNetworkPerDay=100000
Abuse__Quotas__ListingCreatePerDay=100000
Abuse__Quotas__ReportPerDay=100000
Abuse__Quotas__ContactRevealPerDay=100000
Abuse__Listings__MaxOpenPerUser=1000
Abuse__Listings__UpdatePerDay=100000
Abuse__Listings__ContactPerUserPerMinute=100000
Abuse__Listings__ContactPerUserPerHour=100000
Abuse__Listings__ContactPerNetworkPerMinute=100000
Abuse__Listings__ContactPerNetworkPerHour=100000
```

Sonra (kök klasörde): `flutter test test/contract --dart-define=SERVER_URL=http://localhost:5290`.
Aynı ortam CI'da kullanılır (`.github/workflows/server.yml`, `contract` işi). Bu bir geliştirme kolaylığıdır; ortam üretimde bu ayarlarla açılmaz.

Son yerel koşu: 53/53 geçti (Development, `Seed:Demo=true`, yukarıdaki gevşetmeler, sunucunun son derlemesi).

## Kötüye kullanım ve maliyet koruması

Amaç: biri GSM doğrulamasında gereksiz sorgu yapıp SMS harcatamasın; başka bir kişinin numarasını kilitleyip kullanılamaz hale getiremesin; sunucu kaynakları ve disk
tek bir istemci tarafından tüketilmesin. Sayaçlar PostgreSQL'dedir (`usage_counters`, `abuse_blocks`, `sms_send_logs`): sunucu yeniden başlasa ya da birden çok örnek çalışsa da korunur.
HTTP katmanındaki sınırlar (`RateLimit:*`) bellektedir (örnek başına) ve ilk, ucuz kapıdır.

İstemci ağı anahtarı gerçek bağlantı adresinden (IPv6 için /64) türetilir. `X-Forwarded-For` yalnızca `Proxy:KnownProxies`/`KnownNetworks` içindeki vekilden
(Caddy) kabul edilir; istemci başlığı sahteleyerek sınırı aşamaz. Telefon numaraları sayaçlarda ve günlüklerde HMAC özeti ya da maskeli tutulur.

### SMS gönderen uç: `POST /api/auth/otp`

Bir istek aşağıdaki katmanların hepsinden geçmeden SMS gitmez. Aşan istek 429 (+ `Retry-After`) alır; yanıtlar telefonun kayıtlı olup olmadığını açığa vurmaz.

| Katman | Varsayılan eşik | Değiştiren ayar |
| --- | --- | --- |
| IP başına HTTP | saatte 30 istek | `RateLimit:OtpRequest:IpPerHour` |
| Telefon: tekrar gönderim beklemesi | 60 sn, her tekrarda 2 katına çıkar, en çok 900 sn | `Abuse:Sms:ResendCooldownSeconds`, `ResendBackoffFactor`, `ResendCooldownMaxSeconds` |
| Telefon başına SMS (PostgreSQL) | 5 dakikada 3, saatte 5, günde 10 | `Abuse:Sms:PhonePer5Minutes`, `PhonePerHour`, `PhonePerDay` |
| Aynı ağdan aynı telefona SMS | günde 5 (tek ağ, numarasını bildiği birinin günlük hakkını bitiremez) | `Abuse:Sms:PhonePerNetworkPerDay` |
| Ağ başına SMS | saatte 10, günde 30 | `Abuse:Sms:NetworkPerHour`, `NetworkPerDay` |
| Ağ başına FARKLI telefon | saatte 5, günde 10; aşılınca ağ 60 dk engellenir | `Abuse:Sms:NetworkDistinctPhonesPerHour`, `NetworkDistinctPhonesPerDay`, `NetworkBlockMinutes` |
| Tüm uygulama harcama tavanı | saatte 300, günde 2000 (kod varsayılanı; `.env.example` ve compose 60 / 200 ile başlar; kayan pencere); aşılınca herkese 503 `sms_unavailable` | `Sms:HourlyLimit`, `Sms:DailyLimit` |
| Devre kesici (SMS pompalama belirtisi) | son 60 dk'da en az 50 SMS gitmişse ve doğrulanan oranı %10'un altındaysa yeni telefonlara SMS durur | `Sms:CircuitBreaker:Enabled`, `WindowMinutes`, `MinRequests`, `MinSuccessRate` |
| Engelli numaralar | boş liste | `Sms:BlockedPhones` |
| Operatör öneki (isteğe bağlı katı mod) | boş = hepsi | `Sms:AllowedPrefixes` (ör. `50`, `53`, `54`, `55`) |
| Telefon biçimi | yalnızca geçerli 10 haneli cep numarası (+90/0 yazımları aynı numara sayılır) | sabit |

Aynı numaranın `5XXXXXXXXX`, `05XXXXXXXXX`, `+905XXXXXXXXX` yazımları tek numaradır; farklı yazımla ya da farklı IP'den sınır aşılamaz (canlı denendi).

### Kodu doğrulayan uçlar: `POST /api/auth/login` ve `/register`

| Koruma | Varsayılan | Ayar |
| --- | --- | --- |
| Kodun geçerlilik süresi | 5 dakika | `Auth:OtpTtlMinutes` |
| Bir kod için deneme hakkı | ağ başına 5 (bitince kod o ağ için ölür), tüm ağlardan toplam 15 | `Auth:OtpMaxAttempts`, `Auth:OtpMaxAttemptsPerCode` |
| IP başına HTTP | dakikada 20 | `RateLimit:OtpVerify:IpPerMinute` |
| (Telefon, ağ) başına doğrulama kotası | saatte 30 | `Abuse:Quotas:OtpVerifyPerPhonePerHour` |
| Yanlış tahmin kilidi (ağ) | aynı ağdan saatte 10 yanlış tahmin, o numarayı o ağ için 60 dk kilitler (doğru kod bile reddedilir, SMS de gitmez) | `Auth:VerifyFailuresBeforeLock`, `Auth:VerifyLockMinutes` |
| Yanlış tahmin kilidi (telefon) | tüm ağlardan saatte 30 yanlış tahmin, numarayı herkese 60 dk kilitler | `Auth:VerifyFailuresBeforePhoneLock` |
| Kayıt | ağ başına günde 10 | `Abuse:Quotas:RegisterPerNetworkPerDay` |
| Kod tek kullanımlık | kullanılan kod tekrar çalışmaz (400 `invalid_otp`) | sabit |

**Kilit yalnızca gerçek tahmini sayar.** Canlı denemede bulunan bir açık kapatıldı: önceden, hiç SMS/kod istemeden bir telefona 10 yanlış `login` göndermek o telefonu
1 saat kilitliyor ve sahibinin kod istemesini 429 `Retry-After: 3600` ile engelliyordu (SMS harcamadan, ücretsiz saldırı). Artık kod isteğinde bulunulmamış, süresi dolmuş,
kullanılmış ya da deneme hakkı bitmiş bir kod karşısındaki yanlış denemeler (ve altı hane olmayan girişler) kilit ve kota sayaçlarına SAYILMAZ (hepsi 400 `invalid_otp` döner).
Yalnızca canlı bir kodun haklarından birini harcayan tahmin sayılır. Kodun sahibi başka bir ağdaysa saldırganın tahminleri onun hakkını ve erişimini etkilemez. Testler:
`Auth/OtpVerifyWithoutChallengeTests.cs`, `Auth/OtpVerifyLimitTests.cs`.

İnceleme hesabı (`Auth:ReviewAccounts`) için sonuç: sabit kod her istekte yeni bir challenge olduğundan, çok ağlı bir saldırganın saatlik tahmin tavanı telefon kilidi olan 30'dur
(tek ağdan 10). Kodu rastgele seçin ve inceleme bitince hesabı kapatın.

Giriş akışında kayıtsız numara 404 `not_found`, kayıt akışında kayıtlı numara 409 `phone_taken` döner ve **ikisi de kodu tüketmez**: aynı kod (5 dk, 5 hak içinde) diğer
işlemde yeniden kullanılabilir (canlı denendi). Mobil istemci de bu durumda yeni SMS istemez: son 4 dakikada istenmiş ve kullanılmamış kodu yeniden kullanır
(`lib/providers/otp_provider.dart`).

### Kullanım izleme: `GET /api/admin/sms-usage`

Yalnızca yönetici (Bearer). Kişisel veri YOKTUR (telefon, ağ ya da kod içermez), yalnızca sayılar: son saat/bugün (Türkiye saati) gönderilen, hatalı ve sınıra takılıp HİÇ gönderilmeyen SMS,
tavana sayılan tüketim, `RemainingThisHour`/`RemainingToday`, devre kesicinin durumu (`Open`, penceredeki gönderim, doğrulanan, başarı oranı) ve etkin ağ engeli sayısı.
Sunucu ayrıca `Sms:UsageLogIntervalMinutes` (15 dk) aralığıyla günlüğe özet yazar; tavan aşımı Warning olarak düşer.

### Diğer uçların korumaları

| Koruma | Varsayılan | Ayar |
| --- | --- | --- |
| Genel IP sınırı | dakikada 300 | `RateLimit:General:IpPerMinute` |
| Herkese açık okuma (liste, detay, arama, firma) | IP başına dakikada 120 | `RateLimit:Browse:IpPerMinute` |
| Yazma uçları (POST/PUT/DELETE; kendi sınırı yoksa) | kullanıcı başına dakikada 60 | `RateLimit:Writes:UserPerMinute` |
| Telefon gösterme (`/contact`) | kullanıcı: dakikada 10, saatte 60, günde 200; ağ: dakikada 20, saatte 120 | `RateLimit:Contact:*`, `Abuse:Quotas:ContactRevealPerDay`, `Abuse:Listings:ContactPer*` |
| Dosya yükleme | IP başına dakikada 10; kullanıcı günde 40; oturumsuz yükleme ağ başına günde 20; ağ başına günde 50 dosya / 100 MB; kullanıcı toplam 50 MB | `RateLimit:Upload:IpPerMinute`, `Abuse:Quotas:Upload*`, `AnonymousUploadPerNetworkPerDay`, `UploadBytesPer*` |
| Disk doldurma (sunucu çapında) | oturumsuz bekleyen dosyalar toplam 1 GB; boş disk 1 GB altındaysa tüm yüklemeler 503 | `Uploads:MaxAnonymousPendingBytes`, `Uploads:MinFreeDiskBytes` |
| İlan verme / güncelleme | kullanıcı günde 10 yeni, 30 güncelleme; en çok 20 açık ilan; 24 saatte aynı ilan tekrarı (tür, başlık, açıklama, güzergâh notu, bölge) reddedilir | `Abuse:Quotas:ListingCreatePerDay`, `Abuse:Listings:UpdatePerDay`, `MaxOpenPerUser`, `DuplicateWindowHours` |
| Listenin başına dönme | yeniden yayınlama bir ilanı günde en çok 1 kez başa alır | `Abuse:Listings:BumpsPerListingPerDay` |
| İlan şikayeti | kullanıcı günde 20; aynı numaranın aynı ilana şikâyeti (hesabı yenilese de) 30 gün boyunca ikinci kez kaydedilmez | `Abuse:Quotas:ReportPerDay` |
| Favori | kullanıcı başına en çok 500 | `Abuse:Listings:MaxFavorites` |
| Arama alarmı | kullanıcı başına en çok 3 | `Abuse:Listings:MaxSavedSearches` |
| Yönetici kullanıcı araması | saatte 300 | `Abuse:Moderation:AdminSearchPerHour` |
| İstek gövdesi | JSON 1 MB, yükleme 5 MB + 64 KB; en az 240 bayt/sn gövde hızı (yavaş istemci), başlık 10 sn, istek 30 sn (yükleme 60 sn) | `Abuse:Http:*`, `Uploads:MaxBytes` |
| Veritabanı sorgu süresi | 5 sn | `Abuse:Http:DbCommandTimeoutSeconds` |
| Liste sayfası | varsayılan 50, en çok 200 (ilan listesi 100) | `Abuse:Http:*`, `Abuse:Listings:ListLimitMax` |

Kullanıcıya özgü günlük sınırlar (ilan, şikayet, telefon açma, yükleme) telefonun anahtarlı özetine yazılır: hesabı silip aynı numarayla yeniden üye olmak sınırı sıfırlamaz.

Eski kayıtlar bakım işiyle silinir (`Maintenance:Enabled`, saatlik): SMS günlüğü 7 gün, süresi dolmuş OTP istekleri 1 gün, oturum anahtarları 30 gün, süresi dolmuş sayaçlar ve engeller.

### Canlı deneme sonucu (gerçek eşikler, ayrı bir sunucu örneği)

Bu deneme, kilit ve doğrulama kurallarının inceleme sonrası sıkılaştırılmasından ÖNCEKİ sürümle yapıldı; yeni kurallar testlerle sınanmıştır, canlı sunucuda yeniden denenmedi.

Sabit kod kapatılmış (`Auth__FixedOtpCode=' '` tek boşluk; PowerShell'de boş değer değişkeni siler), SMS gönderimi konsola, kodlar günlükten okunarak deneme yapıldı.
Her senaryo kendi sahte `X-Forwarded-For` adresiyle yalıtıldı. Sonuç: 21/21 kontrol geçti.

- Bekleme: ikinci istek 429 + `Retry-After: 60` + Türkçe mesaj; başka IP'den ve `+90`/`0` yazımlarıyla da aynı numara sayıldı; tekrarlanan isteklerde yalnızca 1 SMS gitti.
- Ağ: aynı ağdan 5 farklı numara tamam, 6.'sı 429 ve ağ engellendi; toplam 5 SMS.
- Kilit: 10 yanlış kod telefonu kilitledi (429, `Retry-After: 3600`), doğru kod bile reddedildi, kilitliyken SMS gitmedi.
- Açık (düzeltildi): kod istemeden 10-12 yanlış giriş telefonu kilitliyordu; düzeltmeden sonra 12-15 kodsuz yanlış deneme hepsi 400, kurbanın kod isteği 204; iki canlı kodla 10 yanlış tahmin kilitliyor, sonraki doğru kod 429.
- Kod yeniden kullanımı: giriş 404 sonrası aynı kodla kayıt 200 (1 SMS); kayıt 409 sonrası aynı kodla giriş 200 (1 SMS); kullanılmış kod tekrar 400.
- Doğrulama hızı: IP başına dakikada 20'yi aşan doğrulama 429; geçersiz telefon biçimleri 400 ve SMS yok.

## Yapılandırma

Ayarlar `appsettings.json` varsayılanlarından, sonra ortam değişkenlerinden okunur; iç içe anahtar `__` ile yazılır (`Auth__Secret`, `Sms__Verimor__Password`, dizi öğesi `Admin__Phones__0`).
Gerçek sır kodda ya da depoda tutulmaz; yalnızca ortam değişkeni. Geliştirme veritabanı parolası yalnızca `appsettings.Development.json` ve testlerdedir.

Production ve Staging ortamında açılışta sıkı doğrulama vardır; kural ihlali varsa uygulama anlaşılır bir Türkçe hatayla başlamaz. Development ve Testing gevşektir.

| Ayar (ortam değişkeni) | Sır | Üretimde zorunlu | Not |
| --- | --- | --- | --- |
| `ConnectionStrings:Default` (`ConnectionStrings__Default`) | evet (parola) | evet | Parola en az 12 karakter, `dev` ile başlamaz, boş olamaz |
| `Database:MigrateOnStartup` | hayır | hayır | Varsayılan `false`. Tek örnekte ilk kurulumda `true` (compose öyle ayarlar); çok örnekte migration'ı ayrı çalıştırın |
| `Auth:Secret` | evet | evet | En az 32 karakter, `dev-` ile başlamaz. OTP ve telefon özetleri bu sırla HMAC'lenir; değişirse bekleyen kodlar ve SMS sayaçları sıfırlanır |
| `Auth:FixedOtpCode` | evet | **boş olmalı** | Doluysa Production'da açılış hatası. Yalnızca Development/Testing |
| `Auth:ReviewAccounts` | evet (kod) | hayır | App Store/Play inceleme hesabı: `Phone` + 6 haneli `Code`; yönetici numarası olamaz |
| `Auth:OtpTtlMinutes`, `OtpMaxAttempts`, `OtpMaxAttemptsPerCode`, `TokenDays`, `VerifyFailuresBeforeLock`, `VerifyFailuresBeforePhoneLock`, `VerifyLockMinutes` | hayır | hayır | Varsayılanlar: 5, 5, 15, 90, 10, 30, 60 |
| `Admin:Phones` (`Admin__Phones__0`) | hayır | evet | İlk yönetici(ler); aşağıya bakın |
| `PublicBaseUrl` | hayır | evet | `https://` ile başlamalı; yüklenen dosyaların mutlak adresleri bununla üretilir |
| `Sms:Provider` | hayır | evet | `verimor` ya da `console`. `console` yalnızca inceleme hesabına izin verir (kimseye SMS gitmez) |
| `Sms:Verimor:Username`, `Password`, `SourceAddr` | evet (ilk ikisi) | `verimor` ise evet | Doldurulmazsa ya da `DEGISTIR` yer tutucusu kalırsa açılış hatası. `BaseUrl` (https), `DataCoding` (`0/1/2`), `TimeoutSeconds` (8) isteğe bağlı |
| `Sms:HourlyLimit`, `Sms:DailyLimit` | hayır | önerilir | Harcama tavanı: kod varsayılanı 300 / 2000, `.env.example` ve compose 60 / 200. Günlük, saatlikten küçük olamaz |
| `Sms:BlockedPhones`, `AllowedPrefixes`, `AutofillDomain` | hayır | hayır | Boş varsayılanlar |
| `Sms:CircuitBreaker:*` | hayır | hayır | Açık gelir (`Enabled=true`) |
| `Uploads:Path` | hayır | evet (kalıcı birim) | Varsayılan `uploads` (içerik köküne göre). Docker imajında `/data/uploads` |
| `Uploads:MaxBytes`, `MaxDimension`, `UnattachedMaxAgeHours`, `CleanupIntervalMinutes`, `MaxAnonymousPendingBytes`, `MinFreeDiskBytes` | hayır | hayır | 5 MB, 2048 px, 2 saat, 30 dk, 1 GB, 1 GB |
| `Proxy:KnownProxies`, `Proxy:KnownNetworks` | hayır | önerilir | Doluysa varsayılanın (loopback + Docker köprüsü `172.16.0.0/12`) YERİNE geçer; Caddy'nin ağını açıkça verin. Compose `172.28.0.0/24` verir |
| `Cors:AllowedOrigins` | hayır | hayır | Mobil istemci CORS gerektirmez; boş bırakın |
| `RateLimit:*`, `Abuse:*` | hayır | hayır | Yukarıdaki tablolar |
| `Maintenance:Enabled`, `IntervalMinutes` | hayır | hayır | Eski kayıt temizliği ve ilan bitiş bildirimleri; varsayılan açık, saatlik |
| `Seed:Demo` | hayır | **false olmalı** | Production'da `true` açılış hatası |

Docker Compose ile dağıtımda bu ayarların bir kısmı `.env` dosyasından beslenir; `server/.env.example` hangi satırın doldurulması gerektiğini gösterir.

## Uç matrisi

Hata gövdesi `{ "code": "...", "message": "Türkçe mesaj" }` biçimindedir (doğrulama hatalarında alan ayrıntısı da olabilir). Tüm uçlarda ayrıca genel IP sınırı (dakikada 300) vardır; 429 `Retry-After` ile gelir.

| Uç | Rol | Özel hız sınırı | Başlıca durum kodları |
| --- | --- | --- | --- |
| `GET /healthz` | anonim | yok | 200, 503 (veritabanına ulaşılamıyor) |
| `POST /api/auth/otp` | anonim | IP 30/saat; telefon, ağ, tavan SMS sınırları (yukarıda) | 204, 400, 429, 503 `sms_unavailable` |
| `POST /api/auth/login` | anonim | IP 20/dk, doğrulama kotaları | 200, 400 `invalid_otp`, 404 `not_found`, 429 |
| `POST /api/auth/register` | anonim | IP 20/dk, ağ başına günde 10 kayıt | 200, 400, 409 `phone_taken`, 429 |
| `POST /api/auth/logout` | oturum | yazma | 204, 401 |
| `GET /api/users/me`, `PUT`, `DELETE` | oturum | yazma (PUT/DELETE) | 200/204, 400, 401 |
| `POST /api/files` | anonim | IP 10/dk, günlük kotalar | 200, 400 `invalid_file`, 413, 415, 429, 503 `service_unavailable` |
| `GET /uploads/{name}` | anonim | yok (kapalı) | 200, 404 |
| `GET /api/listings`, `/{id}`, `/api/search/listings`, `/api/companies/{id}`, `/{id}/listings` | anonim | IP 120/dk | 200, 400, 404 |
| `GET /api/listings/mine` | oturum | genel | 200, 401 |
| `POST /api/listings`, `PUT /{id}`, `DELETE /{id}`, `POST /{id}/unpublish`, `/{id}/renew` | oturum (ilan sahibi) | yazma, günlük kotalar | 201/200/204, 400, 401, 403, 404, 409 `duplicate_listing`/`limit_reached`/`invalid_state`, 429 |
| `POST /api/listings/{id}/reports` | oturum | yazma, günde 20 | 204, 400, 401, 404, 429 |
| `GET /api/listings/{id}/contact` | oturum | kullanıcı 10/dk 60/saat 200/gün, ağ 20/dk 120/saat | 200, 401, 404, 429 |
| `GET/PUT/DELETE /api/favorites...` | oturum | yazma, en çok 500 | 200/204, 401, 404, 409 `limit_reached` |
| `GET /api/notifications`, `POST /{id}/read`, `/read-all` | oturum | yazma (POST) | 200/204, 401, 404 |
| `GET /api/moderation/listings`, `/count`, `POST /listings/{id}/approve`, `/reject`, `/remove` | moderatör ya da yönetici | yazma | 200, 400 `invalid_reason`, 401, 403, 404, 409 `invalid_state` |
| `GET /api/moderation/reports`, `/reports/count`, `POST /listings/{id}/reports/dismiss` | moderatör ya da yönetici | yazma (POST) | 200/204, 401, 403, 404 |
| `GET /api/admin/moderators`, `/users`, `PUT /users/{id}/moderator` | yönetici | yazma, arama saatte 300 | 200, 400, 401, 403, 404, 429 |
| `GET /api/admin/users/blocked`, `PUT /users/{id}/blocked` | yönetici | yazma (PUT) | 200, 400, 401, 403, 404 |
| `GET /api/blocks`, `PUT/DELETE /api/blocks/{userId}` | oturum | yazma, en çok 500 | 200/204, 400, 401, 404, 409 `limit_reached` |
| `GET/POST /api/saved-searches`, `DELETE /{id}` | oturum | yazma, en çok 3 | 200/204, 400, 401, 409 `limit_reached` |
| `GET /api/admin/sms-usage` | yönetici | genel | 200, 401, 403 |

## Güvenlik kararları

- **Sırlar yalnızca ortam değişkeninde.** Depoda gerçek sır yok; `.env` `.gitignore`'dadır; Docker imajına `appsettings.Development.json` girmez (`.dockerignore`).
- **Üretimde sabit kod yok.** `Auth:FixedOtpCode` ve `Seed:Demo` Production/Staging'de açılışta hata verir. İnceleme hesabı için sabit kod yerine `Auth:ReviewAccounts` kullanılır (tek numara, yönetici olamaz).
- **Oturum anahtarı** rastgele 256 bit (opak, base64url); veritabanında yalnızca SHA-256 özeti durur, `POST /api/auth/logout` ile iptal edilir, 90 gün sonra dolar. Mobil uygulama çıkışta bu ucu çağırır (sunucuya ulaşılamazsa anahtar yalnızca cihazdan silinir). OTP kodunun özeti ve sayaçlardaki telefon özetleri `Auth:Secret` türevi anahtarlarla HMAC'lenir.
- **Hesap numarası sızdırılmaz.** OTP isteği numaranın kayıtlı olup olmadığına göre farklı davranmaz; ayrım yalnızca kod doğrulandıktan sonra (`login` 404 / `register` 409).
- **Telefon numarası** ilan sahibinin yalnızca oturumlu kullanıcılara, hız sınırıyla ve günlük kotayla gösterilir (`/contact`); listelerde yer almaz. Günlükte maskelenir.
- **Dosya yükleme:** görsel olduğu içerikten doğrulanır (uzantıya güvenilmez), JPEG/PNG yeniden kodlanmadan EXIF/konum gibi üstveriden arındırılır, boyut/ölçü sınırı vardır, ad sunucuda
  rastgele üretilir (yol gezintisi imkânsız), sunarken `nosniff` ve kısıtlayıcı CSP gönderilir; hiçbir kayda bağlanmayan dosya 2 saat sonra silinir.
- **Vekil güveni.** Gerçek istemci adresi yalnızca bilinen vekilden gelen `X-Forwarded-For` ile belirlenir.
- **Parola yok.** Kimlik doğrulama yalnızca telefon + SMS kodudur; kilit ve kotalar yukarıda.
- **Hata mesajları** iç ayrıntı (yığın izi, bağlantı metni) taşımaz; Türkçe ve kısadır.

## İlk yönetici

`Admin:Phones` listesindeki numara ile giriş yapan hesap yönetici olur (`Admin__Phones__0=5XXXXXXXXX`). Önce uygulamadan o numarayla üye olun (SMS kodu gelir), ardından yönetim ekranı açılır.
`Sms:Provider=console` iken SMS gitmez: yönetici hesabı açılamaz, onay ekranları denenemez.
Yönetici başka hesaplara moderatör yetkisi verir/alır (`PUT /api/admin/users/{id}/moderator`). Yönetici numarası `Auth:ReviewAccounts` içinde olamaz (sabit kodlu hesap yönetici olamaz).
Yetki, listedeki numara her girişte yapılır (`admin.assigned` denetim kaydıyla); yeni bir numara eklemek için ayarı değiştirip sunucuyu yeniden başlatmak ve o numarayla giriş yapmak yeterlidir.
Bir numarayı listeden çıkarmak mevcut yönetici yetkisini OTOMATİK geri almaz (bunu yapan bir kod yoktur); gerekiyorsa yetkiyi veritabanında düzeltin.

## SMS (Verimor)

Gönderici `Sms:Provider=verimor` ile Verimor'un OTP uç noktasını (`POST https://sms.verimor.com.tr/v2/otp`, belge: <https://docs.verimor.com.tr/developer/sms/otp>) kullanır.
Hata (kimlik, kredi, IP, zaman aşımı) istemciye 503 `sms_unavailable` olarak döner, ayrıntı yalnızca günlüğe (kimlik bilgisi ve numara olmadan) yazılır.

1. Verimor hesabı açın, SMS kredisi yükleyin ve **gönderici başlığını (header)** onaylatın: en çok 11 karakter, en az bir harf, Türkçe harf yok. Onaylı başlık olmadan gönderim
   yapılmaz; başvuru "KEP Onayı Bekliyor" durumuna düşerse 30 gün içinde KEP adresinden onaylanmalıdır (<https://docs.verimor.com.tr/developer/sms/sms-basligi>).
2. Verimor panelinde (OİM > SMS Hizmeti > SMS Ayarlarım) API şifresini oluşturun (panel şifresi değil) ve **gönderen makinenin genel IPv4 adresini izinli listeye ekleyin**
   (sunucuda VPS'inki, bilgisayardan denemede evinizin internet bağlantısınınki). Liste boşsa 401, adres tutmuyorsa 403 döner; Verimor'un açıklaması sunucu günlüğüne yazılır.
3. `.env` içine `SMS_PROVIDER=verimor`, `VERIMOR_USERNAME`, `VERIMOR_PASSWORD`, `VERIMOR_SOURCE_ADDR` yazın ve API'yi yeniden başlatın (`docker compose up -d`).
4. Yönetici hesabıyla bir deneme yapın, ardından `GET /api/admin/sms-usage` ile `SentLastHour`/`FailedLastHour` değerlerine bakın.
5. `SMS_AUTOFILL_DOMAIN` **boş kalsın**. Doluyken mesaja `@alanadi #kod` eklenir ve iPhone kodu yalnızca o alan adıyla ilişkilendirilmiş uygulamada önerir;
   bu uygulamada ilişkilendirme (associated domains) yoktur, yani otomatik doldurma çalışmaz. Boşken iPhone kodu mesajdan kendisi algılar (gerçek cihazda denenmelidir).

Uyarılar:

- `Auth:FixedOtpCode` üretimde yasaktır ve açılışta reddedilir; "kolay test" diye açmaya çalışmayın.
- `Sms:Provider=console` ile dağıtılırsa kimseye SMS gitmez; yalnızca `Auth:ReviewAccounts` hesabı girebilir (diğer numaralarda uygulama "kod gönderildi" der ama kod gelmez). Sadece inceleme/prova için.
- Sınırları (`Sms:HourlyLimit`, `DailyLimit`) kredi bakiyenize ve beklenen gerçek kullanıma göre ayarlayın; aşıldığında herkes 503 alır.
- Kredinin bitmesi 503 olarak görünür; panelden bakiye uyarısı kurun.

### Bilgisayardan gerçek SMS denemesi

Sunucu kurmadan, yalnızca kendi telefonunuza bir doğrulama kodu göndermek için (Docker çalışıyor ve yukarıdaki `servis-ilan-pg` kapsayıcısı var olmalı). Depo kökünden:

```powershell
.\server\sms-deneme.ps1
```

Betik Verimor kullanıcı adı ve API şifresini sorar, onaylı başlıklarınızı Verimor'dan listeler (yoksa söyleyip durur), telefonu sorar (hiçbiri dosyaya ya da komut geçmişine yazılmaz), sabit kodu kapatır, sunucuyu açar, kodu ister,
gelen kodu doğrular ve sunucuyu kapatır. Kendi veritabanını (`servis_sms_deneme`) kullanır ve saatte 5, günde 10 SMS ile sınırlıdır. Bir SMS kredisi harcar. Elle denemek isterseniz `dotnet run` öncesinde `Auth__FixedOtpCode=' '` vermeyi unutmayın; yoksa SMS hiç gönderilmez.

**App Store / Play inceleme hesabı:** inceleyici gerçek SMS alamaz. `Auth:ReviewAccounts` ile tek bir telefon + 6 haneli sabit kod tanımlanır. `.env` değil, isteğe bağlı bir
`docker-compose.override.yml` ile verin (boş bir ortam değişkeni Linux'ta "tanımlı ama boş" sayılır ve açılış doğrulamasını bozar, bu yüzden `.env.example`'da yoktur):

```yaml
services:
  api:
    environment:
      Auth__ReviewAccounts__0__Phone: "5XXXXXXXXX"
      Auth__ReviewAccounts__0__Code: "NNNNNN"
```

Numarayı ve kodu inceleme notuna yazın. Numara yönetici numarasıyla aynı olamaz. İnceleme bitince **önce** o hesapla girip uygulamadan silin (ilanı varsa yönetici olarak ilan sayfasından engellemek de olur),
sonra override dosyasını silip `docker compose up -d` çalıştırın: yalnızca dosyayı silmek, sabit kodla açılmış oturumu kapatmaz.

## Dosya yükleme

`POST /api/files` (`multipart/form-data`, alan `file`) oturumsuz da kabul edilir (üyelik fotoğrafı oturumdan önce yüklenir); JPEG ve PNG, en çok 5 MB, en çok 2048x2048 piksel (uygulama 512 px'e küçültür).
Yanıt dosyanın mutlak adresini (`PublicBaseUrl` + `/uploads/{ad}`) verir. Dosyalar `Uploads:Path` klasörüne yazılır; Docker'da bu `uploads` adlı kalıcı birimdir
(`/data/uploads`). Hiçbir kayda bağlanmayan dosya `Uploads:UnattachedMaxAgeHours` (2 saat) sonra silinir. Sunum: `GET /uploads/{ad}` (ad yalnızca 32 onaltılık hane + `.jpg`/`.png`),
`Cache-Control: public, max-age=31536000, immutable`. Dizin listeleme yoktur. Disk dolmaya karşı kullanıcı ve ağ başına bayt kotaları, oturumsuz bekleyen dosyalar için toplam sınır ve boş disk eşiği vardır (yukarıda); disk doluluğunu yine izleyin (`df -h`, `docker system df`).

## Docker ile dağıtım (docker-compose)

`server/` klasöründeki dosyalar: `Dockerfile` (çok aşamalı; derleme `sdk:10.0`, çalışma `aspnet:10.0`, Ubuntu tabanlı, alpine değil: Türkçe karşılaştırma için ICU gerekir; root olmayan kullanıcı; `HEALTHCHECK /healthz`),
`.dockerignore`, `docker-compose.yml` (`api` + `postgres:17-alpine` + `caddy`), `Caddyfile`, `.env.example`.

- Dışarı yalnızca Caddy'nin 80/443 portları açılır. **PostgreSQL ve API portu dışarı açılmaz** (yalnızca iç ağ).
- Hacimler: `pgdata` (veritabanı), `uploads` (yüklenen görseller), `caddy_data` (TLS sertifikaları; silmeyin, sertifika limitine takılabilirsiniz), `caddy_config`, `caddy_logs` (erişim kayıtları).
- Sır varsayılanı yoktur: `.env` içindeki zorunlu değişkenler tanımlı değilse `docker compose` hata verir; `.env.example` yer tutucuları (`DEGISTIR`) bilerek geçersizdir.
- API kapsayıcısı: `no-new-privileges`, tüm Linux yetenekleri düşürülmüş, root olmayan kullanıcı.
- Kapsayıcı günlükleri `json-file` sürücüsüyle döner (10 MB x 5 dosya). Erişim kayıtları ayrı tutulur ("Güncelleme, geri alma ve günlükler").

Yerelde (imaj çekilebilen bir makinede) denemek için: `cp .env.example .env`, DEGISTIR satırlarını **ve `ADMIN_PHONE`'u** doldurun, `API_DOMAIN=localhost` verin, Verimor hesabı yoksa
`SMS_PROVIDER=console` yapın (girebilmek için inceleme hesabı gerekir, yukarıda), sonra `docker compose up --build`.

## OVH VPS kurulumu (adım adım)

Örnek alan adı `api.serviscilerburada.com`. **Bu adımlar yazıldı ama bir VPS'te çalıştırılıp doğrulanmadı;** ilk kurulumda her adımın çıktısını kontrol edin.
Adımlar başka sağlayıcının Ubuntu 24.04 VPS'inde de aynıdır. Sunucu ya da yedekler yurt dışındaysa KVKK'nın yurt dışı aktarım yükümlülükleri doğar.

1. **VPS:** OVH'de Ubuntu 24.04 LTS bir VPS alın (en az 2 vCPU / 4 GB RAM / 40 GB disk yeterli başlangıçtır). OVH panelinde güvenlik duvarı varsa 22, 80, 443 (TCP) ve 443 (UDP, HTTP/3) açık olsun.
2. **DNS:** alan adı sağlayıcısında `api` için VPS'in genel IPv4'üne bir **A kaydı** ekleyin. **AAAA kaydı EKLEMEYİN:** compose ağı yalnızca IPv4'tür; IPv6'dan gelen herkes API'ye Docker ağ geçidinin tek adresi olarak görünür ve ağ başına sınırlar bütün IPv6 kullanıcılarını birlikte engeller. IPv6 istenirse önce compose ağında `enable_ipv6: true` ile bir ULA alt ağı tanımlayın, `Proxy__KnownNetworks__1` olarak ekleyin ve 9. adımdaki adres denetimini IPv6'dan da yapın. Yayılmayı `dig +short api.serviscilerburada.com` ile doğrulayın. Caddy sertifikayı almadan önce bu kayıt çözülmelidir.
3. **Sunucu hazırlığı:** SSH ile girin; sistemi güncelleyin (`sudo apt update && sudo apt upgrade -y`). `root` dışında, `sudo` yetkili bir kullanıcıyla çalışın; sağlayıcı yalnızca `root` verdiyse `adduser servis && usermod -aG sudo servis`.
   O kullanıcıya SSH anahtarınızı ekleyin (`root` iken önce `su - servis`): `install -d -m 700 ~/.ssh && nano ~/.ssh/authorized_keys` ile kendi bilgisayarınızdaki `.pub` dosyasının içeriğini yapıştırın
   (anahtarınız yoksa bilgisayarınızda `ssh-keygen -t ed25519`), sonra `chmod 600 ~/.ssh/authorized_keys`.
   **Yeni bir pencerede sunucu parolası sorulmadan, anahtarla girebildiğinizi gördükten sonra** parola girişini ve root girişini kapatın; sunucu parolası soruluyorsa kapatmayın.
   Sonra `sudo ufw allow 22,80,443/tcp && sudo ufw allow 443/udp && sudo ufw enable`; `unattended-upgrades` açın.
4. **Docker:** Docker'ın resmî deposundan Docker Engine + Compose eklentisini kurun (<https://docs.docker.com/engine/install/ubuntu/>). `sudo usermod -aG docker $USER` yazıp oturumu kapatıp açın; `docker compose version` ile doğrulayın. Docker, UFW kurallarını atlayarak yayınlanan portları açabilir: bu yüzden compose'ta yalnızca Caddy portları yayınlanır.
5. **Kodu getirin:** `sudo mkdir -p /opt/servis && sudo chown $USER /opt/servis && git clone <depo-adresi> /opt/servis && cd /opt/servis/server`.
6. **Ayarlar:** `cp .env.example .env && chmod 600 .env && nano .env`. `API_DOMAIN`, `ACME_EMAIL`, `ADMIN_PHONE`, Verimor bilgileri doldurun; `POSTGRES_PASSWORD` için `openssl rand -hex 24`, `AUTH_SECRET` için `openssl rand -hex 32` üretip yapıştırın. **`.env` dosyasını güvenli bir yerde de yedekleyin** (`AUTH_SECRET` kaybolursa bekleyen kodlar geçersiz olur).
   `POSTGRES_PASSWORD` veritabanı hacmine **ilk açılışta** yazılır; sonradan `.env`'i değiştirmek yetmez (API kimlik hatasıyla açılmaz). Parolayı değiştirmek için önce veritabanında
   `docker compose exec postgres psql -U servis servis_ilan -c "ALTER USER servis WITH PASSWORD 'yeni-parola'"`, sonra `.env`'i güncelleyip `docker compose up -d`.
7. **Başlat:** `docker compose up -d --build`. İlk derleme birkaç dakika sürer. `docker compose ps` ile üç servisin de `healthy`/`running` olduğunu görün.
8. **Uygulamayı bu sunucuya bağlayın:** sonraki iki adım için sunucuya bağlanan bir derleme gerekir: `--dart-define=USE_API=true --dart-define=API_BASE_URL=https://api.serviscilerburada.com`
   (`flutter run` ve `flutter build` komutlarının hepsinde, mağaza paketinde de). Bu iki ayar olmadan derlenen uygulama, CI'ın "Telefon paketi" APK'sı dahil, örnek veriyle çalışır:
   kayıt başarılı görünür ama sunucuya hiçbir şey gitmez.
9. **Doğrula:** `curl -i https://api.serviscilerburada.com/healthz` → `200 {"status":"ok"}`. İlk açılışta Caddy sertifikayı alırken birkaç saniye bekleyebilirsiniz; `docker compose logs caddy` ile bakın.
   **Gerçek istemci adresini de doğrulayın:** ağ başına sınırlar buna dayanır. Farklı bir ağdaki telefondan (mobil veri) bir SMS kodu isteyin, ardından
   `docker compose exec postgres psql -U servis servis_ilan -c 'select network, created_at from sms_send_logs order by created_at desc limit 5'`
   çıktısında telefonun genel IP adresi görünmeli; `172.28.0.x` görünüyorsa vekil ya da ağ ayarı yanlıştır.
10. **İlk yönetici** (`SMS_PROVIDER=verimor` gerekir): uygulamadan `ADMIN_PHONE` numarasıyla üye olun. SMS gelmiyorsa nedeni `docker compose logs api` ve şu sorguda görünür (saatler UTC):
    `docker compose exec postgres psql -U servis servis_ilan -c 'select created_at, result, reason from sms_send_logs order by created_at desc limit 10'`
    `sent`: sağlayıcı kabul etti (teslim edildiği anlamına gelmez); `failed`: sağlayıcı hatası; `blocked`: bir sınıra takıldı; `suppressed`: engelli numara. Hiç satır yoksa istek SMS aşamasına gelmemiştir (8. adımı kontrol edin).

Yedekleme ve izleme (sonraki bölümler) ilk gün kurulmalıdır.

## Yedekleme

`yedek.sh` veritabanını, yüklenen dosyaları ve erişim kayıtlarını `/var/backups/servis` klasörüne yazar, 30 günden eski yedekleri siler. Önce elle bir kez çalıştırın, sonra root'un cron'una ekleyin:

```
sudo /opt/servis/server/yedek.sh && sudo ls -l /var/backups/servis
sudo crontab -e
# açılan dosyaya şu satırı ekleyin:
15 3 * * * /opt/servis/server/yedek.sh >> /var/log/servis-yedek.log 2>&1
```

**Geri yükleme** mevcut veritabanını **siler** ve yedekten kurar. Yedek klasörünü yalnız root okuduğu için `sudo -i` ile root kabuğuna geçin; dosya adlarını `ls /var/backups/servis` çıktısına göre değiştirin.
Yeni bir sunucuda önce 1-7. adımlarla sistemi bir kez ayağa kaldırın. Satır sonlarındaki `&&` işaretlerini silmeyin: bir adım hata verirse sonrakiler çalışmaz ve `api` kapalı kalır
(veritabanı tam yüklenmeden başlarsa, kaydı görünmeyen eski dosyaları siler).

```
cd /opt/servis/server
docker compose stop api &&
docker compose exec -T postgres sh -c 'dropdb -U servis --force servis_ilan && createdb -U servis servis_ilan && pg_restore -U servis -d servis_ilan --exit-on-error' < /var/backups/servis/db-2026-01-01-0315.dump &&
docker run --rm -v servis-ilan_uploads:/data -v /var/backups/servis:/in:ro alpine sh -c 'tar xzf /in/uploads-2026-01-01-0315.tgz -C /data && chown -R 1654:1654 /data' &&
docker compose up -d --build
```

- **Yedekleri VPS dışına** da kopyalayın (başka bir sunucu ya da depo). VPS yedek özelliğini de açın.
- Geri yükleme provası yapılmadıkça yedek sayılmaz: ilk haftada bir test sunucusunda deneyin.
- `.env` (sırlar) ve Caddy sertifika hacmi ayrıca saklanmalıdır.
- Geri yükleme erişim kayıtlarını kapsamaz. Sunucu kaybında son `caddy_logs-*.tgz` dosyasını `/var/backups/servis` **dışında** bir yıl saklayın (o klasörde 30 günden eskiler silinir).

## Güncelleme, geri alma ve günlükler

```
cd /opt/servis
git rev-parse --short HEAD                        # geri almak gerekirse bu kodu not edin
sudo server/yedek.sh                              # güncellemeden önce yedek
git checkout main && git pull
cd server && docker compose up -d --build        # yalnızca değişen servis yeniden oluşur; migration açılışta uygulanır
docker compose up -d --force-recreate caddy      # Caddyfile değiştiyse gerekli: yoksa Caddy eski ayarla sürer

docker compose logs -f api                        # canlı API günlüğü
docker compose logs --since 1h api | grep -iE -A4 'warn:|fail:|crit:|Unhandled'
docker compose ps                                 # sağlık durumu
```

- **Geri alma:** `git checkout <not ettiğiniz kod> && docker compose up -d --build && docker compose up -d --force-recreate caddy`. Migration'lar yalnızca ileriye gider: şema değiştiyse güncellemeden önce aldığınız yedeği de yukarıdaki adımlarla geri yükleyin.
- **Erişim kayıtları** `caddy_logs` birimindedir (`docker compose exec caddy tail -n 20 /var/log/caddy/access.log`): her gün yeni dosya, 366 gün saklanır. Arama parametreleri (`query`, `q`) `REDACTED` yazılır; kullanıcı araması ad ya da telefon taşıdığı için bu süzgeci kaldırmayın.
  Süre, 5651'in yer sağlayıcıdan istediği en az 1 yıla göre seçildi; yönetmeliğin ayrıca istediği bütünlük değeri ve zaman damgası **yapılmıyor** (avukatla netleştirin). Kayıtlar IP adresi içerir: gizlilik metninde belirtin.
- API günlükleri JSON-file ile döner ve kalıcı değildir. Önemli Warning'ler: SMS tavan aşımı, devre kesici açıldı, sağlayıcı hatası.
- Disk: `docker system df`, `df -h`; eski imajlar için `docker image prune`. **Hacimleri silen** `docker compose down -v` komutunu üretimde ASLA çalıştırmayın.

## Bilinen eksikler

Dürüst liste: bunlar çalışmıyor ya da denenmedi, ya da kısmen koruyor.

1. **Çok ağlı saldırgan kurbanı yine kilitleyebilir ve SMS hakkını bitirebilir.** Tek ağ artık başkasının kodunu öldüremez, numarasını kilitleyemez ya da günlük SMS hakkını tüketemez;
   ama birkaç farklı adresi olan biri bir koda toplam 15 tahminle kodu öldürebilir, iki kodda 30 tahminle numarayı 60 dk kilitleyebilir ya da telefonun günlük 10 SMS hakkını bitirebilir
   (hepsi kurbana SMS göndertir; bekleme ve ağ sınırlarına tabidir). Kesin çözüm uygulama doğrulaması (aşağıda 1).
2. **Çok IP'li saldırgan.** IP/ağ sınırları botnet'e karşı yeterli değildir; telefon, günlük ve genel tavanlar maliyeti sınırlar (en kötü durumda günde 2000 SMS) ama hizmeti de durdurabilir.
3. **Gerçek Verimor gönderimi denenmedi**; yalnızca sahte HTTP yanıtlarıyla testli. Başlık onayı, IP izni, `AutofillDomain` biçimi gerçek hesapla doğrulanmalı.
4. **`Sms:AllowedPrefixes`** gerçek Türkiye GSM önekleriyle doldurulmadı (doğrulanmış liste yok); boş = tüm geçerli cep numaraları.
5. **Gerçek bir sunucuda kurulum yapılmadı.** Compose yığını yalnızca CI'da `localhost` ile denendi; alan adı, Let's Encrypt sertifikası, gerçek istemci adresi ve cron denenmedi.
6. **Tek örnek.** Compose tek API örneği içindir; HTTP hız sınırları bellektedir (örnek başına). Birden çok örnek için `Database:MigrateOnStartup=false` yapıp migration'ı ayrı çalıştırın ve HTTP sınırlarını paylaşımlı bir depoya taşımayı düşünün.
7. **Yedekleme ve izleme** otomatik kurulu gelmiyor; yedek cron'u elle eklenir. Sunucu çökmesi ya da disk dolması için dış izleme önerilir; `/healthz` yalnızca `GET` kabul eder (ör. UptimeRobot'ta "Keyword" türü ya da `GET` yöntemi).
8. **Onayda sürüm denetimi istemciye bağlıdır.** Uygulama ekranda gösterdiği `submittedAt` değerini onay/red isteğinde gönderir ve 409 `conflict` alınca ilanı yeniler. `submittedAt` göndermeyen bir istemcide sunucu yetkilinin ilan detayını son istediği sürümü kullanır; detayı hiç istemeden karar verilirse denetim yapılamaz.

## Sonraki işler

Bu bölüm yalnızca belgedir; henüz yazılmadı. Bugünkü savunma (telefon, ağ ve genel sınırlar, devre kesici, doğrulama kilidi) botnet'e ya da cihaz
sahtekarlığına karşı yeterli değildir: IP sınırı, çok sayıda IP kullanan saldırgana karşı tek başına zayıftır.

1. **Uygulama doğrulaması:** Apple App Attest (iOS) ve Google Play Integrity (Android). OTP isteği yalnızca sunucunun doğruladığı gerçek bir uygulama
   kopyasından kabul edilir; emülatör, değiştirilmiş istemci ve betik istekleri SMS harcatamaz. En etkili ek koruma budur; istemci ve sunucu birlikte değişir.
2. **CAPTCHA:** şüpheli akışta (ağ sınırına yaklaşma, devre kesici açık, aynı ağdan çok sayıda farklı numara) görünmez bir CAPTCHA ya da proof-of-work
   istenir. Sağlayıcı seçimi ve KVKK etkisi (üçüncü taraf betik, IP paylaşımı) ayrıca değerlendirilmelidir.
3. **`X-Install-Id` tabanlı sınır:** uygulama ilk açılışta rastgele bir kurulum kimliği üretip her istekte gönderir; sunucu kurulum başına sınır koyar.
   Kimlik istemcide üretildiği için tek başına güvenilmez, yalnızca IP sınırını tamamlar (paylaşılan IP arkasındaki gerçek kullanıcıları cezalandırmamak için);
   App Attest/Play Integrity ile bağlanırsa güçlenir.
4. **SMS sağlayıcı geri bildirimi:** gönderim raporu (DLR) ile "iletildi" oranı ölçülürse devre kesici şimdiki "kod doğrulama başarı oranı" yerine gerçek teslim
   oranına bakabilir.
5. **Gerçek zamanlı uyarı:** `Sms:HourlyLimit`/`DailyLimit` aşımı şu an yalnızca Warning günlüğüdür; günlük toplayıcıdan bildirim kuralı kurulmalıdır.
