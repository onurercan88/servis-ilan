import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/app.dart';
import 'package:servis_ilan/core/config/app_config.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/services/contact_launcher.dart';
import 'package:servis_ilan/services/key_value_store.dart';

/// Testlerde sabit saat.
final testNow = DateTime(2026, 12, 11, 12);

const iPhone = Size(390, 844);

class FakeContactLauncher implements ContactLauncher {
  final opened = <String>[];

  @override
  Future<bool> call(String phone) async {
    opened.add('tel:$phone');
    return true;
  }

  @override
  Future<bool> whatsApp(String phone, String message) async {
    opened.add('whatsapp:$phone');
    return true;
  }

  @override
  Future<bool> email(String address) async {
    opened.add('mailto:$address');
    return true;
  }
}

Future<MockDatabase> openDatabase([MemoryStore? store]) =>
    MockDatabase.open(store: store ?? MemoryStore(), clock: () => testNow);

Future<FakeContactLauncher> pumpApp(
  WidgetTester tester, {
  MemoryStore? store,
  Size size = iPhone,
}) async {
  tester.view.physicalSize = size * 3;
  tester.view.devicePixelRatio = 3;
  addTearDown(tester.view.reset);

  final launcher = FakeContactLauncher();
  await tester.pumpWidget(
    await bootstrapApp(
      config: const AppConfig(mockLatency: Duration.zero),
      store: store ?? MemoryStore(),
      clock: () => testNow,
      contactLauncher: launcher,
    ),
  );
  await tester.pumpAndSettle();
  return launcher;
}

/// Görünür hale getirip dokunur ve animasyonları bitirir.
Future<void> tapOn(WidgetTester tester, Finder finder) async {
  await tester.ensureVisible(finder);
  await tester.pumpAndSettle();
  await tester.tap(finder);
  await tester.pumpAndSettle();
}

Finder navigationItem(String label) =>
    find.descendant(of: find.byType(NavigationBar), matching: find.text(label));

/// Karşılama ekranından demo hesapla giriş ("Firma", "Şoför", "Hostes").
Future<void> login(WidgetTester tester, String demo) async {
  await tapOn(tester, find.text('Giriş Yap'));
  await tapOn(tester, find.text('$demo demo'));
  await tapOn(tester, find.text('Kod Gönder'));
  await tester.enterText(find.byType(TextField).last, AppConfig.mockOtp);
  await tester.pumpAndSettle();
}
