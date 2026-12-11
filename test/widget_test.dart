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

  testWidgets('firma üyeliği: form, KVKK onayı, SMS kodu', variant: ios, (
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
    await tapOn(tester, find.text('Yayınla'));

    // Detayda sahibine yönetim düğmeleri gösterilir.
    expect(find.text('İlan Detayı'), findsOneWidget);
    expect(find.text('Süreyi uzat'), findsOneWidget);
    await snapshot('ilan-yayinda');

    await tapOn(tester, find.byType(BackButton));
    expect(find.textContaining('Adım 1/3'), findsOneWidget);
    await tapOn(tester, navigationItem('Ana Sayfa'));
    expect(find.text('Minibüs aranıyor: Kartal – Beşiktaş'), findsWidgets);
  });

  testWidgets('ilanı düzenleme, yayından kaldırma, silme', variant: ios, (
    tester,
  ) async {
    await pumpApp(tester);
    await login(tester, 'Hostes');
    await tapOn(tester, navigationItem('Hesabım'));
    await tapOn(tester, find.text('İlanlarım'));
    await snapshot('ilanlarim');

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

    await tapOn(tester, find.text('Yayından kaldır'));
    await tapOn(tester, find.text('Kaldır'));
    expect(find.text('Yayından kaldırıldı'), findsOneWidget);
    await snapshot('ilan-kaldirildi');

    await tapOn(tester, find.text('Yeniden yayınla'));
    expect(find.textContaining('gün kaldı'), findsOneWidget);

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
      await tapOn(tester, find.text('Yayınla'));
      await check('yayın onayı');
      await tapOn(tester, find.text('Yine de yayınla'));
      await check('ilan detayı');
      await tapOn(tester, find.byType(BackButton));
      await tapOn(tester, navigationItem('Hesabım'));
      await check('hesabım');
    });
  }
}
