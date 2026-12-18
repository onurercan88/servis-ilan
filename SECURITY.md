# Güvenlik politikası

Servisçiler Burada'da bir güvenlik açığı bulduysanız lütfen **herkese açık bir issue, pull request ya da tartışma açmayın**: depo herkese açıktır ve açığı düzeltmeden önce başkalarının da görmesine yol açar. Aşağıdaki yoldan özel olarak bildirin.

## Nasıl bildirirsiniz

1. **Tercih edilen yol:** deponun **Security** sekmesinde **Report a vulnerability** düğmesi (GitHub "private vulnerability reporting": bildirim yalnızca depo sahibine görünür). Düğmeyi görmüyorsanız bu özellik henüz açılmamıştır, 2. yola geçin.
2. **E-posta:** `guvenlik@example.com`.
   **Bu adres bir YER TUTUCUDUR:** `serviscilerburada.com` alan adında henüz posta kutusu açılmadı ve bu adrese gönderilen iletiler kimseye ulaşmaz. Kutu açıldığında ya da özel bildirim özelliği etkinleştirildiğinde bu dosya güncellenecektir.
3. Her iki yol da çalışmıyorsa, **ayrıntı yazmadan**, yalnızca "güvenlik bildirimi yapmak istiyorum" diyen bir issue açın; özel bir iletişim yolu bu issue'dan paylaşılır. Açığın kendisini, kanıtı ya da kullanım adımlarını issue'ya yazmayın.

Bildiriminizde şunlar bulunsun: etkilenen bileşen (sunucu ucu, mobil ekran, iş akışı, dağıtım dosyası), sürüm ya da commit, adımlar, beklenen ve gerçekleşen sonuç, etkisi. Gerçek bir kişinin telefon numarasını ya da kişisel verisini içeren ekran görüntüsü eklemeyin.

## Kapsam

Kapsam içinde:

- `server/` altındaki API (kimlik doğrulama, yetkilendirme, SMS ve kota korumaları, dosya yükleme, veri saklama ve silme).
- Mobil uygulama (`lib/`, `android/`, `ios/`): oturum anahtarının saklanması, ağ iletişimi, veri sızıntısı.
- Dağıtım dosyaları (`server/Dockerfile`, `docker-compose.yml`, `Caddyfile`, `yedek.sh`) ve `.github/workflows/` iş akışları (sır sızıntısı, yetkisiz yayın).
- Depoda ya da geçmişinde unutulmuş sır, anahtar ya da gerçek kişisel veri.

Kapsam dışında:

- Üçüncü taraf hizmetlerin kendi açıkları (GitHub, Apple, Google, SMS sağlayıcısı); bunlar kendi programlarına bildirilmelidir.
- Sosyal mühendislik, fiziksel erişim, kullanıcının kendi cihazının ele geçirilmiş olmasını gerektiren saldırılar.
- Hizmeti aksatmayı hedefleyen yoğun yük ya da hacimli saldırı denemeleri.
- Raporlanabilir etkisi olmayan en iyi uygulama önerileri (yine de issue olarak açılabilir; güvenlik açığı sayılmaz).

## Sorumlu ifşa beklentileri

- Denemelerinizi **kendi hesabınızla** ve tercihen **yerelde çalıştırdığınız sunucuda** yapın (kurulum: `server/README.md`). Geliştirme ortamındaki sabit doğrulama kodu ve demo hesaplar yalnızca yerel kurulum içindir; canlı sunucuda geçerli değildir.
- Başkalarının verisine erişmeyin, değiştirmeyin ya da silmeyin; açığı kanıtlamaya yetecek en az veriyi kullanın. Gerçek SMS gönderen otomatik denemeler (OTP bombalama dahil) yapmayın.
- Bulguyu, düzeltme yayımlanana ya da **90 gün** geçene kadar (hangisi önce olursa) kamuya açıklamayın. Süre, düzeltmenin karmaşıklığına göre karşılıklı olarak uzatılabilir.
- Bu kurallara uyarak ve iyi niyetle yapılan araştırmaya karşı hukuki yola başvurmayı düşünmüyoruz. Ödül programı (bug bounty) yoktur; isterseniz teşekkür bölümünde adınız anılır.

## Yanıt süresi hedefleri

Proje küçüktür; aşağıdakiler taahhüt değil hedeftir:

| Aşama | Hedef |
| --- | --- |
| Bildirimin alındığının doğrulanması | 3 iş günü |
| İlk değerlendirme (geçerli mi, önemi ne) | 7 gün |
| Kritik ve yüksek önemli açığın düzeltilmesi | 30 gün |
| Diğer açıkların düzeltilmesi | 90 gün |

Düzeltme yayımlandıktan sonra, bildirimi yapan kişiyle birlikte kısa bir açıklama yazılır; kullanıcı verisi etkilendiyse KVKK kapsamındaki bildirim yükümlülükleri ayrıca yerine getirilir.
