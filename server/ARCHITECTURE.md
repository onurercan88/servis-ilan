# Sunucu mimarisi (server/)

.NET 10, ASP.NET Core Web API (controller), EF Core 10 + Npgsql, PostgreSQL 17. Sözleşme kaynağı: kökteki
`README.md` ve Dart kodu (çelişirse Dart kodu geçerlidir). Mobil uygulama (`lib/`, `test/`) bu klasörün işi değildir.

## Klasörler

```
ServisIlan.Api/
  Program.cs                 İnce: modülleri ekler, ara katmanı kurar. Sonu "public partial class Program;"
  Domain/                    Enums.cs (README ile birebir camelCase), Entities.*.cs, DomainExtensions
  Data/                      AppDbContext, Configurations/*, Migrations/, EnumConversions
  Infrastructure/
    Json/ Errors/ Auth/ Sms/ RateLimiting/ Abuse/ Http/ Options/ Text/ Maintenance/ Audit/
    ServiceCollectionExtensions.cs   AddServisIlanInfrastructure + Kestrel sınırları
    WebApplicationExtensions.cs      açılış doğrulaması, ara katman SIRASI, uç noktalar
  Features/Auth | Listings | Moderation     her biri <Ad>Module.cs ("Add<Ad>Feature") + controller + servis
  Features/Demo              yalnızca geliştirme: Seed:Demo=true ile mock_seed.dart verisini yükler (controller yok)
ServisIlan.Api.Tests/        xunit; ApiFactory, TestData, ProbeController (yalnızca testte)
Dockerfile, docker-compose.yml, Caddyfile, .env.example   dağıtım (README.md "Docker ile dağıtım" ve "OVH VPS kurulumu")
```

## Yeni uç nokta eklemek

1. `Features/<Ad>/` altına `[ApiController] [Route("api/...")]` controller. Controller ince: bağlama, `ICurrentUser`, servis çağrısı.
   İş kuralı serviste; beklenen hata `throw ApiException.Validation/NotFound/Conflict/Forbidden/RateLimited(...)` (Türkçe mesaj).
2. İstek/yanıt DTO'ları C# `record`; doğrulama öznitelikleri **kurucu parametresine** (`[Required] string Name`), `[property:]` kullanmayın (500 verir).
3. Servisleri `<Ad>Module.cs` içine kaydedin; `Program.cs` zaten çağırıyor.
4. Varsayılan güvenli: oturumsuz uç için `[AllowAnonymous]` yazılmalı; rol için `[Authorize(Policy = AuthPolicies.Staff|Admin)]`.
5. Hız sınırı: POST/PUT/PATCH/DELETE uçlarına "writes" politikası otomatik eklenir. Özel politika için `[EnableRateLimiting(RateLimitPolicies.X)]`.
6. Liste uçları sonucu `Paging.Clamp(limit)` ile sınırlar (varsayılan 50, en çok 200).
7. Veritabanı değişikliği: `dotnet dotnet-ef migrations add <Ad> --project ServisIlan.Api --startup-project ServisIlan.Api --output-dir Data/Migrations`
   (server/ içinden; önce `dotnet tool restore`). Modelle migration ayrışırsa `DatabaseModelTests` kırılır.

## Sözleşme kuralları

- **Hata:** her hata `{ "code", "message" }`; mesaj Türkçe ve iç ayrıntı içermez. Kodlar: `ErrorCodes`. 500 genel mesaj döner, ayrıntı yalnızca günlükte.
  Eşleşmeyen rota 404, yanlış yöntem 405, büyük gövde 413, yanlış içerik türü 415, sınır 429 (+`Retry-After`) bu biçimdedir.
  İstemcinin gönderdiği değerin veritabanında patlaması (PostgreSQL 22021/22001/22P05) 500 değil 400 `validation_error`'dır; yığınsız tek Warning yazılır.
  Hata günlüğü istek başına tek kayıttır: EF Core'un aynı hata için yazdığı komut/sorgu kayıtları Debug'a indirilmiştir (`AddDatabase`); 5xx yığınıyla kalır.
- **JSON:** camelCase, `null` açıkça yazılır, enum yalnızca camelCase metin (sayı/PascalCase reddedilir), `DateTimeOffset` UTC `...Z`,
  `DateOnly` `yyyy-MM-dd`, `TimeOnly` `HH:mm`. jsonb'ye yazarken `JsonDefaults.Options` kullanın. Derinlik sınırı 16.
  Gövde yalnızca UTF-8 okunur (başka `charset` 415). U+0000 (NUL) JSON metinlerinde, adreste ve sorguda 400'dür (PostgreSQL NUL'ü kabul etmez).
  Kullanıcı metni sütun uzunluğuyla NFC normalleştirmeden SONRA karşılaştırılır; jsonb'ye giden süzgeç/ölçüt metni serileştirildikten sonra 4000 karakteri aşamaz.
- **Kimlik:** opak Bearer anahtar (43 karakter), veritabanında yalnızca SHA-256 özeti. Rol/yetki **her istekte veritabanından** okunur;
  engellenen/silinen kullanıcı anında 401. İstemciden gelen rol alanı hiçbir yerde kullanılmaz. Süre 90 gün, kayan (günde en çok bir yazım), oluşturulduktan en çok 365 gün (`Auth:TokenMaxAgeDays`).
