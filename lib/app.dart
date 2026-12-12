import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import 'core/config/app_config.dart';
import 'core/router/app_router.dart';
import 'core/theme/app_theme.dart';
import 'models/models.dart';
import 'providers/core_providers.dart';
import 'providers/listing_providers.dart';
import 'providers/session_provider.dart';
import 'providers/settings_provider.dart';
import 'repositories/api/api_account_repositories.dart';
import 'repositories/mock/mock_database.dart';
import 'services/api_client.dart';
import 'services/contact_launcher.dart';
import 'services/key_value_store.dart';
import 'services/token_storage.dart';

/// Depoyu, oturumu ve ayarları yükleyip uygulamayı hazırlar. Testler saat,
/// depo ve dış servisleri buradan değiştirir.
Future<Widget> bootstrapApp({
  AppConfig config = const AppConfig(),
  KeyValueStore? store,
  DateTime Function() clock = DateTime.now,
  ContactLauncher? contactLauncher,
}) async {
  final keyValueStore = store ?? PreferencesStore();
  final settings = await AppSettings.load(keyValueStore);

  MockDatabase? database;
  TokenStorage? tokens;
  Account? account;
  if (config.useApi) {
    tokens = SecureTokenStorage();
    await _clearTokenOnFirstLaunch(keyValueStore, tokens);
    account = await ApiAuthRepository(
      ApiClient(baseUrl: config.apiBaseUrl, tokens: tokens),
    ).currentAccount();
  } else {
    database = await MockDatabase.open(
      store: keyValueStore,
      clock: clock,
      latency: config.mockLatency,
    );
    account = database.accounts[database.sessionUserId];
  }

  return ProviderScope(
    // Başarısız istekler sessizce tekrarlanmasın; ekranda "Tekrar dene" var.
    retry: (_, _) => null,
    overrides: [
      appConfigProvider.overrideWithValue(config),
      clockProvider.overrideWithValue(clock),
      keyValueStoreProvider.overrideWithValue(keyValueStore),
      initialSettingsProvider.overrideWithValue(settings),
      initialAccountProvider.overrideWithValue(account),
      if (database != null) mockDatabaseProvider.overrideWithValue(database),
      if (tokens != null) tokenStorageProvider.overrideWithValue(tokens),
      if (contactLauncher != null)
        contactLauncherProvider.overrideWithValue(contactLauncher),
    ],
    child: const ServisIlanApp(),
  );
}

/// iOS Anahtar Zinciri uygulama silinince boşalmaz: yeni kurulumda eski
/// oturum geri gelmesin.
Future<void> _clearTokenOnFirstLaunch(
  KeyValueStore store,
  TokenStorage tokens,
) async {
  const key = 'installed_v1';
  try {
    if (await store.read(key) != null) return;
    await tokens.clear();
    await store.write(key, '1');
  } catch (_) {
    // Açılış engellenmez; sonraki açılışta yeniden denenir.
  }
}

/// API modunda oturum geri yüklenirken gösterilir.
class LoadingApp extends StatelessWidget {
  const LoadingApp({super.key});

  @override
  Widget build(BuildContext context) => MaterialApp(
    title: AppConfig.appName,
    debugShowCheckedModeBanner: false,
    theme: buildTheme(Brightness.light),
    darkTheme: buildTheme(Brightness.dark),
    home: const Scaffold(
      body: Center(child: CircularProgressIndicator.adaptive()),
    ),
  );
}

class ServisIlanApp extends ConsumerStatefulWidget {
  const ServisIlanApp({super.key});

  @override
  ConsumerState<ServisIlanApp> createState() => _ServisIlanAppState();
}

class _ServisIlanAppState extends ConsumerState<ServisIlanApp> {
  late final AppLifecycleListener _lifecycle;

  @override
  void initState() {
    super.initState();
    // API modunda veriler ve yetki başka cihazlardan da değişir: arka plandan
    // dönünce yeniden alınır.
    _lifecycle = AppLifecycleListener(
      onShow: () {
        if (ref.read(appConfigProvider).useApi) {
          ref.read(dataRevisionProvider.notifier).bump();
          unawaited(ref.read(sessionProvider.notifier).refreshAccount());
        }
      },
    );
  }

  @override
  void dispose() {
    _lifecycle.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => MaterialApp.router(
    title: AppConfig.appName,
    debugShowCheckedModeBanner: false,
    theme: buildTheme(Brightness.light),
    darkTheme: buildTheme(Brightness.dark),
    themeMode: ref.watch(settingsProvider.select((s) => s.themeMode)),
    locale: const Locale('tr', 'TR'),
    supportedLocales: const [Locale('tr', 'TR')],
    localizationsDelegates: GlobalMaterialLocalizations.delegates,
    routerConfig: ref.watch(routerProvider),
    // iOS sayı klavyesinde "bitti" tuşu yoktur: boşluğa dokununca kapanır.
    builder: (context, child) => GestureDetector(
      onTap: () => FocusManager.instance.primaryFocus?.unfocus(),
      child: child,
    ),
  );
}
