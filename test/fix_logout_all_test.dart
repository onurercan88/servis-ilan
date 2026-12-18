// "Tüm cihazlardan çık": sunucu iptal ederse yerel oturum da kapanır; iptal
// edemezse oturum açık kalır ve kullanıcı bilgilendirilir.
import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/core/theme/app_theme.dart';
import 'package:servis_ilan/features/profile/settings_screen.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/repository_providers.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/repositories/api/api_account_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_account_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/services/api_client.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/services/token_storage.dart';

import 'helpers.dart';

/// Sunucu yerine geçen Dio adaptörü.
class _Server implements HttpClientAdapter {
  final requests = <RequestOptions>[];
  int status = 204;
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
        reason: 'bağlantı yok',
      );
    }
    return ResponseBody.fromString(
      jsonEncode(null),
      status,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

/// Tüm oturumları kapatma isteğini sayar; istenirse bekletir ya da bozar.
class _ControlledAuth extends MockAuthRepository {
  _ControlledAuth(super.db);

  var calls = 0;
  Completer<void>? gate;
  Object? error;

  @override
  Future<void> logoutAll() async {
    calls++;
    await gate?.future;
    if (error != null) throw error!;
    return super.logoutAll();
  }
}

const _unreachable = AppException(
  'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edin.',
  code: 'network',
);

void main() {
  group('sunucu istemcisi', () {
    late _Server server;
    late MemoryTokenStorage tokens;
    late ApiAuthRepository auth;

    setUp(() async {
      server = _Server();
      tokens = MemoryTokenStorage();
      await tokens.write('test-token');
      auth = ApiAuthRepository(
        ApiClient(
          baseUrl: 'https://api.test',
          tokens: tokens,
          dio: Dio()..httpClientAdapter = server,
        ),
      );
    });

    test('sunucu iptal edince anahtar silinir', () async {
      await auth.logoutAll();

      final request = server.requests.single;
      expect(request.method, 'POST');
      expect(request.uri.path, '/api/auth/logout-all');
      expect(request.headers['Authorization'], 'Bearer test-token');
      expect(await tokens.read(), isNull);
    });

    test('sunucu hata verirse hata iletilir, anahtar silinmez', () async {
      for (final status in [429, 500, 503]) {
        server.status = status;
        await expectLater(auth.logoutAll(), throwsA(isA<AppException>()));
        expect(await tokens.read(), 'test-token', reason: 'HTTP $status');
      }
    });

    test('anahtar zaten geçersizse (401) başarı sayılır, anahtar silinir', () async {
      // Sunucu tüm anahtarları iptal etti ama yanıt kayboldu: yeniden denemede
      // 401 gelir. /api/auth/ yolunda ApiClient anahtarı kendisi silmez; hata
      // verilseydi ölü oturum açık kalırdı.
      server.status = 401;

      await auth.logoutAll();

      expect(server.requests, hasLength(1));
      expect(await tokens.read(), isNull);
    });

    test(
      '401 yalnızca anahtar reddi sayılır: 403 hata olarak iletilir',
      () async {
        server.status = 403;
        await expectLater(
          auth.logoutAll(),
          throwsA(
            isA<AppException>().having((e) => e.code, 'code', 'forbidden'),
          ),
        );
        expect(await tokens.read(), 'test-token');
      },
    );

    test('sunucuya ulaşılamazsa hata iletilir, anahtar silinmez', () async {
      server.offline = true;
      await expectLater(
        auth.logoutAll(),
        throwsA(isA<AppException>().having((e) => e.code, 'code', 'network')),
      );
      expect(await tokens.read(), 'test-token');
    });
  });

  group('oturum', () {
    late MockDatabase db;

    setUp(() async => db = await openDatabase());

    ProviderContainer signedIn(_ControlledAuth auth) {
      final container = ProviderContainer.test(
        retry: (_, _) => null,
        overrides: [
          mockDatabaseProvider.overrideWithValue(db),
          keyValueStoreProvider.overrideWithValue(MemoryStore()),
          initialAccountProvider.overrideWithValue(db.accounts['u-hostess']),
          authRepositoryProvider.overrideWithValue(auth),
        ],
      );
      return container;
    }

    test('başarılı olunca yerel oturum temizlenir', () async {
      db.sessionUserId = 'u-hostess';
      final auth = _ControlledAuth(db);
      final container = signedIn(auth);
      expect(container.read(sessionProvider).isSignedIn, isTrue);

      await container.read(sessionProvider.notifier).logoutAll();

      expect(auth.calls, 1);
      expect(container.read(sessionProvider).isSignedIn, isFalse);
      expect(db.sessionUserId, isNull);
    });

    test('sunucu iptal edemezse oturum açık kalır, hata iletilir', () async {
      db.sessionUserId = 'u-hostess';
      final auth = _ControlledAuth(db)..error = _unreachable;
      final container = signedIn(auth);

      await expectLater(
        container.read(sessionProvider.notifier).logoutAll(),
        throwsA(same(_unreachable)),
      );

      expect(container.read(sessionProvider).isSignedIn, isTrue);
      expect(db.sessionUserId, 'u-hostess');
    });

    test('mock modda yerel çıkış yapılır', () async {
      db.sessionUserId = 'u-hostess';
      await MockAuthRepository(db).logoutAll();
      expect(db.sessionUserId, isNull);
    });
  });

  group('ayarlar ekranı', () {
    late MockDatabase db;
    late _ControlledAuth auth;

    setUp(() async {
      db = await openDatabase();
      auth = _ControlledAuth(db);
    });

    Future<ProviderContainer> open(WidgetTester tester) async {
      tester.view.physicalSize = iPhone * 3;
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      db.sessionUserId = 'u-hostess';
      final router = GoRouter(
        routes: [
          GoRoute(
            path: '/',
            builder: (_, _) => const Scaffold(body: Text('alt sayfa')),
          ),
          GoRoute(
            path: '/account/settings',
            builder: (_, _) => const SettingsScreen(),
          ),
          GoRoute(
            path: '/welcome',
            builder: (_, _) => const Scaffold(body: Text('karşılama')),
          ),
        ],
      );
      addTearDown(router.dispose);
      await tester.pumpWidget(
        ProviderScope(
          retry: (_, _) => null,
          overrides: [
            clockProvider.overrideWithValue(() => testNow),
            keyValueStoreProvider.overrideWithValue(MemoryStore()),
            mockDatabaseProvider.overrideWithValue(db),
            initialAccountProvider.overrideWithValue(db.accounts['u-hostess']),
            authRepositoryProvider.overrideWithValue(auth),
          ],
          child: MaterialApp.router(
            theme: buildTheme(Brightness.light),
            routerConfig: router,
          ),
        ),
      );
      await tester.pumpAndSettle();
      router.push('/account/settings');
      await tester.pumpAndSettle();
      return ProviderScope.containerOf(
        tester.element(find.byType(MaterialApp)),
      );
    }

    final tile = find.widgetWithText(ListTile, 'Tüm cihazlardan çık');
    final confirmButton = find.widgetWithText(
      TextButton,
      'Tüm cihazlardan çık',
    );

    testWidgets('onaydan sonra oturum kapanır, karşılama ekranı açılır', (
      tester,
    ) async {
      final container = await open(tester);

      await tapOn(tester, tile);
      expect(
        find.textContaining('Tekrar girmek için SMS kodu'),
        findsOneWidget,
      );
      expect(auth.calls, 0, reason: 'onaydan önce istek yok');
      await tapOn(tester, confirmButton);

      expect(auth.calls, 1);
      expect(container.read(sessionProvider).isSignedIn, isFalse);
      expect(find.text('karşılama'), findsOneWidget);
    });

    testWidgets('vazgeçilirse hiçbir şey olmaz', (tester) async {
      final container = await open(tester);

      await tapOn(tester, tile);
      await tapOn(tester, find.widgetWithText(TextButton, 'Vazgeç'));

      expect(auth.calls, 0);
      expect(container.read(sessionProvider).isSignedIn, isTrue);
      expect(find.text('karşılama'), findsNothing);
    });

    testWidgets('sunucu iptal edemezse oturum açık kalır ve kullanıcı bilir', (
      tester,
    ) async {
      auth.error = _unreachable;
      final container = await open(tester);

      await tapOn(tester, tile);
      await tapOn(tester, confirmButton);

      expect(auth.calls, 1);
      expect(container.read(sessionProvider).isSignedIn, isTrue);
      expect(db.sessionUserId, 'u-hostess');
      expect(find.text('karşılama'), findsNothing);
      expect(
        find.textContaining('Oturumlar kapatılamadı. Sunucuya ulaşılamadı'),
        findsOneWidget,
      );
    });

    testWidgets('çift dokunuş tek onay penceresi ve tek istek açar', (
      tester,
    ) async {
      auth.gate = Completer<void>();
      final container = await open(tester);

      await tester.ensureVisible(tile);
      await tester.pumpAndSettle();
      for (var i = 0; i < 10; i++) {
        await tester.tap(tile, warnIfMissed: false);
      }
      await tester.pumpAndSettle();
      expect(
        find.textContaining('Tekrar girmek için SMS kodu'),
        findsOneWidget,
      );

      // Onay sonrası yanıt beklenirken yeniden başlatılamaz.
      await tester.tap(confirmButton);
      await tester.pump();
      await tester.pump(const Duration(seconds: 1));
      expect(auth.calls, 1);
      await tester.tap(tile, warnIfMissed: false);
      await tester.pump();
      expect(find.textContaining('Tekrar girmek için SMS kodu'), findsNothing);

      auth.gate!.complete();
      await tester.pumpAndSettle();
      expect(auth.calls, 1);
      expect(container.read(sessionProvider).isSignedIn, isFalse);
    });
  });
}
