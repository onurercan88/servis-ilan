// Sunucu iletişim kanalı (e-posta, @kullanıcı, bağlantı) ve parçalı telefon
// kurallarını denetler; istemci bu kuralları aynalamaz, sunucunun 400
// iletisini kullanıcıya gösterir. Yazma istekleri gerçek ApiClient ve API
// depolarından geçer; yalnızca ağ katmanı sahtedir.
import 'dart:convert';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/app.dart';
import 'package:servis_ilan/core/config/app_config.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/repository_providers.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/providers/settings_provider.dart';
import 'package:servis_ilan/repositories/api/api_account_repositories.dart';
import 'package:servis_ilan/repositories/api/api_listing_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_account_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_listing_repositories.dart';
import 'package:servis_ilan/services/api_client.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/services/token_storage.dart';
import 'package:servis_ilan/shared/widgets/form_fields.dart';
import 'package:servis_ilan/shared/widgets/listing_card.dart';

import 'helpers.dart';

/// Sunucunun doğrulama reddi: `400 { code: "validation_error", message }`.
class _RejectingServer implements HttpClientAdapter {
  _RejectingServer(this.message);

  final String message;
  final requests = <RequestOptions>[];

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    requests.add(options);
    return ResponseBody.fromString(
      jsonEncode({'code': 'validation_error', 'message': message}),
      400,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

ApiClient _clientOf(_RejectingServer server) => ApiClient(
  baseUrl: 'https://api.test',
  tokens: MemoryTokenStorage(),
  dio: Dio()..httpClientAdapter = server,
);

/// Yazma uçları sunucuya (sahte ağ) gider, okumalar mock veriden gelir.
class _RejectingListings extends MockListingRepository {
  _RejectingListings(super.db, ApiClient client)
    : _api = ApiListingRepository(client);

  final ApiListingRepository _api;

  @override
  Future<Listing> create(ListingInput input) => _api.create(input);

  @override
  Future<void> report(String id, ReportReason reason, String note) =>
      _api.report(id, reason, note);
}

class _RejectingUsers extends MockUserRepository {
  _RejectingUsers(super.db, ApiClient client)
    : _api = ApiUserRepository(client);

  final ApiUserRepository _api;

  @override
  Future<Account> updateAccount(Account account) => _api.updateAccount(account);
}

Future<void> _pumpAs(
  WidgetTester tester,
  String userId, {
  required _RejectingServer server,
}) async {
  tester.view.physicalSize = iPhone * 3;
  tester.view.devicePixelRatio = 3;
  addTearDown(tester.view.reset);

  final store = MemoryStore();
  final db = await openDatabase(store);
  db.sessionUserId = userId;
  await db.save();
  final client = _clientOf(server);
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
        initialAccountProvider.overrideWithValue(db.accounts[userId]),
        mockDatabaseProvider.overrideWithValue(db),
        listingRepositoryProvider.overrideWithValue(
          _RejectingListings(db, client),
        ),
        userRepositoryProvider.overrideWithValue(_RejectingUsers(db, client)),
        contactLauncherProvider.overrideWithValue(FakeContactLauncher()),
      ],
      child: const ServisIlanApp(),
    ),
  );
  await tester.pumpAndSettle();
}

Future<void> _choose(
  WidgetTester tester,
  Finder field,
  String item, {
  bool multiple = false,
}) async {
  await tapOn(tester, field);
  await tester.enterText(find.widgetWithText(TextField, 'Ara'), item);
  await tester.pumpAndSettle();
  if (multiple) {
    await tapOn(tester, find.widgetWithText(CheckboxListTile, item));
    await tapOn(tester, find.textContaining('Tamam'));
  } else {
    await tapOn(tester, find.widgetWithText(ListTile, item));
  }
}

Finder _field(String label) => find.widgetWithText(PickerField, label);

Finder _input(String label) => find.widgetWithText(TextFormField, label);

Finder _snack(String text) =>
    find.descendant(of: find.byType(SnackBar), matching: find.text(text));

