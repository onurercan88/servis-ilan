// Aynı karede art arda dokunuş (düğmenin kapanması bir sonraki karede görünür)
// ve eşzamanlı çağrılar tek isteğe iner.
import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_riverpod/misc.dart' show Override;
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/core/theme/app_theme.dart';
import 'package:servis_ilan/core/utils/in_flight.dart';
import 'package:servis_ilan/features/auth/register_screen.dart';
import 'package:servis_ilan/features/listings/detail/listing_detail_screen.dart';
import 'package:servis_ilan/features/listings/my_listings_screen.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/favorites_provider.dart';
import 'package:servis_ilan/providers/otp_provider.dart';
import 'package:servis_ilan/providers/repository_providers.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/repositories/mock/mock_account_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/repositories/mock/mock_listing_repositories.dart';
import 'package:servis_ilan/shared/widgets/form_fields.dart';

import 'helpers.dart';

/// Bir çağrının kaç kez geldiğini sayar; istenirse yanıtı bekletir. Bekletilen
/// istek sürerken yapılan dokunuşlar gerçek bir yavaş ağı taklit eder.
class _Calls {
  var count = 0;
  Completer<void>? gate = Completer<void>();

  Future<void> hit() async {
    count++;
    await gate?.future;
  }

  void release() => gate?.complete();
}

class _CountingAuth extends MockAuthRepository {
  _CountingAuth(super.db, this.calls);

  final _Calls calls;

  @override
  Future<void> requestOtp(String phone) => calls.hit();
}

class _CountingListings extends MockListingRepository {
  _CountingListings(super.db);

  final reveals = _Calls();
  final renews = _Calls();
  final reports = _Calls();

  @override
  Future<ContactInfo> revealContact(String id) async {
    await reveals.hit();
    return super.revealContact(id);
  }

  @override
  Future<Listing> renew(String id) async {
    await renews.hit();
    return super.renew(id);
  }

  @override
  Future<void> report(String id, ReportReason reason, String note) async {
    await reports.hit();
    return super.report(id, reason, note);
  }
}

class _CountingFavorites extends MockFavoritesRepository {
  _CountingFavorites(super.db);

  final sets = _Calls();
  Object? failWith;

  @override
  Future<void> setFavorite(String listingId, {required bool isFavorite}) async {
    await sets.hit();
    if (failWith != null) throw failWith!;
    return super.setFavorite(listingId, isFavorite: isFavorite);
  }
}

/// Tek ekranı uygulama temasıyla açar; altında geri dönülecek bir sayfa vardır.
Future<GoRouter> _open(
  WidgetTester tester,
  Widget screen,
  MockDatabase db, {
  String? userId,
  List<Override> overrides = const [],
}) async {
  tester.view.physicalSize = iPhone * 3;
  tester.view.devicePixelRatio = 3;
  addTearDown(tester.view.reset);

  if (userId != null) db.sessionUserId = userId;
  final launcher = FakeContactLauncher();
  final router = GoRouter(
    routes: [
      GoRoute(
        path: '/',
        builder: (_, _) => const Scaffold(body: Text('alt sayfa')),
      ),
      GoRoute(path: '/screen', builder: (_, _) => screen),
      GoRoute(
        path: '/otp',
        builder: (_, _) => const Scaffold(body: Text('doğrulama ekranı')),
      ),
    ],
  );
  addTearDown(router.dispose);

  await tester.pumpWidget(
    ProviderScope(
      retry: (_, _) => null,
      overrides: [
        clockProvider.overrideWithValue(() => testNow),
        keyValueStoreProvider.overrideWithValue(db.store),
        mockDatabaseProvider.overrideWithValue(db),
        initialAccountProvider.overrideWithValue(
          userId == null ? null : db.accounts[userId],
        ),
        contactLauncherProvider.overrideWithValue(launcher),
        ...overrides,
      ],
      child: MaterialApp.router(
        theme: buildTheme(Brightness.light),
        routerConfig: router,
      ),
    ),
  );
  await tester.pumpAndSettle();
  router.push('/screen');
  await tester.pumpAndSettle();
  return router;
}