- **Telefon:** `PhoneNumber.Normalize` (10 hane, 5XXXXXXXXX). Herkese açık metinler `PhoneTextGuard.ContainsPhone` ile denetlenir: görünmez/dolgu karakterleri, harfle, boşlukla ya da noktalamayla (`. - / , _ +`) bölünmüş hane grupları
  (noktalama ayraçlı gruplarda numara `0`/`90` ile başlamalı: kapasite listesi `5+1 8+1 14+1` ve saat dizileri numara sayılmaz), rakam sözcükleri (TR/EN, karışık), benzer harfler (l, O, З), tek fazladan bitişik hane ve ters grup sırası da yakalanır;
  yanlış pozitif sınırı testlerle korunur (saatler, sıkışık saat `0530 0830`, binlik sayılar, kapasite, "2 araç, 14 koltuk, 120.000 km"; sabit tohumlu 5.000 üretilmiş ilanda ret 0).
  **Sunucu tek yetkilidir:** istemcideki `validateNoPhone` yalnızca bu kalıpların dar bir alt kümesiyle ön denetimdir ve bilerek aynalanmaz; sunucunun 400 iletisi istemcide gösterilir.
  Birden çok alana bölünmüş numara için `ContainsPhoneAcross(başlık, güzergâh notu, açıklama)` ve (ad, firma adı) kullanılır; yalnızca alan sınırında YAN YANA duran rakamları birleştirir (bir alanın sonundaki rakamlar + sonraki alanın başındakiler; araya sözcük giren ya da rakam öbeğinin ortasından bölünen numara yakalanmaz).
  Sözcük atlayan birleştirme bırakıldı: meşru ilanların %11-17'sini ("5 gün" + "07:30, 17:45. 2 araç") reddediyordu; ilan metni zaten insan onayından geçer. Bilinen açıklar `PhoneTextGuardEvasionTests.Known_gaps_are_documented` ve `Known_cross_field_gaps_are_documented` içinde belgelidir.
  Ad, firma adı ve ilan metinleri ayrıca `ContactChannelGuard` ile denetlenir (e-posta, `@kullanıcı`, bağlantı, bilinen mesajlaşma/kısaltma alan adları); yalnızca şikâyet notu bağlantı taşıyabilir (kanıt), telefon orada da yasaktır.
  SMS günlüğünde ve sayaçlarda düz telefon yoktur (`SecretHasher.PhoneHash`, HMAC).
- **Zaman:** yalnızca `TimeProvider` (testte `TestClock`). `DateTime.UtcNow` kullanmayın.
- **Denetim:** `db.Audit(clock, actorId, "listing.approve", "listing", id, detay)`: aynı `SaveChanges` ile yazılır, sır koymayın.
- **Sahip bilgisi:** ad/firma/görsel değişince `ListingOwnerSync.RefreshAsync(db, userId)` çağrılır. Onaylı ilanı olan hesapta bu değişiklik `user.public_identity_changed` denetim kaydı bırakır (alan adları ve onaylı ilan sayısı; ad, firma adı ve dosya adresi yazılmaz). İlanların yeniden moderasyona düşmesi ürün kararı bekliyor.

## Kötüye kullanım ve maliyet koruması (sayılar öneridir; `Abuse:*` ile ayarlanır, PostgreSQL'de tutulur, yeniden başlatmada sıfırlanmaz)

