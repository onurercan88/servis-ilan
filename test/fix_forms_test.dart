import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/app.dart';
import 'package:servis_ilan/core/config/app_config.dart';
import 'package:servis_ilan/core/theme/app_theme.dart';
import 'package:servis_ilan/core/utils/validators.dart';
import 'package:servis_ilan/features/auth/profile_form.dart';
import 'package:servis_ilan/features/listings/create/listing_draft.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/shared/widgets/form_fields.dart';

import 'helpers.dart';

const _ios = TargetPlatformVariant(<TargetPlatform>{TargetPlatform.iOS});

/// Tek bir alanı uygulama temasıyla gösterir.
Widget _host(Widget child) => MaterialApp(
  theme: buildTheme(Brightness.light),
  home: Scaffold(
    resizeToAvoidBottomInset: false,
    body: ListView(children: [child]),
  ),
);

void _landscape(WidgetTester tester) {
  tester.view.physicalSize = const Size(844, 390) * 3;
  tester.view.devicePixelRatio = 3;
  addTearDown(tester.view.reset);
}

Finder _input(String label) => find.widgetWithText(TextFormField, label);

void main() {
  setUpAll(() => EditableText.debugDeterministicCursor = true);

  test('metindeki telefon numarası her yaygın ayraçla yakalanır', () {
    for (final text in [
      '0532 111 22 33',
      'Ara 05321112233',
      '+90 (532) 111-22-33',
      '90 532 111 22 33',
      '532 111 22 33',
      '0532/111/22/33',
      '0532,111,22,33',
      '0532_111_22_33',
      '0532.11.12.233',
      '0 5 3 2 1 1 1 2 2 3 3',
      '0212 111 22 33',
      'Yıldız Turizm 0532 111 22 33',
    ]) {
      expect(validateNoPhone(text), isNotNull, reason: text);
    }
  });

  test('ücret aralığı, saat ve tarih telefon sayılmaz', () {
    for (final text in [
      '',
      'Maaş 45.000-55.000 TL',
      '45000 - 55000',
      '50000-55000',
      '50.000 - 55.000',
      '45.000,00 - 55.000,00',
      '500 000 - 550 000 TL',
      'Saat 05.30-07.30 / 16.30-18.30',
      '05.01.2027 - 18.06.2027',
      '2018 model, 16 kişilik',
    ]) {
      expect(validateNoPhone(text), isNull, reason: text);
    }
  });

  test('düzenlemede otomatik başlık yenilenir, elle yazılan korunur', () async {
    final seed = (await openDatabase()).listings['l-1']!;
    final draft = ListingDraft.fromListing(seed);
    expect(draft.title.text, seed.title);

    draft.title.clear();
    final generated = seed.copyWith(content: draft.build());
    expect(generated.title, 'Minibüs aranıyor: Ataşehir – Sarıyer');

    final edited = ListingDraft.fromListing(generated);
    expect(edited.title.text, isEmpty);
    edited.vehicleType = VehicleType.bus;
    edited.toDistricts = ['Beşiktaş'];
    expect(edited.build().title, 'Otobüs aranıyor: Ataşehir – Beşiktaş');
    draft.dispose();
    edited.dispose();
  });

  testWidgets('seçilen tarih kaldırılabilir', (tester) async {
    DateTime? value = DateTime(2026, 12, 20);
    await tester.pumpWidget(
      _host(
        StatefulBuilder(
          builder: (context, setState) => DateField(
            label: 'Tarih',
            value: value,
            first: testNow,
            onChanged: (v) => setState(() => value = v),
          ),
        ),
      ),
    );

    await tester.tap(find.text('Tarihi kaldır'));
    await tester.pump();
    expect(value, isNull);
    expect(find.text('Tarihi kaldır'), findsNothing);
  });

  testWidgets(
    'yatay telefonda saat tekerleğinde Tamam görünür',
    variant: _ios,
    (tester) async {
      _landscape(tester);
      int? picked;
      await tester.pumpWidget(
        _host(
          TimeField(
            label: 'Başlangıç saati',
            minutes: 420,
            onChanged: (v) => picked = v,
          ),
        ),
      );

      await tester.tap(find.byType(PickerField));
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);
      await tester.tap(find.text('Tamam'));
      await tester.pumpAndSettle();
      expect(picked, 420);
    },
  );

  testWidgets('yatay telefonda klavye açıkken ilçe listesi taşmaz', (
    tester,
  ) async {
    _landscape(tester);
    await tester.pumpWidget(
      _host(
        DistrictsField(
          province: 'İstanbul',
          selected: const [],
          onChanged: (_) {},
        ),
      ),
    );
    await tester.tap(find.byType(PickerField));
    await tester.pumpAndSettle();
    await tester.tap(find.byType(TextField));
    // 209 mantıksal piksellik klavye (x3).
    tester.view.viewInsets = const FakeViewPadding(bottom: 627);
    await tester.pumpAndSettle();

    expect(tester.takeException(), isNull);
    expect(find.byType(CheckboxListTile).hitTestable(), findsWidgets);
    // Yerleşim değişirken arama alanı odağı kaybetmez.
    expect(
      tester.widget<EditableText>(find.byType(EditableText)).focusNode.hasFocus,
      isTrue,
    );

    // Klavye kapanınca "Tamam" geri gelir.
    tester.view.resetViewInsets();
    await tester.pumpAndSettle();
    expect(find.text('Tamam').hitTestable(), findsOneWidget);
  });

  for (final scale in [2.0, 3.1]) {
    testWidgets(
      'yatay telefonda büyük yazıda ilçe seçimi onaylanır (x$scale)',
      (tester) async {
        _landscape(tester);
        // Çentik ve ana ekran çubuğu (x3).
        tester.view.padding = const FakeViewPadding(
          left: 141,
          right: 141,
          bottom: 63,
        );
        tester.platformDispatcher.textScaleFactorTestValue = scale;
        addTearDown(tester.platformDispatcher.clearAllTestValues);
        var selected = <String>[];
        await tester.pumpWidget(
          _host(
            DistrictsField(
              province: 'İstanbul',
              selected: const ['Adalar'],
              onChanged: (v) => selected = v,
            ),
          ),
        );
        await tester.tap(find.byType(PickerField));
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
        expect(find.text('Temizle').hitTestable(), findsOneWidget);

        // Klavye açılıp kapanınca da taşma olmaz.
        await tester.tap(find.byType(TextField));
        tester.view.viewInsets = const FakeViewPadding(bottom: 627);
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
        tester.view.resetViewInsets();
        await tester.pumpAndSettle();

        await tester.tap(find.text('Tamam (1)'));
        await tester.pumpAndSettle();
        expect(selected, ['Adalar']);
      },
    );
  }

  testWidgets('firma adına telefon numarası yazılamaz', variant: _ios, (
    tester,
  ) async {
    await pumpApp(tester);
    await tapOn(tester, find.text('Üye Ol'));
    await tapOn(tester, find.text('Firmayım'));
    await tester.enterText(_input('Firma adı'), 'Yıldız Turizm 0532 111 22 33');
    await tapOn(tester, find.text('SMS Kodu Gönder'));
    expect(find.text('Telefon numarası yazmayın.'), findsOneWidget);
    // iOS'ta form hatası 1 sn gecikmeyle seslendirilir; zamanlayıcı kalmasın.
    await tester.pump(const Duration(seconds: 1));
  });

  testWidgets('fotoğraf yüklenirken Kaydet kapalıdır', variant: _ios, (
    tester,
  ) async {
    await pumpApp(tester);
    await login(tester, 'Şoför');
    await tapOn(tester, navigationItem('Hesabım'));
    await tapOn(tester, find.text('Profil bilgilerim'));

    final draft = tester
        .widget<ProfileFields>(find.byType(ProfileFields))
        .draft;
    final save = find.widgetWithText(FilledButton, 'Kaydet');
    draft.uploading.value = true;
    await tester.pump();
    expect(tester.widget<FilledButton>(save).onPressed, isNull);

    draft.uploading.value = false;
    await tester.pump();
    expect(tester.widget<FilledButton>(save).onPressed, isNotNull);
  });

  testWidgets(
    'profil değişince dokunulmamış ilan taslağı yenilenir',
    variant: _ios,
    (tester) async {
      await pumpApp(tester);
      await login(tester, 'Şoför');
      await tapOn(tester, navigationItem('İlan Ver'));
      await tapOn(tester, find.text('Aracımla iş arıyorum'));

      Future<void> changeCapacity(String value) async {
        await tapOn(tester, navigationItem('Hesabım'));
        await tapOn(tester, find.text('Profil bilgilerim'));
        await tester.enterText(_input('Araç kapasitesi (kişi)'), value);
        await tapOn(tester, find.text('Kaydet'));
        await tapOn(tester, navigationItem('İlan Ver'));
      }

      await changeCapacity('19');
      expect(_input('19'), findsOneWidget);

      // Kullanıcının yazdıkları korunur.
      const hint = 'Eklemek istedikleriniz (telefon numarası yazmayın)';
      await tester.enterText(_input(hint), 'Notum');
      await changeCapacity('21');
      expect(_input('19'), findsOneWidget);
      expect(find.text('Notum'), findsOneWidget);
    },
  );

  testWidgets('profil kaydedilirken geri dönülemez', variant: _ios, (
    tester,
  ) async {
    tester.view.physicalSize = iPhone * 3;
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);

    // Gecikmeli istekler için oturum baştan açık.
    final store = MemoryStore();
    final database = await openDatabase(store);
    database.sessionUserId = 'u-driver';
    await database.save();
    await tester.pumpWidget(
      await bootstrapApp(
        config: const AppConfig(mockLatency: Duration(seconds: 1)),
        store: store,
        clock: () => testNow,
        contactLauncher: FakeContactLauncher(),
      ),
    );

    Future<void> finishRequests() async {
      await tester.pump(const Duration(seconds: 5));
      await tester.pumpAndSettle();
    }

    await finishRequests();
    await tapOn(tester, navigationItem('Hesabım'));
    await finishRequests();
    await tapOn(tester, find.text('Profil bilgilerim'));
    await tester.ensureVisible(find.text('Kaydet'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Kaydet'));
    await tester.pump();

    await tester.tap(find.byType(BackButton));
    await tester.pump(const Duration(milliseconds: 500));
    expect(
      ModalRoute.of(tester.element(find.text('Kaydet')))!.isCurrent,
      isTrue,
    );

    await finishRequests();
    expect(find.text('Profil Bilgilerim'), findsNothing);
    await finishRequests();
  });
}
