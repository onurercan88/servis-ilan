import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/app.dart';
import 'package:servis_ilan/core/config/app_config.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/core/router/app_router.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/listing_providers.dart';
import 'package:servis_ilan/providers/moderation_providers.dart';
import 'package:servis_ilan/providers/notification_provider.dart';
import 'package:servis_ilan/providers/repository_providers.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/repositories/mock/mock_account_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/repositories/mock/mock_moderation_repository.dart';
import 'package:servis_ilan/services/api_client.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/services/token_storage.dart';

import 'helpers.dart';

// Demo hesaplar (OTP 123456).
const _admin = '5000000000';
const _driver = '5000000002';
const _moderator = '5000000004';

Matcher _fails(String code) =>
    throwsA(isA<AppException>().having((e) => e.code, 'code', code));

/// Hesap isteğini sayar, bekletir ya da bozar.
class _ControlledAuth extends MockAuthRepository {
  _ControlledAuth(super.db);

  var calls = 0;
  Completer<void>? gate;
  Object? error;

  /// Doluysa depo yerine bu hesap döner (sunucunun yanıtı).
  Account? reply;

  @override
  Future<Account?> currentAccount() async {
    calls++;
    await gate?.future;
    if (error != null) throw error!;
    return reply ?? await super.currentAccount();
  }
}

