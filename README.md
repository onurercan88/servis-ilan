# Servis İlan

Servis taşımacılığı sektörü için ilan platformu. Firmalar, araç sahipleri, şoförler ve hostesler ilan verir, arar ve birbirine ulaşır. Flutter ile yazıldı; önce iOS düşünüldü, Android uyumu korundu.

Bu sürüm **sahte (mock) veriyle** çalışan bir MVP'dir: sunucu ve gerçek SMS yoktur, veriler cihazda saklanır.

## Durum

| Kontrol | Sonuç |
| --- | --- |
| `flutter analyze` | Sorun yok |
| `flutter test` | 27 test geçti |
| Web derlemesi ve tarayıcıda göz kontrolü | Yapıldı (başlıca ekranlar) |
| iOS derlemesi (cihaz için imzasız ve simülatör) | Başarılı ([GitHub Actions](#ios-doğrulaması-github-actions), 11 Aralık 2026) |
| iOS simülatöründe açılış | Uygulama açıldı; karşılama ekranı doğru çizildi |
| iOS'ta ekran akışları | 10 akış testi simülatörde geçti (11 Aralık 2026) |
| Android derlemesi | Doğrulanmadı (bu makinede Android SDK yok) |
| Gerçek cihaz, gerçek API | Denenmedi |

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
- Arama ve birbirini bozmayan filtreler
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
| `flutter_secure_storage` | Oturum anahtarı (iOS Keychain / Android Keystore) |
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

Ekranlar veriye yalnızca `providers/` üzerinden ulaşır; mock mu API mi olduğunu bilmez.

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

Mock ↔ API seçimi yalnızca `lib/providers/repository_providers.dart` dosyasında yapılır. API sınıfları şu sözleşmeyi bekler (sahte bir ağ bağdaştırıcısıyla sınandı, gerçek sunucuyla denenmedi):

| Alan | Uç noktalar |
| --- | --- |
| Kimlik | `POST /api/auth/otp` `{phone}` · `POST /api/auth/login` `{phone, code}` → `{token, account}` · `POST /api/auth/register` (kayıt bilgileri + `code`) |
| Kullanıcı | `GET` / `PUT` / `DELETE /api/users/me` |
| Firma | `GET /api/companies/{id}` · `GET /api/companies/{id}/listings` |
| İlan | `GET /api/listings` (`province`, `featured`, `limit`) · `GET /api/listings/mine` · `GET /api/listings/{id}` · `POST /api/listings` · `PUT` / `DELETE /api/listings/{id}` |
| İlan işlemleri | `POST /api/listings/{id}/unpublish` · `/renew` · `/reports` · `GET /api/listings/{id}/contact` |
| Arama | `GET /api/search/listings` (`q`, `type`, `province`, `district`, `vehicleType`, `capacityMin`, `capacityMax`, `timeBand`, `experience`, `onlyNew`, `salaryMin`, `salaryMax`) |
| Favoriler | `GET /api/favorites` · `GET /api/favorites/ids` · `PUT` / `DELETE /api/favorites/{id}` |
| Bildirimler | `GET /api/notifications` · `POST /api/notifications/{id}/read` · `POST /api/notifications/read-all` |
| Dosya | `POST /api/files` (multipart, alan adı `file`) → `{url}` |

- Oturum açıldıktan sonraki istekler `Authorization: Bearer <token>` başlığı taşır.
- Hatalar `{code, message}` biçiminde döner. Kayıtsız numarayla girişte `404` ve `code: "not_found"` beklenir.
- Anlık (push) bildirim henüz yoktur; uygulama içi bildirim listesi hazırdır.

### Sunucuda zorunlu kurallar

İstemci kontrolleri güvenlik sağlamaz. API şunları kendisi uygulamalıdır:

- İlanı yalnızca sahibi değiştirebilir, kaldırabilir, silebilir; kullanıcı yalnızca rolüne uygun ilan tipini açabilir.
- Telefon numarası ilan listelerinde dönmez; yalnızca `/contact` ucundan, sahibin izni varsa verilir. Bu uca hız sınırı koyun.
- Bireysel ilan sahibinin soyadı kısaltılarak dönülür.
- SMS kodunda süre, deneme ve gönderim sınırı uygulanır.
- İlan metinlerindeki telefon numaraları sunucuda da reddedilir.
- Yüklenen dosyaların türü ve boyutu denetlenir.

## Gizlilik ve KVKK

- İletişim izinleri (telefonla arama, WhatsApp) ilan verirken varsayılan olarak **kapalıdır**.
- İlan başlığına, güzergâha ve açıklamaya telefon numarası yazılamaz.
- Üyelikte aydınlatma metni onayı alınır; hesap uygulama içinden silinebilir.
- `legal_screen.dart` içindeki metinler **taslaktır**; yayın öncesi bir hukukçuya hazırlatılmalıdır.

## Yayın öncesi yapılacaklar

- [ ] Gerçek iPhone'da deneme (ekran klavyesi, telefon araması, WhatsApp, fotoğraf seçme)
- [ ] Android'de derleme ve deneme
- [ ] KVKK aydınlatma metni ve kullanım koşulları
- [ ] Destek e-postası (`destek@example.com` yer tutucudur)
- [ ] Uygulama kimliği (iOS `com.servisilan.servisIlan`, Android `com.servisilan.servis_ilan`), uygulama simgesi ve açılış ekranı
- [ ] API adresi, gerçek SMS sağlayıcısı, push bildirim
- [ ] Kullanıcı engelleme: App Store, kullanıcı içeriği olan uygulamalarda şikâyetin yanında bunu da bekler (kural 1.2); henüz yok
- [ ] İl / ilçe listesini resmî kaynakla karşılaştırma (81 il, 973 ilçe)

## Kapsam dışı (ilk sürüm)

Ücretli üyelik, ödeme, abonelik, canlı konum, mesajlaşma ve güzergâh optimizasyonu yoktur.
