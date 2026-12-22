import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/core/utils/turkish.dart';
import 'package:servis_ilan/features/search/search_screen.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/shared/widgets/form_fields.dart';
import 'package:servis_ilan/shared/widgets/listing_card.dart';

import 'helpers.dart';

/// Açılan seçim sayfasında arayıp seçer.
Future<void> _choose(
  WidgetTester tester,
  Finder field,
  String item, {
  bool multiple = false,
}) async {
  await tapOn(tester, field);
  await tester.enterText(find.widgetWithText(TextField, 'Ara'), item);
  await tester.pumpAndSettle();
  if (multiple) {
    await tapOn(tester, find.widgetWithText(CheckboxListTile, item));
    await tapOn(tester, find.textContaining('Tamam'));
  } else {
    await tapOn(tester, find.widgetWithText(ListTile, item));
  }
}

Finder _field(String label) => find.widgetWithText(PickerField, label);

Finder _input(String label) => find.widgetWithText(TextFormField, label);

/// Firma demo hesabıyla "Araç aranıyor" sihirbazının başlığı.
const _newListingTitle = 'Minibüs aranıyor: Kartal – Beşiktaş';

/// Firma demo hesabının onay bekleyen örnek ilanı (l-17).
const _seedPendingTitle =
    'Kadıköy – Kozyatağı personel servisi için minibüs aranıyor';

/// Firma olarak "Araç aranıyor" ilanını doldurup onaya gönderir.
Future<void> _submitVehicleListing(WidgetTester tester) async {
  await tapOn(tester, navigationItem('İlan Ver'));
  await tapOn(tester, find.text('Araç aranıyor'));
  await tester.enterText(_input('Yolcu kapasitesi'), '16');
  await _choose(tester, _field('İlçeler').first, 'Kartal', multiple: true);
  await _choose(tester, _field('İl').last, 'İstanbul');
  await _choose(tester, _field('İlçeler').last, 'Beşiktaş', multiple: true);
  await tapOn(tester, find.text('Devam'));
  await tapOn(tester, find.text('Telefonla aranmayı onaylıyorum'));
  await tapOn(tester, find.text('Onaya gönder'));
}

/// Hesabım > Yönetim > İlan onayları.
Future<void> _openQueue(WidgetTester tester) async {
  await tapOn(tester, navigationItem('Hesabım'));
  await tapOn(tester, find.text('İlan onayları'));
}

/// Ana sayfadaki zil simgesinden bildirimleri açar.
Future<void> _openNotifications(WidgetTester tester) async {
  await tapOn(tester, navigationItem('Ana Sayfa'));
  await tapOn(tester, find.byTooltip('Bildirimler'));
}

/// İlan kartı: başlığı içeren kart.
Finder _cardOf(String title) =>
    find.ancestor(of: find.text(title), matching: find.byType(ListingCard));

/// Bir alt sayfadaki (sheet) öğeler, arkadaki sayfadakilerle karışmasın.
Finder _inSheet(Finder finder) =>
    find.descendant(of: find.byType(BottomSheet), matching: finder);

/// Arama alanına yazıp bekleme süresinin geçmesini bekler.
Future<void> _typeSearch(WidgetTester tester, Finder field, String text) async {
  await tester.enterText(field, text);
  await tester.pump(const Duration(milliseconds: 400));
  await tester.pumpAndSettle();
}

