// Sunucunun bildirdiği bekleme süresi (Retry-After): hata nesnesine taşınır;
// "Tekrar gönder" sayımı ve "Tekrar dene" düğmesi bu süreye uyar.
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
import 'package:servis_ilan/features/auth/otp_screen.dart';
import 'package:servis_ilan/providers/repository_providers.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/repositories/api/api_account_repositories.dart';
import 'package:servis_ilan/services/api_client.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/services/token_storage.dart';

/// Sunucu yerine geçen Dio adaptörü: yol başına hazır yanıt verir.
class _Server implements HttpClientAdapter {
  final requests = <RequestOptions>[];
  final _replies = <String, ({int status, Object? body, String? retryAfter})>{};
  var offline = false;

  void on(
    String method,
    String path, {
    int status = 204,
    Object? body,
    String? retryAfter,
  }) => _replies['$method $path'] = (
    status: status,
    body: body,
    retryAfter: retryAfter,
  );

  int count(String method, String path) =>
      requests.where((r) => r.method == method && r.path == path).length;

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
    final reply = _replies['${options.method} ${options.path}'];
    return ResponseBody.fromString(
      jsonEncode(reply?.body),
      reply?.status ?? 204,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
        if (reply?.retryAfter != null) 'retry-after': [reply!.retryAfter!],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

const _busyBody = {
  'code': 'rate_limited',
  'message': 'Çok fazla deneme yaptınız. Biraz sonra tekrar deneyin.',
};

ApiClient _client(_Server server) => ApiClient(
  baseUrl: 'https://api.test',
  tokens: MemoryTokenStorage(),
  dio: Dio()..httpClientAdapter = server,
);

Future<AppException> _failure(Future<Object?> request) async {
  try {
    await request;
  } on AppException catch (error) {
    return error;
  }
  throw StateError('istek başarısız olmadı');
}

void main() {
  group('Retry-After hata nesnesine taşınır', () {
    late _Server server;
    late ApiClient api;

    setUp(() {
      server = _Server();
      api = _client(server);
    });

    test('429: sunucunun saniye cinsinden bildirdiği süre', () async {
      server.on('GET', '/x', status: 429, body: _busyBody, retryAfter: '75');
      final error = await _failure(api.get('/x'));
      expect(error.code, 'rate_limited');
      expect(error.retryAfter, const Duration(seconds: 75));
    });

    test('429: gövdesiz yanıtta da süre okunur, mesaj Türkçe kalır', () async {
      server.on('POST', '/x', status: 429, retryAfter: ' 3600 ');
      final error = await _failure(api.post('/x'));
      expect(error.code, 'rate_limited');
      expect(error.message, contains('Çok fazla deneme'));
      expect(error.retryAfter, const Duration(hours: 1));
    });

    test('503: süre taşınır', () async {
      server.on(
        'GET',
        '/x',
        status: 503,
        body: {'code': 'sms_unavailable', 'message': 'SMS şu an yok.'},
        retryAfter: '30',
      );
      final error = await _failure(api.get('/x'));
      expect(error.code, 'sms_unavailable');
      expect(error.retryAfter, const Duration(seconds: 30));
    });

    test('başlık yoksa, anlaşılmıyorsa ya da sıfırsa süre null', () async {
      server.on('GET', '/yok', status: 429, body: _busyBody);
      expect((await _failure(api.get('/yok'))).retryAfter, isNull);

      server.on('GET', '/tarih', status: 429, retryAfter: 'Wed, 21 Oct 2026');
      expect((await _failure(api.get('/tarih'))).retryAfter, isNull);

      server.on('GET', '/sifir', status: 429, retryAfter: '0');
      expect((await _failure(api.get('/sifir'))).retryAfter, isNull);
    });

    test('aşırı büyük süre bir güne sınırlanır', () async {
      server.on('GET', '/x', status: 429, retryAfter: '99999999');
      expect(
        (await _failure(api.get('/x'))).retryAfter,
        const Duration(days: 1),
      );
    });

    test('diğer hatalarda süre yoktur', () async {
      server.on('GET', '/x', status: 500, retryAfter: '10');
      expect((await _failure(api.get('/x'))).retryAfter, isNull);
      server.on('GET', '/y', status: 409, retryAfter: '10');
      expect((await _failure(api.get('/y'))).retryAfter, isNull);
    });
  });

  group('doğrulama ekranı', () {
    late _Server server;

    setUp(() => server = _Server());

    Future<void> open(
      WidgetTester tester, {
      Duration resendIn = Duration.zero,
    }) async {
      tester.view.physicalSize = const Size(390, 844) * 3;
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      final router = GoRouter(
        initialLocation: '/otp',
        routes: [
          GoRoute(
            path: '/otp',
            builder: (_, _) => OtpScreen(
              args: OtpArgs(phone: '5001112233', resendIn: resendIn),
            ),
          ),
          GoRoute(path: '/home', builder: (_, _) => const Text('ana sayfa')),
        ],
      );
      addTearDown(router.dispose);
      await tester.pumpWidget(
        ProviderScope(
          retry: (_, _) => null,
          overrides: [
            keyValueStoreProvider.overrideWithValue(MemoryStore()),
            authRepositoryProvider.overrideWithValue(
              ApiAuthRepository(_client(server)),
            ),
          ],
          child: MaterialApp.router(
            theme: buildTheme(Brightness.light),
            routerConfig: router,
          ),
        ),
      );
      await tester.pump();
    }

    /// Dio'nun zincirinin (anahtar okuma, adaptör) bitmesini bekler.
    Future<void> settle(WidgetTester tester) async {
      for (var i = 0; i < 5; i++) {
        await tester.pump(const Duration(milliseconds: 1));
      }
    }

    Finder resend(String label) => find.widgetWithText(TextButton, label);

    bool enabled(WidgetTester tester, Finder button) =>
        tester.widget<TextButton>(button).onPressed != null;

    FilledButton verifyButton(WidgetTester tester) => tester.widget(
      find.widgetWithText(FilledButton, 'Doğrula'),
    );

    testWidgets('"Tekrar gönder" 429 alınca düğme sunucunun süresi kadar '
        'kapalı kalır', (tester) async {
      server.on(
        'POST',
        '/api/auth/otp',
        status: 429,
        body: _busyBody,
        retryAfter: '120',
      );
      await open(tester);
      expect(enabled(tester, resend('Kodu tekrar gönder')), isTrue);

      await tester.tap(resend('Kodu tekrar gönder'));
      await settle(tester);
      expect(server.count('POST', '/api/auth/otp'), 1);
      expect(find.text(_busyBody['message']!), findsOneWidget);
      expect(resend('Tekrar gönder (2 dk)'), findsOneWidget);
      expect(enabled(tester, resend('Tekrar gönder (2 dk)')), isFalse);

      // Sayım sürerken yeni istek gitmez.
      await tester.tap(resend('Tekrar gönder (2 dk)'), warnIfMissed: false);
      await tester.pump(const Duration(seconds: 118));
      expect(resend('Tekrar gönder (2 sn)'), findsOneWidget);
      expect(server.count('POST', '/api/auth/otp'), 1);

      await tester.pump(const Duration(seconds: 2));
      expect(enabled(tester, resend('Kodu tekrar gönder')), isTrue);
    });

    testWidgets('"Tekrar gönder" süre bildirilmeden başarısız olursa kısa '
        'bekleme konur', (tester) async {
      server.offline = true;
      await open(tester);

      await tester.tap(resend('Kodu tekrar gönder'));
      await settle(tester);
      expect(find.textContaining('Sunucuya ulaşılamadı'), findsOneWidget);
      expect(resend('Tekrar gönder (5 sn)'), findsOneWidget);
      expect(enabled(tester, resend('Tekrar gönder (5 sn)')), isFalse);

      // Art arda basış yeni istek atmaz.
      for (var i = 0; i < 10; i++) {
        await tester.tap(resend('Tekrar gönder (5 sn)'), warnIfMissed: false);
        await tester.pump(const Duration(milliseconds: 100));
      }
      expect(server.count('POST', '/api/auth/otp'), 1);

      await tester.pump(const Duration(seconds: 5));
      server.offline = false;
      await tester.tap(resend('Kodu tekrar gönder'));
      await settle(tester);
      expect(server.count('POST', '/api/auth/otp'), 2);
      expect(resend('Tekrar gönder (60 sn)'), findsOneWidget);
    });

    testWidgets('doğrulama 429 alınca ekran kilitlenir; aynı kod kendiliğinden '
        'yeniden denenmez', (tester) async {
      server.on(
        'POST',
        '/api/auth/login',
        status: 429,
        body: _busyBody,
        retryAfter: '60',
      );
      await open(tester);

      final code = find.byType(TextField);
      await tester.enterText(code, '111111');
      await settle(tester);
      expect(server.count('POST', '/api/auth/login'), 1);
      expect(find.text(_busyBody['message']!), findsOneWidget);
      expect(verifyButton(tester).onPressed, isNull);
      expect(resend('Tekrar gönder (60 sn)'), findsOneWidget);

      // Kilit sürerken kodu silip yeniden yazmak istek atmaz.
      for (var i = 0; i < 5; i++) {
        await tester.enterText(code, '');
        await tester.enterText(code, '111111');
        await tester.pump(const Duration(milliseconds: 100));
      }
      expect(server.count('POST', '/api/auth/login'), 1);

      // Süre dolunca düğmeler açılır ama reddedilen kod kendiliğinden
      // gönderilmez; elle gönderilebilir.
      await tester.pump(const Duration(seconds: 60));
      expect(verifyButton(tester).onPressed, isNotNull);
      expect(enabled(tester, resend('Kodu tekrar gönder')), isTrue);
      await tester.enterText(code, '');
      await tester.enterText(code, '111111');
      await settle(tester);
      expect(server.count('POST', '/api/auth/login'), 1);

      await tester.tap(find.widgetWithText(FilledButton, 'Doğrula'));
      await settle(tester);
      expect(server.count('POST', '/api/auth/login'), 2);

      // Başka bir kod yine kendiliğinden doğrulanır.
      await tester.pump(const Duration(seconds: 60));
      await tester.enterText(code, '222222');
      await settle(tester);
      expect(server.count('POST', '/api/auth/login'), 3);
    });

    testWidgets('süresiz hata (yanlış kod) ekranı kilitlemez', (tester) async {
      server.on(
        'POST',
        '/api/auth/login',
        status: 401,
        body: {'code': 'invalid_otp', 'message': 'Doğrulama kodu hatalı.'},
      );
      await open(tester, resendIn: const Duration(seconds: 30));

      await tester.enterText(find.byType(TextField), '111111');
      await settle(tester);
      expect(find.text('Doğrulama kodu hatalı.'), findsOneWidget);
      expect(verifyButton(tester).onPressed, isNotNull);
      // Yeni sayım başlamaz: önceki sayım sürer.
      expect(resend('Tekrar gönder (30 sn)'), findsOneWidget);
    });
  });
}
