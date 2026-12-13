/// Yayından kaldırma, şikâyet inceleme, hesap engeli ve kullanıcının
/// kullanıcıyı engellemesi: önce mock kuralları (sunucununkilerle aynı), sonra
/// ekranlar.
library;

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/app.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/core/router/app_router.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/listing_providers.dart';
import 'package:servis_ilan/providers/search_provider.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/repositories/mock/mock_account_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/repositories/mock/mock_listing_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_moderation_repository.dart';
import 'package:servis_ilan/services/key_value_store.dart';

import 'helpers.dart';

// Demo hesaplar (OTP 123456).
const _admin = '5000000000';
const _company = '5000000001';
const _driver = '5000000002';
const _hostess = '5000000003';
const _moderator = '5000000004';

/// Demo firmanın (u-company) yayındaki ilanı; demo şoförün favorisinde.
const _listingId = 'l-1';
const _companyName = 'Yıldız Turizm Taşımacılık';

Matcher _fails(String code) =>
    throwsA(isA<AppException>().having((e) => e.code, 'code', code));

/// Demo şoför ve hostes [_listingId] ilanını şikâyet etmiş olur.
Future<void> _twoReports(MockDatabase db) async {
  final listings = MockListingRepository(db);
  final session = db.sessionUserId;
  db.sessionUserId = 'u-driver';
  await listings.report(
    _listingId,
    ReportReason.fraud,
    'Numara başka birine çıktı',
  );
  db.sessionUserId = 'u-hostess';
  await listings.report(_listingId, ReportReason.other, '');
  db.sessionUserId = session;
}

ProviderContainer _container(WidgetTester tester) =>
    ProviderScope.containerOf(tester.element(find.byType(ServisIlanApp)));

MockDatabase _db(WidgetTester tester) =>
    _container(tester).read(mockDatabaseProvider);

Future<void> _pumpAs(
  WidgetTester tester,
  String userId, {
  Future<void> Function(MockDatabase db)? prepare,
}) async {
  final store = MemoryStore();
  final db = await openDatabase(store);
  db.sessionUserId = userId;
  await prepare?.call(db);
  await db.save();
  await pumpApp(tester, store: store);
}

Future<void> _goTo(WidgetTester tester, String path) async {
  _container(tester).read(routerProvider).go(path);
  await tester.pumpAndSettle();
}

String _currentPath(WidgetTester tester) =>
    _container(tester)
        .read(routerProvider)
        .routeInformationProvider
        .value
        .uri
        .path;

Finder _snack(String text) =>
    find.descendant(of: find.byType(SnackBar), matching: find.text(text));

