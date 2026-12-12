# Servis İlan

Servis taşımacılığı sektörü için ilan platformu. Firmalar, araç sahipleri, şoförler ve hostesler ilan verir, arar ve birbirine ulaşır. Flutter ile yazıldı; önce iOS düşünüldü, Android uyumu korundu.

Bu sürüm **sahte (mock) veriyle** çalışan bir MVP'dir: sunucu ve gerçek SMS yoktur, veriler cihazda saklanır.

## Durum

| Kontrol | Sonuç |
| --- | --- |
| `flutter analyze` | Sorun yok |
| `flutter test` | 92 test geçti |
| Web derlemesi | Son kodla derlendi; tarayıcıda göz kontrolü daha eski kodla yapıldı (başlıca ekranlar) |
| iOS derlemesi (cihaz için imzasız ve simülatör) | Başarılı ([GitHub Actions](#ios-doğrulaması-github-actions), 11 Aralık 2026) |
| iOS simülatöründe açılış | Uygulama açıldı; karşılama ekranı doğru çizildi (daha eski kodla bakıldı) |
| iOS'ta ekran akışları | 10 akış testi simülatörde geçti (11 Aralık 2026, son kodla) |
| Android derlemesi (debug APK, release APK ve AAB) | Başarılı ([GitHub Actions](#android-doğrulaması-github-actions), 12 Aralık 2026). Release APK 59,5 MB, AAB 58 MB |
| Android emülatöründe ekran akışları | 12 akış testi Android 14 emülatöründe geçti (12 Aralık 2026) |
| Gerçek cihaz, gerçek API | Denenmedi |

Android emülatöründen alınan 39 ekran görüntüsü de gözle incelendi: bozuk yerleşim ya da taşma yok, açık/koyu tema ve büyük yazı doğru çiziliyor, günlükte çökme yok. İlk çalıştırmada iki görüntü (`16-ilan-kaldirildi`, `17-ilan-silindi`) Android'de bir kare geriden geliyordu (kapanan onay penceresi hâlâ görünüyordu); bu test aracının ekran yakalama gecikmesiydi, uygulama hatası değildi. Yakalamadan önce bir kare çizip kısa süre bekleyerek giderildi ve görüntülerde yeniden doğrulandı.

Simülatör ekran görüntüleri gözle incelendi (39 ekran). Bulunan iki kusur (ilan formunda hata yazısının ekran dışında kalması, "İlanlarım" boş durumunun sola kayması) düzeltildi ve düzeltme simülatörde yeniden denenip görüntüde doğrulandı.

## Çalıştırma

Flutter 3.50.3 (Dart 3.14) ile geliştirildi. Bu bilgisayarda `C:\src\flutter` altında kurulu ve PATH'e eklenmedi. Komutları tam yolla çalıştırın ya da `C:\src\flutter\bin` klasörünü PATH'e ekleyin.

```powershell
C:\src\flutter\bin\flutter.bat pub get
```

### iOS (Mac gerekir)

Xcode ve iOS simülatörü kurulu bir Mac'te:

```bash
flutter pub get
open -a Simulator
flutter run
```

Gerçek cihaz için `ios/Runner.xcworkspace` dosyasını Xcode'da açıp imzalama ekibini (Signing & Capabilities) seçin. En düşük iOS sürümü 15.0'dır.

### iOS doğrulaması (GitHub Actions)

Mac yoksa `.github/workflows/ios.yml` iş akışı derlemeyi GitHub'ın macOS makinesinde yapar:

1. Linux makinesinde `flutter analyze` ve `flutter test`
2. macOS 26 makinesinde gerçek cihaz için imzasız derleme
3. Simülatör için derleme, uygulamayı açma ve 30 saniye sonra hâlâ çalıştığını denetleme
4. `test/widget_test.dart` içindeki ekran akışlarının aynısı simülatörde çalıştırılır (`integration_test/`) ve her önemli ekranın görüntüsü alınır
5. Görüntüler ve günlükler `simulator` adlı çıktı (artifact) olarak saklanır

Simülatörde klavye taklit edilir; ekran klavyesinin davranışı, telefon araması, WhatsApp ve fotoğraf seçme gerçek cihazda denenmelidir. İmzalama sertifikası gerekmez, App Store'a bir şey gönderilmez.

İş akışı `main` dalına gönderimde, çekme isteklerinde ya da GitHub'daki Actions sekmesinden elle (Run workflow) başlar. Yalnızca `.md` dosyalarını değiştiren gönderimler onu başlatmaz.

**Maliyet:** [GitHub'ın faturalama sayfasına](https://docs.github.com/en/billing/concepts/product-billing/github-actions) göre (Aralık 2026) ücretsiz planda özel depolar için ayda 12 ABD doları kullanım dahildir, macOS dakikası 0,062 dolardır. Akış testleriyle birlikte macOS işi yaklaşık 8 dakika sürdü; bu tarifeyle çalıştırma başına yaklaşık 0,55 dolar eder.

### Android

Android Studio ve SDK kurulduktan sonra, emülatör ya da telefon bağlıyken:

```powershell
C:\src\flutter\bin\flutter.bat run
```

Release derlemesi (`flutter build apk --release`) **JDK 21** ister: JDK 17 ile Android Gradle eklentisinin lint adımı çöker (GitHub Actions'ta görüldü). Android Studio'nun kendi JDK'si 21'dir; ayrı JDK kullanıyorsanız 21'i seçin.

### Android doğrulaması (GitHub Actions)

`.github/workflows/android.yml` iki işi ucuz Linux makinesinde, birbirinden bağımsız çalıştırır:

1. **Android derleme:** debug APK, release APK (R8 küçültmesiyle) ve release AAB derlenir; boyutlar iş özetine yazılır.
2. **Android emülatör:** API 34, x86_64, Pixel 6 profilli emülatörde `integration_test/app_flow_test.dart` akışları `flutter drive` ile koşar; ekran görüntüleri ve `logcat` `android-emulator` adlı çıktı olarak saklanır.

Akış testleri `variant: ios` ile yazıldığından Android emülatöründe de iOS davranışını taklit eder; amaç, uygulamanın gerçek Android motorunda ve eklentileriyle açılıp akışları tamamlayabildiğini görmektir. Android'e özgü görünüm ve davranış (geri tuşu, sistem yazı boyutu, klavye) gerçek telefonda denenmelidir. Release derlemesi şimdilik debug anahtarıyla imzalanır ([yayın öncesi](#yayın-öncesi-yapılacaklar)).

### Windows'ta hızlı önizleme (web)

Web yalnızca önizleme içindir; hedef platform değildir.

```powershell
C:\src\flutter\bin\flutter.bat run -d chrome
```

### Testler

```powershell
C:\src\flutter\bin\flutter.bat analyze
```

```powershell
C:\src\flutter\bin\flutter.bat test
```

## Demo hesaplar

SMS gönderilmez. Doğrulama kodu her zaman **123456**'dır.

| Rol | Telefon |
| --- | --- |
| Firma | 0500 000 00 01 |
| Şoför / araç sahibi | 0500 000 00 02 |
| Hostes | 0500 000 00 03 |

Giriş ekranındaki demo düğmeleri numarayı doldurur. Yeni bir numarayla üye de olabilirsiniz; giriş yapmadan ilanlara göz atmak da mümkündür.

## Ekranlar ve özellikler

- Karşılama, üç büyük kartla rol seçimi, telefon + SMS kodu ile üyelik ve giriş
- Ana sayfa: seçili il, bildirimler, arama, 6 kategori, yeni / bölgedeki / öne çıkan ilanlar
- Üç adımlı ilan verme (tip → ayrıntılar → ön izleme), ile göre çoklu ilçe seçimi
- Arama ve birbirini bozmayan filtreler; birden fazla ilçe birlikte aranabilir
- İlan detayı: Ara, WhatsApp, favori, şikâyet; firma profili
- Hesabım: profil, ilanlarım (düzenle, yayından kaldır, yeniden yayınla, uzat, sil), favoriler, bildirimler, ayarlar, yardım
- Açık / koyu tema ve sistem yazı boyutu desteği

İlanlar 14 gün yayında kalır; süre dolmadan veya dolduktan sonra uzatılabilir.

## Kullanılan paketler

| Paket | Amaç |
| --- | --- |
| `material_ui`, `cupertino_ui`, `cupertino_icons` | Arayüz bileşenleri (Flutter 3.50'de Material ve Cupertino SDK dışına taşındı) |
| `flutter_riverpod` | Durum yönetimi ve bağımlılık sağlama |
| `go_router` | Yönlendirme, alt sekmeler, oturum yönlendirmesi |
| `dio` | HTTP istemcisi |
| `shared_preferences` | Ayarlar ve mock veritabanı |
| `flutter_secure_storage` | Oturum anahtarı ve hesabın son kopyası (iOS Keychain / Android Keystore) |
| `url_launcher` | Telefon, WhatsApp ve e-posta açma |
| `image_picker` | Logo ve fotoğraf seçme |
| `flutter_test`, `flutter_lints` (geliştirme) | Test ve kod denetimi |

Paketlerin hepsi iOS ve Android'i destekler.

## Klasör yapısı

```
lib/
  core/          ayarlar, tema, yönlendirme, il/ilçe verisi, yardımcılar
  models/        veri modelleri
  services/      HTTP istemcisi, güvenli depolama, arama/WhatsApp, fotoğraf seçme
  repositories/  arayüzler
    mock/        cihazda çalışan sahte uygulama ve örnek veriler
    api/         REST API uygulaması
  providers/     Riverpod sağlayıcıları
  features/      auth, home, search, listings, favorites, notifications, profile, shell
  shared/widgets ortak bileşenler
test/            veri, API ve ekran akışı testleri
```

Ekranlar veriye yalnızca `providers/` üzerinden ulaşır; veri akışı mock ve API modunda aynıdır (ekranlar moda yalnızca demo düğmeleri ve deneme modu notu için bakar).

## Modeller

- `Account`: oturum sahibi. Rolüne göre `User`, `Company`, `Vehicle`, `DriverProfile`, `HostessProfile` bilgilerini taşır.
- `Listing`: yayındaki ilan. **Telefon numarası içermez.**
- `ListingDetails`: `sealed` sınıf; altı ilan tipinin her biri için ayrı alt sınıf (araç / şoför / hostes aranıyor, aracımla / şoför olarak / hostes olarak iş arıyorum). Eksik tip derleme hatası verir.
- `ListingInput`, `ContactPreference`, `ContactInfo`: ilan girişi ve iletişim izni.
- `SearchFilter`: arama ölçütleri; `toQuery()` ile API sorgusuna dönüşür.

Sunucuya gidip gelen modellerde `toJson` / `fromJson` hazırdır.

## Gerçek API'ye geçiş

Hedef mimari: **mobil uygulama → ASP.NET Core Web API → PostgreSQL** (OVHCloud VPS). Mobil uygulama veritabanına doğrudan bağlanmaz; dosyalar da API üzerinden yüklenir.

```powershell
C:\src\flutter\bin\flutter.bat run --dart-define=USE_API=true --dart-define=API_BASE_URL=https://api.ornek.com
```

Veri kaynağı `lib/providers/repository_providers.dart` dosyasında seçilir. API modunda ayrıca açılışta oturum `GET /api/users/me` ile geri yüklenir; uygulama arka plandan dönünce veriler yeniden istenir; ilan detayı, firma profili ve favoriler ekran kapanınca bellekte tutulmaz. Ana sayfa, arama, ilanlarım, favoriler ve bildirimler aşağı çekilerek yenilenir. Yenileme başarısız olursa ekrandaki veri kalır; arama filtresi, il ya da hesap değiştiyse eski veri yerine hata gösterilir.

API sınıfları şu sözleşmeyi bekler (sahte bir ağ bağdaştırıcısıyla sınandı, gerçek sunucuyla denenmedi):

| Alan | Uç noktalar |
| --- | --- |
| Kimlik | `POST /api/auth/otp` `{phone}` · `POST /api/auth/login` `{phone, code}` → `{token, account}` · `POST /api/auth/register` (kayıt bilgileri + `code`) → `{token, account}` |
| Kullanıcı | `GET` / `PUT` / `DELETE /api/users/me` |
| Firma | `GET /api/companies/{id}` · `GET /api/companies/{id}/listings` |
| İlan | `GET /api/listings` (`province`, `featured`, `limit`) · `GET /api/listings/mine` · `GET /api/listings/{id}` · `POST /api/listings` · `PUT` / `DELETE /api/listings/{id}` |
| İlan işlemleri | `POST /api/listings/{id}/unpublish` · `/renew` · `/reports` · `GET /api/listings/{id}/contact` |
| Arama | `GET /api/search/listings` (`q`, `type`, `province`, `district`, `vehicleType`, `capacityMin`, `capacityMax`, `timeBand`, `experience`, `onlyNew`, `salaryMin`, `salaryMax`) |
| Favoriler | `GET /api/favorites` · `GET /api/favorites/ids` · `PUT` / `DELETE /api/favorites/{id}` |
| Bildirimler | `GET /api/notifications` · `POST /api/notifications/{id}/read` · `POST /api/notifications/read-all` |
| Dosya | `POST /api/files` (multipart, alan adı `file`) → `{url}` |

- Oturum açıldıktan sonraki istekler `Authorization: Bearer <token>` başlığı taşır.
- Hata yanıtları, doğrulama (400) ve sunucu (500) hataları dahil, `{ "code": "...", "message": "..." }` gövdesi döndürür; `message` Türkçe ve kullanıcıya gösterilebilir olmalıdır. `message` yoksa uygulama durum koduna göre kendi metnini gösterir.
- Kayıtsız numarayla girişte `404` ve `code: "not_found"`, hatalı SMS kodunda `400` ve `code: "invalid_otp"` beklenir.
- `/api/auth/` dışındaki anahtarlı bir istek `401` alırsa uygulama anahtarı siler ve oturumu kapatır.
- Açılışta `GET /api/users/me` `401`, `403` (`code: "forbidden"`) ya da `404` (`code: "not_found"`) dönerse anahtar silinir (silinen ya da engellenen hesap). Sunucuya ulaşılamazsa ya da başka bir hata dönerse oturum son bilinen hesapla sürer. Dönen JSON nesnesi hesap olarak okunamazsa anahtar silinir.
- `POST /api/listings`, `PUT /api/listings/{id}`, `unpublish`, `renew` ve `PUT /api/users/me` güncel nesnenin tamamını döndürür (`204 No Content` değil).
- Aramada `district` yinelenebilir (`district=a&district=b`; ASP.NET Core'da `string[] district`). Seçilen ilçelerden birini kapsayan ya da ilçe listesi boş olan (ilin tamamı) ilan eşleşir.
- Anlık (push) bildirim henüz yoktur; uygulama içi bildirim listesi hazırdır.

### Veri biçimi

- Kimlikler metindir (`"l-1"`; sayı değil).
- Enum değerleri camelCase metin olarak gider ve döner (`"driver"`, `"vehicleWanted"`, `"published"`): `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`. Sayı ya da PascalCase kabul edilmez; uygulama tanımadığı değerde hata verir.
- Ücretler tam sayı TL'dir. Telefon ülke kodu olmadan 10 hanedir (`5000000001`).
- `startTime` / `endTime` `HH:mm` biçimindedir. Zaman damgaları UTC ISO-8601'dir (`2026-12-11T09:00:00Z`). `details.startDate` yalnızca tarihtir (`yyyy-MM-dd`; sunucuda `DateOnly`).
- Her ilan yanıtında `contact: { allowCall, allowWhatsApp }` bulunur.
- `GET /api/listings/{id}/contact` yanıtı `{ "phone": "5000000001", "allowCall": true, "allowWhatsApp": false }` biçimindedir. Onaylar güncel olmalıdır: uygulama aramadan ya da WhatsApp'ı açmadan önce bunlara bakar.

Örnek ilan yanıtı:

```json
{
  "id": "l-1",
  "ownerId": "u-company",
  "ownerName": "Örnek Turizm",
  "companyId": "c-u-company",
  "ownerImageUrl": null,
  "status": "published",
  "isFeatured": false,
  "createdAt": "2026-12-11T09:00:00Z",
  "publishedAt": "2026-12-11T09:00:00Z",
  "expiresAt": "2026-12-25T09:00:00Z",
  "title": "Minibüs aranıyor: Ataşehir – Sarıyer",
  "area": { "province": "İstanbul", "districts": ["Ataşehir"] },
  "destination": { "province": "İstanbul", "districts": ["Sarıyer"] },
  "routeNote": "",
  "workDays": ["monday", "tuesday"],
  "startTime": "07:00",
  "endTime": "09:00",
  "salary": { "min": 45000, "max": null },
  "description": "",
  "contact": { "allowCall": true, "allowWhatsApp": true },
  "details": {
    "type": "vehicleWanted",
    "vehicleType": "minibus",
    "passengerCapacity": 16,
    "startDate": "2026-12-15"
  }
}
```

### Sunucuda zorunlu kurallar

İstemci kontrolleri güvenlik sağlamaz. API şunları kendisi uygulamalıdır:

- İlanı yalnızca sahibi değiştirebilir, kaldırabilir, silebilir; kullanıcı yalnızca rolüne uygun ilan tipini açabilir.
- Telefon numarası ilan listelerinde dönmez; yalnızca `/contact` ucundan, sahibin izni varsa verilir. Bu uca hız sınırı koyun. Yalnızca WhatsApp onayı olan ilanda uygulama numarayı ekranda göstermez, ama WhatsApp'ı açabilmek için `/contact` numarayı yine döndürür; bu gizleme yalnızca arayüzdedir.
- Bireysel ilan sahibinin soyadı kısaltılarak dönülür.
- SMS kodunda süre, deneme ve gönderim sınırı uygulanır.
- İlan metinlerindeki ve ad alanlarındaki (firma adı, ad soyad, yetkili adı) telefon numaraları sunucuda da reddedilir. Uygulamadaki denetim yaygın yazımları yakalar, her gizleme yolunu değil.
- Yüklenen dosyaların türü (JPEG, PNG) ve boyutu denetlenir. Üst veriler (EXIF/GPS, XMP, yorum) sunucuda da silinir; yalnızca yön bilgisi korunur.
- Fotoğraf, seçildiği anda (form gönderilmeden önce) `POST /api/files` ile yüklenir. Üyelik sırasında henüz oturum olmadığı için bu istek anahtarsız gelir. Sunucu ya bu ucu kimlik doğrulamasıyla korumalı (o zaman uygulama üyelik fotoğrafını kayıttan sonra yükleyecek şekilde değiştirilmeli) ya da anahtarsız yüklemeyi hız sınırıyla kabul etmeli. İki durumda da hiçbir kayda bağlanmayan dosyalar temizlenmelidir.
- Ad, firma adı ya da görsel değişince (görsel kaldırılınca da) sahibin ilanlarındaki `ownerName` ve `ownerImageUrl` güncellenir.
- `GET /api/favorites` süresi dolan ve yayından kaldırılan ilanları da doğru `status` ve `expiresAt` ile döndürür; uygulama bunları durum etiketiyle gösterir.

## Gizlilik ve KVKK

- İletişim izinleri (telefonla arama, WhatsApp) ilan verirken varsayılan olarak **kapalıdır**. Numara ekrana yalnızca arama onayı varsa yazılır.
- İlan başlığına, güzergâha, açıklamaya ve ad alanlarına telefon numarası yazılamaz.
- Seçilen fotoğraftaki konum (GPS) ve diğer üst veriler yüklemeden önce silinir; yalnızca JPEG ve PNG yüklenir.
- Android'de otomatik yedekleme ve cihazdan cihaza aktarım kapalıdır (`allowBackup="false"`, `data_extraction_rules.xml`): şifreli oturum kaydı Keystore anahtarına bağlıdır, başka telefona taşınamaz; yeni telefonda yeniden giriş yapılır.
- API modunda oturum anahtarı ve hesabın son kopyası güvenli depoda tutulur; çıkışta, hesap silmede ve `401` yanıtında silinir. iOS Anahtar Zinciri uygulama silinince boşalmadığı için yeni kurulumun ilk açılışında da silinir.
- Üyelikte aydınlatma metni onayı alınır; hesap uygulama içinden silinebilir.
- `legal_screen.dart` içindeki metinler **taslaktır**; yayın öncesi bir hukukçuya hazırlatılmalıdır.

## Yayın öncesi yapılacaklar

- [ ] Gerçek iPhone'da deneme (ekran klavyesi, telefon araması, WhatsApp, fotoğraf seçme; HEIC çekilmiş bir fotoğraf dahil)
- [ ] Android'de gerçek telefonda deneme (derleme ve emülatör akışı için [`android.yml`](#android-doğrulaması-github-actions) sonucuna bakın)
- [ ] Android yükleme anahtarı (upload keystore) ve release imzalaması (şu an release derlemesi debug anahtarıyla imzalanıyor)
- [ ] iPad kararı: iOS hedefi şu an iPhone + iPad. Ya iPad'de de denenip mağaza görselleri hazırlanmalı ya da hedef yalnızca iPhone yapılmalı
- [ ] Sunucuda çıkışta anahtarı iptal eden uç ve uygulamadan çağrılması; anahtarlara geçerlilik süresi
- [ ] `POST /api/files` için kimlik doğrulama kararı ve sahipsiz dosya temizliği
- [ ] KVKK aydınlatma metni ve kullanım koşulları
- [ ] Destek e-postası (`destek@example.com` yer tutucudur)
- [ ] Uygulama kimliği (iOS `com.servisilan.servisIlan`, Android `com.servisilan.servis_ilan`), açılış ekranı
- [ ] Marka simgesi: şu anki simge (iOS, Android ve web) kodla çizilmiş sade bir servis minibüsü; kurumsal bir kimlik varsa tasarımcıdan alınmalı
- [ ] API adresi, gerçek SMS sağlayıcısı, push bildirim
- [ ] Kullanıcı engelleme: App Store, kullanıcı içeriği olan uygulamalarda şikâyetin yanında bunu da bekler (kural 1.2); henüz yok
- [ ] İl / ilçe listesini resmî kaynakla karşılaştırma (81 il, 973 ilçe)

## Kapsam dışı (ilk sürüm)

Ücretli üyelik, ödeme, abonelik, canlı konum, mesajlaşma ve güzergâh optimizasyonu yoktur.