void main() {
  group('oturumdaki yetki yenilenir', () {
    late MockDatabase db;
    late MockAuthRepository auth;
    late MockModerationRepository moderation;

    setUp(() async {
      db = await openDatabase();
      auth = MockAuthRepository(db);
      moderation = MockModerationRepository(db);
    });

    /// Mock tek cihazlıdır: yönetici başka bir cihazdaymış gibi işlem yapar,
    /// sonra [phone] hesabına dönülür.
    Future<void> asAdmin(String phone, Future<void> Function() action) async {
      await auth.login(_admin, '123456');
      await action();
      await auth.login(phone, '123456');
    }

    Future<ProviderContainer> signedIn(
      String phone, {
      _ControlledAuth? server,
    }) async {
      final account = await auth.login(phone, '123456');
      final container = ProviderContainer(
        retry: (_, _) => null,
        overrides: [
          mockDatabaseProvider.overrideWithValue(db),
          keyValueStoreProvider.overrideWithValue(MemoryStore()),
          initialAccountProvider.overrideWithValue(account),
          if (server != null) authRepositoryProvider.overrideWithValue(server),
        ],
      );
      addTearDown(container.dispose);
      return container;
    }

    test('verilen yetki açık oturuma gelir, alınan yetki kalkar', () async {
      final container = await signedIn(_driver);
      final session = container.read(sessionProvider.notifier);
      expect(container.read(canModerateProvider), isFalse);

      await asAdmin(_driver, () => moderation.setModerator('u-driver', true));
      // Yenilenene kadar oturum eski yetkiyle sürer.
      expect(container.read(canModerateProvider), isFalse);
      await session.refreshAccount();
      expect(container.read(canModerateProvider), isTrue);
      expect(container.read(isAdminProvider), isFalse);
      expect(container.read(accountProvider)!.user.id, 'u-driver');

      await asAdmin(_driver, () => moderation.setModerator('u-driver', false));
      await session.refreshAccount();
      expect(container.read(canModerateProvider), isFalse);
    });

    test('ağ hatası ya da boş yanıt oturumu bozmaz', () async {
      final server = _ControlledAuth(db);
      final container = await signedIn(_moderator, server: server);
      final session = container.read(sessionProvider.notifier);

      server.error = const AppException('Ağ yok.', code: 'network');
      await session.refreshAccount();
      expect(container.read(canModerateProvider), isTrue);

      // Hesap okunamadı (sunucu null döndü): oturum kapanmaz.
      server.error = null;
      db.sessionUserId = null;
      await session.refreshAccount();
      expect(container.read(sessionProvider).isSignedIn, isTrue);
      expect(container.read(canModerateProvider), isTrue);
    });

    test('başka hesabın yanıtı oturuma yazılmaz', () async {
      final server = _ControlledAuth(db);
      final container = await signedIn(_driver, server: server);
      server.reply = db.accounts['u-admin'];

      await container.read(sessionProvider.notifier).refreshAccount();

      expect(container.read(accountProvider)!.user.id, 'u-driver');
      expect(container.read(canModerateProvider), isFalse);
    });

    test('yanıt beklenirken kaydedilen profil eski yanıtla ezilmez', () async {
      final server = _ControlledAuth(db);
      final container = await signedIn(_driver, server: server);
      final session = container.read(sessionProvider.notifier);
      final old = container.read(accountProvider)!;

      // Sunucu yetkiyi vermiş; yanıt henüz gelmedi ve eski ad taşıyor.
      server
        ..gate = Completer<void>()
        ..reply = old.withStaffRole(StaffRole.moderator);
      final refreshing = session.refreshAccount();

      await session.updateAccount(
        Account(
          user: User(
            id: old.user.id,
            role: old.user.role,
            fullName: 'Ahmet Yeni Soyad',
            phone: old.user.phone,
            province: old.user.province,
            district: old.user.district,
            createdAt: old.user.createdAt,
          ),
          driver: old.driver,
        ),
      );
      server.gate!.complete();
      await refreshing;

      expect(container.read(canModerateProvider), isTrue);
      expect(
        container.read(accountProvider)!.user.fullName,
        'Ahmet Yeni Soyad',
      );
    });

    test('eşzamanlı yenilemeler tek isteğe iner', () async {
      final server = _ControlledAuth(db);
      final container = await signedIn(_driver, server: server);
      final session = container.read(sessionProvider.notifier);

      server.gate = Completer<void>();
      final all = [
        session.refreshAccount(),
        session.refreshAccount(),
        session.refreshAccount(),
      ];
      server.gate!.complete();
      await Future.wait(all);
      expect(server.calls, 1);

      // Bitince yeni istek yapılabilir.
      await session.refreshAccount();
      expect(server.calls, 2);
    });

    test('oturum yokken sunucuya sorulmaz', () async {
      final server = _ControlledAuth(db);
      final container = await signedIn(_driver, server: server);
      await container.read(sessionProvider.notifier).logout();

      await container.read(sessionProvider.notifier).refreshAccount();

      expect(server.calls, 0);
    });

    test('sunucu yetkiyi reddedince hesap yenilenir', () async {
      final container = await signedIn(_moderator);
      expect(await container.read(pendingCountProvider.future), 3);

      // Yetki başka cihazdan alındı; bu oturum henüz bilmiyor.
      await asAdmin(
        _moderator,
        () => moderation.setModerator('u-moderator', false),
      );
      expect(container.read(canModerateProvider), isTrue);

      await expectLater(
        container.read(moderationActionsProvider).approve('l-17'),
        _fails('forbidden'),
      );
      await pumpEventQueue();

      expect(container.read(canModerateProvider), isFalse);
      // Yönetim sağlayıcıları sunucuya gitmeden boş döner.
      expect(await container.read(pendingCountProvider.future), 0);
    });

    test('sayı isteği yetkisizse yetki kalkar', () async {
      final container = await signedIn(_moderator);
      container.listen(pendingCountProvider, (_, _) {});
      await container.read(pendingCountProvider.future);

      await asAdmin(
        _moderator,
        () => moderation.setModerator('u-moderator', false),
      );
      container.read(dataRevisionProvider.notifier).bump();
      await pumpEventQueue();

      expect(container.read(canModerateProvider), isFalse);
      expect(container.read(pendingCountProvider).value, 0);
    });

    test('okunmamış yetki bildirimi gelince yetki yenilenir', () async {
      final container = await signedIn(_driver);
      container.listen(notificationsProvider, (_, _) {});
      await container.read(notificationsProvider.future);
      expect(container.read(canModerateProvider), isFalse);

      await asAdmin(_driver, () => moderation.setModerator('u-driver', true));
      container.read(dataRevisionProvider.notifier).bump();
      await container.read(notificationsProvider.future);
      await pumpEventQueue();
      expect(container.read(canModerateProvider), isTrue);

      await asAdmin(_driver, () => moderation.setModerator('u-driver', false));
      container.read(dataRevisionProvider.notifier).bump();
      await container.read(notificationsProvider.future);
      await pumpEventQueue();
      expect(container.read(canModerateProvider), isFalse);
    });

    test('yetkiyle ilgisiz bildirimde hesap sorulmaz', () async {
      final server = _ControlledAuth(db);
      final container = await signedIn(_driver, server: server);

      final list = await container.read(notificationsProvider.future);
      await pumpEventQueue();

      expect(list, isNotEmpty);
      expect(server.calls, 0);
    });
  });

  group('API modu', () {
    testWidgets('arka plandan dönünce yetki verilir ve alınır', (tester) async {
      tester.view.physicalSize = iPhone * 3;
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);

      final account = (await openDatabase()).accounts['u-driver']!;
      final server = _Server(account);
      final tokens = MemoryTokenStorage();
      await tokens.write('anahtar');
      final api = ApiClient(
        baseUrl: 'https://api.test',
        tokens: tokens,
        dio: Dio()..httpClientAdapter = server,
      );
      await tester.pumpWidget(
        ProviderScope(
          retry: (_, _) => null,
          overrides: [
            appConfigProvider.overrideWithValue(const AppConfig(useApi: true)),
            apiClientProvider.overrideWithValue(api),
            keyValueStoreProvider.overrideWithValue(MemoryStore()),
            initialAccountProvider.overrideWithValue(account),
          ],
          child: const ServisIlanApp(),
        ),
      );
      await tester.pumpAndSettle();
      final container = ProviderScope.containerOf(
        tester.element(find.byType(ServisIlanApp)),
      );

      await tapOn(tester, navigationItem('Hesabım'));
      expect(find.text('Yönetim'), findsNothing);

      // Başka cihazda yetki verildi: uygulama açık kalsa da öne gelince görünür.
      server.role = StaffRole.moderator;
      await _resume(tester);
      expect(container.read(canModerateProvider), isTrue);
      expect((await _savedAccount(tokens)).staffRole, StaffRole.moderator);
      expect(find.text('Yönetim'), findsOneWidget);
      expect(find.text('İlan onayları'), findsOneWidget);
      expect(find.text('Moderatörler'), findsNothing);

      // Onay kuyruğu açıkken yetki alındı: kuyruk kapanır, ana sayfaya dönülür.
      container.read(routerProvider).go('/yonetim/onaylar');
      await tester.pumpAndSettle();
      expect(find.text('Bekleyen ilan yok. Hepsi incelendi.'), findsOneWidget);

      server.role = StaffRole.none;
      await _resume(tester);
      expect(container.read(canModerateProvider), isFalse);
      expect(find.text('Bekleyen ilan yok. Hepsi incelendi.'), findsNothing);
      expect(_path(container), '/home');

      await tapOn(tester, navigationItem('Hesabım'));
      expect(find.text('Yönetim'), findsNothing);
      expect(find.text('İlan onayları'), findsNothing);

      // Hesap kopyası da güncellendi: sunucuya ulaşılamayan açılışta yeni yetki
      // kullanılır.
      expect((await _savedAccount(tokens)).staffRole, StaffRole.none);
    });
  });
}

String _path(ProviderContainer container) =>
    container.read(routerProvider).routeInformationProvider.value.uri.path;

Future<Account> _savedAccount(TokenStorage tokens) async => Account.fromJson(
  jsonDecode((await tokens.readAccount())!) as Map<String, dynamic>,
);

/// Uygulamayı arka plana alıp öne getirir.
Future<void> _resume(WidgetTester tester) async {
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
}

/// Rolü sonradan değişen sahte sunucu: yetkisiz isteğe `403` döner.
class _Server implements HttpClientAdapter {
  _Server(this.account);

  final Account account;
  var role = StaffRole.none;

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    final staff = role.canModerate;
    final (int, Object?) reply = switch (options.path) {
      '/api/users/me' => (200, account.withStaffRole(role).toJson()),
      '/api/moderation/count' => staff ? (200, {'count': 3}) : (403, null),
      '/api/moderation/listings' => staff ? (200, <Object>[]) : (403, null),
      '/api/notifications' => (200, <Object>[]),
      _ => (404, null),
    };
    return ResponseBody.fromString(
      jsonEncode(reply.$2),
      reply.$1,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}