void main() {
  setUpAll(() => EditableText.debugDeterministicCursor = true);

  const ios = TargetPlatformVariant(<TargetPlatform>{TargetPlatform.iOS});

  test('400 validation_error iletisi ve kodu AppException olarak korunur', () {
    const message =
        'Açıklama alanına e-posta, kullanıcı adı (@) ya da bağlantı '
        'yazmayın. İletişim yalnızca uygulamadaki düğmelerle kurulur.';
    final client = _clientOf(_RejectingServer(message));
    return expectLater(
      client.post('/api/listings', data: {}),
      throwsA(
        isA<AppException>()
            .having((e) => e.message, 'message', message)
            .having((e) => e.code, 'code', 'validation_error'),
      ),
    );
  });

  group('sunucu reddi kullanıcıya gösterilir', () {
    testWidgets(
      'ilan oluşturma: ileti görünür, sihirbaz açık kalır',
      variant: ios,
      (tester) async {
        const message =
            'Başlık alanına e-posta, kullanıcı adı (@) ya da bağlantı yazmayın. '
            'İletişim yalnızca uygulamadaki düğmelerle kurulur.';
        final server = _RejectingServer(message);
        await _pumpAs(tester, 'u-company', server: server);

        await tapOn(tester, navigationItem('İlan Ver'));
        await tapOn(tester, find.text('Araç aranıyor'));
        await tester.enterText(_input('Yolcu kapasitesi'), '16');
        await _choose(
          tester,
          _field('İlçeler').first,
          'Kartal',
          multiple: true,
        );
        await _choose(tester, _field('İl').last, 'İstanbul');
        await _choose(
          tester,
          _field('İlçeler').last,
          'Beşiktaş',
          multiple: true,
        );
        await tapOn(tester, find.text('Devam'));
        await tapOn(tester, find.text('Telefonla aranmayı onaylıyorum'));
        await tapOn(tester, find.text('Onaya gönder'));

        expect(server.requests.map((r) => '${r.method} ${r.uri.path}'), [
          'POST /api/listings',
        ]);
        expect(_snack(message), findsOneWidget);
        // Reddedilen ilan yazıları korunur: kullanıcı geri dönüp düzeltir.
        expect(find.text('Onaya gönder'), findsOneWidget);
      },
    );

    testWidgets(
      'profil düzenleme: ileti görünür, sayfa açık kalır',
      variant: ios,
      (tester) async {
        const message =
            'Ad soyad e-posta, kullanıcı adı (@) ya da bağlantı '
            'içeremez.';
        final server = _RejectingServer(message);
        await _pumpAs(tester, 'u-driver', server: server);

        await tapOn(tester, navigationItem('Hesabım'));
        await tapOn(tester, find.text('Profil bilgilerim'));
        await tapOn(tester, find.text('Kaydet'));

        expect(server.requests.map((r) => '${r.method} ${r.uri.path}'), [
          'PUT /api/users/me',
        ]);
        expect(_snack(message), findsOneWidget);
        expect(find.text('Profil Bilgilerim'), findsOneWidget);
        expect(find.text('Profiliniz güncellendi.'), findsNothing);
      },
    );

    testWidgets(
      'şikâyet: ileti sayfada görünür, sayfa açık kalır',
      variant: ios,
      (tester) async {
        const message =
            'Not alanına telefon numarası yazmayın. Numara yalnızca izninizle, '
            'iletişim düğmeleriyle paylaşılır.';
        final server = _RejectingServer(message);
        await _pumpAs(tester, 'u-hostess', server: server);

        await tapOn(tester, find.byType(ListingCard).first);
        await tapOn(tester, find.text('Şikâyet Et'));
        await tapOn(tester, find.text('Spam veya tekrar eden ilan'));
        await tapOn(tester, find.text('Gönder'));

        expect(server.requests.map((r) => '${r.method} ${r.uri.path}'), [
          matches(RegExp(r'^POST /api/listings/.+/reports$')),
        ]);
        expect(find.text(message), findsOneWidget);
        expect(find.text('Gönder'), findsOneWidget, reason: 'sayfa kapanmadı');
        expect(find.textContaining('Şikâyetiniz alındı'), findsNothing);
      },
    );
  });
}
