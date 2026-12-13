// Sunucu incelemesinde uygulama tarafında bulunan eksikler: çıkışta oturumun
// iptali, yetkilinin görmediği içeriği onaylayamaması ve ücret sınırı.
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
import 'package:servis_ilan/core/utils/validators.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/repository_providers.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/providers/settings_provider.dart';
import 'package:servis_ilan/repositories/api/api_account_repositories.dart';
import 'package:servis_ilan/repositories/api/api_moderation_repository.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/repositories/mock/mock_moderation_repository.dart';
import 'package:servis_ilan/services/api_client.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/services/token_storage.dart';

import 'helpers.dart';

/// Sunucu yerine geçen Dio adaptörü.
class _FakeServer implements HttpClientAdapter {
  final requests = <RequestOptions>[];
  int status = 200;
  Object? body;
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
      jsonEncode(body),
      status,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

/// İlk karardan hemen önce ilan sahibinin ilanı değiştirdiği durumu taklit eder.
/// Ekran yenilenmeden önce veri sürümü artmaz: yetkili eski hali görmektedir.
class _EditedWhileReviewing extends MockModerationRepository {
  _EditedWhileReviewing(super.db);

  var _edited = false;

  void _editOnce(String listingId) {
    if (_edited) return;
    _edited = true;
    final listing = db.listings[listingId]!;
    db.listings[listingId] = listing.copyWith(
      submittedAt: listing.submittedAt.add(const Duration(minutes: 5)),
    );
  }

  @override
  Future<Listing> approve(String listingId, {DateTime? submittedAt}) {
    _editOnce(listingId);
    return super.approve(listingId, submittedAt: submittedAt);
  }

