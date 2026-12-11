import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import 'core/config/app_config.dart';
import 'core/router/app_router.dart';
import 'core/theme/app_theme.dart';
import 'models/models.dart';
import 'providers/core_providers.dart';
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

class ServisIlanApp extends ConsumerWidget {
  const ServisIlanApp({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) => MaterialApp.router(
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