void main() {
  setUpAll(() => EditableText.debugDeterministicCursor = true);

  const ios = TargetPlatformVariant(<TargetPlatform>{TargetPlatform.iOS});

  testWidgets('misafir göz atar; iletişim için giriş istenir', variant: ios, (
    tester,
  ) async {
    await pumpApp(tester);
    expect(find.text('Üye Ol'), findsOneWidget);
    await snapshot('karsilama');

    await tapOn(tester, find.text('Üye olmadan ilanlara göz at'));
    await snapshot('misafir-ana-sayfa');
    expect(find.text('Yeni eklenen ilanlar'), findsOneWidget);

    await tapOn(tester, find.byType(ListingCard).first);
    await snapshot('misafir-ilan-detayi');
    expect(find.text('Telefon gizli'), findsOneWidget);
    await tapOn(tester, find.widgetWithText(FilledButton, 'Ara'));
    expect(find.text('İletişime geçmek için giriş yapın.'), findsOneWidget);
    await snapshot('giris-istegi');
  });

  testWidgets(
    'kayıtsız numara üyeliğe yönlenir, geri dönülebilir',
    variant: ios,
    (tester) async {
      await pumpApp(tester);
      await tapOn(tester, find.text('Giriş Yap'));
      await tester.enterText(_input('Cep telefonu'), '0509 999 99 99');
      await tapOn(tester, find.text('Kod Gönder'));
      await tester.enterText(find.byType(TextField).last, '123456');
      await tester.pumpAndSettle();
      expect(find.textContaining('kayıtlı bir hesap yok'), findsOneWidget);
      await snapshot('kayitsiz-numara');

      await tapOn(tester, find.widgetWithText(OutlinedButton, 'Üye Ol'));
      expect(find.text('Firmayım'), findsOneWidget);
      expect(find.byType(BackButton), findsOneWidget);
      await snapshot('rol-secimi');
    },
  );

  testWidgets('firma üyeliği: form, koşulların kabulü, SMS kodu', variant: ios, (
    tester,
  ) async {
    await pumpApp(tester);
    await tapOn(tester, find.text('Üye Ol'));
    await tapOn(tester, find.text('Firmayım'));

    // Boş form gönderilemez.
    await tapOn(tester, find.text('SMS Kodu Gönder'));
    expect(find.text('Bu alan zorunlu'), findsWidgets);
    await snapshot('uyelik-formu-hatalar');

    await tester.enterText(_input('Firma adı'), 'Deneme Turizm');
    await tester.enterText(_input('Yetkili adı soyadı'), 'Ali Veli');
    await _choose(tester, _field('İl'), 'Ankara');
    await _choose(tester, _field('İlçe'), 'Çankaya');
    await tester.enterText(_input('Cep telefonu'), '0501 111 22 33');
    // Doldurulan alanlarda eski hata yazıları kalmaz.
    await tester.pumpAndSettle();
    expect(find.text('Bu alan zorunlu'), findsNothing);
    expect(find.text('Ad ve soyad girin'), findsNothing);
    await tapOn(tester, find.byType(Checkbox));
    await snapshot('uyelik-formu-dolu');
    await tapOn(tester, find.text('SMS Kodu Gönder'));

    await tester.enterText(find.byType(TextField).last, '123456');
    await tester.pumpAndSettle();

    // Ana sayfa, kullanıcının ili seçili.
    expect(find.text('Ankara'), findsWidgets);
    await snapshot('firma-ana-sayfa');
    await tapOn(tester, navigationItem('Hesabım'));
    expect(find.text('Deneme Turizm'), findsOneWidget);
    expect(find.text('0501 111 22 33'), findsOneWidget);
    await snapshot('firma-hesabim');
  });

  testWidgets('üç adımlı sihirbazla ilan verme', variant: ios, (tester) async {
    await pumpApp(tester);
    await login(tester, 'Firma');
    await tapOn(tester, navigationItem('İlan Ver'));

    // Firma yalnızca kendi ilan tiplerini görür.
    expect(find.text('Hostes aranıyor'), findsOneWidget);
    expect(find.text('Aracımla iş arıyorum'), findsNothing);
    await snapshot('ilan-tipi');
    await tapOn(tester, find.text('Araç aranıyor'));

    // Eksik bilgiyle ön izlemeye geçilmez.
    await tapOn(tester, find.text('Devam'));
    expect(find.textContaining('Adım 2/3'), findsOneWidget);

    await tester.enterText(_input('Yolcu kapasitesi'), '16');
    await _choose(tester, _field('İlçeler').first, 'Kartal', multiple: true);
    await _choose(tester, _field('İl').last, 'İstanbul');
    await _choose(tester, _field('İlçeler').last, 'Beşiktaş', multiple: true);

    // Herkese açık metne telefon numarası yazılamaz.
    await tester.enterText(
      _input('Boş bırakırsanız otomatik oluşturulur'),
      'Ara 0532 111 22 33',
    );
    await tapOn(tester, find.text('Devam'));
    expect(find.text('Telefon numarası yazmayın.'), findsOneWidget);
    await snapshot('ilan-formu-hata');
    await tester.enterText(_input('Boş bırakırsanız otomatik oluşturulur'), '');
    await tapOn(tester, find.text('Devam'));

    expect(find.textContaining('Adım 3/3'), findsOneWidget);
    expect(find.text('Minibüs aranıyor: Kartal – Beşiktaş'), findsOneWidget);
    await snapshot('ilan-on-izleme');
    await tapOn(tester, find.text('Telefonla aranmayı onaylıyorum'));
    await tapOn(tester, find.text('Onaya gönder'));

    // Yeni ilan yayınlanmaz, onaya gider; sahibi durumu görür.
    expect(find.text('İlanınız onaya gönderildi.'), findsOneWidget);
    expect(find.text('İlan Detayı'), findsOneWidget);
    expect(find.text('Onay bekliyor'), findsOneWidget);
    expect(find.textContaining('Ekibimiz ilanınızı inceliyor'), findsOneWidget);
    expect(find.text('Süreyi uzat'), findsNothing);
    await snapshot('ilan-onay-bekliyor');

    await tapOn(tester, find.byType(BackButton));
    expect(find.textContaining('Adım 1/3'), findsOneWidget);
    // Onaylanana kadar ana sayfada görünmez.
    await tapOn(tester, navigationItem('Ana Sayfa'));
    expect(find.text('Yeni eklenen ilanlar'), findsOneWidget);
    expect(find.text(_newListingTitle), findsNothing);
  });

  testWidgets('ilanı yayından kaldırma, düzenleme, silme', variant: ios, (
    tester,
  ) async {
    await pumpApp(tester);
    await login(tester, 'Hostes');
    await tapOn(tester, navigationItem('Hesabım'));
    await tapOn(tester, find.text('İlanlarım'));
    await snapshot('ilanlarim');

    // Onaylı ilan: yayından kaldırılır, yeniden yayınlanır.
    await tapOn(tester, find.text('Yayından kaldır'));
    await tapOn(tester, find.text('Kaldır'));
    expect(find.text('Yayından kaldırıldı'), findsOneWidget);
    await snapshot('ilan-kaldirildi');

    await tapOn(tester, find.text('Yeniden yayınla'));
    expect(find.textContaining('gün kaldı'), findsOneWidget);

    await tapOn(tester, find.text('Düzenle'));
    await tapOn(tester, find.text('Devam'));
    expect(find.text('Kaydet'), findsOneWidget);
    await tapOn(tester, find.text('Düzenle'));
    await tester.enterText(
      find.widgetWithText(
        TextFormField,
        'Anadolu yakasında okul servisi '
        'hostesliği',
      ),
      'Güncellenen hostes ilanı',
    );
    await tapOn(tester, find.text('Devam'));
    await tapOn(tester, find.text('Kaydet'));
    expect(find.text('Güncellenen hostes ilanı'), findsOneWidget);

    // Düzenlenen ilan yeniden onaya gider; onaylanana kadar yayında değildir.
    expect(find.text('Onay bekliyor'), findsOneWidget);
    expect(find.textContaining('gün kaldı'), findsNothing);
    expect(find.text('Yayından kaldır'), findsNothing);
    expect(find.text('Süreyi uzat'), findsNothing);
    await snapshot('ilan-yeniden-onayda');

    await tapOn(tester, find.text('Sil'));
    await tapOn(tester, find.widgetWithText(TextButton, 'Sil').last);
    expect(find.text('Bu bölümde ilanınız yok'), findsOneWidget);
    await snapshot('ilan-silindi');
  });

  testWidgets('filtreler birbirini bozmaz', variant: ios, (tester) async {
    await pumpApp(tester);
    await login(tester, 'Şoför');
    await tapOn(tester, navigationItem('İlan Ara'));

    await tapOn(tester, find.byTooltip('Filtrele'));
    await tapOn(tester, find.widgetWithText(ChoiceChip, 'Araç aranıyor'));
    await _choose(tester, _field('İl'), 'İstanbul');
    await _choose(tester, _field('İlçeler'), 'Ataşehir', multiple: true);
    await tapOn(tester, find.widgetWithText(ChoiceChip, 'Minibüs'));
    await snapshot('filtreler');
    await tapOn(tester, find.text('1 ilanı göster'));

    expect(find.text('1 ilan bulundu'), findsOneWidget);
    await snapshot('arama-sonuclari');
    final screen = find.byType(SearchScreen);
    for (final label in ['Araç aranıyor', 'İstanbul', 'Ataşehir', 'Minibüs']) {
      expect(
        find.descendant(
          of: screen,
          matching: find.widgetWithText(InputChip, label),
        ),
        findsOneWidget,
      );
    }

    // Birini kaldırınca diğerleri kalır.
    await tapOn(tester, find.byTooltip('Minibüs filtresini kaldır'));
    expect(find.widgetWithText(InputChip, 'Ataşehir'), findsOneWidget);
    expect(find.widgetWithText(InputChip, 'Minibüs'), findsNothing);

    // Sekme değişince filtreler korunur.
    await tapOn(tester, navigationItem('Ana Sayfa'));
    await tapOn(tester, navigationItem('İlan Ara'));
    expect(find.widgetWithText(InputChip, 'Ataşehir'), findsOneWidget);
  });

  testWidgets(
    'tek süzgeç çipi sonuç sayısı ve kartlarla aynı sol kenarda',
    variant: ios,
    (tester) async {
      await pumpApp(tester);
      await login(tester, 'Şoför');
      await tapOn(tester, navigationItem('İlan Ara'));
      await tapOn(tester, find.byTooltip('Filtrele'));
      await tapOn(tester, find.widgetWithText(ChoiceChip, 'Minibüs'));
      await tapOn(tester, find.textContaining('ilanı göster'));

      // Az çip varken yatay kaydırma alanı içeriği kadar daralıp ortalanmaz.
      final chip = tester.getTopLeft(find.widgetWithText(InputChip, 'Minibüs'));
      final count = tester.getTopLeft(find.textContaining('ilan bulundu'));
      final card = tester.getTopLeft(find.byType(ListingCard).first);
      expect(chip.dx, closeTo(count.dx, 0.5));
      expect(chip.dx, closeTo(card.dx, 0.5));
    },
  );

  testWidgets('favori, arama ve WhatsApp, şikâyet', variant: ios, (
    tester,
  ) async {
    final launcher = await pumpApp(tester);
    await login(tester, 'Hostes');

    await tapOn(tester, find.byType(ListingCard).first);
    await tapOn(tester, find.byTooltip('Favorilere ekle'));
    expect(find.byTooltip('Favorilerden çıkar'), findsOneWidget);

    await tapOn(tester, find.widgetWithText(FilledButton, 'Ara'));
    await tapOn(tester, find.widgetWithText(FilledButton, 'WhatsApp'));
    expect(launcher.opened, ['tel:5000000001', 'whatsapp:5000000001']);
    expect(find.text('0500 000 00 01'), findsOneWidget);
    await snapshot('iletisim-acik');

    await tapOn(tester, find.text('Şikâyet Et'));
    await tapOn(tester, find.text('Spam veya tekrar eden ilan'));
    await tapOn(tester, find.text('Gönder'));
    expect(find.textContaining('Şikâyetiniz alındı'), findsOneWidget);
    await snapshot('sikayet-alindi');

    await tapOn(tester, find.byType(BackButton));
    await tapOn(tester, navigationItem('Hesabım'));
    await tapOn(tester, find.text('Favorilerim'));
    expect(find.byType(ListingCard), findsOneWidget);
    await snapshot('favorilerim');
  });

  testWidgets(
    'oturum ve ayarlar yeniden açılışta korunur; çıkış',
    variant: ios,
    (tester) async {
      final store = MemoryStore();
      await pumpApp(tester, store: store);
      await login(tester, 'Firma');
      await tapOn(tester, navigationItem('Hesabım'));
      await tapOn(tester, find.text('Hesap ayarları'));
      await tapOn(tester, find.widgetWithText(ChoiceChip, 'Koyu'));
      await snapshot('koyu-tema-ayarlar');

      await tester.pumpWidget(const SizedBox());
      await pumpApp(tester, store: store);
      expect(find.text('Yeni eklenen ilanlar'), findsOneWidget);
      expect(
        Theme.of(tester.element(find.text('Yeni eklenen ilanlar'))).brightness,
        Brightness.dark,
      );

      await tapOn(tester, navigationItem('Hesabım'));
      await tapOn(tester, find.text('Çıkış yap'));
      await tapOn(tester, find.widgetWithText(TextButton, 'Çıkış yap'));
      expect(find.text('Üye olmadan ilanlara göz at'), findsOneWidget);
    },
  );

  testWidgets(
    'onay akışı: ilan onaya gider, yönetici onaylar, ilan yayına girer',
    variant: ios,
    (tester) async {
      await pumpApp(tester);
      await login(tester, 'Firma');
      await _submitVehicleListing(tester);
      expect(find.text('İlanınız onaya gönderildi.'), findsOneWidget);
      expect(find.text('Onay bekliyor'), findsOneWidget);
      await snapshot('onay-gonderildi');

      // İlanlarım: durum rozeti görünür, süzgeç onay bekleyenleri ayırır.
      await tapOn(tester, find.byType(BackButton));
      await tapOn(tester, navigationItem('Hesabım'));
      await tapOn(tester, find.text('İlanlarım'));
      expect(
        find.descendant(
          of: _cardOf(_newListingTitle),
          matching: find.text('Onay bekliyor'),
        ),
        findsOneWidget,
      );
      await tapOn(tester, find.text('Onay bekleyen'));
      expect(_cardOf(_newListingTitle), findsOneWidget);
      expect(_cardOf(_seedPendingTitle), findsOneWidget);
      await snapshot('onay-ilanlarim');

      // Herkese açık listelerde ve aramada yoktur.
      await tapOn(tester, find.byType(BackButton));
      await tapOn(tester, navigationItem('Ana Sayfa'));
      expect(find.text(_newListingTitle), findsNothing);
      await tapOn(tester, navigationItem('İlan Ara'));
      final search = find.descendant(
        of: find.byType(SearchScreen),
        matching: find.byType(TextField),
      );
      await _typeSearch(tester, search, 'Beşiktaş');
      expect(find.text(_newListingTitle), findsNothing);

      // Yönetici kuyrukta görür ve onaylar.
      await logout(tester);
      await login(tester, 'Yönetici');
      await tapOn(tester, navigationItem('Hesabım'));
      expect(find.text('Yönetim'), findsOneWidget);
      expect(find.text('Moderatörler'), findsOneWidget);
      await snapshot('onay-yonetim');
      await tapOn(tester, find.text('İlan onayları'));
      // Üç örnek ilan ve yeni ilan.
      expect(find.textContaining('4 ilan onay bekliyor'), findsOneWidget);
      await snapshot('onay-kuyruk');

      await tapOn(tester, find.text(_newListingTitle));
      expect(find.text('İlanı incele'), findsOneWidget);
      expect(find.text(_newListingTitle), findsOneWidget);
      await snapshot('onay-inceleme');
      await tapOn(tester, find.widgetWithText(FilledButton, 'Onayla'));
      expect(find.text('İlanı onayla'), findsOneWidget);
      await tapOn(tester, find.widgetWithText(TextButton, 'Onayla'));
      expect(
        find.text('İlan onaylandı; sahibine bildirim gönderildi.'),
        findsOneWidget,
      );
      // Liste, yeni ilanı bulmak için kaydırılmıştı; özet satırı üstte.
      await tester.drag(
        find.byType(Scrollable).hitTestable().first,
        const Offset(0, 1000),
      );
      await tester.pumpAndSettle();
      expect(find.textContaining('3 ilan onay bekliyor'), findsOneWidget);
      expect(find.text(_newListingTitle), findsNothing);
      await snapshot('onay-onaylandi');

      // Firma bildirimi okur; ilan 14 gün yayında kalacak şekilde yayına girer.
      await tapOn(tester, find.byType(BackButton));
      await logout(tester);
      await login(tester, 'Firma');
      await _openNotifications(tester);
      expect(find.text('İlanınız onaylandı'), findsOneWidget);
      expect(
        find.textContaining('ilanınız yayına alındı. 14 gün görünecek.'),
        findsOneWidget,
      );
      await snapshot('onay-bildirim');

      await tapOn(tester, find.text('İlanınız onaylandı'));
      expect(find.text('İlan Detayı'), findsOneWidget);
      expect(find.text('Onay bekliyor'), findsNothing);
      expect(find.text('Süreyi uzat'), findsOneWidget);
      expect(find.textContaining('Bitiş: 25 Aralık 2026'), findsOneWidget);
      await snapshot('onay-yayinda');

      // Artık aramada görünür.
      await tapOn(tester, find.byType(BackButton));
      await tapOn(tester, find.byType(BackButton));
      await tapOn(tester, navigationItem('İlan Ara'));
      await _typeSearch(tester, search, 'Beşiktaş');
      expect(
        find.descendant(
          of: find.byType(ListingCard),
          matching: find.text(_newListingTitle),
        ),
        findsOneWidget,
      );
      await snapshot('onay-aramada');
    },
  );

  testWidgets(
    'onay akışı: ilan reddedilir, sahibi sebebi okuyup yeniden gönderir',
    variant: ios,
    (tester) async {
      await pumpApp(tester);
      await login(tester, 'Moderatör');
      await _openQueue(tester);
      expect(find.textContaining('3 ilan onay bekliyor'), findsOneWidget);
      await tapOn(tester, find.text(_seedPendingTitle));
      await tapOn(tester, find.text('Reddet'));
      expect(find.text('İlanı reddet'), findsOneWidget);

      // Sebep zorunludur; çok kısa sebep de kabul edilmez.
      await tapOn(tester, _inSheet(find.text('Reddet')));
      expect(find.text('Sebep en az 5 karakter olmalı'), findsOneWidget);
      await snapshot('red-sebep-zorunlu');
      // iOS'ta form hatası 1 sn sonra duyurulur; zamanlayıcı kalmasın.
      await tester.pump(const Duration(seconds: 1));
      await tester.enterText(_input('Sebep'), 'abc');
      await tapOn(tester, _inSheet(find.text('Reddet')));
      expect(find.text('Sebep en az 5 karakter olmalı'), findsOneWidget);
      await tester.pump(const Duration(seconds: 1));

      // Hazır sebep seçilince alan dolar ve ilan reddedilir.
      await tapOn(tester, _inSheet(find.text('Eksik ya da yanıltıcı bilgi')));
      expect(find.text('Sebep en az 5 karakter olmalı'), findsNothing);
      expect(
        find.widgetWithText(TextFormField, 'Eksik ya da yanıltıcı bilgi'),
        findsOneWidget,
      );
      await snapshot('red-sebep-secildi');
      await tapOn(tester, _inSheet(find.text('Reddet')));
      expect(
        find.text('İlan reddedildi; sebep sahibine iletildi.'),
        findsOneWidget,
      );
      expect(find.textContaining('2 ilan onay bekliyor'), findsOneWidget);
      expect(find.text(_seedPendingTitle), findsNothing);
      await snapshot('red-reddedildi');

      // Sahibi bildirimde sebebi okur.
      await tapOn(tester, find.byType(BackButton));
      await logout(tester);
      await login(tester, 'Firma');
      await _openNotifications(tester);
      expect(find.text('İlanınız onaylanmadı'), findsOneWidget);
      expect(
        find.textContaining('Sebep: Eksik ya da yanıltıcı bilgi'),
        findsOneWidget,
      );
      await snapshot('red-bildirim');

      // İlan detayında sebep ve "Düzenle ve yeniden gönder" görünür.
      await tapOn(tester, find.text('İlanınız onaylanmadı'));
      expect(find.text('Onaylanmadı'), findsOneWidget);
      expect(find.text('Onaylanmama sebebi'), findsOneWidget);
      expect(find.text('Eksik ya da yanıltıcı bilgi'), findsOneWidget);
      expect(find.textContaining('Zeynep A.'), findsOneWidget);
      expect(find.text('Süreyi uzat'), findsNothing);
      await snapshot('red-ilan-detayi');

      // Düzenleyip yeniden gönderince ilan tekrar onay bekler.
      await tapOn(tester, find.text('Düzenle ve yeniden gönder'));
      await tester.enterText(
        find.widgetWithText(TextFormField, _seedPendingTitle),
        'Kadıköy – Kozyatağı servisi için minibüs aranıyor',
      );
      await tapOn(tester, find.text('Devam'));
      expect(find.text('Yeniden gönder'), findsOneWidget);
      await snapshot('red-yeniden-gonder');
      await tapOn(tester, find.text('Yeniden gönder'));
      expect(find.text('İlanınız yeniden onaya gönderildi.'), findsOneWidget);
      expect(find.text('Onay bekliyor'), findsOneWidget);
      expect(find.text('Onaylanmadı'), findsNothing);
      expect(find.text('Onaylanmama sebebi'), findsNothing);
      await snapshot('red-tekrar-onay-bekliyor');
    },
  );

  testWidgets(
    'arama alarmı: kurulur, ilan onaylanınca bildirim gelir, silinir',
    variant: ios,
    (tester) async {
      await pumpApp(tester);
      await login(tester, 'Şoför');

      // Ana sayfadaki kategori aramayı süzgeçle açar.
      await tapOn(tester, find.text('Araç aranıyor').first);
      await tapOn(tester, find.text('Bu arama için haber ver'));
      expect(find.text('Haber vereceğiz · Yönet'), findsOneWidget);
      await snapshot('alarm-kuruldu');

      await tapOn(tester, find.text('Haber vereceğiz · Yönet'));
      expect(find.text('Hesap Ayarları'), findsOneWidget);
      await tester.scrollUntilVisible(
        find.byTooltip('Aramayı sil'),
        200,
        scrollable: find.byType(Scrollable).hitTestable().first,
      );
      await snapshot('alarm-ayarlar');
      await tapOn(tester, find.byType(BackButton));

      // Firma ilan verir, yönetici onaylar.
      await logout(tester);
      await login(tester, 'Firma');
      await _submitVehicleListing(tester);
      await tapOn(tester, find.byType(BackButton));
      await logout(tester);
      await login(tester, 'Yönetici');
      await _openQueue(tester);
      await tapOn(tester, find.text(_newListingTitle));
      await tapOn(tester, find.widgetWithText(FilledButton, 'Onayla'));
      await tapOn(tester, find.widgetWithText(TextButton, 'Onayla'));
      await tapOn(tester, find.byType(BackButton));
      await logout(tester);

      // Alarm sahibine haber gelir; dokununca ilan açılır.
      await login(tester, 'Şoför');
      await _openNotifications(tester);
      expect(find.text('Aramanıza uygun yeni ilan'), findsOneWidget);
      await snapshot('alarm-bildirim');
      await tapOn(tester, find.text('Aramanıza uygun yeni ilan'));
      expect(find.text('İlan Detayı'), findsOneWidget);
      expect(find.text(_newListingTitle), findsOneWidget);

      // Alarm silinince düğme yeniden kurmayı önerir.
      await tapOn(tester, find.byType(BackButton));
      await tapOn(tester, find.byType(BackButton));
      await tapOn(tester, navigationItem('İlan Ara'));
      await tapOn(tester, find.text('Haber vereceğiz · Yönet'));
      await tapOn(tester, find.byTooltip('Aramayı sil'));
      expect(find.byTooltip('Aramayı sil'), findsNothing);
      await tapOn(tester, find.byType(BackButton));
      expect(find.text('Bu arama için haber ver'), findsOneWidget);
    },
  );

  testWidgets('sıradan kullanıcı Yönetim bölümünü görmez', variant: ios, (
    tester,
  ) async {
    await pumpApp(tester);
    for (final demo in ['Hostes', 'Şoför', 'Firma']) {
      await login(tester, demo);
      await tapOn(tester, navigationItem('Hesabım'));
      expect(find.text('Yönetim'), findsNothing, reason: demo);
      expect(find.text('İlan onayları'), findsNothing, reason: demo);
      expect(find.text('Moderatörler'), findsNothing, reason: demo);
      if (demo == 'Hostes') await snapshot('yonetim-yok');
      await logout(tester);
    }
  });

  testWidgets(
    'yönetici moderatör yetkisini kaldırır, telefonla arayıp verir',
    variant: ios,
    (tester) async {
      await pumpApp(tester);
      await login(tester, 'Yönetici');
      await tapOn(tester, navigationItem('Hesabım'));
      await tapOn(tester, find.text('Moderatörler'));
      expect(find.text('Zeynep Aksoy'), findsOneWidget);
      // Yönetici içindir: telefon maskelenmez.
      expect(find.text('0500 000 00 04'), findsOneWidget);
      await snapshot('moderatorler');

      // Yetkiyi kaldırmadan önce onay istenir.
      await tapOn(tester, find.widgetWithText(TextButton, 'Yetkiyi kaldır'));
      expect(
        find.textContaining('artık ilanları onaylayıp reddedemeyecek'),
        findsOneWidget,
      );
      await tapOn(
        tester,
        find.widgetWithText(TextButton, 'Yetkiyi kaldır').last,
      );
      expect(
        find.text('Zeynep Aksoy için moderatör yetkisi kaldırıldı.'),
        findsOneWidget,
      );
      expect(find.text('0500 000 00 04'), findsNothing);
      expect(find.textContaining('Henüz moderatör yok'), findsOneWidget);
      await snapshot('moderator-kaldirildi');

      // Başka bir kullanıcıyı telefon numarasıyla bulup yetki verir.
      await _typeSearch(
        tester,
        find.widgetWithText(TextField, 'Telefon ya da ad ile ara'),
        '0500 000 00 02',
      );
      expect(find.text('Ahmet Kaya'), findsOneWidget);
      await snapshot('moderator-arama');
      await tapOn(tester, find.widgetWithText(FilledButton, 'Yetki ver'));
      expect(
        find.text('Ahmet Kaya artık moderatör. Kendisine bildirim gönderildi.'),
        findsOneWidget,
      );
      expect(find.widgetWithText(TextButton, 'Yetkiyi kaldır'), findsOneWidget);
      await snapshot('moderator-eklendi');

      // Yetkisi alınan hesap Yönetim bölümünü görmez, bildirimi vardır.
      await tapOn(tester, find.byType(BackButton));
      await logout(tester);
      await login(tester, 'Moderatör');
      await tapOn(tester, navigationItem('Hesabım'));
      expect(find.text('Yönetim'), findsNothing);
      await _openNotifications(tester);
      expect(find.text('Moderatör yetkiniz kaldırıldı'), findsOneWidget);
      await snapshot('moderator-yetki-kalkti');

      // Yetki verilen hesapta yalnızca "İlan onayları" açılır.
      await tapOn(tester, find.byType(BackButton));
      await logout(tester);
      await login(tester, 'Şoför');
      await tapOn(tester, navigationItem('Hesabım'));
      expect(find.text('Yönetim'), findsOneWidget);
      expect(find.text('İlan onayları'), findsOneWidget);
      expect(find.text('Moderatörler'), findsNothing);
      await snapshot('moderator-yeni-yonetim');
      await _openNotifications(tester);
      expect(find.text('Moderatör yetkisi verildi'), findsOneWidget);
    },
  );

  // Küçük ekran + büyük yazı + koyu tema: taşma hatası olmamalı.
  for (final scale in [1.0, 2.0]) {
    testWidgets('ekranlar taşmadan çizilir (yazı x$scale)', variant: ios, (
      tester,
    ) async {
      tester.platformDispatcher.textScaleFactorTestValue = scale;
      tester.platformDispatcher.platformBrightnessTestValue = Brightness.dark;
      addTearDown(tester.platformDispatcher.clearAllTestValues);

      await pumpApp(tester, size: const Size(375, 667));
      expect(tester.takeException(), isNull, reason: 'karşılama');
      await login(tester, 'Firma');

      Future<void> check(String screen) async {
        final scrollables = find.byType(Scrollable);
        if (scrollables.evaluate().isNotEmpty) {
          await tester.drag(
            scrollables.first,
            const Offset(0, -3000),
            warnIfMissed: false,
          );
          await tester.pumpAndSettle();
        }
        expect(tester.takeException(), isNull, reason: screen);
        final slug = searchKey(screen).replaceAll(' ', '-');
        await snapshot('yazi-x${scale.toInt()}-$slug');
      }

      // check sayfayı sonuna kaydırır; üstteki öğeye dokunmak için başa dön.
      Future<void> toTop() async {
        await tester.drag(
          find.byType(Scrollable).hitTestable().first,
          const Offset(0, 3000),
        );
        await tester.pumpAndSettle();
      }

      await check('ana sayfa');
      await tapOn(tester, navigationItem('İlan Ara'));
      await check('arama');
      await tapOn(tester, find.byTooltip('Filtrele'));
      await check('filtreler');
      await tapOn(tester, find.textContaining('ilanı göster'));
      await tapOn(tester, navigationItem('İlan Ver'));
      await check('ilan tipi');
      await tapOn(tester, find.text('Şoför aranıyor'));
      await check('ilan formu');
      await tapOn(tester, find.text('Devam'));
      await tapOn(tester, find.text('Onaya gönder'));
      await check('onay uyarısı');
      await tapOn(tester, find.text('Yine de gönder'));
      await check('onay bekleyen ilan detayı');
      await tapOn(tester, find.byType(BackButton));
      await tapOn(tester, navigationItem('Hesabım'));
      await check('hesabım');
      await toTop();
      await tapOn(tester, find.text('İlanlarım'));
      await check('ilanlarım');
      await tapOn(tester, find.byType(BackButton));
      await logout(tester);

      // Yönetici: onay kuyruğu, inceleme, red sebebi sheet'i, moderatörler.
      await login(tester, 'Yönetici');
      await tapOn(tester, navigationItem('Hesabım'));
      await check('yönetim');
      await toTop();
      await tapOn(tester, find.text('İlan onayları'));
      await check('ilan onayları');
      await tapOn(tester, find.textContaining('Gönderen:').first);
      await check('ilan inceleme');
      await tapOn(tester, find.text('Reddet'));
      await check('red sebebi');
      await tapOn(tester, find.text('Vazgeç'));
      await tapOn(tester, find.byType(BackButton));
      await tapOn(tester, find.byType(BackButton));
      await tapOn(tester, find.text('Moderatörler'));
      await check('moderatörler');
      await toTop();
      await _typeSearch(
        tester,
        find.widgetWithText(TextField, 'Telefon ya da ad ile ara'),
        '0500 000 00 02',
      );
      await check('moderatör arama');
      await tapOn(tester, find.byType(BackButton));
      await logout(tester);

      // Onaylanmayan ilanın sahibi: bildirim ve durum bandı.
      await login(tester, 'Şoför');
      await _openNotifications(tester);
      await check('bildirimler');
      await tapOn(tester, find.text('İlanınız onaylanmadı'));
      await check('onaylanmayan ilan detayı');
    });
  }
}