  @override
  Future<Listing> reject(
    String listingId,
    String reason, {
    DateTime? submittedAt,
  }) {
    _editOnce(listingId);
    return super.reject(listingId, reason, submittedAt: submittedAt);
  }
}

const _changed =
    'İlan siz incelerken güncellendi. Lütfen ilanı yeniden inceleyin.';

Future<MockDatabase> _openReview(WidgetTester tester) async {
  tester.view.physicalSize = iPhone * 3;
  tester.view.devicePixelRatio = 3;
  addTearDown(tester.view.reset);

  final store = MemoryStore();
  final db = await openDatabase(store);
  db.sessionUserId = 'u-admin';
  await tester.pumpWidget(
    ProviderScope(
      retry: (_, _) => null,
      overrides: [
        appConfigProvider.overrideWithValue(
          const AppConfig(mockLatency: Duration.zero),
        ),
        clockProvider.overrideWithValue(() => testNow),
        keyValueStoreProvider.overrideWithValue(store),
        initialSettingsProvider.overrideWithValue(const AppSettings()),
        initialAccountProvider.overrideWithValue(db.accounts['u-admin']),
        mockDatabaseProvider.overrideWithValue(db),
        moderationRepositoryProvider.overrideWithValue(
          _EditedWhileReviewing(db),
        ),
      ],
      child: const ServisIlanApp(),
    ),
  );
  await tester.pumpAndSettle();
  ProviderScope.containerOf(tester.element(find.byType(ServisIlanApp)))
      .read(routerProvider)
      .go('/yonetim/onaylar/l-17');
  await tester.pumpAndSettle();
  return db;
}

Finder _snack(String text) =>
    find.descendant(of: find.byType(SnackBar), matching: find.text(text));

void main() {
  group('sunucu istemcisi', () {
    late _FakeServer server;
    late MemoryTokenStorage tokens;
    late ApiClient api;

    setUp(() {
      server = _FakeServer();
      tokens = MemoryTokenStorage();
      api = ApiClient(
        baseUrl: 'https://api.test',
        tokens: tokens,
        dio: Dio()..httpClientAdapter = server,
      );
    });

    test('çıkış oturumu sunucuda iptal eder, sonra anahtarı siler', () async {
      await tokens.write('test-token');
      await ApiAuthRepository(api).logout();

      final request = server.requests.single;
      expect(request.method, 'POST');
      expect(request.uri.path, '/api/auth/logout');
      expect(request.headers['Authorization'], 'Bearer test-token');
      expect(await tokens.read(), isNull);
    });

    test('sunucu hata verse de ya da ulaşılamasa da çıkış yapılır', () async {
      await tokens.write('test-token');
      server
        ..status = 500
        ..body = {'code': 'server_error', 'message': 'Hata'};
      await ApiAuthRepository(api).logout();
      expect(await tokens.read(), isNull);

      await tokens.write('test-token');
      server.offline = true;
      await ApiAuthRepository(api).logout();
      expect(await tokens.read(), isNull);
    });

    test('anahtar yoksa çıkışta sunucuya istek gitmez', () async {
      await ApiAuthRepository(api).logout();
      expect(server.requests, isEmpty);
    });

    test('onay ve red, yetkilinin gördüğü sürümü gönderir', () async {
      final database = await openDatabase();
      final repository = ApiModerationRepository(api);
      final seen = DateTime.utc(2026, 12, 11, 9, 30, 15, 123);

      server.body = database.listings['l-1']!.toJson();
      await repository.approve('l-17', submittedAt: seen);
      expect(server.requests.last.data, {
        'submittedAt': '2026-12-11T09:30:15.123Z',
      });

      await repository.reject('l-18', 'Eksik bilgi', submittedAt: seen);
      expect(server.requests.last.data, {
        'reason': 'Eksik bilgi',
        'submittedAt': '2026-12-11T09:30:15.123Z',
      });
    });
  });

  test('mock sunucu eski sürüme karar verdirmez', () async {
    final database = await openDatabase();
    database.sessionUserId = 'u-admin';
    final repository = MockModerationRepository(database);
    final current = database.listings['l-17']!.submittedAt;
    final old = current.subtract(const Duration(minutes: 1));
    final conflict = throwsA(
      isA<AppException>().having((e) => e.code, 'code', 'conflict'),
    );

    await expectLater(repository.approve('l-17', submittedAt: old), conflict);
    await expectLater(
      repository.reject('l-17', 'Geçerli bir sebep', submittedAt: old),
      conflict,
    );
    expect(database.listings['l-17']!.moderation, ModerationStatus.pending);

    final approved = await repository.approve('l-17', submittedAt: current);
    expect(approved.moderation, ModerationStatus.approved);
  });

  test('ücret 1 ile 1.000.000 TL arasında olmalı; boş bırakılabilir', () {
    expect(validateSalaryAmount(null), isNull);
    expect(validateSalaryAmount(''), isNull);
    expect(validateSalaryAmount('1'), isNull);
    expect(validateSalaryAmount('1000000'), isNull);
    expect(validateSalaryAmount('0'), isNotNull);
    expect(validateSalaryAmount('1000001'), isNotNull);
  });

  group('inceleme ekranı', () {
    testWidgets(
      'ilan bu arada değiştiyse onay verilmez, güncel hali yeniden incelenir',
      (tester) async {
        final db = await _openReview(tester);

        await tapOn(tester, find.widgetWithText(FilledButton, 'Onayla'));
        await tapOn(tester, find.widgetWithText(TextButton, 'Onayla'));
        expect(_snack(_changed), findsOneWidget);
        expect(find.text('İlanı incele'), findsOneWidget);
        expect(db.listings['l-17']!.moderation, ModerationStatus.pending);

        // Yenilenen ekrandan verilen karar geçerlidir.
        await tapOn(tester, find.widgetWithText(FilledButton, 'Onayla'));
        await tapOn(tester, find.widgetWithText(TextButton, 'Onayla'));
        expect(db.listings['l-17']!.moderation, ModerationStatus.approved);
      },
    );

    testWidgets(
      'ilan bu arada değiştiyse red sayfası kapanır ve güncel hali gelir',
      (tester) async {
        final db = await _openReview(tester);
        Future<void> reject() async {
          await tapOn(tester, find.widgetWithText(OutlinedButton, 'Reddet'));
          await tapOn(
            tester,
            find.widgetWithText(ChoiceChip, 'Uygunsuz içerik'),
          );
          await tapOn(tester, find.widgetWithText(FilledButton, 'Reddet'));
        }

        await reject();
        expect(_snack(_changed), findsOneWidget);
        expect(
          find.text('Sebep ilan sahibine bildirimle iletilir.'),
          findsNothing,
        );
        expect(find.text('İlanı incele'), findsOneWidget);
        expect(db.listings['l-17']!.moderation, ModerationStatus.pending);

        await reject();
        expect(db.listings['l-17']!.moderation, ModerationStatus.rejected);
      },
    );
  });
}
