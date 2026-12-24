# Servisciler Burada sunucusu

.NET 10, ASP.NET Core, EF Core 10 + PostgreSQL 17. Mimari ve kurallar için `ARCHITECTURE.md`; mobil uygulama sözleşmesi kökteki `README.md`.

## Durum: neyin denendiği, neyin denenmediği

Bu bölüm bilerek en başta. Aşağıdaki her şey için "denendi" yalnızca burada yazan koşulda geçerlidir.

| Konu | Durum |
| --- | --- |
| Sunucu testleri (xunit, gerçek PostgreSQL 17) | Denendi: 1922 test, hepsi geçti (yerel makine, Windows; 18 Aralık 2026, güvenlik düzeltmeleri ve yeni testlerden sonra). GitHub CI'da (Linux) bu sürüm henüz koşmadı: CI'daki son kanıt 1151 test, 13 Aralık 2026 |
| Dart sözleşme testi (`test/contract`, 55 test) | Denendi: yerel sunucuya karşı ve CI'da (`.github/workflows/server.yml`) 55/55 geçti |
| OTP kötüye kullanım korumaları (gerçek eşiklerle, canlı sunucu) | Denendi: 21 kontrolün 21'i geçti (aşağıda "Canlı deneme") |
| `docker compose config` (sözdizimi, zorunlu değişkenler) | Denendi |
| Production yapılandırma doğrulaması (açılışta seçenek denetimi) | Denendi: compose ortam değişkenleriyle seçenekler doğrulamadan geçti; veritabanı olmadığı için sonrasında durdu |
| Docker imajı derlemesi ve Production ayarlarıyla açılış | Denendi: CI'ın `docker` işinde imaj derlendi, kapsayıcı root olmayan kullanıcıyla açıldı ve sağlık denetiminden geçti |
| `docker compose up` ve Caddy | Denendi: CI'ın `docker` işinde `localhost` için, Caddy'nin kendi sertifikasıyla. Gerçek alan adı ve Let's Encrypt sertifikası 18 Aralık 2026'da canlı sunucuda çalıştı |
| Gerçek Verimor SMS gönderimi | **Denenmedi** (onay 14 Aralık 2026'da geldi; gönderici sahte HTTP yanıtlarıyla test edildi). Denemek için aşağıda "Bilgisayardan gerçek SMS denemesi" |
| Gerçek cihaz (iOS/Android) ile sunucu | **Denenmedi** |
| `yedek.sh` ve geri yükleme | Denendi: CI'ın `docker` işinde, hacimler silinip yedekten geri yüklenerek. Betiğin sonradan eklenen hata davranışı (`.yarim` dosyaları, doğrulama, budama sırası, disk uyarısı) yalnızca sahte `docker` komutlarıyla denendi; gerçek compose ile CI'da henüz koşmadı |
| Caddy zaman aşımları, başlık sınırı ve erişim kaydı boyut tavanı | Yazıldı, **çalıştırılmadı** (Caddy bu geliştirme makinesinde çalıştırılamadı). CI'ın `docker` işi `caddy adapt` çıktısında değerleri denetler; ilk koşuda doğrulanacak |
| VPS kurulum adımları, cron | **Denenmedi**, belgelenmiştir; ilk kurulumda adım adım doğrulayın |
| Operatör öneki listesi (`Sms:AllowedPrefixes`) | Mekanizma var ve testli; gerçek Türkiye GSM önek listesi doğrulanmadı, varsayılan boş |

## Yerelde çalıştırma

```
# 1) PostgreSQL. Parola, ServisIlan.Api/appsettings.Development.json içindeki ConnectionStrings:Default parolasıyla AYNI olmalı
#    (README'ye yazılmaz; geliştirme parolası yalnızca o dosyada ve testlerdedir).
#    -p 127.0.0.1:...: yalnızca bu bilgisayardan erişilir. Adres önekini SİLMEYİN: geliştirme parolası herkese açık dosyalarda yazılıdır
#    ve veritabanı süper kullanıcıyla açılır; "-p 54329:5432" aynı ağdaki (Wi-Fi, ofis) herkese açar. İşiniz bitince: docker stop servis-ilan-pg
docker run -d --name servis-ilan-pg -p 127.0.0.1:54329:5432 \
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
| 5000000000 | Yönetici ("Servisciler Burada Yönetimi"); `Admin:Phones` ile eşleşmelidir |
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
| Tüm uygulama harcama tavanı | saatte 300, günde 2000 (kod varsayılanı; `.env.example` ve compose 60 / 200 ile başlar; kayan pencere); aşılınca herkese 503 `sms_unavailable` + `Retry-After` (kayan pencerenin bir hak açacağı süre; en çok 24 saat; saatlik ve günlük tavan birlikte doluysa ilk dolu kuralın süresi, yani alt sınır; tüm numaralar için aynı değer) | `Sms:HourlyLimit`, `Sms:DailyLimit` |
| Devre kesici (SMS pompalama belirtisi) | son 60 dk'da en az 50 SMS gitmişse ve doğrulanan oranı %10'un altındaysa yeni telefonlara SMS durur (503 `sms_unavailable` + `Retry-After: 60`; açılış zamanı önceden hesaplanamadığından sabit ve kısa bir İPUCU, kesin açılış zamanı değil: devre bundan önce kapanabilir ya da sonra da kapalı kalabilir, istemci o zaman yeniden dener) | `Sms:CircuitBreaker:Enabled`, `WindowMinutes`, `MinRequests`, `MinSuccessRate` |
| Engelli numaralar | boş liste | `Sms:BlockedPhones` |
| Operatör öneki (isteğe bağlı katı mod) | boş = hepsi | `Sms:AllowedPrefixes` (ör. `50`, `53`, `54`, `55`) |
| Telefon biçimi | yalnızca geçerli 10 haneli cep numarası (+90/0 yazımları aynı numara sayılır) | sabit |
| Eşzamanlı denetim kapısı | sınır denetimi tek bir genel kilitte sıralanır; kilidi bekleyen her istek havuzdan bir bağlantı tutardı. Aynı anda en çok 8 denetim bağlantı alır, fazlası bağlantısız bekler (en çok 8 x kapasite istek, en çok `Abuse:Http:DbCommandTimeoutSeconds` sn); kuyruk ya da süre dolunca istek hemen 503 `sms_unavailable` + `Retry-After: 5` alır, SMS gitmez. 1-64 arası olmalı (üstü açılışta reddedilir); havuzla çapraz denetim YOKTUR: `Database:MaxPoolSize` 32'nin altına inerse bunu da havuzun dörtte birinin altına indirin (ör. havuz 10 ise 2), yoksa varsayılan 8 havuzun büyük kısmını tutabilir. Bu 503'ler istek başına günlük yazmaz: yığınsız, 5 dakikada bir tek Warning | `Abuse:Sms:MaxConcurrentChecks` |

**Devre kesici eşiği: risk ve ayar önerisi.** Varsayılan eşik (50 gönderim, doğrulanma oranı %10 altı) iki yönde de dikkatle okunmalıdır.
(1) *Kesinti yolu:* kesici açıkken yalnızca penceredeki SMS'i zaten almış numaralar yeniden kod isteyebilir, yeni numaralara SMS durur. Eşik düşük kaldığı sürece doğrulanmayan az sayıda istek bile kesiciyi açıp yeni kullanıcıları geçici durdurabilir
(küresel tavanın dolmasına benzer bir kesinti). Compose'un saatlik tavanı 60 iken eşik (50) tavana çok yakındır: kesici ek koruma sağlamaz, yalnızca ek bir kesinti yolu açar.
Kod varsayılanlarında (saatte 300) eşik tavandan 6 kat düşüktür ve kesinti çok daha kolay başlar.
(2) *Yanlış pozitif:* SMS gecikmesi, çok sayıda "tekrar gönder" ya da yeni bir kampanya sonrası doğal olarak düşen dönüşüm kesiciyi kendiliğinden açabilir.
Değeri değiştirmeden öneri: önce tavanı (`SMS_HOURLY_LIMIT`, `SMS_DAILY_LIMIT`) beklenen gerçek tepe kullanımın birkaç katına indirin; sonra `MinRequests` değerini saatlik tavanın altında ama gerçek tepe kullanımınızın en az 2-3 katı seçin
(tepe yük eşiğe yaklaşmamalı). Kesiciyi izleyin: açılınca günlükte "SMS devre kesici AÇIK" Warning'i (`Sms:UsageLogIntervalMinutes` aralığıyla, varsayılan 15 dk) ve `GET /api/admin/sms-usage` içinde `CircuitBreaker.Open=true` görünür. Düşük hacimde tavan tek başına maliyeti sınırlıyorsa
`Sms:CircuitBreaker:Enabled=false` bu ek kesinti yolunu kapatır (SMS pompalama belirtisini ise artık görmezsiniz).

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
(tek ağdan 10). Kodu rastgele seçin ve inceleme bitince hesabı kapatın. Production/Staging'de tahmin edilmesi kolay kod (aynı rakam `000000`, tekrarlayan blok `121212`/`123123`, ardışık `123456`/`654321`)
açılışta REDDEDİLİR (hata metni kodu yazmaz); Development/Testing'de serbesttir. `Auth:ReviewAccounts` doluyken her açılışta Warning yazılır (yalnızca hesap sayısı; numara ve kod yazılmaz): inceleme bitince kaldırmayı unutmayın.

**Yetkili hesap izleme.** Yönetici (`Admin:Phones`) ya da moderatör (veritabanında yetkili) numarasında doğrulama kilidi YENİ konduğunda (ağ ya da telefon kilidi) `Warning` yazılır:
"Yönetici/moderatör numarasında çok sayıda yanlış doğrulama kodu ... (numara ******4567)". Numara yalnızca son 4 hane görünür. Kilit satırı bir gün sonra silindiğinden bu satır, yetkili hesabı hedefleyen kod tahmininin tek kalıcı izidir:
`docker compose logs api | grep 'Yönetici/moderatör'` ile arayın.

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
| Yüklenen görselleri sunma (`GET`/`HEAD /uploads/{ad}`) | IP başına dakikada 600 (bilerek gevşek: bir sayfa onlarca görsel çeker, bir operatör ağı çok kişiyi tek IP'de toplar); genel IP sınırına SAYILMAZ, geçersiz adlara verilen 404 de bu sınıra yazılır (adreste NUL `%00` olan istek de: bu uçta NUL denetimi yapılmaz, ad geçersizse 404 döner); Authorization başlığı okunmaz. Eskiden sınırsızdı: dağıtımdan sonra `/uploads` 429 oranını izleyin, operatör NAT'ı gibi yoğun ağlarda görseller 429 alıyorsa `RateLimit:Media:IpPerMinute` değerini yükseltin | `RateLimit:Media:IpPerMinute` |
| Yazma uçları (POST/PUT/DELETE; kendi sınırı yoksa) | kullanıcı başına dakikada 60 | `RateLimit:Writes:UserPerMinute` |
| Telefon gösterme (`/contact`) | kullanıcı: dakikada 10, saatte 60, günde 200; ağ: dakikada 20, saatte 120 | `RateLimit:Contact:*`, `Abuse:Quotas:ContactRevealPerDay`, `Abuse:Listings:ContactPer*` |
| Dosya yükleme | IP başına dakikada 10; kullanıcı günde 40; oturumsuz yükleme ağ başına günde 20; ağ başına günde 50 dosya / 100 MB; kullanıcı toplam 50 MB | `RateLimit:Upload:IpPerMinute`, `Abuse:Quotas:Upload*`, `AnonymousUploadPerNetworkPerDay`, `UploadBytesPer*` |
| Disk doldurma (sunucu çapında) | oturumsuz bekleyen dosyalar toplam 1 GB; boş disk 1 GB altındaysa tüm yüklemeler 503 | `Uploads:MaxAnonymousPendingBytes`, `Uploads:MinFreeDiskBytes` |
| İlan verme / güncelleme | kullanıcı günde 10 yeni, 30 güncelleme; en çok 20 açık ilan; 24 saatte aynı ilan tekrarı (tür, başlık, açıklama, güzergâh notu, bölge; noktalama, emoji, büyük/küçük harf ve başlık sonundaki tek kısa sayaç görmezden gelinir, kapasite `16+1` ya da saat `06:30` gibi belirteçler farklı sayılır) reddedilir | `Abuse:Quotas:ListingCreatePerDay`, `Abuse:Listings:UpdatePerDay`, `MaxOpenPerUser`, `DuplicateWindowHours` |
| Listenin başına dönme | yeniden yayınlama bir ilanı günde en çok 1 kez başa alır | `Abuse:Listings:BumpsPerListingPerDay` |
| İlan şikayeti | kullanıcı günde 20; aynı numaranın aynı ilana şikâyeti (hesabı yenilese de) 30 gün boyunca ikinci kez kaydedilmez; aynı kullanıcının aynı ilana eşzamanlı şikâyetleri tek satır ve tek kota birimidir | `Abuse:Quotas:ReportPerDay` |
| Favori | kullanıcı başına en çok 500 | `Abuse:Listings:MaxFavorites` |
| Arama alarmı | kullanıcı başına en çok 3 | `Abuse:Listings:MaxSavedSearches` |
| Yönetici kullanıcı araması | saatte 300 | `Abuse:Moderation:AdminSearchPerHour` |
| İstek gövdesi | JSON 1 MB, yükleme 5 MB + 64 KB; en az 240 bayt/sn gövde hızı (yavaş istemci), başlık 10 sn, istek 30 sn (yükleme 60 sn) | `Abuse:Http:*`, `Uploads:MaxBytes` |
| Veritabanı sorgu süresi | 5 sn | `Abuse:Http:DbCommandTimeoutSeconds` |
| Veritabanı bağlantı havuzu | en çok 40 bağlantı (Npgsql varsayılanı 100, PostgreSQL varsayılan `max_connections` ile aynıydı: yedek ve bakım için pay kalmıyordu); compose PostgreSQL'i `max_connections=200` ile açar. Havuz ya da veritabanı yoğunsa istek 500 değil 503 + `Retry-After: 5` alır; veritabanının geri aldığı geçici çakışma (kilitlenme, serileştirme hatası) 503 + `Retry-After: 1` alır | `Database:MaxPoolSize` |
| Liste sayfası | varsayılan 50, en çok 200 (ilan listesi 100) | `Abuse:Http:*`, `Abuse:Listings:ListLimitMax` |

Kullanıcıya özgü günlük sınırlar (ilan, şikayet, telefon açma, yükleme) telefonun anahtarlı özetine yazılır: hesabı silip aynı numarayla yeniden üye olmak sınırı sıfırlamaz.

Eski kayıtlar bakım işiyle silinir (`Maintenance:Enabled`, saatlik): SMS günlüğü 7 gün, süresi dolmuş OTP istekleri 1 gün, oturum anahtarları 30 gün, süresi dolmuş sayaçlar ve engeller.
Aynı işe şunlar da dahildir (hepsi küçük dilimlerle silinir, tek komut 5 sn komut zaman aşımını aşmaz):

- **Denetim kayıtları** (`audit_logs`) `Retention:AuditLogDays` (365; 0 = hiç silme) sonra silinir.
- **Şikâyet notu** (`listing_reports.note`, serbest metin): şikâyet eden hesabını sildiyse not, şikâyet çözümlendikten (çözümlenmediyse açıldıktan) `Retention:ReportNoteDays` (90; 0 = hiç boşaltma) sonra BOŞALTILIR; şikâyetin kendisi ve sebebi kalır.
- **Silinmiş hesapların kalıntıları:** hesap silme her şeyi tek işlemde siler; ama silmeden SONRA kilitle korunmayan bir yoldan (yükleme, giriş, başka kullanıcının yazdığı bildirim, silinen hesabı hedef alan engelleme) yazılan satırlar bu adımla temizlenir; bekleme süresi yoktur:
  dosya kaydı (diskteki dosyasıyla birlikte), ilan, favori, kayıtlı arama, engel (hesap engelleyen ya da engellenen olarak), bildirim; şikâyette silinmiş hesabı gösteren şikâyetçi kimliği NULL yapılır (şikâyet kanıt olarak kalır, notunu yukarıdaki adım saklama süresi sonunda boşaltır);
  ve silinmiş hesabın kullanıcı satırında yeniden dolmuş kişisel alanlar (ad, il, ilçe, telefon, fotoğraf, yetki, son giriş, koşulların kabul zamanı: hesap silmenin boşalttığı kümeyle aynı) boşaltılır. Zaten boş satıra dokunulmaz.
- **Sıra ve hata yalıtımı:** önce kişisel veri taşıyan adımlar (silinmiş hesap kalıntıları, kullanıcı satırı, şikâyet notu), sonra denetim kayıtları, en sonda eski toplu silmeler (SMS günlüğü, OTP, anahtar, kota sayacı, ağ engeli; bunlar dilimli DEĞİLDİR). Her adım kendi hata yalıtımıyla çalışır: bir adımın hatası (zaman aşımı, kilit) Error olarak günlüğe yazılır ve sonraki adımları engellemez; dilimli adım bir sonraki saatte kaldığı yerden sürer.
  `users.status` üzerinde indeks yoktur: kullanıcı satırı süpürmesi tabloyu tur başına bir kez tarar (bu ölçekte ucuz; kullanıcı sayısı çok büyürse `WHERE status = 'deleted'` kısmi indeksi eklenebilir).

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
| `Database:MaxPoolSize` | hayır | hayır | Varsayılan 40 (5-500). `ConnectionStrings:Default` içinde `Maximum Pool Size` (ya da `MaxPoolSize`) AÇIKÇA yazılmışsa o geçerlidir, bu ayar yok sayılır. PostgreSQL `max_connections` değerinin belirgin altında kalmalı (compose: 200). Havuzu 32'nin altına indirirseniz `Abuse:Sms:MaxConcurrentChecks` (varsayılan 8) değerini de havuzun dörtte birinin altına indirin |
| `Auth:Secret` | evet | evet | En az 32 karakter, `dev-` ile başlamaz. OTP ve telefon özetleri bu sırla HMAC'lenir; değişirse bekleyen kodlar ve SMS sayaçları sıfırlanır |
| `Auth:FixedOtpCode` | evet | **boş olmalı** | Doluysa Production'da açılış hatası. Yalnızca Development/Testing |
| `Auth:ReviewAccounts` | evet (kod) | hayır | App Store/Play inceleme hesabı: `Phone` + 6 haneli `Code`; yönetici numarası olamaz; Production/Staging'de tahmin edilmesi kolay kod (aynı/tekrarlayan/ardışık rakam) açılış hatası; doluyken her açılışta Warning |
| `Auth:OtpTtlMinutes`, `OtpMaxAttempts`, `OtpMaxAttemptsPerCode`, `TokenDays`, `VerifyFailuresBeforeLock`, `VerifyFailuresBeforePhoneLock`, `VerifyLockMinutes` | hayır | hayır | Varsayılanlar: 5, 5, 15, 90, 10, 30, 60 |
| `Auth:TokenMaxAgeDays` | hayır | hayır | Oturum anahtarının MUTLAK ömrü, oluşturulduğu günden başlar (varsayılan 365; `TokenDays` ile 3650 arası). Kayan 90 günlük süre ne kadar uzarsa uzasın bu sınırı aşamaz; dolunca kullanıcı yeniden giriş yapar |
| `Retention:AuditLogDays`, `Retention:ReportNoteDays` | hayır | hayır | Denetim kaydı saklama süresi (365; 0 = silme, değilse 30-3650) ve silinmiş şikâyetçinin şikâyet notunu boşaltma süresi (90; 0 = boşaltma, değilse 7-3650). Ayrıntı: "Diğer uçların korumaları" |
| `Admin:Phones` (`Admin__Phones__0`) | hayır | evet | İlk yönetici(ler); aşağıya bakın |
| `PublicBaseUrl` | hayır | evet | `https://` ile başlamalı; yüklenen dosyaların mutlak adresleri bununla üretilir |
| `Sms:Provider` | hayır | evet | `verimor` ya da `console`. `console` yalnızca inceleme hesabına izin verir (kimseye SMS gitmez). Üretimde engellenmez (inceleme/prova dağıtımı ve CI imaj denemesi kullanır) ama açılışta günlüğe yazılır: Warning; `Auth:ReviewAccounts` da boşsa Error ("kimse giriş yapamaz") |
| `Sms:Verimor:Username`, `Password`, `SourceAddr` | evet (ilk ikisi) | `verimor` ise evet | Doldurulmazsa ya da `DEGISTIR` yer tutucusu kalırsa açılış hatası. `BaseUrl` (https), `DataCoding` (`0/1/2`), `TimeoutSeconds` (8) isteğe bağlı |
| `Sms:HourlyLimit`, `Sms:DailyLimit` | hayır | önerilir | Harcama tavanı: kod varsayılanı 300 / 2000, `.env.example` ve compose 60 / 200. Günlük, saatlikten küçük olamaz |
| `Sms:BlockedPhones`, `AllowedPrefixes`, `AutofillDomain` | hayır | hayır | Boş varsayılanlar |
| `Sms:CircuitBreaker:*` | hayır | hayır | Açık gelir (`Enabled=true`) |
| `Uploads:Path` | hayır | evet (kalıcı birim) | Varsayılan `uploads` (içerik köküne göre). Docker imajında `/data/uploads` |
| `Uploads:MaxBytes`, `MaxDimension`, `UnattachedMaxAgeHours`, `CleanupIntervalMinutes`, `MaxAnonymousPendingBytes`, `MinFreeDiskBytes` | hayır | hayır | 5 MB, 2048 px, 2 saat, 30 dk, 1 GB, 1 GB |
| `Proxy:KnownProxies`, `Proxy:KnownNetworks` | hayır | önerilir | Doluysa varsayılanın (loopback + Docker köprüsü `172.16.0.0/12`) YERİNE geçer; Caddy'nin ağını açıkça verin. Compose `172.28.0.0/24` verir |
| `Cors:AllowedOrigins` | hayır | hayır | Mobil istemci CORS gerektirmez; boş bırakın |
| `RateLimit:*`, `Abuse:*` | hayır | hayır | Yukarıdaki tablolar. `RateLimit:Enabled=false` yalnızca Development/Testing'de kullanılabilir (sözleşme testi): Production/Staging'de açılış hatası |
| `Maintenance:Enabled`, `IntervalMinutes` | hayır | hayır | Eski kayıt temizliği ve ilan bitiş bildirimleri; varsayılan açık, saatlik |
| `Seed:Demo` | hayır | **false olmalı** | Production'da `true` açılış hatası |

Docker Compose ile dağıtımda bu ayarların bir kısmı `.env` dosyasından beslenir; `server/.env.example` hangi satırın doldurulması gerektiğini gösterir.

## Uç matrisi

Hata gövdesi `{ "code": "...", "message": "Türkçe mesaj" }` biçimindedir (doğrulama hatalarında alan ayrıntısı da olabilir). Tüm uçlarda ayrıca genel IP sınırı (dakikada 300) vardır; 429 `Retry-After` ile gelir.

| Uç | Rol | Özel hız sınırı | Başlıca durum kodları |
| --- | --- | --- | --- |
| `GET /healthz` | anonim | yok (sınır dışı; sonuç 5 sn önbelleklenir, eşzamanlı istekler tek yoklamada birleşir; kimlik başlığı okunmaz) | 200, 503 (veritabanına ulaşılamıyor) |
| `POST /api/auth/otp` | anonim | IP 30/saat; telefon, ağ, tavan SMS sınırları (yukarıda) | 204, 400, 429, 503 `sms_unavailable` (tavan, devre kesici ve yoğunlukta `Retry-After` ile) |
| `POST /api/auth/login` | anonim | IP 20/dk, doğrulama kotaları | 200, 400 `invalid_otp`, 404 `not_found`, 429 |
| `POST /api/auth/register` | anonim | IP 20/dk, ağ başına günde 10 kayıt | 200, 400, 409 `phone_taken`, 429 |
| `POST /api/auth/logout` | oturum | yazma | 204, 401 |
| `POST /api/auth/logout-all` | oturum | yazma | 204, 401 |
| `GET /api/users/me`, `PUT`, `DELETE` | oturum | yazma (PUT/DELETE) | 200/204, 400, 401 |
| `POST /api/files` | anonim | IP 10/dk, günlük kotalar | 200, 400 `invalid_file`, 413, 415, 429, 503 `service_unavailable` |
| `GET /uploads/{name}` | anonim | IP 600/dk (genel sınıra sayılmaz; kimlik başlığı okunmaz) | 200, 404, 429 |
| `GET /api/listings`, `/{id}`, `/api/search/listings`, `/api/companies/{id}`, `/{id}/listings` | anonim | IP 120/dk | 200, 400, 404 |
| `GET /api/listings/mine` | oturum | genel | 200, 401 |
| `POST /api/listings`, `PUT /{id}`, `DELETE /{id}`, `POST /{id}/unpublish`, `/{id}/renew` | oturum (ilan sahibi) | yazma, günlük kotalar | 201/200/204, 400, 401, 403, 404, 409 `duplicate_listing`/`limit_reached`/`invalid_state`, 429 |
| `POST /api/listings/{id}/reports` | oturum | yazma, günde 20 | 204, 400, 401, 404, 429 |
| `GET /api/listings/{id}/contact` | oturum | kullanıcı 10/dk 60/saat 200/gün, ağ 20/dk 120/saat | 200, 401, 404, 429 |
| `GET/PUT/DELETE /api/favorites...` | oturum | yazma, en çok 500 | 200/204, 401, 404, 409 `limit_reached` |
| `GET /api/notifications`, `POST /{id}/read`, `/read-all` | oturum | yazma (POST) | 200/204, 401, 404 |
| `GET /api/moderation/listings`, `/count`, `POST /listings/{id}/approve`, `/reject`, `/remove` | moderatör ya da yönetici | yazma | 200, 400 `invalid_reason`/`validation_error`, 401, 403, 404, 409 `invalid_state` |
| `GET /api/moderation/reports`, `/reports/count`, `POST /listings/{id}/reports/dismiss` | moderatör ya da yönetici | yazma (POST) | 200/204, 400 `validation_error`, 401, 403, 404 |
| `GET /api/admin/moderators`, `/users`, `PUT /users/{id}/moderator` | yönetici | yazma, arama saatte 300 (telefon maskeli, denetim kaydı: aşağıda) | 200, 400, 401, 403, 404, 429 |
| `GET /api/admin/users/blocked`, `PUT /users/{id}/blocked` | yönetici | yazma (PUT) | 200, 400, 401, 403, 404 |
| `GET /api/blocks`, `PUT/DELETE /api/blocks/{userId}` | oturum | yazma, en çok 500 | 200/204, 400, 401, 404, 409 `limit_reached` |
| `GET/POST /api/saved-searches`, `DELETE /{id}` | oturum | yazma, en çok 3 | 200/204, 400, 401, 409 `limit_reached` |
| `GET /api/admin/sms-usage` | yönetici | genel | 200, 401, 403 |

**Moderasyon kuyruklarında sayfalama.** `GET /api/moderation/listings` (onay bekleyen ilanlar) ve `GET /api/moderation/reports` (açık şikâyeti olan ilanlar) isteğe bağlı üç sorgu parametresi alır; hiçbiri verilmezse yanıt eskisi gibidir (en eskiden yeniye, en çok `Abuse:Http:MaxListLimit` = 200 satır, aynı JSON gövdesi):

| Parametre | Anlamı |
|---|---|
| `limit` | Bu istekte en çok kaç satır dönsün. Verilmezse tavan (200); tavandan büyükse tavana indirilir; 1'den küçükse 400 `validation_error`. |
| `offset` | Baştan atlanacak satır sayısı (varsayılan 0); negatifse 400. Kuyruğun 200 satırlık tavanın ötesini okumak için `offset` artırılır. |
| `order` | `oldest` (varsayılan) ya da `newest` (tam ters sıra, sayfalar `oldest` sıralamasının aynasıdır); başka değer 400. Şikâyet kuyruğunda sıra anahtarı ilanın EN ESKİ açık şikâyetinin tarihidir (eşitlikte ilan kimliği). |

Toplam sayı için `GET /api/moderation/count` ve `GET /api/moderation/reports/count` (`{ "count": n }`) kullanılır. Yetki kuralları aynıdır: yetkisiz oturum 403, oturumsuz 401. Not: yönetici ekranları şimdilik bu parametreleri kullanmaz (kuyruk 200 satırı aşana dek gerekmez).

## Güvenlik kararları

- **Sırlar yalnızca ortam değişkeninde.** Depoda gerçek sır yok; `.env` `.gitignore`'dadır; Docker imajına `appsettings.Development.json` girmez (`.dockerignore`).
- **Üretimde sabit kod yok.** `Auth:FixedOtpCode` ve `Seed:Demo` Production/Staging'de açılışta hata verir. İnceleme hesabı için sabit kod yerine `Auth:ReviewAccounts` kullanılır (tek numara, yönetici olamaz).
- **Oturum anahtarı** rastgele 256 bit (opak, base64url); veritabanında yalnızca SHA-256 özeti durur. Kullanılmadıkça 90 gün sonra dolar; kullanıldıkça günde en çok bir kez 90 güne uzar AMA oluşturulduktan en çok 365 gün (`Auth:TokenMaxAgeDays`) yaşar: çalınan bir anahtar kayan süreyle sonsuza dek yaşamaz, 365. günde kullanıcı yeniden giriş yapar.
  `POST /api/auth/logout` yalnızca isteği yapan anahtarı, `POST /api/auth/logout-all` kullanıcının TÜM açık anahtarlarını (isteği yapan dahil, `auth.logout_all` denetim kaydıyla; kayıttaki `revoked` yalnızca gerçekten açık, yani iptal edilmemiş VE süresi dolmamış anahtarların sayısıdır) iptal eder; telefon kaybında ya da şüphede kullanıcı kendi başına bütün cihazlardan çıkabilir. Mobil uygulama çıkışta ilk ucu çağırır (sunucuya ulaşılamazsa anahtar yalnızca cihazdan silinir).
  OTP kodunun özeti ve sayaçlardaki telefon özetleri `Auth:Secret` türevi anahtarlarla HMAC'lenir. `Auth:Secret` DEĞİŞTİRMEK oturumları kapatmaz ("Olay müdahalesi").
- **Yönetici araması** (`GET /api/admin/users?query=`) telefon listesi çıkarmanın yolu olmasın diye telefonu MASKELİ döner (`5** *** ** 67`); numara yalnızca sorgu tam bir 10 haneli numaraysa (`5xx...`, `05xx...`, `+90 5xx...` yazımları dahil) açık gelir. Her gerçek arama `admin.user_search` denetim kaydı bırakır: yönetici kimliği, sorgu uzunluğu ve sonuç sayısı; sorgu metni YAZILMAZ. Boş/anlamsız sorgu, 400 ve 429 yanıtları kayıt bırakmaz. Telefonun BİLEREK maskesiz döndüğü yönetici yanıtları yalnızca şunlardır: yetkili listesi (`GET /api/admin/moderators`), engelli hesap listesi (`GET /api/admin/users/blocked`; ikisi de yetkiyi/engeli yönetmek için gerekir ve yalnızca yetkili ya da engelli hesapları kapsar) ve gerçekten DEĞİŞTİRİLEN hesabın yanıtı (`PUT .../moderator` ve `.../blocked`: denetim kaydı yazılır, hedefe bildirim gider ya da oturumu kapanır). "Değişiklik yok" yanıtları (zaten o durumdaki hesap) denetimsizdir; bu yüzden telefon MASKELİ döner (`5** *** ** 67`). Yönetici uçlarında telefon dönen başka yanıt yoktur (`StaffAdminTests`).
- **Hesap silme** yazan kodla AYNI kullanıcı kilitlerini işlemin başında, sabit sırayla alır (`listing.write`, `favorite.write`, `savedsearch.write`, `block.write`); kilidi bekleyen bir yazma, hesabı silinmiş bulursa 401 alır ve silinmiş hesaba satır yazılmaz. Çift silme isteğinin ikincisi 401 alır (tek denetim kaydı).
  Silmeyle SIRALANAN yollar (kullanıcının kendi hesabı için): ilan oluşturma/düzenleme/yenileme, **profil güncelleme** (`listing.write`: silinmiş hesaba ad/il/ilçe yeniden yazılmaz ve ilanlardaki ad ile görsel eski değerle kalmaz), **şikâyet gönderme** (`listing.write`, sonra `report.create` çift kilidi: sıra sabit), favori, kayıtlı arama, engelleme (engelleyenin kilidi).
  KİLİTSİZ yollar: giriş (son giriş zamanı, anahtar), dosya yükleme, başka kullanıcıya yazılan bildirim ve silinen hesabı HEDEF alan engelleme (hedef için kilit alınsaydı karşılıklı engellemede kilit döngüsü olurdu). Bunlardan sızan artıkları bakım işi süpürür (yukarıda "Silinmiş hesapların kalıntıları").
  Veritabanı bir işlemi kilitlenme (40P01) ya da serileştirme hatasıyla geri alırsa istek 500 değil 503 + `Retry-After: 1` alır (geçici çakışma; istemci yeniden dener, günlükte yığınsız Warning).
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
Bir numarayı listeden çıkarmak mevcut yönetici yetkisini OTOMATİK geri almaz (bunu yapan bir kod yoktur) ve uygulamadan da alınamaz (yönetici düşürülemez: bilinçli sınırdır, yöneticiler birbirinin yetkisini alamasın); gerekiyorsa yetkiyi veritabanında düzeltin, SQL "Olay müdahalesi" bölümünde.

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
- Sınırları (`Sms:HourlyLimit`, `DailyLimit`) kredi bakiyenize ve beklenen gerçek kullanıma göre ayarlayın; aşıldığında herkes 503 alır (`Retry-After` ile, uygulama iletiyi gösterir).
- Kod SMS'ten ÖNCE kaydedilir (hak alındıktan sonra): kayıt başarısız olursa (veritabanı doygun) SMS GİTMEZ, istemci hata alır ve `sms_send_logs` içinde `blocked` / `before_send_failed` satırı kalır (SMS hiç gitmediğinden bu satır hiçbir sayaca girmez: telefon bekleme ve pencereleri, ağ sayaçları ve genel tavan saymaz, kullanıcı hemen yeniden deneyebilir; `GET /api/admin/sms-usage` içinde "reddedilen" görünür. Sonuç satırı da yazılamazsa `queued` kalır ve sayılır; sağlayıcı hatası ise iletilmiş olabileceğinden `failed` olur ve sayılır); SMS başarısız olursa kaydedilen kod silinir, önceki geçerli kod yeniden geçerli olur.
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
- PostgreSQL `max_connections=200` ile açılır (`command:` bayrağı; varsayılan 100). API'nin bağlantı havuzu `Database__MaxPoolSize` (40) ile sınırlıdır; kalan pay yedek (`pg_dump`), `psql` ve ikinci bir API örneği içindir.
- Kapsayıcı günlükleri `json-file` sürücüsüyle döner (10 MB x 5 dosya). Erişim kayıtları ayrı tutulur ("Güncelleme, geri alma ve günlükler").

Yerelde (imaj çekilebilen bir makinede) denemek için: `cp .env.example .env`, DEGISTIR satırlarını **ve `ADMIN_PHONE`'u** doldurun, `API_DOMAIN=localhost` verin, Verimor hesabı yoksa
`SMS_PROVIDER=console` yapın (girebilmek için inceleme hesabı gerekir, yukarıda), sonra `docker compose up --build`.

## OVH VPS kurulumu (adım adım)

Örnek alan adı `api.serviscilerburada.com`. Kurulum 18 Aralık 2026'da başka bir sağlayıcının Ubuntu 24.04 VPS'inde yapıldı; OVH'ye özgü adımlar denenmedi. Her adımın çıktısını kontrol edin.
Adımlar başka sağlayıcının Ubuntu 24.04 VPS'inde de aynıdır. Sunucu ya da yedekler yurt dışındaysa KVKK'nın yurt dışı aktarım yükümlülükleri doğar.

1. **VPS:** OVH'de Ubuntu 24.04 LTS bir VPS alın (en az 2 vCPU / 4 GB RAM / 40 GB disk yeterli başlangıçtır). OVH panelinde güvenlik duvarı varsa 22, 80, 443 (TCP) ve 443 (UDP, HTTP/3) açık olsun.
2. **DNS:** alan adı sağlayıcısında `api` için VPS'in genel IPv4'üne bir **A kaydı** ekleyin. **AAAA kaydı EKLEMEYİN:** compose ağı yalnızca IPv4'tür; IPv6'dan gelen herkes API'ye Docker ağ geçidinin tek adresi olarak görünür ve ağ başına sınırlar bütün IPv6 kullanıcılarını birlikte engeller. IPv6 istenirse önce compose ağında `enable_ipv6: true` ile bir ULA alt ağı tanımlayın, `Proxy__KnownNetworks__1` olarak ekleyin ve 9. adımdaki adres denetimini IPv6'dan da yapın. Yayılmayı `dig +short api.serviscilerburada.com` ile doğrulayın. Caddy sertifikayı almadan önce bu kayıt çözülmelidir.
3. **Sunucu hazırlığı:** SSH ile girin; sistemi güncelleyin (`sudo apt update && sudo apt upgrade -y`). `root` dışında, `sudo` yetkili bir kullanıcıyla çalışın; sağlayıcı yalnızca `root` verdiyse `adduser servis && usermod -aG sudo servis`.
   O kullanıcıya SSH anahtarınızı ekleyin (`root` iken önce `su - servis`): `install -d -m 700 ~/.ssh && nano ~/.ssh/authorized_keys` ile kendi bilgisayarınızdaki `.pub` dosyasının içeriğini yapıştırın
   (anahtarınız yoksa bilgisayarınızda `ssh-keygen -t ed25519`), sonra `chmod 600 ~/.ssh/authorized_keys`.
   Ardından, **bu adımın sonuna kadar** aşağıdaki ["Sunucu sertleştirme"](#sunucu-sertleştirme-3-adım) bölümünü komut komut uygulayın (parola ve root girişini kapatma, güvenlik duvarı, fail2ban, otomatik güvenlik güncellemeleri). **Sıra önemlidir:** yanlış sırada kendinizi sunucudan dışarıda bırakabilirsiniz.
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

### Bilgi sayfaları (gizlilik, hesap silme, destek)

Mağazaların istediği üç adresi Caddy, `site/` klasöründen API alan adında sunar: `/gizlilik`, `/hesap-silme`, `/destek`. İletişim adresi ve veri sorumlusu depoda değil `.env` dosyasındadır.
İkisinden biri boşken üç sayfa da 404 döner; **ikisi dolunca yayına çıkar**.

1. `site/` içindeki metinleri okuyun ve bir hukukçuya gösterin. Kodun yaptığına göre yazıldılar; hukuki sebepler ve başvuru yolu hukuki görüş değildir. Yayından önce şunlar da doğru olmalı:
   - `SMS_PROVIDER=verimor` açık (metin SMS'lerin Verimor'la gönderildiğini söyler) ve uygulamadaki kullanım koşullarının (`lib/features/auth/terms_screen.dart`) taslak uyarısı hukukçu onayıyla kalkmış.
   - Destek yazışmaları sonuçlandıktan en çok 1 yıl sonra siliniyor (metindeki söz; başka bir süre seçerseniz `gizlilik.html` ve `hesap-silme.html` içinde değiştirin). `gizlilik.html` destek kutusunun TuemCloud’da ve Türkiye’deki sunucularda olduğunu söyler. Firma postaları normalde yurt dışındaki bir aracıdan (MailBaby) gönderir; bizim alan adımız isteğimizle kendi sunucularından çıkıyor (24 Aralık 2026’da deneme postasının başlığından doğrulandı). Sağlayıcı ya da bu ayar değişirse aktarım listesindeki o satırı da değiştirin.
   - Apple, verinin gittiği sağlayıcıların eş düzeyde koruma sağladığının yazılmasını ister. Verimor ve barındırma sözleşmesinde bunu doğrulayınca aktarım listesinin altına ekleyin: "Bu sağlayıcılar verilerinizi yalnızca bize hizmet vermek için kullanır ve en az bu metindeki düzeyde korur."
2. `.env` dosyasına şu iki satırı yazın (yoksa ekleyin; her biri dosyada **bir kez** geçsin): `SUPPORT_EMAIL=...` ve `DATA_CONTROLLER='Ad Soyad ya da unvan, ilçe/il'` (hukukçu ilçe ve ilin yeteceğini söyledi; metin posta adresinin e-postayla sorulabileceğini yazar, soranlara bildirin. KEP adresiniz varsa sonuna ekleyin). İkinci değer tek satırda ve tek tırnak içinde olmalı; içinde kesme işareti gerekiyorsa `'` yerine `’` yazın, yoksa `.env` okunamaz ve yedek dahil bütün `docker compose` komutları durur.
   Sonra `docker compose config --quiet && docker compose up -d caddy` çalıştırın, üç adresi açın ve `/gizlilik` sayfasında ad ile adresin eksiksiz göründüğünü denetleyin.
3. Adresleri girin: App Store Connect'te gizlilik (`/gizlilik`) ve destek (`/destek`); Play Console'da gizlilik (`/gizlilik`) ve Veri güvenliği formunda hesap silme (`/hesap-silme`).

Sayfada `data-ayar` ile işaretli süreler ayar dosyalarıyla testte karşılaştırılır; ayar değişirse metni de değiştirin. Şunlar değişirse metni elle güncelleyin: yedekleri ya da erişim kayıtlarını sunucu dışına kopyalamak, sağlayıcının anlık görüntüsünü (snapshot) açmak, SMS, e-posta ya da barındırma sağlayıcısını değiştirmek, uygulamaya veri toplayan bir paket eklemek.

**E-postayla gelen silme talebi** (Google Play, uygulamayı yeniden yüklemeden talep edilebilmesini ister). Talep size ulaştığı günden başlayarak en geç 30 gün içinde sonuçlanmalı:

1. Doğrulayın: hesaptaki numarayı **siz arayın**; e-postadaki başka bir numarayı aramayın. Numara artık talep sahibinde değilse hesaptaki bilgilerden en az üçünü sorun; en az biri ilanlarında görünmeyen bir bilgi olsun (tam soyadı, üyelik ayı gibi).
2. Uygulama telefonunda yüklüyse oradan hemen silebileceğini yazabilirsiniz, ama uygulamayı yeniden yüklemesini ya da giriş yapmasını şart koşmayın. Doğrulanan talebi siz tamamlayın.
3. Hesabı engelleyin. Uygulamada engelleme yalnızca ilan detay sayfasındadır; hesabın ilanı yoksa `server/` klasöründe şu komut aynı işi yapar. Tek satır dönmeli ve ad, talep sahibinin adı olmalı; hiç satır dönmezse durun (numara yanlış, hesap zaten engelli ya da yönetici hesabı):
   ```
   docker compose exec -T postgres psql -U servis servis_ilan -c "UPDATE users SET status = 'blocked', staff_role = 'none' WHERE phone = '5XXXXXXXXX' AND status = 'active' AND staff_role <> 'admin' RETURNING full_name, province, created_at"
   ```
4. ["Engelli kullanıcının verisini silme"](#engelli-kullanıcının-verisini-silme-kvkk-silme-talebi) bloğunu çalıştırın ve sonucu talep sahibine **e-postayla** bildirin.

### Sunucu sertleştirme (3. adım)

Aşağıdakiler 3. adımda, Docker'dan **önce** uygulanır. Kendinizi dışarıda bırakmamak için kurallar: (1) şu anki SSH oturumunuzu **en sonda** kapatın; (2) her değişiklikten sonra **ikinci bir pencerede** yeni bağlantıyı deneyin; (3) `ufw enable`'dan önce SSH kuralını ekleyin; (4) `sshd` ayarını `-t` ile denetleyip `reload` edin (`restart` değil). Sorun olursa OVH panelindeki KVM/VNC konsolundan girip düzeltebilirsiniz.

```
# 1) Güvenlik duvarı: SSH hız sınırlı (30 sn içinde 6+ bağlantı denemesi engellenir), 80/443 açık. SSH kuralı enable'dan ÖNCE gelir.
#    SSH'ı başka bir porta aldıysanız 22 yerine onu yazın.
sudo ufw limit 22/tcp && sudo ufw allow 80,443/tcp && sudo ufw allow 443/udp && sudo ufw enable
sudo ufw status verbose

# 2) SSH: parola, klavye-etkileşimli ve root girişi kapalı; yalnız anahtar. Dosya adı 10- ile başlar: sshd ilk bulduğu değeri kullanır ve
#    sshd_config.d dosyalarını alfabetik okur. Ubuntu bulut imajlarındaki 50-cloud-init.conf içinde "PasswordAuthentication yes" olabilir;
#    yalnızca /etc/ssh/sshd_config'i düzenlerseniz parola girişi AÇIK kalır.
#    ÖNCE: ikinci bir pencerede "ssh servis@VPS_IP" ile PAROLA SORULMADAN girebildiğinizi doğrulayın.
sudo tee /etc/ssh/sshd_config.d/10-servis.conf > /dev/null <<'EOF'
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin no
PubkeyAuthentication yes
EOF
sudo sshd -t && sudo systemctl reload ssh
sudo sshd -T | grep -Ei '^(passwordauthentication|kbdinteractiveauthentication|permitrootlogin|pubkeyauthentication) '
# beklenen: passwordauthentication no, kbdinteractiveauthentication no, permitrootlogin no, pubkeyauthentication yes

# 3) Brute force: fail2ban (Ubuntu'da sshd jail'i varsayılan açıktır). Parola girişi kapalı olsa da günlüğü ve yükü azaltır.
sudo apt install -y fail2ban && sudo systemctl enable --now fail2ban
sudo fail2ban-client status sshd

# 4) Otomatik güvenlik güncellemeleri (Ubuntu güvenlik havuzu için). Docker'ın kendi apt deposunu KAPSAMAZ: onu "Güncelleme" bölümündeki ay sonu düzeniyle elle güncelleyin.
sudo apt install -y unattended-upgrades && sudo dpkg-reconfigure -f noninteractive unattended-upgrades
systemctl is-enabled unattended-upgrades && cat /etc/apt/apt.conf.d/20auto-upgrades   # Unattended-Upgrade "1" görünmeli
```

Doğrulama (**kendi bilgisayarınızdan**, sunucudan değil; yeni bir pencerede):

```
ssh -o PreferredAuthentications=password -o PubkeyAuthentication=no servis@VPS_IP   # beklenen: "Permission denied (publickey)"
ssh root@VPS_IP                                                                    # beklenen: reddedilir
nmap -Pn -p- VPS_IP                      # beklenen: yalnızca 22, 80, 443 (tcp) açık; 5432 ve 8080 görünmemeli
sudo nmap -Pn -sU -p 443 VPS_IP          # HTTP/3 için UDP 443: "open|filtered" normaldir
```

Compose ayağa kalktıktan sonra (7. adım) sunucuda `sudo ss -tulpn` çıktısına da bakın: `5432` ve `8080` dışarıya (`0.0.0.0` / `[::]`) dinleyen satır olmamalıdır; sistem servisleri (DHCP, NTP) dışında yalnızca 22, 80 ve 443 görünmelidir. Bütün bunlar doğrulanmadan eski oturumunuzu kapatmayın.

## Yedekleme

`yedek.sh` veritabanını, yüklenen dosyaları ve erişim kayıtlarını `/var/backups/servis` klasörüne yazar. Klasör `0700`, dosyalar `0600` olur (yalnız root okur; yedekler telefon numaraları taşır). Önce elle bir kez çalıştırın, sonra root'un cron'una ekleyin:

```
sudo /opt/servis/server/yedek.sh && sudo ls -l /var/backups/servis
sudo crontab -e
# açılan dosyaya şu satırı ekleyin:
15 3 * * * /opt/servis/server/yedek.sh >> /var/log/servis-yedek.log 2>&1
```

Betiğin hata davranışı:

- Her dosya önce `.yarim` uzantısıyla yazılır ve doğrulanır (döküm `pg_restore -l` ile, arşivler `tar tzf` ile okunur). Üçü de tamamsa nihai adlarına (`db-<tarih>.dump`, `uploads-<tarih>.tgz`, `caddy_logs-<tarih>.tgz`) alınır; bir adım başarısız olursa o çalışmanın `.yarim` dosyaları silinir, betik **sıfırdan farklı kodla çıkar** ve eski yedeklere dokunulmaz. Yani adı `.yarim` ile bitmeyen her dosya doğrulanmış bir yedektir.
- Eski yedekler **yalnızca başarılı bir yedekten sonra** silinir: veritabanı ve yüklemeler 30 gün, erişim kayıtları arşivi 7 gün (her `caddy_logs` arşivi o güne kadarki tüm kayıtları içerir, 30 kopya diski doldurur; uzun saklama için aşağıdaki son maddeye bakın). 24 saatten eski artık `.yarim` dosyaları da silinir. Elle aldığınız güvenlik kopyaları (`onceki-*.dump`) otomatik silinmez.
- Yedek klasörünün diski %90 ve üstü doluysa betik uyarı yazar ama yedeği yine dener; disk doluyken yedek başarısız olur (kısmi dosyalar yer açmak için silinir, eski yedekler korunur). Uyarıyı ve hatayı görmek için günlüğü izleyin (aşağıda).
- Tar için kullanılan yardımcı imaj `alpine:3.22` sürüme sabittir (yanlışlıkla `latest` çekilmez).

Cron çıktısı yalnızca bir dosyaya gider ve kimseye haber vermez. Günlüğü döndürün ve yedek hiç çalışmazsa ya da başarısız olursa haber alın (ölü adam izleme: betik başarısız olursa `&&` ping'i atlar, ping gelmeyince hizmet e-posta yollar; healthchecks.io gibi bir hizmet kullanılabilir, ping yalnızca boş bir istektir ve veri taşımaz):

```
sudo tee /etc/logrotate.d/servis-yedek > /dev/null <<'EOF'
/var/log/servis-yedek.log {
    monthly
    rotate 12
    compress
    missingok
    notifempty
}
EOF
# isteğe bağlı ölü adam izleme; cron satırı şöyle olur (KONTROL-KIMLIGI izleme hizmetinden alınır):
15 3 * * * /opt/servis/server/yedek.sh >> /var/log/servis-yedek.log 2>&1 && curl -fsS -m 10 --retry 3 -o /dev/null https://hc-ping.com/KONTROL-KIMLIGI
```

**Geri yükleme** mevcut veritabanını **siler** ve yedekten kurar. Yedek klasörünü yalnız root okuduğu için `sudo -i` ile root kabuğuna geçin; dosya adlarını `ls /var/backups/servis` çıktısına göre değiştirin.
Yeni bir sunucuda önce 1-7. adımlarla sistemi bir kez ayağa kaldırın.

**Önce güvenlik kopyası ve dosya denetimi** (canlı veritabanı silinmeden önce; yeni, boş bir sunucuda kopya adımı gerekmez). Bozuk ya da yarım bir dosyayla silmeye başlarsanız hem eski hem yeni veri gider; bu iki komut buna karşı sigortadır. İkisi de hatasız bitmeden aşağıdakine geçmeyin:

```
cd /opt/servis/server && umask 077 &&
docker compose exec -T postgres pg_dump -U servis -Fc servis_ilan < /dev/null > /var/backups/servis/onceki-$(date +%F-%H%M).dump &&
docker compose exec -T postgres pg_restore -l < /var/backups/servis/db-2026-01-01-0315.dump > /dev/null && echo "dosya okunabiliyor"
```

Satır sonlarındaki `&&` işaretlerini silmeyin: bir adım hata verirse sonrakiler çalışmaz ve `api` kapalı kalır
(veritabanı tam yüklenmeden başlarsa, kaydı görünmeyen eski dosyaları siler).

```
cd /opt/servis/server
docker compose stop api &&
docker compose exec -T postgres sh -c 'dropdb -U servis --force servis_ilan && createdb -U servis servis_ilan && pg_restore -U servis -d servis_ilan --exit-on-error' < /var/backups/servis/db-2026-01-01-0315.dump &&
docker run --rm -v servis-ilan_uploads:/data -v /var/backups/servis:/in:ro alpine:3.22 sh -c 'tar xzf /in/uploads-2026-01-01-0315.tgz -C /data && chown -R 1654:1654 /data' &&
docker compose up -d --build
```

**Geri yükleme sonrası yapılacaklar.** Yedek, o andaki durumu geri getirir; yedekten SONRA yapılan her şey kaybolur ve silinenler geri gelir. `api` yeniden açılmadan önce (gerekirse `docker compose stop api` ile durdurup) şunları uygulayın:

- **Silinmiş kullanıcılar geri gelir.** Yedekten sonra silinen hesaplar (KVKK silme talepleri) yeniden kişisel veriyle görünür. Silme talebi kayıtlarınıza bakıp yedek tarihinden sonra yapılan her silmeyi yeniden uygulayın (kullanıcıdan silmesini isteyin ya da "Engelli kullanıcının verisini silme" bölümündeki komutu kullanın). Bunu atlamak, silinmesi gereken veriyi tutmak demektir.
- **Engellenen kullanıcılar ve kaldırılan ilanlar geri döner.** Yedekten sonra engellediğiniz kullanıcıları yeniden engelleyin; kaldırdığınız ilanları yeniden kaldırın (yönetim ekranı).
- **İptal edilmiş oturumlar yeniden geçerli olur** ("Oturumları iptal etme" ile yapılanlar dahil) ve geri alınmış yönetici/moderatör yetkileri geri gelir. Yedek bir olaydan (hesap ele geçirme, yetki istismarı) sonra geri yüklüyorsa bu tehlikelidir: **önce** "Olay müdahalesi" bölümündeki oturum iptali ve yetki geri alma komutlarını yeniden çalıştırın. Emin değilseniz tüm oturumları kapatın (`update auth_tokens set revoked_at = now() where revoked_at is null`; herkes yeniden SMS koduyla girer).
- **SMS ve kota sayaçları yedek anına döner;** yedek ile geri yükleme arasındaki kullanım kayıtları yoktur, bu yüzden ilk saatlerde tavanlar gevşek davranabilir.
- Güvenlik kopyasını (`onceki-*.dump`) geri yüklemenin işe yaradığını doğruladıktan sonra elle silin (kişisel veri taşır).

Yedekleme ile ilgili diğer notlar:

- **Yedekleri VPS dışına** kopyalayın ve kopyayı **şifreleyin**; yedek telefon numaraları taşır. Başka bir sunucu ya da şifreli nesne depolama olabilir. **Herkese açık bir depoya (bu GitHub deposu dahil) yedek, `.env` ya da döküm koymayın.** Parolayı yedekle aynı yerde saklamayın. Örnek: `gpg --symmetric --cipher-algo AES256 db-2026-01-01-0315.dump` (`.gpg` dosyası üretir). VPS yedek özelliğini de açın.
  Bunları yapmadan önce `site/gizlilik.html` ve `site/hesap-silme.html` içindeki yedek süresini ve verinin tutulduğu yeri güncelleyin; dışarıdaki kopyaları da aynı sürede silin.
- Geri yükleme provası yapılmadıkça yedek sayılmaz: ilk haftada bir test sunucusunda deneyin.
- `.env` (sırlar) ve Caddy sertifika hacmi ayrıca saklanmalıdır.
- Geri yükleme erişim kayıtlarını kapsamaz. Sunucu kaybında son `caddy_logs-*.tgz` dosyasını `/var/backups/servis` **dışında** bir yıl saklayın (o klasörde erişim kayıtları arşivleri 7 günden sonra silinir); kayıtları boyut tavanıyla döndüğü için yoğun günlerde 366 günden önce silinebilir ("Güncelleme, geri alma ve günlükler").

## Güncelleme, geri alma ve günlükler

```
cd /opt/servis
git rev-parse --short HEAD                        # geri almak gerekirse bu kodu not edin
sudo server/yedek.sh                              # güncellemeden önce yedek (hata verirse DURUN)
git checkout main && git fetch origin
git log --oneline HEAD..origin/main               # gelecek değişiklikleri okuyun
git diff --stat HEAD..origin/main                 # özellikle Dockerfile, docker-compose.yml, Caddyfile, yedek.sh, .github ve site/ (site/ metinleri merge ile hemen yayına girer)
git merge --ff-only origin/main                   # yalnızca okuduğunuz değişiklikleri alır
cd server
docker compose pull postgres caddy                # postgres ve caddy imajlarının yeni yama sürümleri
docker compose build --pull                       # api: .NET taban imajlarının yeni yama sürümleri
docker compose up -d                              # yeni imajı ya da ayarı olan servisler yeniden oluşur; migration açılışta uygulanır
docker compose up -d --force-recreate caddy      # Caddyfile değiştiyse gerekli: yoksa Caddy eski ayarla sürer
docker image prune -f                             # eski imaj katmanlarını sil

docker compose logs -f api                        # canlı API günlüğü
docker compose logs --since 1h api | grep -iE -A4 'warn:|fail:|crit:|Unhandled'
docker compose ps                                 # sağlık durumu
```

- **İmajları yenilemek şarttır.** `docker compose up -d --build` tek başına taban imajları yenilemez: Docker yerelde var olan `aspnet:10.0`, `postgres:17-alpine` ve `caddy:2-alpine` imajlarını yeniden çekmez ve Dockerfile'daki `apt-get` katmanını önbellekten kullanır; yani ilk kurulumdaki çalışma zamanı sürümü aylarca kalır. `pull` ve `build --pull` bunu çözer. `up -d` yalnızca imajı değişen servisi yeniden oluşturur (PostgreSQL ve Caddy birkaç saniye kapanır; trafiği az olduğu bir saat seçin).
- **Yama günü (ayda bir ve ASP.NET Core / PostgreSQL / Caddy / Ubuntu için güvenlik duyurusu çıkınca):** kodda değişiklik olmasa bile yukarıdaki imaj komutlarını çalıştırın; ayrıca ana makineyi güncelleyin: `sudo apt update && sudo apt upgrade -y`. Otomatik güvenlik güncellemesi (`unattended-upgrades`) yalnızca Ubuntu'nun güvenlik havuzunu kapsar, Docker'ın kendi deposunu (`docker-ce`, `containerd.io`) kapsamaz; onları bu komut günceller (Docker motoru yeniden başlarsa kapsayıcılar kısa süre kapanır, önce yedek alın). `/var/run/reboot-required` dosyası varsa bakım saatinde `sudo reboot` yapın ve sonra `docker compose ps` ile üç servisin döndüğünü görün. Sürümü doğrulamak için: `docker compose exec api dotnet --list-runtimes`.
- **İmaj etiketi sabitleme önerisi (yapılmadı).** Dockerfile ve compose ana ya da ana.küçük etiket kullanır (`sdk:10.0`, `aspnet:10.0`, `postgres:17-alpine`, `caddy:2-alpine`): bu etiketler yama sürümlerini kendiliğinden alır ve yukarıdaki düzen bunları yeniler. Tam sürüme ya da digest'e (`@sha256:...`) sabitlemek aynı imajı yeniden üretilebilir kılar ama her yamayı elle yükseltmeyi gerektirir; bir güncelleme aracı (Renovate ya da Dependabot `docker` ekosistemi) olmadan imajlar eskir ve güvenlik yamaları kaçar. Bu depoda `dependabot.yml` bilerek yoktur ("Yayın öncesi" bölümünde macOS CI maliyeti notu). Bu yüzden etiketler değiştirilmedi; sabitlemek isterseniz güncelleme aracıyla birlikte yapın. Yalnızca yardımcı `alpine:3.22` imajı (yedek) sabitlenmiştir.
- **Geri alma:** `git checkout <not ettiğiniz kod> && docker compose up -d --build && docker compose up -d --force-recreate caddy`. Migration'lar yalnızca ileriye gider: şema değiştiyse güncellemeden önce aldığınız yedeği de yukarıdaki adımlarla geri yükleyin. Sonra `git checkout main` ile ana dala dönmeyi unutmayın.
- **Erişim kayıtları** `caddy_logs` birimindedir (`docker compose exec caddy tail -n 20 /var/log/caddy/access.log`): her gün yeni dosya, NORMAL trafikte 366 gün saklanır; yoğun bir günde ya da saldırıda en eski dosyalar daha erken silinir (aşağıdaki "Disk tavanı"; asıl güvence kayıtların sunucu dışına aylık kopyalanmasıdır). Arama parametreleri (`query`, `q`) `REDACTED` yazılır; kullanıcı araması ad ya da telefon taşıdığı için bu süzgeci kaldırmayın.
  Süre, 5651'in yer sağlayıcıdan istediği en az 1 yıla göre seçildi; yönetmeliğin ayrıca istediği bütünlük değeri ve zaman damgası **yapılmıyor** (avukatla netleştirin). Kayıtlar IP adresi içerir: gizlilik metninde belirtin.
  **Disk tavanı:** her dosya en çok 25 MiB'a kadar büyür (`roll_size`) ve en çok 400 dosya tutulur (`roll_keep`); ikisinin çarpımı (sıkıştırılmamış üst sınır) 10 GiB'dır, döndürülmüş dosyalar gzip'lendiği için gerçek kullanım çok altındadır. Bedeli: günde ~25 MiB'tan fazla kayıt üreten (kabaca 25-30 bin isteği aşan) bir trafikte ya da bir saldırı sırasında dosyalar boyutla da döner ve en eskiler 366 günden önce silinir. O hâlde 5651 saklama süresini yalnızca bu birimle güvence altına alamazsınız: trafik büyürken kayıtları (ör. aylık `caddy_logs` arşivini) sunucu dışına alın ve avukatla netleştirin; bilgi sayfalarındaki erişim kaydı süresini de buna göre güncelleyin.
  Caddy ayrıca başlık okuma 10 sn, gövde okuma 60 sn, yanıt yazma 60 sn, boşta bekleme 2 dk zaman aşımları ve 16 KiB başlık sınırı uygular (yavaş bağlantılarla bağlantı tüketmeyi ve şişirilmiş başlıkla kayıt/bellek şişirmeyi azaltır); yükleme ucu bu sürelere sığar (görsel en çok 5 MB). Gerçek mobil ağda gövde 60 sn'yi aşarsa `Caddyfile`'daki `read_body` değerini artırın. `write` de aynı biçimde sınırlar: yanıtın TAMAMININ yazılma süresidir (HTTP/2'de akış başına), yani zayıf bir mobil ağda 5 MB'a yakın bir görselin indirilmesi 60 sn'yi aşarsa bağlantı kesilir; kesik görsel indirmesi bildirilirse `write` değerini de artırın. Bu süreleri ya da başlık sınırını değiştirirseniz `.github/workflows/server.yml` içindeki `caddy adapt` denetim değerlerini de aynı değere getirin (`DeploymentFilesTests` Caddyfile ile iş akışını karşılaştırır).
- API günlükleri JSON-file ile döner ve kalıcı değildir. Önemli Warning'ler: SMS tavan aşımı, devre kesici açıldı, sağlayıcı hatası, yönetici/moderatör numarasında doğrulama kilidi (kod tahmini şüphesi), açılışta `Auth:ReviewAccounts` dolu uyarısı; Error: `Sms:Provider=console` ve inceleme hesabı yok ("kimse giriş yapamaz").
- Disk: `docker system df`, `df -h`; eski imajlar için `docker image prune`. **Hacimleri silen** `docker compose down -v` komutunu üretimde ASLA çalıştırmayın.

## Olay müdahalesi

Şüphe anında sırayla: (1) etkiyi durdurun (oturumları iptal edin, yetkiyi alın), (2) ne olduğuna bakın (denetim kaydı, erişim kayıtları), (3) sırları yenileyin, (4) etkilenenleri bilgilendirin.
Komutlar `server/` klasöründe çalışır; `5XXXXXXXXX` yerine gerçek numarayı yazın. **Yazma komutları (`update`, `delete`) geri alınmaz: önce aynı koşulla `select` çalıştırıp satırları görün.**
Rol ve oturum durumu her istekte veritabanından okunduğu için aşağıdaki değişiklikler API'yi yeniden başlatmadan HEMEN etkilidir.

**Önce bilin:** `Auth:Secret` değiştirmek oturumları KAPATMAZ (oturum anahtarları rastgeledir, sırdan türemez; aşağıda). Uygulamadan bir yöneticinin yetkisi de alınamaz (bilinçli sınır). İkisi için de yol veritabanıdır.

### Oturumları iptal etme

```
# TÜM kullanıcıların TÜM oturumlarını kapatır (herkes yeniden SMS koduyla girer). Geri alınmaz.
docker compose exec postgres psql -U servis servis_ilan -c "update auth_tokens set revoked_at = now() where revoked_at is null"

# Tek kullanıcının tüm oturumları (kullanıcının kendi yolu: uygulamada "tüm cihazlardan çık" = POST /api/auth/logout-all)
docker compose exec postgres psql -U servis servis_ilan -c "update auth_tokens set revoked_at = now() where revoked_at is null and user_id = (select id from users where phone = '5XXXXXXXXX' and status <> 'deleted')"
```

İptal edilen anahtar bir sonraki istekte 401 alır. Hesabı engellemek de kullanıcının anahtarlarını iptal eder (`PUT /api/admin/users/{id}/blocked`); engel kalkınca eski anahtarlar geri GELMEZ.

### Yönetici yetkisini geri alma

Yönetici düşüren bir uç yoktur. Numarayı `.env` içindeki `ADMIN_PHONE`'dan da çıkarmazsanız hesap bir sonraki girişte yeniden yönetici yapılır:

```
# Yetkilileri listele
docker compose exec postgres psql -U servis servis_ilan -c "select id, full_name, phone, staff_role, status, last_login_at from users where staff_role <> 'none' order by staff_role, full_name"

# Yöneticiyi (ya da moderatörü) normal hesaba çevir; ardından aynı kullanıcının oturumlarını da iptal edin (yukarıdaki ikinci komut)
docker compose exec postgres psql -U servis servis_ilan -c "update users set staff_role = 'none' where phone = '5XXXXXXXXX' and status <> 'deleted'"
```

Ardından `.env`'de `ADMIN_PHONE`'u düzeltin ve `docker compose up -d api` ile API'yi yeniden oluşturun.

### Yönetici hesabından şüphe

1. Yukarıdaki iki komutla ilgili oturumları iptal edin ve yetkiyi alın; bilinmeyen yetkili var mı diye listeye bakın.
2. Denetim kaydına bakın (kimlik ve eylem tutar; telefon, kod, anahtar tutmaz; `Retention:AuditLogDays` kadar saklanır). Yönetici araması yalnızca sorgu uzunluğu ve sonuç sayısıyla görünür; aranan metin yazılmaz:
   `docker compose exec postgres psql -U servis servis_ilan -c "select at, action, actor_id, target_type, target_id, detail from audit_logs where at > now() - interval '30 days' and (actor_id = 'YONETICI-KIMLIGI' or target_id = 'YONETICI-KIMLIGI') order by at desc limit 200"`
   Sorgu hesabın YAPTIĞI (`actor_id`) ve hesaba YAPILAN (`target_id`) kayıtları birlikte getirir; `or` parantez içinde kalmalı (parantezsiz yazılırsa tarih süzgeci bozulur). Bu gerekli: `admin.assigned` kaydında (`ADMIN_PHONE` numarasıyla girişte yetkinin verilmesi) `actor_id` BOŞTUR, hesap `target_id` olarak görünür; `user.staff_role_changed` kaydında `actor_id` yetkiyi VEREN yönetici, `target_id` yetkiyi ALAN hesaptır (şüpheli hesabın yetkisini kimin verdiğini bu sorguyla, o hesabın kimliğini yazarak bulursunuz); `admin.user_search` kaydının `target_id` değeri boştur.
   Dikkat edilecekler, yani kodun denetim kaydına yazdığı eylemlerin tamamı (yetki ve engel olayları öncelikli): `admin.assigned`, `user.staff_role_changed`, `user.blocked`, `user.unblocked`, `admin.user_search` (sayısı ve sıklığı), `listing.approve`, `listing.reject`, `listing.remove`, `report.dismiss`, `auth.logout_all`, `user.public_identity_changed`, `user.delete`.
3. Erişim kaydına bakın (kaynak IP): `docker compose exec caddy tail -n 200 /var/log/caddy/access.log` (arama parametreleri `REDACTED` yazılır).
4. Giriş, çıkış ve anahtar üretimi denetim kaydına YAZILMAZ (yalnızca `auth.logout_all` ve yetki olayları): kimin ne zaman girdiği sunucuda izlenemez, `users.last_login_at` yalnızca son girişi gösterir.
5. Sunucuya ya da `.env`'e erişim şüphesi varsa aşağıdaki sırları da yenileyin ve tüm oturumları iptal edin.
6. Kişisel veri (telefon) sızmış olabilirse KVKK ihlal bildirimi yükümlülüğü doğabilir (Kurul kararındaki süre için avukatla netleştirin); etkilenen kullanıcıların sayısını yukarıdaki aramalar ve erişim kaydından belirleyin.

### `Auth:Secret` (`AUTH_SECRET`) yenileme

Üretmek için `openssl rand -hex 32`. `.env`'de değiştirip `docker compose up -d api`.

- **Oturumları KAPATMAZ:** oturum anahtarları rastgele ve opaktır, veritabanında yalnızca SHA-256 özeti durur; sırra bağlı değildir. Oturumları kapatmak için yukarıdaki SQL'i çalıştırın.
- **Sıfırlanan:** bekleyen OTP kodları geçersiz olur (kullanıcı yeni kod ister); telefon ve kullanıcı özetleri (HMAC) değiştiği için SMS sayaçları, kota öznesi (günlük ilan/şikâyet/yükleme/telefon açma hakları) fiilen sıfırlanır: yenilemeyi trafik düşükken yapın, ilk saatlerde SMS ve kota sınırları gevşek davranır.
- Sır sızıntısının tek başına telefon özetlerini çözmeye yetmediğini unutmayın: telefonlar veritabanında zaten düz metindir (`users.phone`); asıl risk veritabanına erişimdir.

### Verimor parolası ya da `ADMIN_PHONE` değişimi

**Verimor API şifresi** (sızdıysa ya da çalışan ayrıldıysa):
1. Verimor panelinde (OİM > SMS Hizmeti > SMS Ayarlarım) yeni API şifresi oluşturun; eski şifreyi geçersiz kılın. Aynı yerde izinli IP listesinin yalnızca sunucunuzu içerdiğini doğrulayın ve son gönderimlere bakın (beklenmedik SMS harcaması).
2. `.env` içinde `VERIMOR_PASSWORD='...'` (tek tırnak) değerini güncelleyin, `docker compose up -d api`.
3. Yeni şifre yürürlüğe girene kadar SMS gönderimi 503 `sms_unavailable` verir (kimse giriş kodu alamaz, açık oturumlar etkilenmez). Yönetici hesabıyla bir giriş deneyin; `GET /api/admin/sms-usage` içinde `FailedLastHour` artmamalı.

**`ADMIN_PHONE`** (yönetici numarası değişiyorsa):
1. Yeni numaranın SİZDE olduğundan ve doğru yazıldığından emin olun: geçerli ama yanlış bir numara yazarsanız onun gerçek sahibi kayıt olunca yönetici olur. Eski numara başkasına devredilecekse önce aşağıdaki 4. adımı yapın.
2. `.env`'de `ADMIN_PHONE`'u değiştirin, `docker compose up -d api`.
3. Yeni numarayla uygulamadan giriş yapın: hesap yönetici olur (`admin.assigned` denetim kaydı). Yönetici ekranının açıldığını doğrulayın.
4. Eski yöneticinin yetkisi kendiliğinden gitmez: "Yönetici yetkisini geri alma" komutunu eski numarayla çalıştırın ve o hesabın oturumlarını iptal edin.

### Engelli kullanıcının verisini silme (KVKK silme talebi)

Engelli bir kullanıcı oturum açamaz ve silme ucunu çağıramaz; yönetici de onun adına silemez. Uygulaması yüklüyse ve kendisi silmek isterse yönetici ekranından engeli kaldırabilirsiniz; bunu şart koşmayın.
Diğer durumlarda uygulamanın silme adımlarının aynısını veritabanında tek işlemle uygulayın. Önce hesabın kimliğini ve durumunu görün; komut bloğu `blocked` olmayan ya da bulunmayan hesapta hata verip hiçbir şey değiştirmez:

```
docker compose exec -T postgres psql -U servis servis_ilan -v ON_ERROR_STOP=1 <<'SQL'
\set telefon '5XXXXXXXXX'
BEGIN;
SELECT id AS uid FROM users WHERE phone = :'telefon' AND status = 'blocked' \gset
DELETE FROM listings WHERE owner_id = :'uid';
DELETE FROM favorites WHERE user_id = :'uid';
DELETE FROM user_blocks WHERE blocker_id = :'uid' OR blocked_id = :'uid';
DELETE FROM notifications WHERE user_id = :'uid';
DELETE FROM saved_searches WHERE user_id = :'uid';
DELETE FROM auth_tokens WHERE user_id = :'uid';
DELETE FROM otp_challenges WHERE phone = :'telefon';
UPDATE listing_reports SET reporter_id = NULL WHERE reporter_id = :'uid';
UPDATE listings SET reviewed_by_name = NULL WHERE reviewed_by_id = :'uid';
DELETE FROM uploaded_files WHERE owner_id = :'uid';
DELETE FROM companies WHERE user_id = :'uid';
DELETE FROM vehicles WHERE user_id = :'uid';
DELETE FROM driver_profiles WHERE user_id = :'uid';
DELETE FROM hostess_profiles WHERE user_id = :'uid';
UPDATE users SET phone = '', full_name = '', province = '', district = '', photo_url = NULL, staff_role = 'none',
  status = 'deleted', deleted_at = now(), last_login_at = NULL, privacy_consent_at = NULL WHERE id = :'uid';
COMMIT;
SQL
```

Diskteki görseller (`uploaded_files` kayıtları silindiği için kayıtsız kalır) en geç `Uploads:UnattachedMaxAgeHours` (2 saat) içinde dosya temizliğiyle silinir. Denetim kayıtlarında yalnızca kimlik kalır; yedeklerdeki kopya en geç yaklaşık 32 günde silinir ("Yedekleme").
Bu komutu yazılı bir talebe dayandırın ve işlemi kayıt altına alın (kim, ne zaman, hangi talep).

## Yayın öncesi (sunucu ve depo)

Canlıya (gerçek kullanıcıya) çıkmadan önce işaretleyin. Kökteki `README.md` "Yayın öncesi yapılacaklar" listesi ürün ve mağaza maddelerini, bu liste sunucu, güvenlik ve depo maddelerini içerir.

- [ ] **Güvenlik bildirim adresi (yer tutucu):** [`SECURITY.md`](../SECURITY.md) içindeki `guvenlik@example.com` bir YER TUTUCUDUR (destek e-postasındaki `destek@example.com` gibi): bu adreste posta kutusu yoktur, yazılanlar kimseye ulaşmaz. Alan adında kutu açılınca (ör. `guvenlik@serviscilerburada.com`) ya da GitHub "Private vulnerability reporting" (aşağıda) açılınca `SECURITY.md`'yi güncelleyin; çalışmayan bir adresi yayında bırakmayın.
- [ ] **Sunucu sertleştirme** ("OVH VPS kurulumu", 3. adım): parola ve root girişi kapalı, `ufw limit 22/tcp`, fail2ban, otomatik güvenlik güncellemeleri; dışarıdan `nmap` ile yalnızca 22/80/443 doğrulandı.
- [ ] **Yedek:** cron kuruldu, ilk yedek elle alındı, geri yükleme bir test sunucusunda denendi, yedek VPS dışına **şifreli** kopyalanıyor (önce bilgi sayfalarındaki yedek süresini güncelleyin), günlük döndürme ve ölü adam izleme kuruldu ("Yedekleme").
- [ ] **Güncelleme düzeni:** ayda bir yama günü (imajlar + `apt upgrade`) takvime yazıldı ("Güncelleme, geri alma ve günlükler"); sunucuya yalnızca gözden geçirdiğiniz commit alınıyor (`git fetch` + `git diff` + `--ff-only`). İsterseniz sürümleri imzalı etiketle işaretleyip (`git tag -s`) sunucuda `git verify-tag` ile doğrulayın.
- [ ] **GitHub depo ayarları** (aşağıdaki kontrol listesi).

### GitHub depo ayarları kontrol listesi

Depo herkese açıktır; aşağıdaki özelliklerin hepsi açık depoda ücretsizdir. Komutlar `gh` ile ve belgelenmiş GitHub API uç noktalarıyla yazıldı ama **çalıştırılmadı**; değişiklik yapan komutları (`-X PUT/PATCH/POST`) yapıştırmadan önce okuyun ve `gh auth status` ile doğru hesapta olduğunuzu görün. `gh` jetonunuzda `repo` (ve iş akışı işleri için `workflow`) kapsamı gerekir.

```
DEPO=onurercan88/servis-ilan

# Şu anki durum (salt okunur)
gh api repos/$DEPO --jq '.security_and_analysis'
gh api repos/$DEPO/private-vulnerability-reporting
```

1. **Secret scanning + push protection.** Yanlışlıkla commit edilen anahtar ve parolalar push anında engellenir (`.gitignore` yalnızca ilk savunmadır):
   ```
   gh api -X PATCH repos/$DEPO --input - <<'EOF'
   {"security_and_analysis": {
     "secret_scanning": {"status": "enabled"},
     "secret_scanning_push_protection": {"status": "enabled"}}}
   EOF
   ```
   Aynı gövdeye `secret_scanning_non_provider_patterns` ve `secret_scanning_validity_checks` alanları da (`{"status": "enabled"}`) eklenebilir; Apple `.p8` ve Android `.jks` gibi sağlayıcı kalıbı olmayan sırları yakalamaya yardım eder. Hesap ayarında da "Push protection for yourself" açık olsun (github.com/settings/security_analysis).
2. **Private vulnerability reporting** (`SECURITY.md`'deki ilk yol): `gh api -X PUT repos/$DEPO/private-vulnerability-reporting`.
3. **Ana dal koruması (ruleset):** `main` silinemez ve geçmişi `force-push` ile yeniden yazılamaz:
   ```
   gh api -X POST repos/$DEPO/rulesets --input - <<'EOF'
   {"name": "main-koruma", "target": "branch", "enforcement": "active",
    "conditions": {"ref_name": {"include": ["~DEFAULT_BRANCH"], "exclude": []}},
    "rules": [{"type": "deletion"}, {"type": "non_fast_forward"}]}
   EOF
   ```
   "Pull request zorunlu" kuralı (`pull_request`) tek geliştiricinin doğrudan `main`'e gönderme akışını durdurur; eklerseniz kendi rolünüzü kural için "bypass" listesine koyun. Bu kural, hesabı ele geçiren bir yöneticiye karşı tek başına yetmez (ruleset'i kapatabilir): asıl savunma 5. madde.
4. **Dependabot uyarıları ve güvenlik güncellemeleri** (yalnızca bilinen bir açık çıkınca PR açar):
   ```
   gh api -X PUT repos/$DEPO/vulnerability-alerts
   gh api -X PUT repos/$DEPO/automated-security-fixes
   ```
   **Sürüm güncellemesi için `.github/dependabot.yml` bilerek EKLENMEDİ:** her Dependabot PR'ı `android.yml` ve `ios.yml`'i tetikler (macOS runner). Depo herkese açıkken bu ücretsizdir; depo özel yapılırsa macOS dakikaları pahalıdır ve haftalık PR'lar faturayı hızla şişirir. Eklemek isterseniz seyrek ve sınırlı başlayın (örnek, dosya olarak EKLENMEDİ):
   ```
   version: 2
   updates:
     - package-ecosystem: github-actions
       directory: /
       schedule: { interval: monthly }
       open-pull-requests-limit: 2
     - package-ecosystem: nuget
       directory: /server
       schedule: { interval: monthly }
       open-pull-requests-limit: 2
   ```
   (Flutter için `pub`, imajlar için `docker` ekosistemleri de vardır.)
5. **2FA:** hesabınızda passkey ya da donanım güvenlik anahtarıyla iki adımlı doğrulama açık olmalı (github.com/settings/security); kurtarma kodlarını çevrimdışı saklayın. Bu ayar API'den okunamaz, elle doğrulanır. Hesabınızın ele geçirilmesi, imzalama sırlarının ve sunucu dağıtımının ele geçirilmesi demektir: en önemli madde budur.
6. **Yayın sırlarını Environment'a taşımak (onay gerekli).** Sırlar (`ANDROID_KEYSTORE_*`, `ASC_*`, `APPLE_TEAM_ID`) şu an depo düzeyindedir; yazma yetkisi olan her iş akışı dosyası bunlara erişebilir. Bir `release` ortamı tanımlayıp yalnızca `main` dalına ve sizin onayınıza bağlayabilirsiniz:
   ```
   gh api user --jq .id                       # KULLANICI_KIMLIGI olarak aşağıya yazın
   gh api -X PUT repos/$DEPO/environments/release --input - <<'EOF'
   {"reviewers": [{"type": "User", "id": KULLANICI_KIMLIGI}],
    "deployment_branch_policy": {"protected_branches": false, "custom_branch_policies": true}}
   EOF
   gh api -X POST repos/$DEPO/environments/release/deployment-branch-policies -f name=main -f type=branch
   gh secret set ANDROID_KEYSTORE_PASSWORD --env release --repo $DEPO     # her sır için tekrarlayın (değeri sorar)
   gh secret delete ANDROID_KEYSTORE_PASSWORD --repo $DEPO                # depo düzeyindekini silin
   ```
   **Bu adım iş akışlarını da değiştirmeyi gerektirir ve bu yüzden yapılmadı:** işlerin `environment: release` kullanması gerekir; ama `play.yml` ve `testflight.yml` kendi dosyaları değişince `pull_request` ile de çalışıyor ve PR dalı `main` kuralıyla eşleşmediği için ortam onayında takılır. Ya PR tetikleyicisini kaldırın ya da sırlı adımları ayrı bir işe taşıyın. Her yayında onay isteyeceği için akışı yavaşlatır; kararı sizin.
7. **Fork PR onayı** (yabancı katkıcıların iş akışları sizin onayınızı bekler): `gh api -X PUT repos/$DEPO/actions/permissions/fork-pr-contributor-approval -f approval_policy=all_external_contributors`.

Doğrulama: ilk komut bloğundaki salt okunur sorguları yeniden çalıştırın (`security_and_analysis` altında `secret_scanning` ve `secret_scanning_push_protection` `enabled` görünmeli) ve `gh api repos/$DEPO/rulesets --jq '.[].name'` ile kuralı görün.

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
9. **Yönetici araması maskeyi yalnızca çıktıda uygular (kalıntı risk).** Telefon parçası araması numaranın tamamı üzerinde çalışır; sonuç satırlarında numara maskeli ama hangi hesapların sorguya uyduğu görünür. Ele geçirilmiş bir yönetici hesabı bundan numara parçaları hakkında bilgi çıkarabilir. Bilinçli kabul edildi: ürün parça aramasını kullanıyor; kod değiştirilmedi. Azaltıcılar: arama saatte 300 ile sınırlı, her gerçek arama denetim kaydı bırakır (`admin.user_search`), sonuç en çok 20 satır, maskesiz telefon yalnızca tam 10 haneli sorguda döner. Kesin çözüm parça aramasını kaldırıp yalnızca tam numara ve ad aramak olur (ürün kararı).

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
