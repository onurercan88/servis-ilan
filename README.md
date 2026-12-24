# Servisciler Burada

Servis taşımacılığı sektörü için ilan platformu. Firmalar, araç sahipleri, şoförler ve hostesler ilan verir, arar ve birbirine ulaşır. Flutter ile yazıldı; önce iOS düşünüldü, Android uyumu korundu.

**Ad ve alan adı:** Uygulamanın adı **Servisciler Burada**, alan adı `serviscilerburada.com` (sizin; şimdilik sunucusu yok). Telefonun ana ekranında simgenin altına sığması için kısa etiket **Servisciler** kullanılır; uygulama içinde ve mağaza adında tam ad geçer. Uygulama kimliği iOS ve Android'de `com.serviscilerburada.app` olarak ayarlıdır. Dart paket adı (`servis_ilan`), `ServisIlanApp` sınıfı ve GitHub deposu adı (`servis-ilan`) iç ad olarak bilerek korundu: kullanıcıya görünmezler, değiştirmek yüzlerce içe aktarma satırını bozma riski taşır.

Uygulama varsayılan olarak **sahte (mock) veriyle** çalışan bir MVP'dir: veriler cihazda saklanır, SMS gönderilmez. Sunucu `server/` klasöründe yazıldı ve yerelde denendi; henüz hiçbir yerde yayında değil ve gerçek SMS bağlanmadı ([Sunucu](#sunucu)).

## Durum