| Koruma | Varsayılan | Nerede |
|---|---|---|
| Aynı telefona SMS bekleme (geri çekilmeli) | 60 sn, her ek gönderimde x2, en çok 900 sn (1 saatlik pencere) | `IUsageLimiter` |
| Aynı telefona SMS | 3/5 dk (geri çekilmeyle pratikte erişilemez; `ResendBackoffFactor=1` ile sınanır), 5/saat, 10/gün; **aynı ağdan aynı telefona 5/gün** (tek ağ başkasının günlük hakkını bitiremesin) | `IUsageLimiter` |
| Aynı ağdan SMS (IPv4 /32, IPv6 /64) | 10/saat, 30/gün; aşılınca ağ 60 dk engellenir (`abuse_blocks`, düz 429, ayrıntı sızdırmaz) | `IUsageLimiter`, `AbuseBlocker` |
| Aynı ağdan **farklı** telefon (numara tarama) | 5/saat, 10/gün (aşılınca aynı ağ engeli) | `IUsageLimiter` |
| Tüm uygulama (maliyet tavanı) | `Sms:HourlyLimit` 300/saat, `Sms:DailyLimit` 2000/gün; aşılınca **503 `sms_unavailable`** + `Retry-After` (pencerenin bir hak açacağı süre) + Warning günlüğü, pencere kayınca kendiliğinden açılır | `IUsageLimiter` |
| Tüm uygulama (devre kesici) | son 60 dk içinde en az 50 OTP isteği ve başarı oranı < %10 ise yeni numaralara gönderim durur (sabit kodlu hesaplar sayılmaz) | `SmsRuntime` |
| Kod doğrulama | ağ başına kod başına 5 deneme, kod toplam 15; (telefon, ağ) 1 saatte 10 yanlış **gerçek tahmin** -> yalnızca o ağ 1 saat kilitli; tüm ağlardan 30 yanlış -> telefon her ağa 1 saat kilitli (kilit yeni OTP isteğini de 429 yapar); IP başına 20/dk. Canlı kod yokken ya da altı hane olmayan girişte hiçbir sayaç işlemez | `OtpService`, `OtpVerify` |
| Kotalar (IQuotaCounter, UTC günü; açık işlem içinde `db` alan aşırı yükler, işlemle birlikte geri alınır) | ilan 10, şikâyet 20, telefon açma 200, yükleme/kullanıcı 40, oturumsuz yükleme/ağ 20, yükleme/ağ 50 dosya + 100 MB, kullanıcı toplamı 50 MB, kayıt/ağ 10, kod doğrulama/(telefon, ağ) 30 saatte. Kullanıcıya özgü kotaların öznesi telefonun anahtarlı özetidir (`UserQuotaSubject`): hesabı silip yeniden açmak sınırı sıfırlamaz | ilgili özellik (`FileUploadService`, `AuthService`) |
| Sunucu çapında yükleme kapıları | oturumsuz bekleyen dosyalar toplam 1 GB; yükleme diskinde boş alan 1 GB altındaysa hiçbir yükleme kabul edilmez (503 `service_unavailable`) | `FileUploadService` |
| HTTP: IP başına genel | 300/dk | `EarlyRateLimitMiddleware` (kimlikten önce) |
| HTTP: otp isteği IP | 30/saat (telefon başına bellek sayacı YOKTUR: SMS göndermeyen istekler başkasının numarasını tüketebilirdi; telefon sınırları `ISmsDispatcher`dadır) | `[EnableRateLimiting(OtpRequest)]` |
| HTTP: kod doğrulama IP, telefon açma/kullanıcı, yükleme IP, yazma/kullanıcı | 20/dk · 10/dk 60/saat · 10/dk · 60/dk | adlandırılmış politikalar |
| HTTP: herkese açık okuma (ilan listesi/detayı, arama, firma) IP başına | 120/dk (`Browse`; tarama/scraping) | `[EnableRateLimiting(Browse)]` |
| HTTP: yüklenen görselleri sunma (`/uploads/{ad}`) IP başına | 600/dk (`Media`, bilerek gevşek; genel 300/dk'ya sayılmaz, geçersiz ad 404'ü de yazılır). Kimlik başlığı okunmaz (`IgnoreBearer`) | `[EnableRateLimiting(Media)]`, `EarlyRateLimitMiddleware` |
| OTP sınır denetimi eşzamanlılığı | denetim tek genel advisory kilitte sıralanır; kilidi bekleyen istek havuzdan bağlantı tutar. Aynı anda en çok 8 denetim bağlantı alır, fazlası bağlantısız kuyrukta bekler; dolunca 503 `sms_unavailable` + `Retry-After` (`sms.global.busy`, SMS günlüğüne yazılmaz) | `UsageLimiter`, `ConcurrencyGate` |
| Veritabanı bağlantı havuzu | en çok 40 bağlantı (`Database:MaxPoolSize`); havuz tükenmesi ve sunucu bağlantı sınırı 503 + `Retry-After` (5 sn) verir; veritabanının geri aldığı kilitlenme (40P01) ve serileştirme hatası (40001) ayrı dalda 503 + `Retry-After` (1 sn) ve yığınsız Warning ("Veritabanı çakışması (yeniden denenebilir)") olur. Açık işlem (transaction) içinde kota sayacı İKİNCİ bağlantı açmaz: isteğin kendi bağlamını kullanır | `DatabaseOptions`, `QuotaCounter`, `ExceptionHandlingMiddleware` |
| Telefon açma (iş kuralı): **farklı** ilan sayısı | kullanıcı 10/dk, 60/saat, 200/gün; ağ (IP) 20/dk, 120/saat; aynı ilanı yeniden açmak sayılmaz | `ContactRevealGuard` |
| Aynı anda açık ilan | kullanıcı başına 20 (onay bekleyen + yayındaki); aşılınca 409 `limit_reached` | `ListingService` |
| İlan düzenleme / kopya içerik | günde 30 düzenleme (yalnızca gerçek değişiklik); aynı tür+başlık+açıklama+güzergâh notu+bölge 24 saat içinde 409 `duplicate_listing` (anahtarı değiştirmeyen düzenleme denetlenmez; metinler büyük/küçük harf, Türkçe harf, noktalama, emoji, boşluk ve başlık sonuna eklenen TEK kısa sayaca (en çok 3 hane: "Hat 1" = "Hat 2") karşı sağlamdır; kapasite `16+1`, saat `06:30`, ücret `45.000` gibi iki parçalı belirteçler sayaç sayılmaz: `ListingContent.DuplicateText`) | `ListingService` |
| Listenin başına dönme | yeniden yayınlama ilanı günde en çok 1 kez başa alır (`BumpsPerListingPerDay`) | `ListingService` |
| Favori, arama | favori 500/kullanıcı (409 `limit_reached`); `q` <= 100 karakter ve `district` <= 50 (aşılırsa 400); arama sonucu <= 200 ve liste `limit` <= 100 (üstü sessizce kırpılır) | `FavoritesService`, `ListingSearchService` |
| Gövde | JSON 1 MB, yükleme 5 MB + 64 KB; JSON derinliği 16 | `RequestSizeLimitMiddleware`, Kestrel |
| Zaman aşımı | istek 30 sn, yükleme 60 sn, başlık 10 sn, en düşük hız 240 B/sn, DB komutu 5 sn | Kestrel, `RequestTimeouts`, EF |
| Saklama | SmsSendLog 7 gün, OTP 1 gün, anahtar 30 gün, süresi dolan ağ engeli ve kota sayacı; denetim kaydı `Retention:AuditLogDays` (365); silinmiş şikâyetçinin şikâyet notu `Retention:ReportNoteDays` (90) sonra boşaltılır; silinmiş hesapların kalıntı satırları ve dosyaları (dilimli silme, 200 satır/dilim; engel, şikâyetçi kimliği ve kullanıcı satırındaki kişisel alanlar dahil; her adım hata yalıtımlı, kişisel veri adımları önce) | `DataRetentionService` (saatlik), `DataRetentionJob` |
| Bağlanmamış dosya | 2 saat sonra diskten ve `uploaded_files` tablosundan silinir | `UnattachedFileCleanup` (30 dk) |

Kurallar: **OTP SMS'inin tek yolu `ISmsDispatcher`** (sınır, gönderim, günlük). `ISmsSender` doğrudan çağrılmaz; sınıra takılan istek sağlayıcıya ulaşmaz.
Sayım yalnızca harcanan kayıtlara bakar (Queued/Sent/Failed); `Blocked` kayıtlar tutulur ama sayılmaz. `Suppressed` (sınırı geçti ama SMS gitmedi: engelli kullanıcı / `Sms:BlockedPhones`) telefon ve ağ sayaçlarına girer, global harcamaya ve devre kesici oranına girmez. Sayaçlar `pg_advisory_xact_lock` altında
(global + ağ + telefon anahtarı, sabit sırayla) yazılır: eşzamanlı 20 istek sınırı aşamaz (test: `UsageLimiterTests`).
İstemci ağı yalnızca güvenilen vekilden (`Proxy:KnownProxies/KnownNetworks`, boşsa loopback + 172.16.0.0/12) gelen `X-Forwarded-For` ile belirlenir.
Uç kuralları: `/api/auth/otp` -> `OtpRequest` (IP) + `ISmsDispatcher`; login/register -> `OtpVerify` + `otp.verify` kotası; dosya -> `[UploadEndpoint]`
+ `[RequestTimeout("upload")]` + `Upload`; telefon açma -> `Contact` + günlük kota.

