import 'dart:convert';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/app.dart';
import 'package:servis_ilan/core/config/app_config.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/core/utils/formatters.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/listing_providers.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/providers/settings_provider.dart';
import 'package:servis_ilan/repositories/api/api_account_repositories.dart';
import 'package:servis_ilan/services/api_client.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/services/token_storage.dart';
import 'package:servis_ilan/shared/widgets/listing_card.dart';

import 'helpers.dart';

/// Sunucu yerine geçen Dio adaptörü.
class _FakeServer implements HttpClientAdapter {
  final requests = <RequestOptions>[];
  var status = 200;
  Object? body;

  /// Doluysa gövde yerine HTML döner (ör. kablosuz ağın giriş sayfası).
  String? html;
  var offline = false;

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    requests.add(options);
    if (offline) {
      throw DioException.connectionError(
        requestOptions: options,
        reason: 'çevrimdışı',
      );
    }
    return ResponseBody.fromString(
      html ?? jsonEncode(body),
      status,
      headers: {
        Headers.contentTypeHeader: [
          html == null ? Headers.jsonContentType : 'text/html',
        ],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

Matcher _fails(String code) =>
    throwsA(isA<AppException>().having((e) => e.code, 'code', code));

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  const ios = TargetPlatformVariant(<TargetPlatform>{TargetPlatform.iOS});

  late _FakeServer server;
  late MemoryTokenStorage tokens;
  late ApiClient api;
  late int expired;

  setUp(() {
    server = _FakeServer();
    tokens = MemoryTokenStorage();
    expired = 0;
    api = ApiClient(
      baseUrl: 'https://api.test',
      tokens: tokens,
      onUnauthorized: () => expired++,
      dio: Dio()..httpClientAdapter = server,
    );
  });

  group('API hataları', () {
    test('bağlantı mesajı yalnızca yanıt gelmediğinde', () async {
      server.offline = true;
      await expectLater(api.get('/api/listings'), _fails('network'));

      server
        ..offline = false
        ..status = 500;
      await expectLater(api.get('/api/listings'), _fails('server_error'));

      server
        ..status = 400
        ..body = {'title': 'One or more validation errors occurred.'};
      await expectLater(api.post('/api/listings'), _fails('invalid_request'));

      server
        ..status = 413
        ..body = null;
      await expectLater(api.post('/api/files'), _fails('too_large'));
    });

    test('401 anahtarı siler; giriş uçlarında silmez', () async {
      await tokens.write('anahtar');
      server.status = 401;
      await expectLater(api.post('/api/auth/login'), _fails('invalid_otp'));
      expect(await tokens.read(), 'anahtar');
      expect(expired, 0);

      // Gövdedeki kod ne olursa olsun durum koduna bakılır.
      server.body = {'code': 'token_expired', 'message': 'Süre doldu.'};
      await expectLater(api.get('/api/favorites'), _fails('token_expired'));
      expect(await tokens.read(), isNull);
      expect(expired, 1);
    });
  });

  group('açılışta oturum', () {
    late Account account;

    setUp(() async {
      account = (await openDatabase()).accounts['u-company']!;
      server.body = {'token': 'anahtar', 'account': account.toJson()};
      await ApiAuthRepository(api).login('5000000001', '123456');
    });

    Future<Account?> restore() => ApiAuthRepository(api).currentAccount();

    test('sunucuya ulaşılamazsa son bilinen hesapla sürer', () async {
      server.offline = true;
      expect((await restore())?.user.id, account.user.id);

      server
        ..offline = false
        ..status = 500
        ..body = null;
      expect((await restore())?.user.id, account.user.id);

      server
        ..status = 200
        ..html = '<html></html>';
      expect((await restore())?.user.id, account.user.id);
      expect(await tokens.read(), 'anahtar');
    });

    test('401 oturumu siler', () async {
      server.status = 401;
      expect(await restore(), isNull);
      expect(await tokens.read(), isNull);
      expect(await tokens.readAccount(), isNull);
    });

    for (final status in [403, 404]) {
      test('silinen ya da engellenen hesap oturumu siler ($status)', () async {
        server
          ..status = status
          ..body = null;
        expect(await restore(), isNull);
        expect(await tokens.read(), isNull);
        expect(await tokens.readAccount(), isNull);
      });
    }

    test('okunamayan hesap hata fırlatmaz, oturumu siler', () async {
      server.body = {
        'user': {'id': 7},
      };
      expect(await restore(), isNull);
      expect(await tokens.read(), isNull);
    });
  });

  test('yeni kurulumda Keychain’de kalan anahtar silinir', () async {
    FlutterSecureStorage.setMockInitialValues({'auth_token': 'eski'});
    final store = MemoryStore();
    await bootstrapApp(config: const AppConfig(useApi: true), store: store);
    expect(await SecureTokenStorage().read(), isNull);
    expect(store.values, contains('installed_v1'));
  });

  group('oturum', () {
    test('reddedilen anahtar oturumu kapatır', () async {
      final database = await openDatabase();
      await tokens.write('eski');
      final container = ProviderContainer.test(
        overrides: [
          tokenStorageProvider.overrideWithValue(tokens),
          keyValueStoreProvider.overrideWithValue(MemoryStore()),
          initialAccountProvider.overrideWithValue(
            database.accounts['u-company'],
          ),
          initialSettingsProvider.overrideWithValue(
            const AppSettings(city: 'İzmir'),
          ),
        ],
      );
      container.listen(sessionProvider, (_, _) {});
      final client = container.read(apiClientProvider);
      client.dio.httpClientAdapter = server;
      server.status = 401;

      await expectLater(client.get('/api/favorites'), _fails('unauthorized'));
      await container.pump();

      expect(container.read(sessionProvider).isSignedIn, isFalse);
      expect(container.read(settingsProvider).city, isNull);
    });

    test('çıkışta ana sayfadaki şehir seçimi unutulur', () async {
      final store = MemoryStore();
      final database = await openDatabase(store);
      final container = ProviderContainer.test(
        overrides: [
          keyValueStoreProvider.overrideWithValue(store),
          mockDatabaseProvider.overrideWithValue(database),
        ],
      );
      await container
          .read(settingsProvider.notifier)
          .update(const AppSettings(city: 'İzmir', notifyExpiry: false));

      await container.read(sessionProvider.notifier).logout();

      final saved = await AppSettings.load(store);
      expect(saved.city, isNull);
      expect(saved.notifyExpiry, isFalse);
    });
  });

  group('veri biçimi', () {
    test('tanınmayan enum değeri ilk değere düşmez', () {
      expect(enumByName(UserRole.values, 'driver'), UserRole.driver);
      expect(
        () => enumByName(UserRole.values, 'Driver'),
        throwsFormatException,
      );
      expect(() => enumByName(UserRole.values, 1), throwsFormatException);
    });

    test('ücret ondalıklı gelebilir; üst sınırsız ücret filtreye takılmaz', () {
      expect(SalaryRange.fromJson({'min': 45000.0, 'max': null}).min, 45000);
      expect(const SalaryRange(min: 70000).overlaps(50000, null), isTrue);
      expect(const SalaryRange(max: 40000).overlaps(50000, null), isFalse);
    });

    test('UTC zaman cihaz saatine çevrilir, başlama tarihi yalnız gün', () {
      final utc = DateTime.utc(2026, 12, 11, 22, 30);
      expect(formatDate(utc), formatDate(utc.toLocal()));
      expect(
        formatRelativeDate(utc, utc.toLocal().add(const Duration(minutes: 1))),
        'Bugün',
      );

      final details = VehicleWantedDetails(
        requestedType: VehicleType.minibus,
        passengerCapacity: 16,
        startDate: DateTime(2026, 12, 15),
      );
      expect(details.toJson()['startDate'], '2026-12-15');
    });
  });

  group('API modunda yenileme', () {
    test('ilan detayı yeniden açılınca sunucudan alınır', () async {
      final database = await openDatabase();
      server.body = database.listings['l-1']!.toJson();
      final container = ProviderContainer.test(
        overrides: [
          appConfigProvider.overrideWithValue(const AppConfig(useApi: true)),
          apiClientProvider.overrideWithValue(api),
        ],
      );

      for (var visit = 0; visit < 2; visit++) {
        final screen = container.listen(listingProvider('l-1'), (_, _) {});
        await container.read(listingProvider('l-1').future);
        screen.close();
        await container.pump();
      }

      expect(server.requests, hasLength(2));
    });

    testWidgets('arka plandan dönünce veriler yenilenir', (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            appConfigProvider.overrideWithValue(const AppConfig(useApi: true)),
            keyValueStoreProvider.overrideWithValue(MemoryStore()),
          ],
          child: const ServisIlanApp(),
        ),
      );
      await tester.pumpAndSettle();
      for (final state in [
        AppLifecycleState.inactive,
        AppLifecycleState.hidden,
        AppLifecycleState.inactive,
        AppLifecycleState.resumed,
      ]) {
        // ignore: invalid_use_of_protected_member
        tester.binding.handleAppLifecycleStateChanged(state);
      }
      await tester.pumpAndSettle();

      final container = ProviderScope.containerOf(
        tester.element(find.byType(ServisIlanApp)),
      );
      expect(container.read(dataRevisionProvider), 1);
    });
  });

  group('misafir girişten sonra kaldığı yere döner', () {
    testWidgets('ilan detayına', variant: ios, (tester) async {
      await pumpApp(tester);
      await tapOn(tester, find.text('Üye olmadan ilanlara göz at'));
      await tapOn(tester, find.byType(ListingCard).first);
      await tapOn(tester, find.widgetWithText(FilledButton, 'Ara'));
      await login(tester, 'Hostes');

      expect(find.text('İlan Detayı'), findsOneWidget);
      await tapOn(tester, find.byType(BackButton));
      expect(find.text('İlan Detayı'), findsNothing);
      expect(find.byType(NavigationBar), findsOneWidget);
    });

    testWidgets('İlan Ver sekmesine', variant: ios, (tester) async {
      await pumpApp(tester);
      await tapOn(tester, find.text('Üye olmadan ilanlara göz at'));
      await tapOn(tester, navigationItem('İlan Ver'));
      await login(tester, 'Firma');

      expect(find.textContaining('Adım 1/3'), findsOneWidget);
    });
  });
}