| Kontrol | Sonuç |
| --- | --- |
| `flutter analyze` | Sorun yok |
| `flutter test` | 523 test geçti (55 sözleşme testi sunucu adresi verilmeden atlanır) |
| Web derlemesi | Son kodla (yeni tasarım ve inceleme düzeltmeleri dahil) derlendi; 390×844 ölçüsünde ana sayfa, arama ve filtre sayfası gözle incelendi (12 Aralık 2026, [Tasarım](#tasarım)). Alan, çip, rozet ve kart yerleşimi ayrıca gerçek Nunito ile çizilen görüntülerde açık ve koyu temada incelendi |
| Yumuşak tasarım (Nunito) | Renk karşıtlığı ve taşma (yazı ×1 ve ×2, açık ve koyu tema) widget testleriyle denendi. iOS simülatörü ve Android emülatöründen alınan 81'er ekran görüntüsü (yeni kodla, 12 Aralık 2026) gözle incelendi: Nunito iki platformda da doğru ağırlıkla çiziliyor, uygulama adı her yerde "Servisçiler Burada" (o günkü yazımıyla). Büyük yazıda (×2) çıkan iki kusur (çipler birbirine yapışıyor, filtre sayfasındaki "ilanı göster" düğmesinin etiketi iki satıra bölünüp hapın ucuna taşıyor) giderildi, testle korundu ve düzeltmeli kodla alınan simülatör ve emülatör görüntülerinde (filtre sayfası ×2, red sebebi sayfası ×2) doğrulandı. Gerçek cihazda denenmedi |
| iOS derlemesi (cihaz için imzasız ve simülatör) | Başarılı ([GitHub Actions](#ios-doğrulaması-github-actions), 13 Aralık 2026, arama alarmı değişiklikleriyle) |
| iOS simülatöründe açılış | Uygulama açıldı ve 30 saniye sonra hâlâ çalışıyordu (13 Aralık 2026). Karşılama ekranının görüntüsüne en son daha eski kodla bakıldı |
| iOS'ta ekran akışları | Akış testleri simülatörde geçti (13 Aralık 2026), [onay akışı](#onay-akışı) akışları ve arama alarmı dahil; 84 ekran görüntüsü alındı. Alarm ekranlarına 13 Aralık'ta bakıldı; tüm görüntüler en son 12 Aralık'ta incelendi |
| Android derlemesi (debug APK, release APK ve AAB) | Başarılı ([GitHub Actions](#android-doğrulaması-github-actions), 13 Aralık 2026, arama alarmı değişiklikleriyle) |
| Android emülatöründe ekran akışları | 18 akış testi Android 14 emülatöründe geçti (13 Aralık 2026), onay akışı akışları ve arama alarmı dahil; 84 ekran görüntüsü alındı. Alarm ekranlarına 13 Aralık'ta bakıldı (günlükte çökme izi yoktu); tüm görüntüler en son 12 Aralık'ta incelendi |
| Onay akışı ve yönetim paneli | Mock veride widget ve akış testleriyle, iOS simülatöründe ve Android emülatöründe akış testleriyle denendi (onay, red, yeniden gönderme, moderatör yetkisi). Yerel sunucuya karşı sözleşme testleriyle de denendi; gerçek cihazda ve yayındaki bir sunucuda denenmedi |
| Şikâyet, kaldırma ve engelleme | Sunucu, widget ve sözleşme testleriyle denendi; yeni ekranlara web önizlemede gözle bakıldı. Simülatör ve emülatör akışları bu ekranları kapsamaz; gerçek cihazda denenmedi |
| Sunucu (`server/`, .NET 10 + PostgreSQL) | 1922 sunucu testi yerel makinede (Windows) geçti (18 Aralık 2026, güvenlik düzeltmelerinden sonra); GitHub CI'da (Linux) bu sürüm henüz koşmadı, CI'daki son kanıt 1151 test (13 Aralık 2026). `test/contract` altındaki 55 Dart sözleşme testi, demo veriyle açılmış sunucuya karşı yerelde ve CI'da 55/55 geçti. SMS kötüye kullanım korumaları (bekleme, telefon/ağ/genel sınırlar, kilit) canlı sunucuda gerçek eşiklerle denendi (21/21); bu denemede bulunan bir kilitleme açığı kapatıldı. CI'da ([`server.yml`](.github/workflows/server.yml)) Docker imajı da derlendi, Production ayarlarıyla açıldı ve sağlık denetiminden geçti. API 18 Aralık 2026'dan beri gerçek alan adıyla bir VPS'te çalışıyor; gerçek SMS (Verimor) ve gerçek cihaz denenmedi. Ayrıntı: [server/README.md](server/README.md) |
| Arama alarmı | Sunucu, widget ve sözleşme testleriyle yerelde ve CI'da denendi (13 Aralık 2026), ekranlara web önizlemede gözle bakıldı. Kurma, onayda bildirim ve silme ekran akışı testlerindedir. Yalnızca uygulama içi bildirim vardır (push yok). Gerçek cihazda denenmedi |
| Gerçek cihaz, gerçek API | Denenmedi |

Onay akışından önce Android emülatöründen alınan 39 ekran görüntüsü de gözle incelendi: bozuk yerleşim ya da taşma yok, açık/koyu tema ve büyük yazı doğru çiziliyor, günlükte çökme yok. İlk çalıştırmada iki görüntü (`16-ilan-kaldirildi`, `17-ilan-silindi`) Android'de bir kare geriden geliyordu (kapanan onay penceresi hâlâ görünüyordu); bu test aracının ekran yakalama gecikmesiydi, uygulama hatası değildi. Yakalamadan önce bir kare çizip kısa süre bekleyerek giderildi ve görüntülerde yeniden doğrulandı.

Onay akışından önce simülatör ekran görüntüleri gözle incelendi (39 ekran). Bulunan iki kusur (ilan formunda hata yazısının ekran dışında kalması, "İlanlarım" boş durumunun sola kayması) düzeltildi ve düzeltme simülatörde yeniden denenip görüntüde doğrulandı.

Onay akışının ekranları (ilan onayları, inceleme, red sheet'i, moderatörler, durum bandı) ekran akışı testlerinde taşma denetiminden geçer (375×667, koyu tema, yazı ×1 ve ×2). Aynı ekranlar (yazı ×1 ve ×2) iOS simülatörü ve Android emülatörü görüntülerinde de gözle incelendi; giderilen iki büyük yazı kusuru dışında ciddi taşma çıkmadı, küçükleri aşağıdaki listededir.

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

**Maliyet:** [GitHub'ın faturalama sayfasına](https://docs.github.com/en/billing/concepts/product-billing/github-actions) göre (Aralık 2026) ücretsiz planda özel depolar için ayda 12 ABD doları kullanım dahildir, macOS dakikası 0,062 dolardır. Akış testleriyle birlikte macOS işi yaklaşık 11 dakika sürdü (13 Aralık 2026); bu tarifeyle çalıştırma başına yaklaşık 0,68 dolar eder.

### Android

Android Studio ve SDK kurulduktan sonra, emülatör ya da telefon bağlıyken:

```powershell
C:\src\flutter\bin\flutter.bat run
```

Release derlemesi (`flutter build apk --release`) **JDK 21** ister: JDK 17 ile Android Gradle eklentisinin lint adımı çöker (GitHub Actions'ta görüldü). Android Studio'nun kendi JDK'si 21'dir; ayrı JDK kullanıyorsanız 21'i seçin.

#### Release imzası

`android/key.properties` varsa release paketleri oradaki anahtarla, yoksa debug anahtarıyla imzalanır (Google Play debug imzalı paketi kabul etmez). Yükleme anahtarı bir kez üretilir; `keytool` Android Studio ile gelir ve parolayı sorar. Studio başka yere kuruluysa ya da hiç yoksa yolu değiştirin; herhangi bir JDK'nin `bin\keytool.exe` dosyası olur. Anahtar dosyasını ve parolayı yedekleyin, depoya koymayın. `-dname` verilmezse `keytool` adınızı sorar ve yazdığınız bilgi paketin sertifikasına girer.

```powershell
& "C:\Program Files\Android\Android Studio\jbr\bin\keytool.exe" -genkeypair -v -keystore $env:USERPROFILE\upload-keystore.jks -keyalg RSA -keysize 2048 -validity 10000 -alias upload -dname "CN=Servisciler Burada"
```

Ardından `android/key.properties` (git'e girmez) oluşturulur; yolda `/` kullanın, iki parola aynıdır:

```properties
storeFile=C:/Users/KULLANICI/upload-keystore.jks
storePassword=PAROLA
keyAlias=upload
keyPassword=PAROLA
```

### Android doğrulaması (GitHub Actions)

`.github/workflows/android.yml` iki işi ucuz Linux makinesinde, birbirinden bağımsız çalıştırır:

1. **Android derleme:** debug APK, release APK (R8 küçültmesiyle) ve release AAB derlenir; boyutlar iş özetine yazılır.
2. **Android emülatör:** API 34, x86_64, Pixel 2 profilli emülatörde `integration_test/app_flow_test.dart` akışları `flutter drive` ile koşar; ekran görüntüleri ve `logcat` `android-emulator` adlı çıktı olarak saklanır.

Akış testleri `variant: ios` ile yazıldığından Android emülatöründe de iOS davranışını taklit eder; amaç, uygulamanın gerçek Android motorunda ve eklentileriyle açılıp akışları tamamlayabildiğini görmektir. Android'e özgü görünüm ve davranış (geri tuşu, sistem yazı boyutu, klavye) gerçek telefonda denenmelidir. CI'da yükleme anahtarı yoktur: release paketleri debug anahtarıyla imzalanır; AAB bu anahtarı `key.properties` üzerinden alarak [yayın yolunu](#release-imzası) da dener.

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

## Test dağıtımı (TestFlight ve Google Play)

İki iş akışı Actions sekmesinden elle başlatılır (Run workflow, `main` dalı). API adresi (`https://` ile başlayan) **zorunludur**: boş bırakılırsa iş akışı, imzalama sırlarına dokunmadan hata verip durur. Adressiz paket örnek veriyle çalışır (sahte doğrulama kodu 123456, demo yönetici) ve mağazaya gönderilmemelidir; sunucusuz bir deneme için "Telefon paketi" iş akışı (`apk.yml`) vardır. Sürüm numarası iş akışının koşu numarasıdır.
Anahtarlar GitHub'da depo sırrı olarak saklanır, dosyalara yazılmaz. `gh secret set AD` komutu değeri sorar; dosyalar aşağıdaki biçimle kaydedilir.

### TestFlight (iPhone)

Apple [Nisan 2027'den itibaren](https://developer.apple.com/news?id=k1mtkt1k) yüklemelerde iOS 27 SDK ister: o tarihten önce `testflight.yml` içinde `runs-on: xcode-27` yapılmalıdır.

Bir kez:

1. [Apple Developer Program](https://developer.apple.com/programs/enroll/) üyeliği (yıllık 99 ABD doları).
2. developer.apple.com > Certificates, Identifiers & Profiles > Identifiers: `com.serviscilerburada.app` için App ID (Explicit). Ek yetenek seçmeyin.
3. App Store Connect > Apps > yeni uygulama: iOS, ad, ana dil Türkçe, bu paket kimliği ve bir SKU.
4. App Store Connect > Users and Access > Integrations > App Store Connect API: erişim isteyin, sonra **Admin** rollü bir Team Key oluşturun. `.p8` dosyası yalnızca bir kez indirilir; depo klasörünün dışında saklayın. Key ID ve Issuer ID'yi not edin. Team ID, developer.apple.com hesabının Membership bölümündedir.
5. Sırları kaydedin (`AuthKey_KIMLIK.p8` yerine indirdiğiniz dosya):

```powershell
gh secret set APPLE_TEAM_ID --repo onurercan88/servis-ilan
gh secret set ASC_KEY_ID --repo onurercan88/servis-ilan
gh secret set ASC_ISSUER_ID --repo onurercan88/servis-ilan
gh secret set ASC_KEY_BASE64 --repo onurercan88/servis-ilan --body ([Convert]::ToBase64String([IO.File]::ReadAllBytes("$env:USERPROFILE\Downloads\AuthKey_KIMLIK.p8")))
```

Her sürümde:

1. Actions > **TestFlight yüklemesi** > Run workflow.
2. Şifreleme sorusu `Info.plist` içindeki `ITSAppUsesNonExemptEncryption = false` ile yanıtlanır (yalnızca standart HTTPS; beyan size aittir). Bu yanıt uygulamanın **Fransa'da dağıtılmamasına** dayanır: mağaza yayınından önce App Store Connect > Pricing and Availability bölümünden Fransa'yı çıkarın. Fransa eklenecekse anahtarı kaldırın ve Fransız şifreleme beyanını yükleyin.
3. Dahili gruba test edecekleri ekleyin. Dahili testçi App Store Connect kullanıcınız olmalıdır (en çok 100) ve Apple incelemesi yoktur. Bağlantıyla davet (dış test) inceleme ister; ondan önce deneme yazıları ve taslak metinler kaldırılmalıdır.

### Google Play dahili test (Android)

Bir kez:

1. Play Console hesabı (bir kez 25 ABD doları; kimlik doğrulaması ve gerçek bir Android telefon ister).
2. Play Console'da uygulamayı oluşturun; paket adı tam olarak `com.serviscilerburada.app` olmalıdır (sonradan değiştirilemez).
3. [Yükleme anahtarını](#release-imzası) (takma ad `upload`) üretin ve sırları kaydedin:

```powershell
gh secret set ANDROID_KEYSTORE_BASE64 --repo onurercan88/servis-ilan --body ([Convert]::ToBase64String([IO.File]::ReadAllBytes("$env:USERPROFILE\upload-keystore.jks")))
gh secret set ANDROID_KEYSTORE_PASSWORD --repo onurercan88/servis-ilan
```

Her sürümde:

1. Actions > **Google Play paketi** > Run workflow; bitince `servisciler-aab` çıktısını indirip zip'i açın (3 gün saklanır).
2. Play Console > Testing > Internal testing > yeni sürüm: `app-release.aab` dosyasını yükleyin. Testers sekmesinde e-posta listesi oluşturup davet bağlantısını gönderin.
3. Telefonda elle kurulmuş deneme APK'sı varsa önce kaldırılmalıdır (imzaları farklıdır).

İsteğe bağlı otomatik yükleme (ilk paket elle yüklendikten sonra): Google Cloud'da bir proje açıp **Google Play Android Developer API**'yi etkinleştirin, bir hizmet hesabı ve JSON anahtarı oluşturun; Play Console > Users and permissions bölümünde hizmet hesabının e-postasını davet edip test kanalına sürüm yayınlama izni verin. JSON dosyasını depo klasörünün dışında saklayın, `PLAY_SERVICE_ACCOUNT_BASE64` sırrına kaydedin (`DOSYA.json` yerine indirdiğiniz dosya) ve akışı **Dahili teste yükle** işaretli çalıştırın. Uygulama henüz Google onayından geçmediyse **taslak** işaretli kalır ve sürüm Play Console'dan yayınlanır.

```powershell
gh secret set PLAY_SERVICE_ACCOUNT_BASE64 --repo onurercan88/servis-ilan --body ([Convert]::ToBase64String([IO.File]::ReadAllBytes("$env:USERPROFILE\Downloads\DOSYA.json")))
```

## Demo hesaplar

SMS gönderilmez. Doğrulama kodu her zaman **123456**'dır.

| Rol | Telefon |
| --- | --- |
| Firma | 0500 000 00 01 |
| Şoför / araç sahibi | 0500 000 00 02 |
| Hostes | 0500 000 00 03 |
| Yönetici (admin; firma hesabı "Servisciler Burada Yönetimi") | 0500 000 00 00 |
| Moderatör (hostes hesabı "Zeynep Aksoy") | 0500 000 00 04 |

Giriş ekranındaki demo düğmeleri numarayı doldurur. Demo veride onay bekleyen 3 ilan ve sahibine sebebiyle bildirilmiş 1 onaylanmayan ilan (Şoför demo) vardır; ilk açılışta yönetici hesabıyla girip **Hesabım > Yönetim** bölümünden deneyebilirsiniz. Yeni bir numarayla üye de olabilirsiniz; giriş yapmadan ilanlara göz atmak da mümkündür.

## Ekranlar ve özellikler

- Karşılama, üç büyük kartla rol seçimi, telefon + SMS kodu ile üyelik ve giriş
- Ana sayfa: seçili il, bildirimler, arama, 6 kategori, yeni / bölgedeki / öne çıkan ilanlar
- Üç adımlı ilan verme (tip → ayrıntılar → ön izleme), ile göre çoklu ilçe seçimi
- Arama ve birbirini bozmayan filtreler; birden fazla ilçe birlikte aranabilir
- İlan detayı: Ara, WhatsApp, favori, şikâyet, ilan sahibini engelleme; firma profili
- Arama alarmı: aranan süzgece uyan yeni ilan yayınlanınca uygulama içi bildirim ([Arama alarmı](#arama-alarmı))
- Hesabım: profil, ilanlarım (düzenle, yayından kaldır, yeniden yayınla, uzat, sil; "Onay bekleyen" ve "Onaylanmayan" süzgeçleri), favoriler, engellediklerim, bildirimler, ayarlar, yardım
- İlan onayı: yeni ilan önce incelenir; sahibi durumu ve red sebebini görür ([Onay akışı](#onay-akışı))
- Yönetim (yalnızca yetkililere): İlan onayları (onayla / sebep yazarak reddet), Şikâyetler (yayından kaldır ya da kapat), Moderatörler ve Engellenen hesaplar (yalnızca yönetici) ([Şikâyet, kaldırma ve engelleme](#şikâyet-kaldırma-ve-engelleme))
- Yumuşak tasarım (Nunito yazı tipi), açık / koyu tema ve sistem yazı boyutu desteği ([Tasarım](#tasarım))

İlanlar onaylandıktan sonra 14 gün yayında kalır; süre dolmadan veya dolduktan sonra uzatılabilir.

## Tasarım

Görünüm sıcak, sakin ve yuvarlaktır (yumuşak tema). Tasarım yalnızca görünümü değiştirdi; metinler, yollar ve özellikler aynı kaldı.

- **Yazı tipi:** Nunito (yuvarlak uçlu, Türkçe karakterleri destekler). Tek dosyalık değişken font `assets/fonts/Nunito-wght.ttf` olarak uygulamayla gelir ve `pubspec.yaml`'da kayıtlıdır. Başlıklar kalın (w700 / w800), gövde w500; harf aralığı normaldir.
- **Renk:** sakin, yumuşak mavi birincil renk; arka plan hafif soğuk gri-mavi. Seçili çip, rozet, durum etiketi ve ikon zeminleri pastel "tonal" kaplardır. Durum (onay bekliyor, onaylandı, onaylanmadı, öne çıkan, WhatsApp, hata) yalnızca renkle değil, metin ve simgeyle de verilir. Koyu tema saf siyah değil yumuşak lacivert-gridir; gölge yerine bir ton açık yüzey kullanır.
- **Şekil:** kartlar 22, girişler 16, diyaloglar 24, alt sayfalar üstte 28 yarıçaplıdır; düğmeler ve çipler hap biçimlidir; alt gezinmede hap gösterge vardır. Kartlar sert kenarlık yerine dağınık, hafif gölge taşır. Hiçbir bileşende sabit yükseklik yoktur (yazı ×2'de taşma olmaz); dokunma hedefleri en az 44×44'tür.
- **Kontrast:** normal metin en az 4,5:1, büyük metin ve arayüz bileşenleri en az 3:1 (açık ve koyu temada); `test/theme_test.dart` bunu hesaplar. Bileşen sınırı olarak giriş alanı ve çip çerçevelerinin sayfa, kart, diyalog ve dolgu rengine karşı oranı da sınanır: alan dolgusu yüzeyden yalnızca ~1,1:1 ayrıştığından alan ve çip, `outline` renginde 1 px çerçeve taşır; seçili çipte birincil renkli çerçeve, tonal dolgu ve onay simgesi birlikte bulunur.
- **Giriş alanları:** Yüzen etiket her zaman dolgunun içinde, değerin üstünde durur (`lib/core/theme/soft_input_border.dart`); çerçeve çizgisine oturup üstteki başlığa sokulmaz. Çip grupları satır arasında ek boşluk bırakmaz (çipin 48 px dokunma alanı zaten pay verir); İlanlarım'daki durum çipleri tek satırda yatay kayar.
- **Kod:** değerler `lib/core/theme/` altındadır (`app_colors.dart` renk ve tonal çiftler, `app_tokens.dart` yarıçap / boşluk / gölge, `app_typography.dart`, `app_theme.dart`). Pastel ortak bileşenler `lib/shared/widgets/tonal.dart` dosyasındadır (`TonalIcon`, `TonalLabel`, `SoftBottomBar`). Ekranlar renk ya da yarıçapı sabit yazmaz, temadan okur. Kalan birkaç sabit gerekçesiyle kodda yorumludur: logonun marka geçişi ve beyaz simgesi, WhatsApp düğmesinin markaya özgü yeşili.
- **Lisans:** Nunito, SIL Open Font License 1.1 ile dağıtılır; telif: The Nunito Project Authors (<https://github.com/googlefonts/nunito>). Lisans metni `assets/fonts/OFL.txt` dosyasındadır ve yazı tipi dosyasıyla birlikte durmalıdır.

**Doğrulanmayanlar (yumuşak tasarım):**

- Gerçek cihazda (iPhone, Android telefon) denenmedi: dokunma duyarlılığı, gölge ve yazı tipi görünümü ekranda gözle değerlendirilmedi.
- Web'deki gözle kontrol Chrome tabanlı bir tarayıcı bölmesinde (390×844) yapıldı; iOS'un kendi sistem yazı tipi yedeği, Dynamic Type ve Cupertino geçişleri bu yolla görülmez. Büyük yazı (×2) web'de gözle incelenmedi; simülatör ve emülatör görüntülerinde incelendi.
- Taşma testleri varsayılan test yazı tipiyle (Ahem, Nunito'dan geniştir) çalışır. Nunito ile de ayrıca bir kez koşuldu (ekran akışı ve yönetim testleri); taşma çıkmadı.

**Bilinen küçük eksikler (bağımsız inceleme bulguları, düzeltilmedi):** Hepsi düşük önemde; "Önceden vardı" diye işaretlenenler tasarımdan bağımsızdır.

- Hesabım ekranındaki sayaçlar veri gelene kadar 0 gösterir, sonra gerçek değere atlar.
- Alt gezinmede "İlan Ver" seçiliyken simgeden değil yalnızca etiketin kalınlığından anlaşılır.
- OTP ekranındaki "Tekrar gönder (… sn)" gibi devre dışı metinler Material varsayılanıyla %38 opaklıkta çizilir; geri sayım zor okunur.
- Nunito'nun küçük x-yüksekliği nedeniyle 11-12 punto metinler (rozet, tarih, gezinme etiketi) gözle biraz daha küçük okunur.
- Büyük yazıda bildirim ve filtre simgesindeki rozet etiketi 48×48 düğmedeki simgeyi örter; 375 px genişlikte iki satıra inen kategori etiketinin simge kutusu komşularından yukarıda kalır; başka yerlerdeki çok satırlı hap düğmelerin (yazı ×2'de) metni yuvarlak uçlara yakın kalabilir (filtre sayfasındaki düğme alt alta dizilerek giderildi).
- Simülatör ve emülatör görüntülerinden (12 Aralık 2026): İlanlarım kartında dört eylem düğmesi (Düzenle, Süreyi uzat, Yayından kaldır, Sil) dar ekranda iki satıra bölünür ve "Sil" ikinci satırda kalır; yazı ×2'de arama ve başlık alanlarının ipucu metni "…" ile kesilir, Hesabım sayaçları hap biçimini kaybeder; üyelik formunda onay kutusu ile etiketi arasındaki boşluk ve alttaki bağlantıların girintisi form kenarıyla hizalı değildir.
- Kartlar tema gölgesi olarak Material'ın yükselti-2 gölgesini kullanır (`AppShadows.card` kartlarda kullanılmıyor); görünüm yumuşaktır ama yönergedeki dağınık gölge değeri birebir uygulanmadı.
- Önceden vardı: tüm uygulamayı saran dokunma algılayıcısı kök düğüme etiketsiz bir "dokun" eylemi ekler (`lib/app.dart`); ana sayfada logo, uygulama adı ve şehir seçici tek bir grup olarak okunur; hareket azaltma tercihi (`disableAnimations`) okunmaz (yalnızca hatalı alana kaydırma animasyonu var); "İlan başlığı" alanının ekran okuyucu etiketi yoktur (ipucu metni okunur).
- Testlerin tamamı Ahem ile koşar; gerçek Nunito ile koşulunca yönetim ekranları testlerinden biri, alt sayfa kısaldığı için kırılır (uygulama hatası değil, test düzeneği).

## Onay akışı

İlan verildiğinde yayınlanmaz, **onaya gider**. Yönetici ya da moderatör onaylar veya sebep yazarak reddeder; sahibine bildirim gider.

| Durum | Anlamı |
| --- | --- |
| Onay bekliyor (`pending`) | Yeni ya da düzenlenmiş ilan; yetkili kararını bekler |
| Onaylandı (`approved`) | Yayında; 14 günlük süre onay anında başlar |
| Onaylanmadı (`rejected`) | Sebep sahibine bildirilir; ilan düzenlenip yeniden gönderilebilir |

- **Görünürlük:** Onaylanmamış ilan ana sayfada, aramada, il ve firma sayfalarında, öne çıkanlarda ve favorilerde görünmez; başkası için "bulunamadı" demektir. Yalnızca sahibi (İlanlarım, ilan detayı) ve yetkililer görür. Onaylanmamış ilanda Ara, WhatsApp, favori ve şikâyet yoktur.
- **Süre:** 14 gün **onay anında** başlar, beklerken işlemez. "Süreyi uzat" ve "Yeniden yayınla" yalnızca onaylı ilanda çalışır; yayından kaldırma ve silme her durumda mümkündür.
- **Düzenleme:** İçeriği değişen ilan yeniden onaya gider ve onaylanana kadar yayında görünmez. Onaylanmayan ilanda detaydaki "Düzenle ve yeniden gönder" aynı yolu kullanır. Yalnızca iletişim izni kapatılırsa (rızayı geri alma) ilan yayında kalır; izni açmak içerik değişikliği sayılır.
- **Yetkililer:** *Yönetici* (admin) ve *moderatör*. İkisi de ayrı hesap türü değildir; normal bir hesaba (firma, şoför, hostes) bağlı `staffRole` yetkisidir. Moderatör yetkisini yalnızca yönetici verir ve alır (Hesabım > Yönetim > Moderatörler; telefon numarası ya da adla kullanıcı aranır). Yönetici yetkisi uygulamadan verilmez ya da alınmaz, sunucuda atanır.
- **Kendi ilanı:** Yöneticinin ilanı onaysız yayınlanır. Moderatörün ilanı onaya düşer ve kendi ilanını onaylayamaz ya da reddedemez; başka bir yetkili karar verir.
- **Red sebebi zorunludur** (kırpıldıktan sonra 5-300 karakter). Hazır sebepler (telefon numarası içeriyor, eksik ya da yanıltıcı bilgi, uygunsuz içerik, tekrar eden ilan, diğer) alanı doldurur, istenirse düzenlenir.
- **Bildirimler** (uygulama içi; ayarlardan kapatılamaz): "İlanınız onaylandı" (“{başlık}” ilanınız yayına alındı. 14 gün görünecek.), "İlanınız onaylanmadı" (… Sebep: {sebep}; dokununca ilana gider), "Moderatör yetkisi verildi" ve "Moderatör yetkiniz kaldırıldı".
- **Yetki kontrolü sunucuda yapılmalıdır.** Arayüz yetkisizlere Yönetim bölümünü göstermez ve yetkisiz adreslerde ana sayfaya yönlendirir, ama bu güvenlik sağlamaz. Mock bunu taklit eder; yetkisiz çağrı `forbidden` hatası verir.

## Şikâyet, kaldırma ve engelleme

- **Yayından kaldırma:** Yetkili (moderatör ya da yönetici), ilan detayındaki yetkili menüsünden ya da Şikâyetler listesinden yayındaki ilanı sebep yazarak kaldırır (sebep 5-300 karakter). İlan "Onaylanmadı" olur, listelerden çıkar, sahibine "İlanınız yayından kaldırıldı" bildirimi (sebebiyle) gider; sahibi düzenleyip yeniden onaya gönderebilir. Yetkili kendi ilanını bu yolla kaldıramaz.
- **Şikâyetler:** Hesabım > Yönetim > Şikâyetler, açık şikâyeti olan onaylı ilanları (süresi dolmuş ya da sahibince çekilmiş olsa da: yeniden yayınlanabilir) en uzun süredir bekleyen önce gösterir: sebep, not, tarih ve sayı. Şikâyet edenin kimliği gösterilmez. Yetkili ilanı kaldırır ya da şikâyeti kapatır. Kapatılan şikâyeti aynı kişi aynı ilan için yeniden açamaz. İlan kaldırılınca (ya da reddedilince) açık şikâyetleri kapanır. Şikâyet ilanı kendiliğinden gizlemez.
- **Hesap engeli (yalnızca yönetici):** İlan detayından bir hesap engellenir, Hesabım > Yönetim > Engellenen hesaplar'dan geri alınır. Engellenen hesabın oturumu kapanır, giriş yapamaz, ilanları görünmez, moderatör yetkisi alınır (engel kalkınca geri verilmez). Yönetici hesabı engellenemez.
- **Kullanıcının kullanıcıyı engellemesi:** İlan detayındaki "Bu ilan sahibini engelle" ile. O kişinin ilanları engelleyene listelerde, aramada, firma sayfasında ve favorilerde görünmez; Hesabım > Engellediklerim'den geri alınır. **Tek yönlüdür:** engellenen kişi engelleyenin ilanlarını görmeye ve arayabilmeye devam eder, kendisine bildirim gitmez. Uygulama içi mesajlaşma olmadığı için iletişim telefon üzerindendir; uygulama gelen aramayı engellemez.

## Arama alarmı

- **Kurma:** İlan Ara ekranında süzgeç ya da arama metni seçiliyken "Bu arama için haber ver". Ayrı bir form yoktur. Hesabım > Ayarlar > "Haber verilecek aramalar" listeler ve siler. Kullanıcı başına en çok 3 alarm; aynı süzgeç ikinci kez eklenmez. Misafire giriş penceresi açılır.
- **Ne zaman:** İlan **onaylandığında** (yöneticinin ilanında yayınlanınca; yayından kaldırılmışken onaylanan ilanda yeniden yayınlanınca), ilan başına bir kez. Düzenlenip yeniden onaylanan ilan tekrar duyurulmaz. Kendi ilanınız ve engellediğiniz kişilerin ilanları sayılmaz.
- **Eşleşme:** Aramayla aynı kurallar. "Yeni eklenenler" süzgeci alarmda yok sayılır.
- **Bildirim:** Bildirimlerim'de "Aramanıza uygun yeni ilan"; dokununca ilan açılır. Okunmamış bir eşleşme bildirimi varken yenisi eklenmez, o güncellenir ("Birden fazla yeni ilan…"). Ayarlardaki "Yeni ve aramama uygun ilanlar" kapalıysa listede gösterilmez.
- **Sınır:** Telefon bildirimi (push) henüz yoktur; bildirim uygulama açılınca görülür.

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

**Yazı tipi:** Nunito (SIL Open Font License 1.1; telif: The Nunito Project Authors). Paket değil, depodaki bir dosyadır: `assets/fonts/Nunito-wght.ttf`, lisans metni `assets/fonts/OFL.txt`. Ayrıntı: [Tasarım](#tasarım).

## Klasör yapısı

```
lib/
  core/          ayarlar, tema (renk, yarıçap, gölge, Nunito), yönlendirme, il/ilçe verisi, yardımcılar
  models/        veri modelleri
  services/      HTTP istemcisi, güvenli depolama, arama/WhatsApp, fotoğraf seçme
  repositories/  arayüzler
    mock/        cihazda çalışan sahte uygulama ve örnek veriler
    api/         REST API uygulaması
  providers/     Riverpod sağlayıcıları
  features/      auth, home, search, listings, favorites, notifications, profile, admin (ilan onayı, moderatörler), shell
  shared/widgets ortak bileşenler (kart, form alanları, pastel tonal etiket ve simge, onay rozetleri)
assets/fonts/    Nunito yazı tipi ve lisansı
test/            veri, API, onay (moderasyon), tema (kontrast, yazı tipi) ve ekran akışı testleri
```

Ekranlar veriye yalnızca `providers/` üzerinden ulaşır; veri akışı mock ve API modunda aynıdır (ekranlar moda yalnızca demo düğmeleri ve deneme modu notu için bakar).

## Modeller

- `Account`: oturum sahibi. Rolüne göre `User`, `Company`, `Vehicle`, `DriverProfile`, `HostessProfile` bilgilerini taşır. `User.staffRole` (`none`, `moderator`, `admin`) yetkiyi belirtir.
- `Listing`: ilan. **Telefon numarası içermez.** Onay bilgisini taşır: `moderation` (`ModerationStatus`: `pending`, `approved`, `rejected`), `rejectionReason`, `submittedAt`, `reviewedAt`, `reviewedByName`. `stateAt(now)` onay beklerken `pending`, reddedilmişse `rejected`, aksi hâlde yayında / süresi dolmuş / kaldırılmış döner.
- `ListingDetails`: `sealed` sınıf; altı ilan tipinin her biri için ayrı alt sınıf (araç / şoför / hostes aranıyor, aracımla / şoför olarak / hostes olarak iş arıyorum). Eksik tip derleme hatası verir.
- `ListingInput`, `ContactPreference`, `ContactInfo`: ilan girişi ve iletişim izni.
- `SearchFilter`: arama ölçütleri; `toQuery()` ile API sorgusuna dönüşür.

Sunucuya gidip gelen modellerde `toJson` / `fromJson` hazırdır.

## Gerçek API'ye geçiş

### Sunucu

Sunucu `server/` klasöründedir (ASP.NET Core 10 + PostgreSQL 17; mimari `server/ARCHITECTURE.md`, çalıştırma, ayarlar, SMS maliyet koruması, Docker ve OVH VPS kurulumu `server/README.md`). Yerelde `cd server && dotnet run --project ServisIlan.Api --urls http://localhost:5290` ile açılır (`Seed:Demo=true` ile bu uygulamanın sahte verisinin aynısı yüklenir; geliştirmede SMS kodu `123456`), ardından `flutter test test/contract --dart-define=SERVER_URL=http://localhost:5290` istemcinin gerçek API sınıflarını ona karşı sınar. Bu test tek adresten onlarca hesap açtığı için sunucu gevşetilmiş sınırlarla başlatılmalıdır ([ayarlar](server/README.md#dart-sözleşme-testini-yerel-sunucuya-karşı-çalıştırma)).

### Uygulama tarafı

Hedef mimari: **mobil uygulama → ASP.NET Core Web API → PostgreSQL** (OVHCloud VPS). Mobil uygulama veritabanına doğrudan bağlanmaz; dosyalar da API üzerinden yüklenir.

```powershell
C:\src\flutter\bin\flutter.bat run --dart-define=USE_API=true --dart-define=API_BASE_URL=https://api.ornek.com
```

Veri kaynağı `lib/providers/repository_providers.dart` dosyasında seçilir. API modunda ayrıca açılışta oturum `GET /api/users/me` ile geri yüklenir; uygulama arka plandan dönünce veriler yeniden istenir; ilan detayı, firma profili ve favoriler ekran kapanınca bellekte tutulmaz. Ana sayfa, arama, ilanlarım, favoriler ve bildirimler aşağı çekilerek yenilenir. Yenileme başarısız olursa ekrandaki veri kalır; arama filtresi, il ya da hesap değiştiyse eski veri yerine hata gösterilir.

API sınıfları şu sözleşmeyi bekler (sahte bir ağ bağdaştırıcısıyla ve yerel `server/` sunucusuna karşı `test/contract` ile sınandı; yayındaki bir sunucuyla denenmedi):

| Alan | Uç noktalar |
| --- | --- |
| Kimlik | `POST /api/auth/otp` `{phone}` · `POST /api/auth/login` `{phone, code}` → `{token, account}` · `POST /api/auth/register` (kayıt bilgileri + `code`) → `{token, account}` · `POST /api/auth/logout` (yalnızca bu cihazın oturumu, 204) · `POST /api/auth/logout-all` (kullanıcının tüm cihazlardaki oturumları, bu istek dahil, 204; 401 oturumsuz; yanıtı kaybolup yeniden denenen çağrıda 401 gelirse istemci bunu başarı sayar, anahtar zaten geçersizdir) |
| Kullanıcı | `GET` / `PUT` / `DELETE /api/users/me` |
| Firma | `GET /api/companies/{id}` · `GET /api/companies/{id}/listings` |
| İlan | `GET /api/listings` (`province`, `featured`, `limit`) · `GET /api/listings/mine` · `GET /api/listings/{id}` · `POST /api/listings` · `PUT` / `DELETE /api/listings/{id}` |
| İlan işlemleri | `POST /api/listings/{id}/unpublish` · `/renew` · `/reports` · `GET /api/listings/{id}/contact` |
| Arama | `GET /api/search/listings` (`q`, `type`, `province`, `district`, `vehicleType`, `capacityMin`, `capacityMax`, `timeBand`, `experience`, `onlyNew`, `salaryMin`, `salaryMax`) |
| Onay (moderatör ve yönetici) | `GET /api/moderation/listings?status=pending` (en eskiden yeniye) · `GET /api/moderation/count` → `{ "count": 3 }` · `POST /api/moderation/listings/{id}/approve` `{submittedAt}` · `POST /api/moderation/listings/{id}/reject` `{reason, submittedAt}` |
| Kaldırma ve şikâyet (moderatör ve yönetici) | `POST /api/moderation/listings/{id}/remove` `{reason, submittedAt}` · `GET /api/moderation/reports` · `GET /api/moderation/reports/count` → `{ "count": 1 }` · `POST /api/moderation/listings/{id}/reports/dismiss` `{until}` |
| Yönetici | `GET /api/admin/moderators` · `GET /api/admin/users?query=` · `PUT /api/admin/users/{id}/moderator` `{enabled}` · `GET /api/admin/users/blocked` · `PUT /api/admin/users/{id}/blocked` `{enabled}` |
| Kullanıcı engeli | `GET /api/blocks` → `[{userId, name, blockedAt}]` · `PUT` / `DELETE /api/blocks/{userId}` |
| Arama alarmı | `GET /api/saved-searches` → `[{id, criteria, createdAt}]` · `POST /api/saved-searches` (gövde: arama parametreleri) · `DELETE /api/saved-searches/{id}` |
| Favoriler | `GET /api/favorites` · `GET /api/favorites/ids` · `PUT` / `DELETE /api/favorites/{id}` |
| Bildirimler | `GET /api/notifications` · `POST /api/notifications/{id}/read` · `POST /api/notifications/read-all` |
| Dosya | `POST /api/files` (multipart, alan adı `file`) → `{url}` |

- Oturum açıldıktan sonraki istekler `Authorization: Bearer <token>` başlığı taşır.
- Hata yanıtları, doğrulama (400) ve sunucu (500) hataları dahil, `{ "code": "...", "message": "..." }` gövdesi döndürür; `message` Türkçe ve kullanıcıya gösterilebilir olmalıdır. `message` yoksa uygulama durum koduna göre kendi metnini gösterir.
- Kayıtsız numarayla girişte `404` ve `code: "not_found"`, hatalı SMS kodunda `400` ve `code: "invalid_otp"` beklenir.
- `/api/auth/` dışındaki anahtarlı bir istek `401` alırsa uygulama anahtarı siler ve oturumu kapatır.
- Açılışta `GET /api/users/me` `401`, `403` (`code: "forbidden"`) ya da `404` (`code: "not_found"`) dönerse anahtar silinir (silinen ya da engellenen hesap). Sunucuya ulaşılamazsa ya da başka bir hata dönerse oturum son bilinen hesapla sürer. Dönen JSON nesnesi hesap olarak okunamazsa anahtar silinir.
- Yetki başka cihazdan değişebilir; bu yüzden `GET /api/users/me` açılışın yanında uygulama arka plandan dönünce, okunmamış bir yetki bildirimi (`staffRoleChanged`) listede görününce ve `/api/moderation/*` ya da `/api/admin/*` uçları `403` döndürünce yeniden çağrılır. Yanıttaki `staffRole` değiştiyse Hesabım'daki Yönetim bölümü ve yönetim yolları uygulama yeniden açılmadan açılır ya da kapanır. Ağ hatası, `401` dışındaki hatalar ve boş yanıt oturuma dokunmaz.
- `POST /api/listings`, `PUT /api/listings/{id}`, `unpublish`, `renew` ve `PUT /api/users/me` güncel nesnenin tamamını döndürür (`204 No Content` değil).
- Aramada `district` yinelenebilir (`district=a&district=b`; ASP.NET Core'da `string[] district`). Seçilen ilçelerden birini kapsayan ya da ilçe listesi boş olan (ilin tamamı) ilan eşleşir.
- Yetkisiz istek `403` (`code: "forbidden"`), zaten değerlendirilmiş ya da onay beklemeyen ilan `409` (`code: "invalid_state"`), geçersiz red sebebi `400` (`code: "invalid_reason"`) döner.
- `submittedAt` yetkilinin ekranda gördüğü değerdir. İlan bu arada yeniden gönderilmişse sunucu `409` (`code: "conflict"`) döner; uygulama ilanı yeniler ve karar yeniden verilir.
- Sınır yanıtları: çok sık istek `429` (`rate_limited`), SMS gönderilemiyor ya da genel SMS tavanı doldu `503` (`sms_unavailable`; tavan dolduysa `Retry-After` ile), açık ilan ya da favori sınırı `409` (`limit_reached`), aynı ilanın tekrarı `409` (`duplicate_listing`), kayıtlı numarayla üyelik `409` (`phone_taken`). Uygulama `message` metnini gösterir. Eşikler: [server/README.md](server/README.md#kötüye-kullanım-ve-maliyet-koruması).
- `approve` ve `reject` güncel ilanı, `PUT .../moderator` güncel `User` nesnesini döndürür. `GET /api/admin/moderators` önce yöneticileri, sonra moderatörleri (ada göre) `User` olarak, telefon BİLEREK maskesiz döner (engelli listesi ve gerçekten değişen hesabın `PUT` yanıtı da öyle; zaten o durumda olan hesaba verilen "değişiklik yok" yanıtında telefon maskelidir). `GET /api/admin/users?query=` telefon rakamlarıyla (başında `0` ya da `+90` olabilir) ya da ad / firma adı parçasıyla en çok 20 `Account` döner; yöneticiler `staffRole` ile görünür. Sonuçlardaki `phone` MASKELİDİR (`5** *** ** 67`); yalnızca sorgu tam bir 10 haneli numaraysa açık gelir. Her arama sunucuda denetim kaydına yazılır (sorgu metni olmadan). Zaten o roldeki kullanıcıya `PUT .../moderator` bir şey yapmaz ve bildirim göndermez; yönetici hesabında `403` verir.
- `remove` güncel ilanı döndürür; yalnızca onaylı ilanda çalışır (aksi `409` `invalid_state`), kendi ilanında `403`. `submittedAt` onay ve reddeki gibidir: ilan bu arada yeniden gönderilmişse `409` (`conflict`).
- `GET /api/moderation/reports` → `[{ listing, reportCount, reports: [{reason, note, createdAt}] }]`: en uzun süredir bekleyen şikâyeti olan ilan önce, ilan başına en yeni 20 şikâyet (`reportCount` hepsini sayar), şikâyet edenin kimliği yok. `dismiss` `204` döner; `until` verilirse (ekrandaki en yeni şikâyetin zamanı) sonradan gelen şikâyet açık kalır.
- `PUT .../blocked` güncel `User` nesnesini döndürür; `GET .../users/blocked` `User` listesi döner.
- `PUT` / `DELETE /api/blocks/{userId}` `204` döner ve tekrarlanabilir. Kendini engelleme `400`, olmayan kullanıcı `404`, en çok 500 engel (aşılırsa `409` `limit_reached`). `name`, ilanlarda görünen addır (firma adı ya da kısaltılmış ad).
- `POST /api/saved-searches` kaydı (`200`) döndürür; aynı süzgeç zaten varsa onu döndürür. `criteria` alan adları arama parametreleriyle aynıdır (`onlyNew` yoktur, `district` dizidir, seçilmeyen alan `null`). Hiç koşul yoksa `400`, 3 alarm doluyken yenisi `409` (`limit_reached`). `DELETE` `204` döner ve tekrarlanabilir.
- Anlık (push) bildirim henüz yoktur; uygulama içi bildirim listesi hazırdır.

### Veri biçimi

- Kimlikler metindir (`"l-1"`; sayı değil).
- Enum değerleri camelCase metin olarak gider ve döner (`"driver"`, `"vehicleWanted"`, `"published"`): `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`. Sayı ya da PascalCase kabul edilmez; uygulama tanımadığı değerde hata verir.
- Ücretler tam sayı TL'dir (1 ile 1.000.000 arası). Telefon ülke kodu olmadan 10 hanedir (`5000000001`).
- `startTime` / `endTime` `HH:mm` biçimindedir. Zaman damgaları UTC ISO-8601'dir (`2026-12-11T09:00:00Z`). `details.startDate` yalnızca tarihtir (`yyyy-MM-dd`; sunucuda `DateOnly`).
- Her ilan yanıtında `contact: { allowCall, allowWhatsApp }` bulunur.
- Onay alanları: `moderation` (`"pending"`, `"approved"`, `"rejected"`), `rejectionReason`, `submittedAt` (en son onaya gönderilme), `reviewedAt`, `reviewedByName` (karar vereni gösteren kısa ad, örn. `"Zeynep A."`). Alan yoksa uygulama `approved` sayar; `submittedAt` yoksa `createdAt` kullanılır. Onay beklerken ve reddedilmişken `publishedAt` / `expiresAt` yer tutucudur, onayda yeniden yazılır; uygulama bunları yalnızca onaylı ilanda gösterir.
- `User` nesnesinde `staffRole` (`"none"`, `"moderator"`, `"admin"`) bulunur; yoksa `none` sayılır.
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
  "moderation": "approved",
  "rejectionReason": null,
  "submittedAt": "2026-12-11T08:30:00Z",
  "reviewedAt": "2026-12-11T09:00:00Z",
  "reviewedByName": "Zeynep A.",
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
- `GET /api/favorites` süresi dolan ve yayından kaldırılan ilanları da doğru `status` ve `expiresAt` ile döndürür; uygulama bunları durum etiketiyle gösterir. Onaylanmamış ilanı döndürmez.
- **Yetki sunucuda denetlenir.** `/api/moderation/*` yalnızca moderatör ve yöneticiye, `/api/admin/*` yalnızca yöneticiye açıktır (aksi `403`). Rol veritabanından okunur; istemciden gelen `staffRole` (kayıt ve `PUT /api/users/me` dahil) yok sayılır. Arayüzdeki gizleme güvenlik sağlamaz.
- **Onaylanmamış ilan gizlidir.** `moderation` değeri `approved` olmayan ilan genel listelerde (`/api/listings`, arama, firma ilanları, öne çıkanlar) dönmez. `GET /api/listings/{id}` onaylanmamış ilanı yalnızca sahibine ve yetkililere verir, diğerlerine `404` döner; `/contact` onaylanmamış ilan için `404` verir. `GET /api/listings/mine` her durumu içerir.
- **Yaşam döngüsü:** Yeni ilan `pending` başlar (sahibi yönetici ise doğrudan `approved`). İçerik değişince `PUT` ilanı `pending` yapar, `rejectionReason` ve `reviewedAt` temizlenir, `submittedAt` güncellenir. Yalnızca `contact` izinleri kapatılırsa bunların hiçbiri değişmez (reddedilmiş ilan hariç). İstemcinin gönderdiği `moderation`, `publishedAt`, `expiresAt` yok sayılır. `renew` ve yeniden yayınlama yalnızca `approved` ilanda çalışır (aksi `409`).
- **Karar:** `approve` ilanı yalnızca `pending` iken kabul eder (aksi `409`) ve `publishedAt = şimdi`, `expiresAt = şimdi + 14 gün` yazar. `reject` sebebi kırpıp 5-300 karakter arasında doğrular. Yetkili kendi ilanına karar veremez (`403`). Karar, sahibine bildirimle (metinler [Onay akışı](#onay-akışı) bölümünde) aynı işlemde kaydedilir.
- **Kaldırma ve şikâyet** uçları yalnızca moderatör ve yöneticiye, **hesap engeli** yalnızca yöneticiye açıktır. Engellenen hesabın anahtarları iptal edilir, ilanları genel listelerde ve detayda (sahibi ve yetkililer dışında) görünmez, SMS kodu gönderilmez.
- **Kullanıcı engeli** sunucuda süzülür: oturumlu isteklerde `/api/listings`, arama, firma ilanları ve favoriler engellenen kişinin ilanlarını döndürmez. İlan detayı ve `/contact` etkilenmez (engel tek yönlüdür). Hesap silinince iki yöndeki engel kayıtları silinir.
- **Arama alarmı** sunucuda eşleştirilir: ilan yayına girince, ilan başına bir kez, aramayla aynı süzme kurallarıyla. İlan sahibine, sahibi engellemiş olanlara ve etkin olmayan hesaplara bildirim yazılmaz. Hesap silinince alarmlar da silinir.
- Her karar, kaldırma, şikâyet kapatma, engel ve yetki değişikliği denetim kaydına yazılmalıdır (kim, ne zaman, hangi ilan ya da kullanıcı).

## Gizlilik ve KVKK

- İletişim izinleri (telefonla arama, WhatsApp) ilan verirken varsayılan olarak **kapalıdır**. Numara ekrana yalnızca arama onayı varsa yazılır.
- İlan başlığına, güzergâha, açıklamaya ve ad alanlarına telefon numarası yazılamaz.
- Seçilen fotoğraftaki konum (GPS) ve diğer üst veriler yüklemeden önce silinir; yalnızca JPEG ve PNG yüklenir.
- Android'de otomatik yedekleme ve cihazdan cihaza aktarım kapalıdır (`allowBackup="false"`, `data_extraction_rules.xml`): şifreli oturum kaydı Keystore anahtarına bağlıdır, başka telefona taşınamaz; yeni telefonda yeniden giriş yapılır.
- API modunda oturum anahtarı ve hesabın son kopyası güvenli depoda tutulur; çıkışta, hesap silmede ve `401` yanıtında silinir (çıkışta anahtar sunucuda da iptal edilir). iOS Anahtar Zinciri uygulama silinince boşalmadığı için yeni kurulumun ilk açılışında da silinir.
- Aydınlatma metni için onay istenmez; üyelik ve giriş ekranında numara gönderilmeden önce bağlantısı görünür. Üyelik formundaki kutu yalnızca kullanım koşullarını kabul eder. Hesap uygulama içinden silinebilir.
- Aydınlatma metni tek yerdedir: sunucudaki `/gizlilik` sayfası (`server/site`). Uygulama adresi `API_BASE_URL`'den türetip sayfayı uygulama içi tarayıcıda açar; sayfa yayında değilse ya da örnek veriyle çalışıyorsa bunu söyler (`lib/shared/info_page.dart`).
- Kullanım koşulları (`lib/features/auth/terms_screen.dart`) **taslaktır**; hukukçu onaylamadan taslak uyarısı kaldırılmaz.

## SMS sağlayıcı seçimi

Doğrulama kodu şu an **sahtedir** (her zaman 123456, SMS gitmez). Gerçek sistemde kodu sunucu üretir, hash'ler ve bir SMS sağlayıcısı üzerinden gönderir; uygulama sağlayıcıya doğrudan bağlanmaz ve sağlayıcı anahtarı yalnızca sunucuda durur. Sunucu sözleşmesi (`/api/auth/otp`, `login`, `register`) bu yüzden sağlayıcıdan bağımsızdır: sağlayıcıyı değiştirmek uygulamayı etkilemez (yalnızca Firebase seçilirse sözleşme değişir, aşağıya bakın). Sunucuda sağlayıcıyı bir arayüzle (`ISmsSender`) sarmalamak, ana + yedek sağlayıcıya izin verir.

**Türkiye (+90) için kalıcı olarak ücretsiz SMS gönderen bir operatör ya da servis bulunamadı.** Aşağıdaki "ücretsiz" olanlar yalnızca deneme kredisidir. Bilgiler 12 Aralık 2026'da resmî sayfalardan okundu ve bağımsız bir denetimden geçti; fiyat sayfalarının çoğunda yayın tarihi yoktur, **sözleşmeden önce panelden teyit edin**.

| Sağlayıcı | Fiyat (yerel olanlar KDV + ÖİV dahil) | Ücretsiz deneme | Notlar |
| --- | --- | --- | --- |
| [Verimor](https://www.verimor.com.tr/fiyatlandirma/) | 10.000 OTP yıllık 1.699 TL (yeni abone 869 TL); 1.000 OTP 369 TL | Yeni aboneye 2.000 OTP (tek seferlik) | Ayrı `/v2/otp` ucu, öncelikli kuyruk, İYS dışı; Türkçe karakter için `datacoding=1` ([doküman](https://docs.verimor.com.tr/developer/sms/otp)). Abonelik formunda şirket türleri var |
| [İletimerkezi](https://www.iletimerkezi.com/toplu-sms-fiyatlari) | 10.000 SMS 1.599 TL (yeni abone ilk ödeme 879 TL); 1.000 SMS 359 TL | Yeni hesaba 100 SMS (yalnızca dokümanda geçer) ve `APITEST` test göndericisi (kredi tüketebilir) | Ulaşmayan SMS ücretsiz; şahıs için ad-soyad başlığı yolu belgeli; OTP'ye özel ayrı fiyat yok |
| [Netgsm](https://www.netgsm.com.tr/fiyatlar/otp-sms) | 1.000 OTP 400 TL (yeni abone 316 TL); 10.000 OTP 2.790 TL (yeni abone 1.999 TL) | Kendi sayfalarında görülmedi | OTP kanalı **Türkçe karakter kabul etmez**, en fazla 1 SMS boyu, iade yok. API dokümanı okunamadı |
| Firebase Authentication (Phone) | Türkiye SMS başına 0,01 USD | Günde ilk 10 SMS; ücretsiz planda (Spark) SMS yok, kullandıkça öde planı (Blaze) şart | Google gönderir, başlık kaydı yükü yok. **Mimariyi değiştirir:** Flutter'a Firebase SDK'sı girer, kodu sunucu doğrulamaz, uygulama Firebase kimlik anahtarını (`idToken`) sunucuya gönderir |
| Twilio Verify / AWS | Twilio SMS 0,0305 USD, Verify ek 0,05 USD (toplam yaklaşık 0,08 USD); AWS SMS 0,03 USD (+ OTP özelliği 0,045 USD) | Twilio: 30 gün, yalnızca doğrulanmış 5 numaraya | Yabancı sağlayıcıda başlık kaydı şirket belgesi ister ve 2-4 hafta sürer; pahalı. Azure Communication Services Türkiye'ye SMS göndermiyor |

Operatörlerin (Turkcell, Vodafone, Türk Telekom) kurumsal OTP ürünleri taahhüt/teklif ister ve bu ölçekte uygun değildir. Ayda 1.000 doğrulama, yerel sağlayıcılarda kabaca 100-400 TL, Firebase'de yaklaşık 7 USD'dir. Dolar fiyatlarının KDV durumu sayfalarda yazmaz.

Kendi SIM kartı ya da GSM modem ile SMS ağ geçidi kurmak **önerilmez**: 5809 sayılı Kanun md. 60/4 aboneliğin ticari amaçla üçüncü kişilere sunulmasını yasaklar ve sözleşmenin iptalini öngörür; operatör paketleri kişisel kullanım içindir. (Hukuki tavsiye değildir; kesin görüş için avukata danışın.)

**Karar verirken bilinmesi gerekenler**

- **Başlık (gönderici adı) zorunludur.** 1 Nisan 2026'dan itibaren BTK kuralları (2025/DK-YED/399) SMS sistemine girişte güvenli e-imza ve abonelik başvurusunun KEP üzerinden alınmasını gerektirir. Yerel sağlayıcıda başlık onayı 1-3 iş günü sürer; kayıtsız alfanümerik başlıklar yabancı rotalarda bloklanıyor (Twilio: [Türkiye rehberi](https://www.twilio.com/en-us/guidelines/tr/sms), 18 Kasım 2026'dan itibaren).
- **Şahıs mı şirket mi:** İletimerkezi şahsa kendi ad-soyadıyla başlık verir (kimlik, e-Devlet yerleşim belgesi, KEP, e-Devlet BTK e-Kayıt onayı). "Servisciler Burada" gibi bir marka adı için büyük olasılıkla şirket ya da tescilli marka gerekir. Önce **KEP adresi** ve e-Devlet doğrulaması hazırlanmalı; başlık onayı en uzun adımdır.
- **SMS metni:** Link koymayın (yabancı rotalarda 1 Nisan 2026'dan beri linkli SMS engellenebiliyor). Kısa tutun; Netgsm OTP kanalı için Türkçe karaktersiz (ş, ğ, ı yok) yazın. iOS'un alan adına bağlı otomatik doldurma biçimi (`@alanadi.com #123456`) bu filtreye takılabilir; seçilen sağlayıcıyla gerçek cihazda ve üç operatörde denenmeli. Uygulamadaki kod alanı iOS'ta zaten `oneTimeCode` ile otomatik doldurmaya hazırdır.
- **BTK kararının OTP trafiğini kapsayıp kapsamadığı** metinden anlaşılmıyor; sağlayıcıdan "OTP trafiği 1 Nisan 2026 kurallarından etkilenmiyor" diye yazılı teyit alın.
- **KVKK:** Doğrulama SMS'i kişisel veri işlemesidir (KVKK Kurulu 2025/1072); ticari ileti izni aynı SMS ile alınamaz. Uygulama, numara gönderilmeden önce aydınlatma metninin bağlantısını gösterir.
- **App Store incelemesi** (kural 2.1): incelemeci SMS alamaz. Sunucuda yalnızca bir inceleme hesabı için sabit kod tanımlanmalı (yapılandırmayla açılıp kapanır); aksi hâlde uygulama reddedilir. Yalnızca kendi telefon + OTP girişiniz varsa Sign in with Apple zorunlu değildir (kural 4.8); Google/Facebook girişi eklerseniz zorunlu olur.

**Sunucu kontrol listesi (sahte istekle maliyet şişirme saldırısına karşı)**

1. Kod 6 hane, güvenli rastgele sayı üretecinden; ömrü 5 dk; tek kullanımlık; en fazla 5 yanlış deneme; yeni kod eskisini geçersiz kılar. Kodu anahtarlı HMAC ile sakla, hiç loglama.
2. Yalnızca `^5\d{9}$` (+90 cep) numaralarına gönder; uluslararası ve premium aralıkları reddet.
3. Hız sınırı: numara başına saatte 5 / günde 10, cihaz başına saatte 5, IP başına saatte 10 (CGNAT nedeniyle gevşek); yeniden gönderme aralığı en az 60 sn, sonra artan bekleme. Sağlayıcı panelinde günlük harcama tavanı koy. (Sayılar önerimizdir, gerçek trafikle ayarlanmalı.)
4. `/api/auth/otp` numaranın kayıtlı olup olmadığını sızdırmamalı: yanıt hep aynı olmalı; `not_found` ve `phone_taken` yalnızca kod doğrulandıktan sonra dönmeli.
5. İstemci doğrulama (Apple App Attest / Google Play Integrity) sahte istekleri azaltır; ASP.NET Core `RateLimiter` sayaçları her örnekte bellekte tutulur (çok örnekte limit örnek sayısıyla çarpılır).
6. Teslim raporu (DLR) ve başarısız gönderimler izlenmeli.

**Karar (12 Aralık 2026): SMS ile devam. Güncelleme: Verimor'da bireysel abonelik açıldı, belgeler yüklendi, onay bekleniyor (bireysel başvuru kabul ediliyormuş); İletimerkezi yedek yol olarak kalıyor.** İlk karar şirketsiz birey için önce İletimerkezi'ydi, çünkü Verimor'un bireysel yolu yazılı doğrulanamamıştı. E-posta doğrulaması seçilmedi: çok ucuz olsa da (ayda 1.000-5.000 e-posta ücretsiz kotalara sığar) telefon numarasının sahibini doğrulamaz; uygulamada iletişim arama ve WhatsApp ile kurulduğu için başkasının numarasını ilana yazmak mümkün olurdu. E-posta, ileride yalnızca hesap kurtarma gibi ikincil bir kanal olarak düşünülebilir.

Bireysel (şirketsiz) yol, bağımsız denetimden geçen bulgulara göre:

- **İletimerkezi:** Resmî sayfalarında "Gerçek Kişi" kurum türü ve ad-soyad başlığı yolu açıkça yazılı. İstenenler: renkli T.C. kimlik fotoğrafı, e-Devlet yerleşim yeri belgesi, kişiye ait **KEP adresi**, e-Devlet BTK e-Kayıt onayı (NFC'li telefon ve çipli kimlik). Belge kontrolü 1 iş günü, başlık onayı 1-2 iş günü, başlık ücretsiz. **Tek açık risk:** sağlayıcı, bireysel hesabın ad-soyad başlığını "yalnızca kişisel içerik" için kullanabileceğini, ticari mesajlar için ticari unvan ve İYS gerektiğini yazıyor. Ücretsiz bir ilan platformunun doğrulama kodunun "kişisel içerik" sayılıp sayılmadığı yazılı bir yerde geçmiyor. **Ödeme yapmadan önce yazılı teyit alın.**
- **Verimor:** Ana sayfa SSS'si "bireysel abonelik başvurusu yapılabilir" diyor ve sözleşme şablonunda "Bireysel" tür ile alfanümerik başlık alanı var. Buna karşılık abonelik formunda gerçek kişi türü yok (yalnızca şahıs şirketi ve kurumlar), başlık sayfası "yalnızca İYS'ye kayıtlı işletmelere" diyor, KEP rehberi "kişisel KEP adresi bu süreçte kabul edilmez" diyor. Şirketsiz bireye başlık verilip verilmediği **hiçbir Verimor sayfasında açık değil**. Yazılı sorulacaklar: (1) şirketsiz gerçek kişi olarak API ile OTP gönderen abonelik açılır mı, hangi kanaldan; (2) ad-soyad başlığı alınabilir mi, İYS ve MERSİS şartı OTP için uygulanır mı; (3) kişisel KEP kabul edilir mi; (4) API ile gönderimde panel e-imzası şart mı; (5) belge listesi ve onay süresi. Yeni aboneye 2.000 ücretsiz OTP olduğu için yanıt olumluysa Verimor ilk yıl için daha ucuzdur.
- **Netgsm ve VatanSMS:** Şirketsiz bireye başlık verdikleri yazılı doğrulanamadı; denetim iletimerkezi'ni tek açıkça belgelenmiş birey yolu olarak buldu.
- **Başlıksız seçenek yok (Verimor):** Belgelerine göre 1 Nisan 2026'dan beri harf içeren onaylı başlık olmadan gönderim yapılmıyor ([SMS başlığı](https://docs.verimor.com.tr/developer/sms/sms-basligi)).

**Verimor bireysel başvuru durumu (kullanıcı bildirimi, 12 Aralık 2026):** Panelde ücretsiz kredi görünüyor. Bireysel abonelik için e-imza/mobil imza **istenmedi**; yalnızca form ve e-Devlet yerleşim yeri belgesi yüklendi, onaylanırsa hizmetler açılacak. Bu yüzden aşağıdaki "mobil imza ve KEP" kalemleri Verimor yolunda büyük olasılıkla gerekmiyor (yalnızca İletimerkezi yedek yolu için geçerli). Henüz doğrulanmadı: başlık (gönderici adı) bu başvuruda ayrıca istenecek mi.

**Verimor onayı 14 Aralık 2026'da geldi (2.000 ücretsiz SMS). Kontrol edilecekler:** (1) gönderici adı (başlık) alınabiliyor mu, ad-soyad olarak mı, ek belge ya da KEP isteniyor mu; (2) onaylı başlıkla mesajlar telefona ulaşıyor mu (deneme betiği: `server/sms-deneme.ps1`); (3) API ile `/v2/otp` göndermek için ek bir imza ya da onay gerekiyor mu (BTK kuralı gereği panel gönderim ekranları e-imza isteyebilir, API'de gerekmediği Verimor'da yazılı değil); (4) OTP için İYS ya da ticari unvan şartı uygulanıyor mu; (5) gerçek bir iPhone ve bir Android'e OTP gidip kod otomatik doluyor mu. Yanıtlar olumsuz çıkarsa aşağıdaki sırayla İletimerkezi'ne geçilir; sağlayıcı sunucuda `ISmsSender` arkasında olduğu için uygulama değişmez.

**Bireysel kurulum maliyeti ve süresi (tahmin; ilk yıl; mobil imza ve KEP yalnızca İletimerkezi yolunda ya da Verimor ek belge isterse gerekir):**

| Kalem | Tutar | Not |
| --- | --- | --- |
| Mobil imza (Turkcell, yıllık) | 330 TL | **128K SIM gerekir, e-SIM'de çalışmaz.** Hattınız e-SIM ise USB/kartlı e-imza gerekir (yaklaşık 1.800-2.000 TL). Mobil imzanın KEP ile ileti göndermeye yetip yetmediği resmî kaynakla teyit edilemedi |
| PTT KEP (yıllık) + 1-2 KEP iletisi | yaklaşık 215 TL + 8,70 TL/ileti | Resmî PTT tarifesi okunamadı (ikincil kaynak, 2025 tarifesi); PTT tarifeleri her yıl 15 Aralık'ta değişiyor gibi görünüyor |
| SMS kredisi | 1.050-5.900 TL/yıl | Ayda yaklaşık 300 ile 3.000 doğrulama; yeniden gönderimler sayıyı artırır. İletimerkezi 5.000 SMS 1.049 TL, 10.000 SMS 1.599 TL, 25.000 SMS 3.949 TL; Verimor aylık paket 1.000 SMS 299 TL (kullanılmayan kredi ay sonunda yanar), yıllık 1.000 SMS 369 TL |
| **İlk yıl toplamı** | **yaklaşık 1.600-6.500 TL** | Süre: 3-7 iş günü (belirsiz); mobil imza SIM'inin teslim süresi doğrulanamadı |

BTK kararı (2025/DK-YED/399) SMS gönderim ekranlarına girişte e-imza şartı koyuyor; API ile gönderen için bu şartın uygulanmadığını İletimerkezi yazıyor, Verimor yazmıyor. Yine de abonelik başvurusundaki KEP belgelerini göndermek için e-imza ya da mobil imza gerekecek.

**Sıradaki adımlar (sırayla):**

1. Hattın e-SIM mi fiziksel SIM mi olduğuna bakın; mobil imza ve KEP başvurusunu yapın.
2. İletimerkezi'ne ücretsiz kaydolun (100 ücretsiz SMS ve `APITEST` göndericisi ile entegrasyonu test edebilirsiniz; test mesajlarının kredi tüketip tüketmediği dokümanlarda tutarsız).
3. Ödeme yapmadan önce İletimerkezi'ne yazılı sorun: "Şirketim yok; gerçek kişi olarak ad-soyad başlığıyla, ücretsiz bir ilan uygulamasının giriş doğrulama kodlarını (OTP) API ile gönderebilir miyim? Bu mesajlar 'kişisel içerik' sayılır mı, İYS ya da ticari unvan gerekir mi?"
4. Yanıt olumluysa başlık başvurusunu yapın; sunucuda `ISmsSender` arayüzünü İletimerkezi ile uygulayın. Sağlayıcı sunucuda değiştirilebilir olduğu için Verimor yanıtı olumlu gelirse sonradan geçmek uygulamayı etkilemez.
5. Yanıt olumsuzsa sırayla: Verimor'un yazılı yanıtı, Firebase Authentication telefon doğrulaması (şirket, KEP ve başlık gerektirmez; kullandıkça öde planı ve kredi kartı şart; Türkiye'de teslim oranı ve kayıtsız başlık engeli belgelenmedi, mimari de değişir) ya da şahıs şirketi kurmak (yalnızca maliyet karşılaştırması: kuruluş yaklaşık 3.500-6.000 TL, muhasebeci aylık 1.500 TL'den, Bağ-Kur 4/b 2026 en düşük aylık prim 11.808 TL; kişiye göre muhasebeciyle teyit edin).

Doğrulanamayanlar: Netgsm API dokümanı ve Mutlucell sayfaları açılmadı; PTT'nin resmî KEP tarifesi okunamadı; BTK kararının OTP trafiğini kapsayıp kapsamadığı metinden anlaşılmıyor (sağlayıcıdan yazılı teyit alın); WhatsApp ile OTP'nin Türkiye'deki Meta fiyatı okunamadı; fiyat sayfalarının çoğunda tarih yoktur.

## Sonraki işler (plan)

Uygulamadaki sahte doğrulama kodu (123456) gerçek SMS ile değiştirilecek. Sıra:

1. **Verimor onayı** (bireysel abonelik, belgeler yüklendi): onay gelince [SMS sağlayıcı seçimi](#sms-sağlayıcı-seçimi) bölümündeki kontrol listesi doldurulur (başlık, başlıksız gönderim, API için ek imza, İYS). Olumsuzsa İletimerkezi'ne geçilir.
2. **Sunucu (ASP.NET Core + PostgreSQL, OVHCloud):** `server/` klasöründe yazıldı ve yerelde denendi; OVHCloud'a henüz kurulmadı. Kalanlar: Verimor bilgilerini girip gerçek SMS ile denemek ve VPS'e kurmak ([server/README.md](server/README.md)).
3. **App Store inceleme hesabı:** İnceleyici SMS alamayacağı için sunucuda yalnızca bir demo numarasına sabit kod tanımlanabilir (`Auth:ReviewAccounts`); kurulumda ayarlanır, inceleme bitince kapatılır.
4. **Uygulamayı gerçek sunucuya bağlama** (`USE_API=true`, `API_BASE_URL`) ve gerçek iPhone ve Android'de deneme: kod otomatik doluyor mu, SMS ulaşıyor mu, bekleme ve hata iletileri doğru mu.
5. Sunucu ayağa kalkana kadar uygulama sahte kodla çalışmaya devam eder (yalnızca demo ve testler için; mağazaya sahte kodla çıkılmaz).

## Yayın öncesi yapılacaklar

- [ ] Gerçek iPhone'da deneme (ekran klavyesi, telefon araması, WhatsApp, fotoğraf seçme; HEIC çekilmiş bir fotoğraf dahil)
- [ ] Android'de gerçek telefonda deneme (derleme ve emülatör akışı için [`android.yml`](#android-doğrulaması-github-actions) sonucuna bakın)
- [ ] Android yükleme anahtarı (upload keystore): imzalama ayarı hazır, anahtarı üretip `android/key.properties` yazmak kaldı ([Release imzası](#release-imzası))
- [x] iPad kararı: iOS hedefi yalnızca iPhone, iPad'e ayrı mağaza görseli gerekmez. Uygulama iPad'de iPhone uyumluluk kipinde açılır (App Store incelemesi orada da deneyebilir). iPad desteği sonradan eklenebilir; yayınlandıktan sonra ise kaldırılamaz
- [x] Sunucuda çıkışta anahtarı iptal eden uç, uygulamadan çağrılması ve anahtarlara geçerlilik süresi (yerel sunucuda denendi)
- [x] `POST /api/files`: anahtarsız yükleme sınırlarla kabul ediliyor, hiçbir kayda bağlanmayan dosyalar temizleniyor
- [ ] İlk yönetici: arayüzden yönetici yetkisi verilemez; sunucu kurulumunda `Admin:Phones` ayarına gerçek numara yazılmalı. Demo yöneticisi (0500 000 00 00) gerçek sunucuda bulunmamalıdır
- [ ] Onay kuyruğunun işleyişi: kim ve ne kadar sürede karar verecek. Yeni ilan gelince yetkiliye bildirim (push) gitmez; kuyruğa yalnızca uygulamadan bakılır
- [ ] KVKK aydınlatma metni ve kullanım koşulları: ikisi de yazıldı, hukukçu onayı bekliyor. Onaydan sonra `terms_screen.dart` içindeki taslak uyarısı kaldırılır
- [ ] Destek e-postası: kutu açılınca sunucuda `SUPPORT_EMAIL` doldurulur. Uygulama o zamana dek ve varsayılan olarak web destek sayfasını açar; doğrudan e-posta düğmesi istenirse derlemeye `--dart-define=SUPPORT_EMAIL=...` eklenir
- [ ] Güvenlik bildirim adresi (`SECURITY.md` içindeki `guvenlik@example.com` yer tutucudur; kutu açılınca ya da GitHub "Private vulnerability reporting" etkinleşince güncellenir). Sunucu sertleştirme, yedek ve GitHub depo ayarları maddeleri: [server/README.md](server/README.md#yayın-öncesi-sunucu-ve-depo)
- [x] Uygulama kimliği ve görünen ad: iOS ve Android `com.serviscilerburada.app`, ad "Servisciler Burada" (ana ekran etiketi "Servisciler"). Kimlik bir kez mağazaya yüklenince değiştirilemez; yayınlamadan önce son kez onaylayın. Açılış ekranı ayrıca düşünülmedi
- [ ] `serviscilerburada.com` için sunucu: API (`api.serviscilerburada.com` gibi), destek e-postası kutusu. API sunucusu kuruldu (18 Aralık 2026). Mağazaların istediği gizlilik, hesap silme ve destek sayfaları hazır; metinler onaylanıp iletişim bilgisi girilince yayına çıkar ([server/README.md](server/README.md#bilgi-sayfaları-gizlilik-hesap-silme-destek))
- [ ] Marka simgesi: şu anki simge (iOS, Android ve web) kodla çizilmiş sade bir servis minibüsü; kurumsal bir kimlik varsa tasarımcıdan alınmalı
- [ ] Gerçek SMS: Verimor onayı, sunucuda kod üretme ve gönderme, App Store inceleme hesabı için sabit kod; sahte kod (123456) kaldırılmadan mağazaya çıkılmaz ([Sonraki işler](#sonraki-işler-plan), [SMS sağlayıcı seçimi](#sms-sağlayıcı-seçimi))
- [ ] API adresi, push bildirim
- [x] App Store kural 1.2 için moderasyon: yetkili yayındaki ilanı kaldırabiliyor ve şikâyetleri görüyor, yönetici hesap engelliyor, kullanıcı başka kullanıcıyı engelliyor ([Şikâyet, kaldırma ve engelleme](#şikâyet-kaldırma-ve-engelleme)). Kuralın beklediği yayımlanmış iletişim bilgisi için aşağıdaki destek e-postası maddesi hâlâ açık. Mağaza incelemesinden geçmiş değil
- [x] İl / ilçe listesi [Harita Genel Müdürlüğü'nün 2026 listesiyle](https://www.harita.gov.tr/il-ve-ilce-yuzolcumleri) karşılaştırıldı (13 Aralık 2026): 81 il ve 973 ilçe eşleşiyor. Adlarda güncel resmî kullanım esastır (19 Mayıs, Kahramankazan, Eyüpsultan)

## Kapsam dışı (ilk sürüm)

Ücretli üyelik, ödeme, abonelik, canlı konum, mesajlaşma ve güzergâh optimizasyonu yoktur.