### Kimlik özelliğinin kuralları (Features/Auth)

- **Yanıt sızdırmaz:** `POST /api/auth/otp` her numara için 204 (ya da aynı 429/503) verir; kayıtlı, engelli, kara listede ya da yeni numara ayırt edilmez.
  Engelli kullanıcı ve `Sms:BlockedPhones` numaraları aynı sınırlardan geçer ama SMS gitmez (`ISmsDispatcher.SimulateOtpAsync`, kayıt `Suppressed`);
  süre, son gönderim sürelerinin üstel ortalamasıyla (`SmsRuntime.TypicalSendDuration`) yaklaşıklanır, birebir ölçülmedi.
- **Sayaç hakkı sağlayıcı çağrısından ÖNCE ayrılır** ve sağlayıcı hatası iade edilmez (saldırgan hata tetikleyip sınırı atlayamaz).
  Challenge, hak alındıktan sonra ama SMS'ten ÖNCE yazılır (`ISmsDispatcher.SendOtpAsync(..., beforeSend)`): kayıt başarısızsa (veritabanı doygun) SMS hiç gitmez ve günlük satırı `blocked`/`before_send_failed` olur (hiçbir sayaca girmez; sağlayıcı hatası ise `failed` olur ve sayılır);
  SMS başarısızsa yazılan challenge silinir, önceki geçerli kod yeniden en yeni olur. Sınıra takılan istek hak alamadığından hiçbir şey yazmaz: kurbanın geçerli kodunu geçersiz kılamaz.
  Eski kodların kapatılması SMS gittikten sonra yapılır ve başarısız olursa yalnızca günlüğe düşer (doğrulama zaten EN YENİ kodu seçer); gönderim süresince (en çok sağlayıcı zaman aşımı) yeni kod en yeni sayılır.
  Hak alındıktan sonra kayıt, gönderim ve sonuç yazımı isteğin iptaline bağlanmaz (bağlantısı kopan kullanıcıya giden kod geçerli kalır); sonuç yazımı (`Sent`/`Failed`) başarısız olursa yalnızca günlüğe düşer, satır `queued` kalır ve sayaçlara yine girer. SMS gitmeyen (engelli) numarada
  hiçbir kodla eşleşmeyen bir challenge yazılır: deneme ve kilit davranışı diğer numaralardan ayırt edilemez.
- **Doğrulama:** kod HMAC özetiyle tutulur, sabit zamanlı karşılaştırılır, kullanılan kod tekrar kullanılamaz. `not_found` (giriş) ve `phone_taken` (kayıt)
  yalnızca kod DOĞRULANDIKTAN sonra döner; giriş `not_found` ve kayıt `phone_taken` kodu tüketmez (aynı kod, geçerlilik ve hak süresi içinde diğer işlemde kullanılabilir; canlı denendi).
- **Kilit sayacı yalnızca canlı kodu sayar (`OtpService.VerifyAsync` sırası):** kilit denetimi (telefon ve telefon+ağ) → telefonun son kodunu oku → kod yok / kullanılmış / süresi dolmuş / toplam
  hakkı (15) bitmiş ya da altı hane değilse `InvalidCode()` (hiçbir sayaca DOKUNMADAN) → bu ağın bu koddaki hakkı (`otp.try`, 5) → `otp.verify` kotası (429) → kodun toplam hakkından atomik ayırma →
  yalnızca hak gerçekten ayrıldıysa `RegisterFailureAsync` (ağ kilidi 10, telefon kilidi 30). Aksi halde kimse SMS harcamadan, yalnızca yanlış kod göndererek başka birinin numarasını kilitleyip
  sahibinin kod istemesini engelleyebilirdi (`OtpVerifyWithoutChallengeTests`, `OtpVerifyLimitTests`).
- **Kayıt:** kullanıcı + profil tek işlemde; istemcinin `staffRole` alanı yok sayılır; yönetici yalnızca `Admin:Phones` ile (denetim kaydıyla).
  İl/ilçe sunucuda gömülüdür (`TurkeyLocations`, 81 il / 973 ilçe; `TurkeyLocationsTests` Dart dosyasıyla karşılaştırır). Ad alanlarında telefon yasak.
- **Hesap silme (KVKK):** ilan, favori, bildirim, arama alarmı, anahtar ve dosyalar silinir; kullanıcı satırı anonimleştirilir (telefon serbest kalır), denetim kaydı kişisel veri içermez.
  Silme, yazan kodla AYNI kullanıcı kilitlerini (`UserWriteLocks`: `listing.write`, `favorite.write`, `savedsearch.write`, `block.write`) işlemin en başında, SABİT sırayla alır ve etkin kullanıcıyı kilidin İÇİNDE okur (çift silme: ikincisi 401, tek denetim kaydı).
  Kilit kuralı: sayım+ekleme yapan her yazma kendi kilidini alır ve kilidin içinde hesabın hâlâ etkin olduğunu doğrular (`UserWriteLocks.AcquireForActiveUserAsync`; ilan oluşturmada ve profil güncellemede kullanıcı kilitten SONRA okunur); bir istek bu dört kilitten en çok birini tutar, hesap silme dördünü birden alan TEK koddur ve hiçbir kilit/satır kilidinden önce alır (döngü olmaz). Yeni bir kullanıcı-başı yazma kilidi eklenirse `UserWriteLocks.DeleteOrder`a da eklenmelidir.
  Hangi yol hangi kilidi alır: ilan oluşturma/düzenleme/yenileme, profil güncelleme (`AccountService.UpdateAsync`) ve şikâyet gönderme `listing.write`; favori `favorite.write`; kayıtlı arama `savedsearch.write`; engelleme yalnızca ENGELLEYENİN `block.write` kilidi. Profil güncelleme ilanlardaki ad/görseli (`ListingOwnerSync`) aynı işlemde yeniler: `listing.write` ile ilan oluşturmayla sıralanır (yeni ilan güncel adla yazılır) ve ilan satır kilitlerini silmeyle ters sırada almaz (40P01 olmaz). Şikâyet, kullanıcı kilidinden SONRA yalnızca (kullanıcı, ilan) çiftinin `report.create` kilidini alır; çift kilidini başka kod almadığı için sıra döngü yapmaz.
  KİLİTSİZ yollar: giriş (`LastLoginAt`, anahtar), dosya yükleme, başka kullanıcıya yazılan bildirim ve silinen hesabı HEDEF alan engelleme (karşılıklı engellemede kilit döngüsü olmasın diye hedef için kilit alınmaz). Bunlardan sızan kalıntıları `DataRetentionJob` süpürür: dosya, ilan, favori, kayıtlı arama, engel (iki yönde), bildirim; şikâyette silinmiş hesabı gösteren şikâyetçi kimliğini NULL yapar; silinmiş hesabın kullanıcı satırında yeniden dolan kişisel alanları (silmenin boşalttığı kümeyle aynı) boşaltır. Her adım hata yalıtımlıdır (bir adımın hatası sonrakileri engellemez).
