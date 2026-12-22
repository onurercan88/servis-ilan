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

/// Simülatör ya da cihazda ekran görüntüsü alır; masaüstü testlerinde boş geçer.
Future<void> Function(String name) snapshot = (_) async {};

class FakeContactLauncher implements ContactLauncher {
  final opened = <String>[];

  /// Bilgi sayfası yayında mı.
  var pageOnline = true;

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

  @override
  Future<bool> webPage(Uri page) async {
    if (pageOnline) opened.add('$page');
    return pageOnline;
  }
}

Future<MockDatabase> openDatabase([MemoryStore? store]) =>
    MockDatabase.open(store: store ?? MemoryStore(), clock: () => testNow);

Future<FakeContactLauncher> pumpApp(
  WidgetTester tester, {
  MemoryStore? store,
  Size size = iPhone,
}) async {
  if (tester.binding is LiveTestWidgetsFlutterBinding) {
    // Cihazda gerçek ekran boyutu kullanılır. Ekran klavyesi akışı bozmasın
    // diye metin girişi masaüstündeki gibi taklit edilir.
    tester.testTextInput.register();
  } else {
    tester.view.physicalSize = size * 3;
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
  }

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
  // Alttaki bildirim düğmeyi örtebilir; gerçek zamanlı çalışmada (simülatör)
  // süresi henüz dolmamış olur.
  final messenger = find.byType(ScaffoldMessenger);
  if (messenger.evaluate().isNotEmpty) {
    tester
        .state<ScaffoldMessengerState>(messenger.first)
        .removeCurrentSnackBar();
    await tester.pumpAndSettle();
  }
  // Tembel listede ekran dışındaki öğe henüz oluşturulmamış olabilir.
  for (var i = 0; i < 10 && finder.evaluate().isEmpty; i++) {
    await tester.drag(
      find.byType(Scrollable).hitTestable().first,
      const Offset(0, -300),
    );
    await tester.pumpAndSettle();
  }
  await tester.ensureVisible(finder);
  await tester.pumpAndSettle();
  await tester.tap(finder);
  await tester.pumpAndSettle();
}

Finder navigationItem(String label) =>
    find.descendant(of: find.byType(NavigationBar), matching: find.text(label));

/// Karşılama ekranından demo hesapla giriş ("Firma", "Şoför", "Hostes",
/// "Yönetici", "Moderatör").
Future<void> login(WidgetTester tester, String demo) async {
  await tapOn(tester, find.text('Giriş Yap'));
  await tapOn(tester, find.text('$demo demo'));
  await tapOn(tester, find.text('Kod Gönder'));
  await tester.enterText(find.byType(TextField).last, AppConfig.mockOtp);
  await tester.pumpAndSettle();
}

/// Hesabım'dan çıkış yapar; karşılama ekranında biter.
Future<void> logout(WidgetTester tester) async {
  await tapOn(tester, navigationItem('Hesabım'));
  await tapOn(tester, find.text('Çıkış yap'));
  await tapOn(tester, find.widgetWithText(TextButton, 'Çıkış yap'));
}
