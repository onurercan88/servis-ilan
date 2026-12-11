// Simülatör görüntülerinde bulunan iki kusurun denemesi:
// 1) hatalı alanın hata yazısı kaydırma alanının altında kalıyordu,
// 2) aşağı çekip yenileme sarmalayıcısı boş durumu sola yaslıyordu.
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/shared/widgets/common.dart';
import 'package:servis_ilan/shared/widgets/form_fields.dart';

import 'helpers.dart';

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

  // 390x844 eski, 402x874 yeni iPhone'ların mantıksal boyutudur.
  for (final size in const [Size(390, 844), Size(402, 874)]) {
    testWidgets('ilk hatalı alan hata yazısıyla görünür $size', variant: ios, (
      tester,
    ) async {
      await pumpApp(tester, size: size);
      await login(tester, 'Firma');
      await tapOn(tester, navigationItem('İlan Ver'));
      await tapOn(tester, find.text('Araç aranıyor'));
      await tapOn(tester, find.text('Devam'));
      await tester.enterText(_input('Yolcu kapasitesi'), '16');
      await _choose(tester, _field('İlçeler').first, 'Kartal', multiple: true);
      await _choose(tester, _field('İl').last, 'İstanbul');
      await _choose(tester, _field('İlçeler').last, 'Beşiktaş', multiple: true);
      await tester.enterText(
        _input('Boş bırakırsanız otomatik oluşturulur'),
        'Ara 0532 111 22 33',
      );
      await tapOn(tester, find.text('Devam'));
      await tester.pumpAndSettle();

      final error = find.text('Telefon numarası yazmayın.');
      expect(error, findsOneWidget);
      final viewport = tester.getRect(
        find.ancestor(of: error, matching: find.byType(Scrollable)).first,
      );
      final text = tester.getRect(error);
      expect(text.top, greaterThanOrEqualTo(viewport.top));
      expect(text.bottom, lessThanOrEqualTo(viewport.bottom));
      // iOS'ta form hatası 1 sn sonra duyurulur; bekleyen zamanlayıcı kalmasın.
      await tester.pump(const Duration(seconds: 1));
    });
  }

  testWidgets('eksik alanlar varken ilk hatalı alan görünür bölgeye gelir', (
    tester,
  ) async {
    await pumpApp(tester);
    await tapOn(tester, find.text('Üye Ol'));
    await tapOn(tester, find.text('Firmayım'));
    await tapOn(tester, find.text('SMS Kodu Gönder'));
    final error = find.text('Bu alan zorunlu');
    expect(error, findsWidgets);
    final viewport = tester.getRect(
      find.ancestor(of: error.first, matching: find.byType(Scrollable)).first,
    );
    final text = tester.getRect(error.first);
    expect(text.top, greaterThanOrEqualTo(viewport.top));
    expect(text.bottom, lessThanOrEqualTo(viewport.bottom));
  });

  testWidgets('yenileme sarmalayıcısında boş durum ortalanır', (tester) async {
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Column(
            children: [
              Expanded(
                child: PullToRefresh(
                  onRefresh: () async => null,
                  child: const SingleChildScrollView(
                    physics: AlwaysScrollableScrollPhysics(),
                    child: EmptyState(
                      icon: Icons.post_add,
                      title: 'Bu bölümde ilanınız yok',
                    ),
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
    final screen = tester.getRect(find.byType(Scaffold));
    expect(tester.getCenter(find.byIcon(Icons.post_add)).dx, screen.center.dx);
    expect(
      tester.getCenter(find.text('Bu bölümde ilanınız yok')).dx,
      screen.center.dx,
    );
  });
}