void main() {
  late MockDatabase db;
  late MockAuthRepository auth;
  late MockListingRepository listings;
  late MockModerationRepository moderation;
  late MockSearchRepository search;
  late MockFavoritesRepository favorites;
  late MockNotificationRepository notifications;
  late MockBlockRepository blocks;

  void wire(MockDatabase database) {
    db = database;
    auth = MockAuthRepository(db);
    listings = MockListingRepository(db);
    moderation = MockModerationRepository(db);
    search = MockSearchRepository(db);
    favorites = MockFavoritesRepository(db);
    notifications = MockNotificationRepository(db);
    blocks = MockBlockRepository(db);
  }

  Future<void> login(String phone) => auth.login(phone, '123456');

  /// İlanın herkese açık listelerde (son ilanlar, arama, firma) görünmesi.
  Future<bool> listed() async {
    final latest = (await listings.latest()).any((l) => l.id == _listingId);
    final found = (await search.search(const SearchFilter()))
        .any((l) => l.id == _listingId);
    final company = (await listings.byCompany(
      db.accounts['u-company']!.company!.id,
    )).any((l) => l.id == _listingId);
    expect({latest, found, company}, hasLength(1), reason: 'listeler tutarlı');
    return latest;
  }

  setUp(() async => wire(await openDatabase()));

  group('yayından kaldırma', () {
    test('ilan reddedilmiş olur, sahibine bildirilir', () async {
      await login(_moderator);
      final removed = await moderation.remove(_listingId, '  Yanıltıcı ilan ');
      expect(removed.moderation, ModerationStatus.rejected);
      expect(removed.rejectionReason, 'Yanıltıcı ilan');
      expect(await listed(), isFalse);

      await login(_company);
      final notification = (await notifications.list()).first;
      expect(notification.title, 'İlanınız yayından kaldırıldı');
      expect(notification.body, contains('Yanıltıcı ilan'));
      expect(notification.listingId, _listingId);

      // Sahibi düzenleyip yeniden onaya gönderebilir.
      final resent = await listings.update(_listingId, removed.content);
      expect(resent.moderation, ModerationStatus.pending);
    });

    test('eski sürümü gören yetkili ilanı kaldıramaz', () async {
      await login(_moderator);
      final seen = db.listings[_listingId]!.submittedAt;
      await expectLater(
        moderation.remove(
          _listingId,
          'Geçerli sebep',
          submittedAt: seen.subtract(const Duration(minutes: 5)),
        ),
        _fails('conflict'),
      );
      expect(await listed(), isTrue);
      await moderation.remove(_listingId, 'Geçerli sebep', submittedAt: seen);
      expect(await listed(), isFalse);
    });

    test('yetki, sebep ve durum denetimleri', () async {
      await login(_driver);
      await expectLater(
        moderation.remove(_listingId, 'Geçerli sebep'),
        _fails('forbidden'),
      );
      await login(_moderator);
      await expectLater(
        moderation.remove(_listingId, 'abc'),
        _fails('invalid_reason'),
      );
      await expectLater(
        moderation.remove('yok', 'Geçerli sebep'),
        _fails('not_found'),
      );
      await expectLater(
        moderation.remove('l-17', 'Geçerli sebep'),
        _fails('invalid_state'),
      );
      expect(await listed(), isTrue);
    });
  });

  group('şikâyetler', () {
    test('yalnızca yetkili görür; kimlik taşınmaz', () async {
      await _twoReports(db);
      await login(_company);
      await expectLater(moderation.reports(), _fails('forbidden'));
      await expectLater(moderation.reportedCount(), _fails('forbidden'));
      await expectLater(
        moderation.dismissReports(_listingId),
        _fails('forbidden'),
      );

      await login(_moderator);
      expect(await moderation.reportedCount(), 1);
      final row = (await moderation.reports()).single;
      expect(row.listing.id, _listingId);
      expect(row.reportCount, 2);
      expect(
        row.reports.map((r) => r.reason),
        containsAll([ReportReason.fraud, ReportReason.other]),
      );
    });

    test('kapatılan şikâyet aynı kişiden yeniden açılmaz', () async {
      await _twoReports(db);
      await login(_moderator);
      await moderation.dismissReports(_listingId);
      expect(await moderation.reportedCount(), 0);
      expect(await listed(), isTrue);

      await login(_driver);
      await listings.report(_listingId, ReportReason.spam, 'yine');
      await login(_moderator);
      expect(await moderation.reportedCount(), 0);
    });

    test('yayından kaldırınca şikâyetler kapanır', () async {
      await _twoReports(db);
      await login(_moderator);
      await moderation.remove(_listingId, 'Uygunsuz içerik');
      expect(await moderation.reportedCount(), 0);
    });
  });

  group('hesap engeli', () {
    test('ilanları gizlenir, giriş yapamaz; kaldırınca geri gelir', () async {
      await login(_admin);
      await moderation.setBlocked('u-company', true);
      expect((await moderation.blockedAccounts()).map((u) => u.id), [
        'u-company',
      ]);
      expect(await listed(), isFalse);

      await login(_driver);
      expect(await listings.getById(_listingId), isNull);
      expect(await favorites.favorites(), isEmpty);
      await expectLater(login(_company), _fails('forbidden'));

      await login(_admin);
      await moderation.setBlocked('u-company', false);
      expect(await moderation.blockedAccounts(), isEmpty);
      expect(await listed(), isTrue);
      await login(_company);
    });

    test('yalnızca yönetici; yönetici hesabı engellenemez', () async {
      await login(_moderator);
      await expectLater(
        moderation.setBlocked('u-company', true),
        _fails('forbidden'),
      );
      await expectLater(moderation.blockedAccounts(), _fails('forbidden'));
      await login(_admin);
      await expectLater(
        moderation.setBlocked('u-admin', true),
        _fails('forbidden'),
      );
      await expectLater(
        moderation.setBlocked('yok', true),
        _fails('not_found'),
      );
    });

    test('moderatör yetkisi alınır ve engel kalkınca dönmez', () async {
      await login(_admin);
      await moderation.setBlocked('u-moderator', true);
      final user = await moderation.setBlocked('u-moderator', false);
      expect(user.staffRole, StaffRole.none);
      await login(_moderator);
      await expectLater(moderation.pending(), _fails('forbidden'));
    });
  });

  group('kullanıcı engeli', () {
    test('yalnızca engelleyen için listeler ve favoriler süzülür', () async {
      await login(_driver);
      await blocks.block('u-company');
      expect(await listed(), isFalse);
      expect(await favorites.favorites(), isEmpty);
      expect(await favorites.favoriteIds(), isEmpty);
      // Detay ve iletişim etkilenmez: engel tek yönlüdür, ekran uyarır.
      expect(await listings.getById(_listingId), isNotNull);
      final blocked = (await blocks.blocked()).single;
      expect(blocked.userId, 'u-company');
      expect(blocked.name, _companyName);

      await login(_hostess);
      expect(await listed(), isTrue);
      expect(await blocks.blocked(), isEmpty);

      await login(_driver);
      await blocks.unblock('u-company');
      expect(await listed(), isTrue);
      expect((await favorites.favorites()).single.id, _listingId);
    });

    test('kendisi ve olmayan kullanıcı engellenemez; giriş şart', () async {
      await expectLater(blocks.block('u-company'), _fails('unauthorized'));
      await login(_driver);
      await expectLater(blocks.block('u-driver'), _fails('validation_error'));
      await expectLater(blocks.block('yok'), _fails('not_found'));
    });

    test('engel kalıcıdır; hesap silinince temizlenir', () async {
      final store = MemoryStore();
      wire(await openDatabase(store));
      await login(_driver);
      await blocks.block('u-company');

      wire(await openDatabase(store));
      expect(db.userBlocks['u-driver'], contains('u-company'));

      await login(_company);
      await MockUserRepository(db).deleteAccount();
      expect(db.userBlocks['u-driver'] ?? const {}, isEmpty);
    });
  });

  group('ekranlar', () {
    testWidgets('giriş ve çıkışta listeler bakana göre yeniden yüklenir', (
      tester,
    ) async {
      // Şoför firmayı engellemiş; uygulama misafir olarak açılıyor.
      final store = MemoryStore();
      final db = await openDatabase(store);
      db.userBlocks['u-driver'] = {'u-company': testNow};
      await db.save();
      await pumpApp(tester, store: store);
      await tapOn(tester, find.text('Üye olmadan ilanlara göz at'));

      final container = _container(tester);
      // Ana sayfa sekmesi kapanmadan da güncellenmesi için dinlenir.
      final latest = container.listen(latestListingsProvider, (_, _) {});
      final results = container.listen(searchResultsProvider, (_, _) {});
      bool shows(AsyncValue<List<Listing>> value) =>
          value.requireValue.any((l) => l.ownerId == 'u-company');
      await tester.pumpAndSettle();
      expect(shows(latest.read()), isTrue);
      expect(shows(results.read()), isTrue);

      final session = container.read(sessionProvider.notifier);
      await session.login(_driver, '123456');
      await tester.pumpAndSettle();
      expect(shows(latest.read()), isFalse);
      expect(shows(results.read()), isFalse);

      await session.logout();
      await tester.pumpAndSettle();
      expect(shows(latest.read()), isTrue);
      expect(shows(results.read()), isTrue);
    });

    testWidgets('ilan sahibini engelle, listeden engeli kaldır', (
      tester,
    ) async {
      await _pumpAs(tester, 'u-driver');
      await _goTo(tester, '/listing/$_listingId');

      await tapOn(tester, find.text('Bu ilan sahibini engelle'));
      // Vazgeçilirse bir şey olmaz.
      await tapOn(tester, find.widgetWithText(TextButton, 'Vazgeç'));
      expect(_db(tester).userBlocks['u-driver'] ?? const {}, isEmpty);

      await tapOn(tester, find.text('Bu ilan sahibini engelle'));
      await tapOn(tester, find.widgetWithText(TextButton, 'Engelle'));
      expect(_db(tester).userBlocks['u-driver'], contains('u-company'));
      expect(_snack('Engellendi.'), findsOneWidget);
      // İletişim ve favori eylemleri kalkar.
      expect(find.text('Ara'), findsNothing);
      expect(find.text('WhatsApp'), findsNothing);
      expect(find.byTooltip('Favorilerden çıkar'), findsNothing);
      expect(find.text('Engeli kaldır'), findsOneWidget);

      await _goTo(tester, '/account/blocked');
      expect(find.text(_companyName), findsOneWidget);
      await tapOn(tester, find.text('Engeli kaldır'));
      expect(find.text('Kimseyi engellemediniz.'), findsOneWidget);
      expect(_db(tester).userBlocks['u-driver'] ?? const {}, isEmpty);
    });

    testWidgets('kendi ilanında engelle ve yetkili menüsü yoktur', (
      tester,
    ) async {
      await _pumpAs(tester, 'u-company');
      await _goTo(tester, '/listing/$_listingId');
      expect(find.text('Bu ilan sahibini engelle'), findsNothing);
      expect(find.byTooltip('Yetkili işlemleri'), findsNothing);
    });

    testWidgets('moderatör ilanı detaydan yayından kaldırır', (tester) async {
      await _pumpAs(tester, 'u-moderator');
      await _goTo(tester, '/listing/$_listingId');

      await tapOn(tester, find.byTooltip('Yetkili işlemleri'));
      expect(find.text('Hesabı engelle'), findsNothing);
      await tapOn(tester, find.text('Yayından kaldır'));
      expect(find.text('İlanı yayından kaldır'), findsOneWidget);
      await tapOn(tester, find.text('Uygunsuz içerik'));
      await tapOn(tester, find.widgetWithText(FilledButton, 'Yayından kaldır'));

      expect(_snack('İlan yayından kaldırıldı.'), findsOneWidget);
      final listing = _db(tester).listings[_listingId]!;
      expect(listing.moderation, ModerationStatus.rejected);
      expect(listing.rejectionReason, 'Uygunsuz içerik');
    });

    testWidgets('şikâyet listesi: rozet, sebep ve kapatma', (tester) async {
      await _pumpAs(tester, 'u-moderator', prepare: _twoReports);
      await tapOn(tester, navigationItem('Hesabım'));
      final semantics = tester.ensureSemantics();
      await tester.pumpAndSettle();
      expect(find.bySemanticsLabel(RegExp('1 şikâyetli ilan')), findsOneWidget);
      semantics.dispose();
      expect(find.text('Engellenen hesaplar'), findsNothing);
      await tapOn(tester, find.text('Şikâyetler'));

      expect(find.text('Numara başka birine çıktı'), findsOneWidget);
      expect(find.textContaining('2 şikâyet'), findsOneWidget);
      // Şikâyet edenin adı yazılmaz.
      final reporter = _db(tester).accounts['u-driver']!.user;
      expect(
        find.textContaining(reporter.fullName.split(' ').first),
        findsNothing,
      );

      await tapOn(tester, find.text('Şikâyeti kapat'));
      await tapOn(tester, find.widgetWithText(TextButton, 'Kapat'));
      expect(find.text('Açık şikâyet yok.'), findsOneWidget);
      expect(
        _db(tester).listings[_listingId]!.moderation,
        ModerationStatus.approved,
      );
    });

    testWidgets('yetkili şikâyet edince rozet hemen güncellenir', (
      tester,
    ) async {
      await _pumpAs(tester, 'u-moderator');
      // Rozet şikâyetten önce hesaplanmış olsun: eski değer kalmamalı.
      await tapOn(tester, navigationItem('Hesabım'));
      await _goTo(tester, '/listing/$_listingId');
      await tapOn(tester, find.text('Şikâyet Et'));
      await tapOn(tester, find.text('Spam veya tekrar eden ilan'));
      await tapOn(tester, find.text('Gönder'));
      await _goTo(tester, '/account');

      final semantics = tester.ensureSemantics();
      await tester.pumpAndSettle();
      expect(find.bySemanticsLabel(RegExp('1 şikâyetli ilan')), findsOneWidget);
      semantics.dispose();
    });

    testWidgets('şikâyet listesinden yayından kaldırma', (tester) async {
      await _pumpAs(tester, 'u-admin', prepare: _twoReports);
      await _goTo(tester, '/yonetim/sikayetler');
      await tapOn(tester, find.text('Yayından kaldır'));
      await tapOn(tester, find.text('Uygunsuz içerik'));
      await tapOn(
        tester,
        find.widgetWithText(FilledButton, 'Yayından kaldır').last,
      );
      expect(find.text('Açık şikâyet yok.'), findsOneWidget);
      expect(
        _db(tester).listings[_listingId]!.moderation,
        ModerationStatus.rejected,
      );
    });

    testWidgets('yönetici hesabı engeller ve engeli kaldırır', (tester) async {
      await _pumpAs(tester, 'u-admin');
      await _goTo(tester, '/listing/$_listingId');
      await tapOn(tester, find.byTooltip('Yetkili işlemleri'));
      await tapOn(tester, find.text('Hesabı engelle'));
      await tapOn(tester, find.widgetWithText(TextButton, 'Engelle'));
      expect(_db(tester).blockedAccounts, contains('u-company'));
      await tapOn(tester, find.byTooltip('Yetkili işlemleri'));
      expect(find.text('Hesap engelini kaldır'), findsOneWidget);
      await tester.tapAt(const Offset(5, 5));
      await tester.pumpAndSettle();

      await _goTo(tester, '/yonetim/engellenenler');
      expect(find.textContaining('500 000 00 01'), findsOneWidget);
      await tapOn(tester, find.text('Engeli kaldır'));
      expect(find.text('Engellenen hesap yok.'), findsOneWidget);
      expect(_db(tester).blockedAccounts, isEmpty);
    });

    testWidgets('yeni ekranlar büyük yazıda taşmaz', (tester) async {
      tester.platformDispatcher.textScaleFactorTestValue = 2;
      tester.platformDispatcher.platformBrightnessTestValue = Brightness.dark;
      addTearDown(tester.platformDispatcher.clearAllTestValues);
      await _pumpAs(
        tester,
        'u-admin',
        prepare: (db) async {
          await _twoReports(db);
          db.blockedAccounts.add('u-bogaz');
          db.userBlocks['u-admin'] = {'u-company': testNow};
        },
      );
      tester.view.physicalSize = const Size(375, 667) * 3;
      await tester.pumpAndSettle();

      Future<void> check(String path) async {
        await _goTo(tester, path);
        final scrollables = find.byType(Scrollable);
        if (scrollables.evaluate().isNotEmpty) {
          await tester.drag(
            scrollables.first,
            const Offset(0, -3000),
            warnIfMissed: false,
          );
          await tester.pumpAndSettle();
        }
        expect(tester.takeException(), isNull, reason: path);
      }

      await check('/account');
      await check('/yonetim/sikayetler');
      await check('/yonetim/engellenenler');
      await check('/account/blocked');
      await check('/listing/$_listingId');
      await check('/yonetim/sikayetler');
      await tapOn(tester, find.text('Yayından kaldır'));
      expect(tester.takeException(), isNull, reason: 'kaldırma sebebi');
    });

    testWidgets('yönetim yolları yetkiye göre korunur', (tester) async {
      await _pumpAs(tester, 'u-moderator');
      await _goTo(tester, '/yonetim/engellenenler');
      expect(_currentPath(tester), '/home');
      await _goTo(tester, '/yonetim/sikayetler');
      expect(_currentPath(tester), '/yonetim/sikayetler');
    });
  });
}