/// Aynı karede, hiç kare çizilmeden [times] kez dokunur.
Future<void> _tapRepeatedly(
  WidgetTester tester,
  Finder finder, {
  int times = 6,
}) async {
  for (var i = 0; i < times; i++) {
    await tester.tap(finder, warnIfMissed: false);
  }
}

Finder _field(String label) => find.widgetWithText(PickerField, label);

Finder _input(String label) => find.widgetWithText(TextFormField, label);

Future<void> _choose(WidgetTester tester, Finder field, String item) async {
  await tapOn(tester, field);
  await tester.enterText(find.widgetWithText(TextField, 'Ara'), item);
  await tester.pumpAndSettle();
  await tapOn(tester, find.widgetWithText(ListTile, item));
}

void main() {
  setUpAll(() => EditableText.debugDeterministicCursor = true);

  group('InFlight', () {
    test('aynı anahtarla ikinci çağrı çalışmaz, null döner', () async {
      final flight = InFlight();
      final gate = Completer<int>();
      var runs = 0;

      final first = flight.run(() {
        runs++;
        return gate.future;
      });
      expect(flight.isRunning(), isTrue);
      expect(await flight.run(() async => runs++), isNull);
      expect(runs, 1);

      gate.complete(7);
      expect(await first, 7);
      expect(flight.isRunning(), isFalse);
      expect(await flight.run(() async => 'tekrar'), 'tekrar');
    });

    test('farklı anahtarlar birbirini engellemez', () async {
      final flight = InFlight();
      final gate = Completer<void>();
      final a = flight.run(() => gate.future, key: 'a');
      expect(flight.isRunning('a'), isTrue);
      expect(flight.isRunning('b'), isFalse);
      expect(await flight.run(() async => 1, key: 'b'), 1);
      gate.complete();
      await a;
    });

    test('hata fırlasa da kilit açılır', () async {
      final flight = InFlight();
      await expectLater(
        flight.run<void>(() async => throw const AppException('hata')),
        throwsA(isA<AppException>()),
      );
      expect(flight.isRunning(), isFalse);
      expect(await flight.run(() async => 'sonra'), 'sonra');
    });

    test('eşzamanlı senkron çağrılarda yalnız ilki çalışır', () async {
      final flight = InFlight();
      final gate = Completer<void>();
      var runs = 0;
      final results = [
        for (var i = 0; i < 100; i++)
          flight.run(() {
            runs++;
            return gate.future;
          }),
      ];
      expect(runs, 1);
      gate.complete();
      await Future.wait(results);
    });
  });

  group('OtpRequests', () {
    test('eşzamanlı yüz istek tek SMS olur', () async {
      final gate = Completer<void>();
      var sent = 0;
      final requests = OtpRequests((phone) {
        sent++;
        return gate.future;
      }, clock: () => testNow);

      final tickets = [
        for (var i = 0; i < 100; i++) requests.send('5001112233'),
        for (var i = 0; i < 100; i++) requests.ensureSent('5001112233'),
      ];
      expect(sent, 1);

      gate.complete();
      final results = await Future.wait(tickets);
      expect(sent, 1);
      expect(results.toSet(), hasLength(1), reason: 'herkes aynı bileti alır');

      // İstek bitti: sonraki "Tekrar gönder" yeni SMS ister.
      await requests.send('5001112233');
      expect(sent, 2);
    });

    test('farklı numaralar ayrı istek olur', () async {
      final gate = Completer<void>();
      final phones = <String>[];
      final requests = OtpRequests((phone) {
        phones.add(phone);
        return gate.future;
      }, clock: () => testNow);

      final a = requests.send('5001112233');
      final b = requests.send('5004445566');
      requests.send('5001112233').ignore();
      expect(phones, ['5001112233', '5004445566']);
      gate.complete();
      await Future.wait([a, b]);
    });

    test('başarısız istek kilidi bırakır, yeniden denenebilir', () async {
      var attempts = 0;
      final requests = OtpRequests((phone) async {
        attempts++;
        if (attempts == 1) throw const AppException('Bağlantı kurulamadı.');
      }, clock: () => testNow);

      final failing = [
        for (var i = 0; i < 5; i++)
          requests.send('5001112233').then<Object?>((_) => null, onError: (e) => e),
      ];
      final errors = await Future.wait(failing);
      expect(attempts, 1);
      expect(errors, everyElement(isA<AppException>()));

      await requests.send('5001112233');
      expect(attempts, 2);
    });
  });

  group('üyelik formu', () {
    testWidgets('"SMS Kodu Gönder" art arda basılsa tek SMS, tek sayfa açar', (
      tester,
    ) async {
      final db = await openDatabase();
      final calls = _Calls();
      final router = await _open(
        tester,
        const RegisterScreen(role: UserRole.company),
        db,
        overrides: [
          authRepositoryProvider.overrideWithValue(_CountingAuth(db, calls)),
        ],
      );

      await tester.enterText(_input('Firma adı'), 'Deneme Turizm');
      await tester.enterText(_input('Yetkili adı soyadı'), 'Ali Veli');
      await _choose(tester, _field('İl'), 'Ankara');
      await _choose(tester, _field('İlçe'), 'Çankaya');
      await tester.enterText(_input('Cep telefonu'), '0501 111 22 33');
      await tester.pumpAndSettle();
      await tapOn(tester, find.byType(Checkbox));

      await tester.ensureVisible(find.text('SMS Kodu Gönder'));
      await tester.pumpAndSettle();
      await _tapRepeatedly(tester, find.text('SMS Kodu Gönder'));
      await tester.pump();
      expect(calls.count, 1);

      calls.release();
      await tester.pumpAndSettle();
      expect(calls.count, 1);
      expect(find.text('doğrulama ekranı'), findsOneWidget);
      // Kayıt ekranı + doğrulama ekranı: ikinci bir doğrulama sayfası yok.
      expect(router.routerDelegate.currentConfiguration.matches, hasLength(3));
    });
  });

  group('ilan ayrıntısı', () {
    testWidgets('Ara düğmesine art arda basılsa tek iletişim isteği gider', (
      tester,
    ) async {
      final db = await openDatabase();
      final listings = _CountingListings(db);
      await _open(
        tester,
        const ListingDetailScreen(listingId: 'l-1'),
        db,
        userId: 'u-hostess',
        overrides: [listingRepositoryProvider.overrideWithValue(listings)],
      );

      final call = find.widgetWithText(FilledButton, 'Ara');
      await tester.ensureVisible(call);
      await tester.pumpAndSettle();
      await _tapRepeatedly(tester, call);
      // Aynı sırada WhatsApp ya da "Numarayı göster" de yeni istek açmaz.
      await tester.tap(
        find.widgetWithText(FilledButton, 'WhatsApp'),
        warnIfMissed: false,
      );
      await tester.pump();
      expect(listings.reveals.count, 1);

      listings.reveals.release();
      await tester.pumpAndSettle();
      expect(listings.reveals.count, 1);
    });

    testWidgets('favori kalbine art arda basılsa tek istek gider', (
      tester,
    ) async {
      final db = await openDatabase();
      final favorites = _CountingFavorites(db);
      await _open(
        tester,
        const ListingDetailScreen(listingId: 'l-1'),
        db,
        userId: 'u-hostess',
        overrides: [favoritesRepositoryProvider.overrideWithValue(favorites)],
      );

      await _tapRepeatedly(tester, find.byTooltip('Favorilere ekle'));
      await tester.pump();
      expect(favorites.sets.count, 1);
      // Arayüz hemen güncellenir.
      expect(find.byTooltip('Favorilerden çıkar'), findsOneWidget);

      favorites.sets.release();
      await tester.pumpAndSettle();
      expect(favorites.sets.count, 1);
      expect(db.favorites['u-hostess'], contains('l-1'));
    });

    testWidgets('şikâyet "Gönder"e art arda basılsa tek şikâyet gider', (
      tester,
    ) async {
      final db = await openDatabase();
      final listings = _CountingListings(db);
      await _open(
        tester,
        const ListingDetailScreen(listingId: 'l-1'),
        db,
        userId: 'u-hostess',
        overrides: [listingRepositoryProvider.overrideWithValue(listings)],
      );

      await tapOn(tester, find.text('Şikâyet Et'));
      await tapOn(tester, find.text('Spam veya tekrar eden ilan'));
      await _tapRepeatedly(tester, find.text('Gönder'));
      await tester.pump();
      expect(listings.reports.count, 1);

      listings.reports.release();
      await tester.pumpAndSettle();
      expect(listings.reports.count, 1);
      expect(find.textContaining('Şikâyetiniz alındı'), findsOneWidget);
    });
  });

  group('ilanlarım', () {
    testWidgets('"Süreyi uzat"a art arda basılsa ilan bir kez uzatılır', (
      tester,
    ) async {
      final db = await openDatabase();
      final listings = _CountingListings(db);
      await _open(
        tester,
        const MyListingsScreen(),
        db,
        userId: 'u-hostess',
        overrides: [listingRepositoryProvider.overrideWithValue(listings)],
      );

      await _tapRepeatedly(tester, find.text('Süreyi uzat'));
      await tester.pump();
      expect(listings.renews.count, 1);

      listings.renews.release();
      await tester.pumpAndSettle();
      expect(listings.renews.count, 1);
    });
  });

  group('favoriler sağlayıcısı', () {
    ProviderContainer container(MockDatabase db, _CountingFavorites favorites) {
      db.sessionUserId = 'u-hostess';
      return ProviderContainer.test(
        retry: (_, _) => null,
        overrides: [
          clockProvider.overrideWithValue(() => testNow),
          keyValueStoreProvider.overrideWithValue(db.store),
          mockDatabaseProvider.overrideWithValue(db),
          initialAccountProvider.overrideWithValue(db.accounts['u-hostess']),
          favoritesRepositoryProvider.overrideWithValue(favorites),
        ],
      );
    }

    test('aynı ilan için eşzamanlı çağrılar tek istek olur', () async {
      final db = await openDatabase();
      final favorites = _CountingFavorites(db);
      final c = container(db, favorites);
      final controller = c.read(favoriteIdsProvider.notifier);
      await c.read(favoriteIdsProvider.future);

      final all = [for (var i = 0; i < 10; i++) controller.toggle('l-2')];
      await pumpEventQueue();
      expect(favorites.sets.count, 1);
      expect(c.read(favoriteIdsProvider).value, contains('l-2'));

      favorites.sets.release();
      await Future.wait(all);
      expect(favorites.sets.count, 1);
    });

    test('farklı ilanlar birbirini engellemez', () async {
      final db = await openDatabase();
      final favorites = _CountingFavorites(db);
      final c = container(db, favorites);
      final controller = c.read(favoriteIdsProvider.notifier);
      await c.read(favoriteIdsProvider.future);

      final all = [controller.toggle('l-2'), controller.toggle('l-3')];
      await pumpEventQueue();
      expect(favorites.sets.count, 2);
      favorites.sets.release();
      await Future.wait(all);
      expect(c.read(favoriteIdsProvider).value, containsAll(['l-2', 'l-3']));
    });

    test('istek başarısız olursa yalnız o ilan geri alınır', () async {
      final db = await openDatabase();
      final favorites = _CountingFavorites(db)
        ..sets.gate = null
        ..failWith = const AppException('Bağlantı kurulamadı.');
      final c = container(db, favorites);
      final controller = c.read(favoriteIdsProvider.notifier);
      final before = {...await c.read(favoriteIdsProvider.future)};

      await expectLater(
        controller.toggle('l-2'),
        throwsA(isA<AppException>()),
      );
      expect(c.read(favoriteIdsProvider).value, before);

      // Kilit açıldı: sonraki dokunuş yeniden denenir.
      favorites.failWith = null;
      await controller.toggle('l-2');
      expect(favorites.sets.count, 2);
      expect(c.read(favoriteIdsProvider).value, contains('l-2'));
    });
  });
}
