// Aydınlatma metni, kullanım koşulları ve destek: hangi ekrandan ne açılır,
// sayfa açılamayınca ne olur.
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/core/config/app_config.dart';
import 'package:servis_ilan/core/theme/app_theme.dart';
import 'package:servis_ilan/features/auth/phone_login_screen.dart';
import 'package:servis_ilan/features/auth/register_screen.dart';
import 'package:servis_ilan/features/auth/terms_screen.dart';
import 'package:servis_ilan/features/profile/help_screen.dart';
import 'package:servis_ilan/features/profile/settings_screen.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/providers/settings_provider.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/shared/info_page.dart';

import 'helpers.dart';

const _api = AppConfig(
  useApi: true,
  apiBaseUrl: 'https://api.test',
  supportEmail: '',
);
const _privacyUrl = 'https://api.test/gizlilik';

Future<FakeContactLauncher> _open(
  WidgetTester tester,
  Widget screen, {
  AppConfig config = _api,
  Size size = iPhone,
  double textScale = 1,
}) async {
  tester.view.physicalSize = size * 3;
  tester.view.devicePixelRatio = 3;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(tester.view.reset);
  addTearDown(tester.platformDispatcher.clearAllTestValues);

  final launcher = FakeContactLauncher();
  final router = GoRouter(
    routes: [
      GoRoute(path: '/', builder: (_, _) => screen),
      GoRoute(path: '/legal/terms', builder: (_, _) => const TermsScreen()),
    ],
  );
  addTearDown(router.dispose);
  await tester.pumpWidget(
    ProviderScope(
      retry: (_, _) => null,
      overrides: [
        appConfigProvider.overrideWithValue(config),
        keyValueStoreProvider.overrideWithValue(MemoryStore()),
        initialSettingsProvider.overrideWithValue(const AppSettings()),
        initialAccountProvider.overrideWithValue(null),
        contactLauncherProvider.overrideWithValue(launcher),
      ],
      child: MaterialApp.router(
        theme: buildTheme(Brightness.light),
        routerConfig: router,
      ),
    ),
  );
  await tester.pumpAndSettle();
  return launcher;
}

void main() {
  final privacyRow = find.text(InfoPage.privacy.title);
  final privacyLink = find.text('KVKK Aydınlatma Metni');

  testWidgets('ayarlardaki gizlilik satırı web sayfasını açar', (tester) async {
    final launcher = await _open(tester, const SettingsScreen());
    await tapOn(tester, privacyRow);
    expect(launcher.opened, [_privacyUrl]);
    expect(find.byType(AlertDialog), findsNothing);
  });

  testWidgets('sayfa açılamazsa adresi yazılır ve yeniden denenir', (
    tester,
  ) async {
    final launcher = await _open(tester, const SettingsScreen());
    launcher.pageOnline = false;
    await tapOn(tester, privacyRow);
    expect(find.text('Sayfa açılamadı'), findsOneWidget);
    expect(find.textContaining(_privacyUrl), findsOneWidget);

    await tester.tap(find.text('Tekrar dene'));
    await tester.pumpAndSettle();
    expect(find.text('Sayfa açılamadı'), findsOneWidget);

    launcher.pageOnline = true;
    await tester.tap(find.text('Tekrar dene'));
    await tester.pumpAndSettle();
    expect(find.text('Sayfa açılamadı'), findsNothing);
    expect(launcher.opened, [_privacyUrl]);
  });

  testWidgets('örnek veride sayfa yerine açıklama çıkar', (tester) async {
    final launcher = await _open(
      tester,
      const SettingsScreen(),
      config: const AppConfig(useApi: false),
    );
    await tapOn(tester, privacyRow);
    expect(find.textContaining('örnek veriyle çalışır'), findsOneWidget);
    expect(launcher.opened, isEmpty);
  });

  testWidgets('girişte numara gönderilmeden aydınlatma metni açılabilir', (
    tester,
  ) async {
    final launcher = await _open(tester, const PhoneLoginScreen());
    expect(
      tester.getTopLeft(privacyLink).dy,
      lessThan(tester.getTopLeft(find.text('Kod Gönder')).dy),
    );
    await tapOn(tester, privacyLink);
    expect(launcher.opened, [_privacyUrl]);
  });

  testWidgets('üyelikte kutu yalnızca koşulları kabul eder', (tester) async {
    final launcher = await _open(
      tester,
      const RegisterScreen(role: UserRole.company),
    );
    await tapOn(tester, privacyLink);
    expect(launcher.opened, [_privacyUrl]);

    expect(find.byType(Checkbox), findsOneWidget);
    expect(
      find.descendant(
        of: find.byType(CheckboxListTile),
        matching: find.textContaining('Aydınlatma'),
      ),
      findsNothing,
    );
    await tapOn(tester, find.text('Kullanım Koşulları'));
    expect(find.byType(TermsScreen), findsOneWidget);
    expect(find.textContaining('Bu metin taslaktır'), findsOneWidget);
  });

  testWidgets('destek: adres yoksa web sayfası, varsa e-posta', (tester) async {
    var launcher = await _open(tester, const HelpScreen());
    await tapOn(tester, find.text('Destek sayfası'));
    expect(launcher.opened, ['https://api.test/destek']);

    await tester.pumpWidget(const SizedBox());
    launcher = await _open(
      tester,
      const HelpScreen(),
      config: const AppConfig(useApi: true, supportEmail: 'destek@ornek.test'),
    );
    expect(find.text('Destek sayfası'), findsNothing);
    await tapOn(tester, find.text('Destek ekibine yaz'));
    expect(launcher.opened, ['mailto:destek@ornek.test']);
  });

  for (final (name, screen) in [
    ('giriş', const PhoneLoginScreen()),
    ('üyelik', const RegisterScreen(role: UserRole.company)),
    ('ayarlar', const SettingsScreen()),
    ('yardım', const HelpScreen()),
    ('koşullar', const TermsScreen()),
  ]) {
    testWidgets('$name dar ekranda büyük yazıyla taşmaz', (tester) async {
      await _open(tester, screen, size: const Size(375, 667), textScale: 2);
      for (var i = 0; i < 8; i++) {
        await tester.drag(
          find.byType(Scrollable).first,
          const Offset(0, -500),
          warnIfMissed: false,
        );
        await tester.pump();
      }
      await tester.pumpAndSettle();
    });
  }
}