- **Oturum anahtarı ömrü:** kayan süre `Auth:TokenDays` (90), mutlak üst sınır `Auth:TokenMaxAgeDays` (365, `AuthToken.CreatedAt`'ten; `BearerTokenHandler` hem reddeder hem kayan uzatmayı sınırlar, şema değişmez). `POST /api/auth/logout` yalnızca isteği yapan anahtarı, `POST /api/auth/logout-all` kullanıcının TÜM açık anahtarlarını iptal eder (`auth.logout_all` denetim kaydı: yalnızca iptal sayısı).
- **Dosya:** yalnızca JPEG/PNG (içerikten tanınır), 5 MB, üst veri temizlenir (yön korunur), rastgele Guid adı, `/uploads/{ad}`.
  Adres `PublicBaseUrl`'den üretilir, yoksa istek ana bilgisayarından. Başka modüller görsel adresi için `IUploadedImages.ResolveAsync` kullanır
  (yalnızca bizim adreslerimizi kabul eder). Yöneticiye özel `GET /api/admin/sms-usage` kişisel veri içermez; SMS sayaçları ayrıca `Sms:UsageLogIntervalMinutes`'te bir Information olarak günlüğe yazılır.

### İlanlar özelliğinin kuralları (Features/Listings)

- **Tek doğrulayıcı, tek içerik kaydı:** `ListingValidator.Validate(request, today)` -> `ListingContent` (temizlenmiş içerik; sahip, onay durumu ve tarihler yoktur).
  `ListingContent.ApplyTo(listing)` varlığa yazar ve `SearchText`/`TimeBand`/türetilmiş sütunları üretir. Tohum verisi ve başka kod ilanı bu yoldan kurmalı.
  İstemcinin gönderdiği `moderation`, `status`, `publishedAt`, `expiresAt`, `isFeatured`, `ownerId`, `reviewed*` alanları DTO'da yoktur: yok sayılır (oluşturma ve PUT).
- **Yanıt:** `ListingMapper.ToResponse(listing, includeReview)`: README örneğiyle anahtar sırası dahil birebir (`ListingContractTests` README'yi okur). `details` jsonb'dir;
  PostgreSQL anahtar sırasını değiştirdiği için `DetailsCanonical` ile istemci sırasında (type, vehicleType, ...) yazılır ve içerik karşılaştırması bununla yapılır.
  `reviewedAt`/`reviewedByName` yalnızca ilan sahibine ve yetkililere gösterilir (karar veren yetkilinin adı herkese açık değildir). Telefon HİÇBİR ilan yanıtında yoktur.
- **Görünürlük:** `ListingLifecycle.Public(now)` (onaylı + yayında + süresi dolmamış + sahibi etkin) liste, arama ve firma ilanlarının tek tanımıdır. Detay onaylı ilanı herkese
  (süresi dolmuş/kaldırılmış da, favoriler için), onaysız ilanı yalnızca sahibine ve yetkililere verir (diğerlerine 404). Sahibi olmayan kişi onaylı ilanda 403, onaysızda 404 alır.
- **Sıra:** liste ve arama en yeni yayınlanan önce (`publishedAt` azalan; `NewestFirst`). "Öne çıkanlar" yalnızca süzgeçtir, sırayı değiştirmez (istemci mock'u böyle).
- **Yaşam döngüsü:** yeni ilan `pending` (yönetici: `approved`, 14 gün); içerik değişirse `pending`, karar bilgisi silinir, `submittedAt` yenilenir; içerik aynıysa ya da yalnızca iletişim izni kapatıldıysa (reddedilmemişse) onay durumu ve tarihler korunur (izin kapatma günlük düzenleme sınırından da sayılmaz);
  `renew` yalnızca onaylıda (aksi 409 `invalid_state`) süreyi şimdi + 14 gün yapar, aktif değilse `publishedAt = şimdi` (günde en çok bir kez). "Açık" ilan = yayında ve (onay bekleyen ya da onaylı + süresi dolmamış).
- **Eşzamanlılık:** ilan yazan işlemler kullanıcı başına `pg_advisory_xact_lock` altında sıralanır (açık ilan sınırı ve kopya kontrolü aşılamaz); telefon açma (kullanıcı, ilan) çifti için,
  favori ekleme kullanıcı için kilitlenir; hesap silme bu kilitlerin hepsini alır (`UserWriteLocks`). Şikâyet bir kullanıcı/ilan için tek satırdır (kısmi benzersiz indeks); tekrarı sessizce 204. Eşzamanlı şikâyetler önce kullanıcı kilidi (`listing.write`; hesap silmeyle sıralanır, silinmiş hesap 401), sonra `report.create:{kullanıcı}:{ilan}` kilidi altında sıralanır: kota ve ekleme aynı işlemdedir, yarışı kaybeden kota harcamaz. Şikâyet edilen ilan kilitler beklenirken silinirse (yabancı anahtar ihlali, 23503) yanıt 404 `not_found`dır ve kota harcanmaz.
- **Telefon açma:** `GET /api/listings/{id}/contact` yalnızca onaylı + yayındaki ilan için (aksi 404), sahibi paylaşmıyorsa (ikisi de kapalı) 403 `forbidden`, kendi ilanı sınırsız.
  `ContactRevealGuard` iki aşamalıdır: önce bütün sayaçlar OKUNUR (reddedilen istek hiçbir kota tüketmez, saatlik/günlük hak dakikalık retle erimez), sonra tüketilir ve
  "bu ilan bugün açıldı" işareti (kullanıcı+ilan HMAC özeti; ham çift saklanmaz) konur. Yeni açmada sahibine `contactReceived` bildirimi gider (okunmamış varken yenisi eklenmez; bakan kimliği yok).
  Yanıt `Cache-Control: no-store`.
- **Arama:** SQL'de tek sorgu; kurallar `SearchFilter.matches` ile aynı (tür, il/ilçe kapsamı, araç, kapasite, saat bandı, deneyim, yeni, ücret kesişimi). Metin: `SearchText` (başlık, tür etiketi,
  bölgeler, not, açıklama, araç etiketi) + `OwnerSearch` (katlanmış sahip adı), her kelime AND, Türkçe harf/büyük-küçük duyarsız, `\ % _` kaçışlı LIKE. `OwnerSearch` ad değişince `ListingOwnerSync` ile güncellenir.
- **Kullanıcı engeli:** `user_blocks` (engelleyen, engellenen; birincil anahtar ikisi). `ListingLifecycle.VisibleTo(db, viewerId)` liste, arama, firma ilanları ve favorilerde engellenenin ilanlarını eler; detay ve `/contact` etkilenmez (tek yönlü).
  Yeni bir ilan listesi ucu eklenirse bu süzgeç de uygulanmalı. Ekleme `block.write:{kullanıcı}` danışma kilidi altında (`Abuse:Listings:MaxBlockedUsers`, 500); ekleme ve çıkarma eşgüçlü. Hesap silmede iki yöndeki kayıtlar silinir.
- **Arama alarmı:** `saved_searches` (kanonik süzgeç JSON'u + ön eleme için `type`, `province`). `SavedSearchAlerts.TryNotifyAsync` onay KAYDEDİLDİKTEN sonra çağrılır (yetkili onayı, yöneticinin ilan açması/düzenlemesi, yeniden yayınlama); hata onayı bozmaz, günlüğe yazılır. Eşleştirme işlem dışında yapılır; yazım kısa işlemde ve `savedsearch.notify` danışma kilidiyle sıralıdır. İlan `listings.alerted_at` ile bir kez işlenir (göç mevcut onaylı ilanları işlenmiş sayar). Süzme `ListingSearchService.Parse/Apply` ile (aramayla tek kaynak). İlanı yayınlayan yeni bir yol eklenirse o da çağırmalı. Sınır `savedsearch.write:{kullanıcı}` danışma kilidi altında (`Abuse:Listings:MaxSavedSearches`, 3).
- **Hata kodları (yeni):** `duplicate_listing` (409), `limit_reached` (409). Günlük kota aşımı 429 `rate_limited` + `Retry-After`.

### Demo veri özelliğinin kuralları (Features/Demo)

- **Yalnızca geliştirme:** `Seed:Demo=true` (`DemoOptions`). `DemoOptionsValidator` Production/Staging'de açılışı durdurur (`IsRelaxed()` değilse). Sabit OTP kodu `Auth:FixedOtpCode` ayarındandır, tohumlayıcı kod üretmez.
- **Nerede çalışır:** `Program.cs` içinde `InitializeServisIlanAsync` (doğrulama + migration) SONRASINDA `SeedDemoDataAsync()`; arka plan hizmeti değil, böylece ilk istekle yarışmaz. `WebApplicationFactory` de bunu çalıştırır.
- **Veri:** `lib/repositories/mock/mock_seed.dart` ile aynı 12 hesap ve 20 ilan (`DemoSeeder`); testler başlık/telefon/ad eşitliğini Dart dosyasından okuyarak sınar. İlanlar gerçek yoldan kurulur
  (`ListingValidator.Validate` → `ListingContent.ApplyTo` → `ListingLifecycle.Approve`); bildirimler `INotificationService.Create` + `NotificationMessages` ile (çağıran kaydeder).
- **Tekrarlanabilir:** kimlikler `DemoIds.For(anahtar)` ile belirlenimci (SHA-256'dan Guid); varolan hesap telefonla eşleşir ve değiştirilmez; yeniden çalıştırma hiçbir şey eklemez. Onaylı ilanların tarihi
  `TimeProvider` saatine göre ileri sarılır (liste hep dolu kalsın); bekleyen ve reddedilmiş ilanlara dokunulmaz.

### Onay ve bildirim özelliğinin kuralları (Features/Moderation)

- **Kuyruk:** onay bekleyen + yayında + sahibi etkin + sahibi karar verenden başka (kendi ilanını görmez). `GET .../listings?status=pending` varsayılan en eskiden yeniye, en çok 200; isteğe bağlı `limit`, `offset`, `order=oldest|newest` ile sayfalanır (`QueuePage`; README "Moderasyon kuyruklarında sayfalama"); `count` aynı kapsamdadır.
  Yalnızca `pending` (ya da boş) kabul edilir, başka değer 400 `validation_error`.
- **Karar:** `ModerationService.Approve/Reject` tek işlemde ilanı, sahibe bildirimi ve denetim kaydını (`listing.approve`/`listing.reject`) yazar. Sıra: 404 → kendi ilanı 403 `forbidden`
  → beklemede değil 409 `invalid_state` → (yetkilinin gördüğü sürüm eskiyse: istemcinin `submittedAt` değeri, göndermiyorsa ilan detayını son açtığı andaki sürüm; `review_sightings`) 409 `conflict`. `xmin` eşzamanlılık belirteci sayesinde aynı anda iki karardan biri kazanır, diğeri 409 alır;
  sahibi ilanı karar sırasında silerse bildirimin yabancı anahtarı patlar ve bu da 404'e çevrilir. Red sebebi kırpılır, 5-300 karakter, telefon içeremez (`invalid_reason`). Denetim kaydında telefon yoktur.
- **Yayından kaldırma:** `ModerationService.Remove` yalnızca onaylı ilanda (aksi 409), kendi ilanında 403. İlan `rejected` olur (ayrı bir durum yoktur), açık şikâyetleri kapanır, sahibe `listingRejected` türünde "yayından kaldırıldı" bildirimi ve `listing.remove` denetim kaydı aynı işlemde yazılır.
- **Şikâyet incelemesi:** `ReportReviewService`. Açık = `resolved_at` boş. Liste yalnızca onaylı + sahibi etkin + yetkilinin kendi ilanı olmayanlar; şikâyet edenin kimliği yanıtta yoktur. Aynı `limit`/`offset`/`order` parametreleriyle sayfalanır. Kapatma (`report.dismiss`), red ve kaldırma `resolved_at` yazar; satır silinmediği için aynı kullanıcı aynı ilanı yeniden şikâyet edemez.
- **Hesap engeli:** `StaffAdminService.SetBlocked` (yalnızca yönetici; hedef yönetici ise 403). `users.status = blocked`, moderatör yetkisi alınır, anahtarlar iptal edilir; `staff.role:{id}` kilidi yetki verme ile aynıdır.
- **Bildirimler:** her yazan kod `INotificationService.Create(...)` kullanır (kaydetmez: çağıranın `SaveChanges`'ine katılır, böylece karar ve bildirim aynı işlemdedir). Metinler `NotificationMessages`'ta tek yerde (mock ile aynı).
  `GET /api/notifications` en yeni önce, en çok `Notifications:ListMax` (100); başkasının bildirimi 404; `read-all` listelenen 100 ile sınırlı değildir, kullanıcının tüm okunmamışlarını kapatır.
- **Süresi dolmak üzere:** `ExpiryNotificationJob` (arka plan hizmeti `ExpiryNotificationService`, `Maintenance:Enabled` ile açılır) yayındaki ilanın bitişine `ExpiryLeadHours` (48) kalınca sahibine tur başına BİR bildirim yazar.
  Tur = `ExpiresAt - 14 gün` sonrası; yenileme yeni tur başlatır. İş `pg_advisory_xact_lock` altında, `ExpiryBatchSize`'lık gruplarla çalışır (çoklu örnekte kopya yazılmaz). Bildirimler `RetentionDays` (120; 0 = hiç silme) sonra silinir.
  Saat `TimeProvider`'dandır: testte `factory.Clock` ile ilerletilip `factory.RunExpiryJobAsync()` ile elle çalıştırılır.
- **Yönetici uçları (`Admin` ilkesi):** `moderators` (yöneticiler önce, sonra Türkçe ada göre; telefon maskesiz), `users?query=` (en çok 20; telefon biçimleri `5xx`, `05xx`, `+90 5xx`, parça ya da ad/firma adı parçası;
  Türkçe harf ve büyük-küçük duyarsız, `% _ \` düz metin; engelli/silinmiş görünmez), `PUT users/{id}/moderator`. Arama numara listesi çıkarmanın yolu olmasın diye telefonu MASKELİ verir (`PhoneMask.Display`: `5** *** ** 67`); yalnızca sorgu tam bir 10 haneli numaraysa (0/+90 yazımları dahil) açıktır.
  Her gerçek arama `admin.user_search` denetim kaydı yazar (yönetici, sorgu uzunluğu, sonuç sayısı; sorgu metni YAZILMAZ, sonuçsuz arama da yazılır; boş/geçersiz sorgu, 400 ve 429 yazmaz). Ayrıca yönetici başına saatlik kota vardır
  (`Abuse:Moderation:AdminSearchPerHour`, 300; yalnızca gerçek aramalar sayılır; aşımda 429 + `Retry-After`) ve sorgu en çok `AdminSearchQueryMaxLength` (100) karakterdir. BİLEREK maskesiz olanlar: `moderators` ve engelli listesi (yetki/engel yönetimi için; yalnızca yetkili/engelli hesapları kapsar) ve gerçekten değiştirilen hesabın yanıtı (denetlenir, hedefe bildirilir ya da oturumu kapanır). "Değişiklik yok" yanıtları (`PUT .../moderator`, `.../blocked`: zaten o durumdaki hesap) denetimsiz olduğundan telefonu MASKELİ verir; aksi halde bu uçlar denetimsiz numara okumanın yolu olurdu.
- **Yetki verme:** rol her istekte veritabanından okunur, bu yüzden mevcut oturum anahtarlarıyla anında geçerli olur (yeniden giriş gerekmez). Kullanıcı başına `staff.role:{id}` danışma kilidi + koşullu `ExecuteUpdate`
  (arada silinen hesaba yetki yazılmaz). Aynı rolü yeniden vermek hiçbir şey yapmaz (bildirim ve denetim kaydı yok; yanıtta telefon maskeli). Yönetici hesabı 403, bilinmeyen/silinmiş 404, engelli hesaba yetki verme 409 `invalid_state` (almak serbest).

## Yapılandırma

Ortam değişkeni çift alt çizgiyle (`Auth__Secret`, `ConnectionStrings__Default`, `Admin__Phones__0`, `Abuse__Sms__PhonePerHour`). Gerçek sır kodda/depoda yok.
Açılışta doğrulanır, hata varsa **uygulama açılmaz** (Production/Staging sıkıdır; Development/Testing gevşek): sır >= 32 karakter ve `dev-` ile başlamaz,
`Auth:FixedOtpCode` yalnızca Development/Testing, `RateLimit:Enabled=false` yalnızca Development/Testing, `ReviewAccounts` yöneticilerle çakışamaz ve (Production/Staging'de) tahmin edilmesi kolay kod taşıyamaz, `Sms:Provider=verimor` kimlik bilgisi ister, bağlantı parolası
>= 12 karakter ve `dev` ile başlamaz, `PublicBaseUrl` https. Seçenekler geç bağlanır (`IOptions`); testlerde `UseSetting` ile değiştirilebilir.

## Testler

`dotnet test ServisIlan.slnx` (PostgreSQL gerekir: `localhost:54329` ya da `TEST_DB_CONNECTION`). Her test sınıfı kendi `test_<guid>` veritabanını açar, sonunda siler.

- `ApiFactory` (gevşek: hız sınırı kapalı, SMS sınırları yüksek) · `StrictAbuseApiFactory` (gerçek SMS eşikleri) · `RateLimitApiFactory` (küçük HTTP sınırları)
  · `ConfiguredApiFactory(ortam, ayar)` (yapılandırma testleri; `IClassFixture` yapılmaz) · `KestrelApiFactory` (gerçek Kestrel).
- İlan testleri (`Listings/ListingTestSupport.cs`): `ListingsApiFactory` (ilan sınırları kapalı) · `TightListingsApiFactory` (açık ilan 3, günlük ilan 5/düzenleme 3/şikâyet 2, favori 3, liste ve arama tavanı 5) ·
  `ContactLimitsApiFactory` (telefon açma dk 3/saat 5/gün 7, ağ dk 4/saat 6) · `BrowseLimitApiFactory` (HTTP `Browse` 3/dk). `factory.ActorAsync(rol)` / `CompanyAsync()` oturumlu kullanıcı + benzersiz IP'li istemci,
  `ListingTestSupport.Request(tür)` istek gövdesi, `factory.SeedListingAsync(...)` ilanı gerçek doğrulayıcıyla doğrudan veritabanına yazar, `factory.StartFreshDay()` saati ertesi gün 09:00'a alır (pencere kenarı belirsizliği olmasın).
- Onay testleri (`Moderation/ModerationTestSupport.cs`): `ModerationApiFactory` (ilan sınırları kapalı) · `AdminSearchLimitApiFactory` (yönetici araması saatte 3) · `SmallBatchApiFactory` (süre işi grup 2, saklama kapalı).
  `ModeratorAsync/AdminAsync`, `PendingListingAsync`, `ApproveAsync/RejectAsync`, `NotificationsOfAsync/AuditOfAsync`, `RunExpiryJobAsync()`; `HeldTransaction` ayrı bağlantıda satır kilidi tutar (eşzamanlılık testleri için).
- `factory.SeedUserAsync(role, staffRole, status, phone, name)` -> `(userId, token)`; `client.WithToken(token)`; `factory.AddTokenAsync(...)`;
  `TestData.NewListing`, `NewPhone`; `factory.Clock` (`Advance/Set`), `factory.Sms` (`Sent`, `LastCodeFor`, `FailWith`); `PostJsonAsync`, `SendRawJsonAsync`, `ReadErrorAsync`.
- `X-Test-Remote-Ip` doğrudan bağlanan adresi, `X-Forwarded-For` istemci adresini taklit eder (ağ anahtarını ayırmak için testte farklı IP kullanın).
- Demo testleri (`Demo/DemoSeedTests.cs`): `DemoApiFactory` (`Seed:Demo=true`, `Auth:FixedOtpCode=123456`) · Dart mock verisiyle eşitlik · idempotentlik · tarih ileri sarma (ayrı fixture) · Production/Staging'de açılış hatası.
  OTP kilidi: `Auth/OtpVerifyWithoutChallengeTests.cs` (`StrictAbuseApiFactory`; `abuse_blocks`/`usage_counters` sayıları mutlak değil FARKLA karşılaştırılır, sınıf veritabanını paylaşır).
- `ProbeController` yalnızca testte yüklenir (`/probe/...`): hata, yetki, JSON, hız sınırı, `ISmsDispatcher` ve kota uçlarını HTTP hattında sınar.
- `AuthFlowHelpers.LoginAsync` gerçek OTP akışıdır (Kimlik özelliği ile doğrulandı).
- `StrictConfiguredApiFactory(ayar)` gerçek SMS eşikleriyle özel ayar verir; `Restart()` aynı veritabanı ve saatle yeni sunucu açar (sayaçların yeniden başlatmada korunduğunu sınar).
  `factory.Logs` (`LogCapture`) günlük satırlarını yakalar (telefonun günlüğe düz yazılmadığını sınamak için).
- Test paralelliği `AssemblyConfig.cs` ile 6 sınıfla sınırlıdır: her sınıf kendi veritabanını açtığı için sınırsız paralellik yerel PostgreSQL kapsayıcısında bağlantı zaman aşımına yol açıyordu.

## Tuzaklar

- `[property: Required]` record'larda 500 verir; kurucu parametresine yazın.
- `appsettings.json` dizileri birleştirilir: üretimde `Admin__Phones__0` verirken dosyadaki dizi boş olmalı (boştur).
- `Sms:Provider=console` üretimde SMS göndermez; yalnızca `Auth:ReviewAccounts` girebilir (açılışta Warning; inceleme hesabı da yoksa Error). Bilerek engellenmez: CI'daki üretim imajı denemesi ve inceleme/prova dağıtımı kullanır.
- İlk migration sırasında EF, henüz olmayan `__EFMigrationsHistory` için bir "fail" satırı günlüğe yazar; normaldir.
- Günlük kotalar UTC gününe hizalıdır (Türkiye saatiyle 03:00'te sıfırlanır).
- Veritabanında düz telefon yalnızca `users.phone` ve kısa ömürlü `otp_challenges.phone` içindedir.
- Dart sözleşme testini yerel sunucuya karşı çalıştırırken tek IP'den onlarca hesap açıldığı için sınırlar gevşetilir (bkz. `server/README.md`). CI'da aynı ortam `.github/workflows/server.yml` `contract` işindedir.
- PowerShell'de `$env:X=''` değişkeni SİLER; `appsettings.Development.json`'daki `FixedOtpCode` açık kalır. Sabit kodu kapatmak için `Auth__FixedOtpCode=' '` (tek boşluk) verin.
- Docker imajı Ubuntu tabanlıdır (alpine değil): Türkçe büyük/küçük harf ve sıralama için ICU gerekir. `appsettings.Development.json` imaja girmez (`.dockerignore`).
- `TurkeyLocations` iki kısmi dosyada: statik alan başlatma sırası dosyalar arasında belirsizdir; veri bu yüzden `LoadRaw()` metodundan okunur (alan olarak bırakmayın, kayıt 500 verir).
