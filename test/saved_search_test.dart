/// Arama alarmı: önce süzgeç ve mock kuralları (sunucununkilerle aynı), sonra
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
import 'package:servis_ilan/providers/search_provider.dart';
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
const _moderator = '5000000004';

const _istanbulDrivers = SearchFilter(
  type: ListingType.driverWanted,
  province: 'İstanbul',
);

Matcher _fails(String code) =>
    throwsA(isA<AppException>().having((e) => e.code, 'code', code));

ProviderContainer _container(WidgetTester tester) =>
    ProviderScope.containerOf(tester.element(find.byType(ServisIlanApp)));

Future<void> _goTo(WidgetTester tester, String path) async {
  _container(tester).read(routerProvider).go(path);
  await tester.pumpAndSettle();
}

Future<void> _pumpAs(WidgetTester tester, String userId) async {
  final store = MemoryStore();
  final db = await openDatabase(store);
  db.sessionUserId = userId;
  await db.save();
  await pumpApp(tester, store: store);
}

void main() {
  group('süzgeç', () {
    test('sunucu biçiminden geri okunur ve aynı alarm sayılır', () {
      const filter = SearchFilter(
        query: ' Kadıköy ',
        type: ListingType.driverWanted,
        province: 'İstanbul',
        districts: ['Üsküdar', 'Kadıköy'],
        capacity: CapacityRange.from17To29,
        timeBand: TimeBand.morning,
        experience: Experience.oneToThree,
        onlyNew: true,
        salaryMin: 45000,
      );

      final read = SearchFilter.fromQuery(filter.forAlert.toQuery());

      expect(read.sameAlert(filter), isTrue);
      expect(read.onlyNew, isFalse, reason: 'alarmda anlamsız');
      expect(read.query, 'Kadıköy');
      expect(read.capacity, CapacityRange.from17To29);
      expect(
        read.summary,
        '“Kadıköy” · Şoför aranıyor · İstanbul (Kadıköy, Üsküdar) · '
        '17-29 kişi · Sabah (05-09) · Deneyim: 1-3 yıl · '
        '45.000 TL ve üzeri / ay',
      );
    });

    test('boş ya da yalnızca "yeni eklenenler" süzgeci alarm olamaz', () {
      expect(const SearchFilter().canAlert, isFalse);
      expect(const SearchFilter(onlyNew: true).canAlert, isFalse);
      expect(const SearchFilter(query: '   ').canAlert, isFalse);
      expect(const SearchFilter(province: 'Ankara').canAlert, isTrue);
    });
  });

  group('mock kuralları', () {
    late MockDatabase db;
    late MemoryStore store;
    late MockAuthRepository auth;
    late MockListingRepository listings;
    late MockModerationRepository moderation;
    late MockSavedSearchRepository searches;
    late MockNotificationRepository notifications;
    late MockBlockRepository blocks;

    void wire(MockDatabase database) {
      db = database;
      auth = MockAuthRepository(db);
      listings = MockListingRepository(db);
      moderation = MockModerationRepository(db);
      searches = MockSavedSearchRepository(db);
      notifications = MockNotificationRepository(db);
      blocks = MockBlockRepository(db);
    }

    Future<void> login(String phone) => auth.login(phone, '123456');

    /// Demo firmanın yeni ilanı; onay bekler.
    Future<Listing> submit() async {
      await login(_company);
      final template = db.listings['l-1']!.content;
      return listings.create(template);
    }

    Future<Listing> approve(Listing listing) async {
      await login(_moderator);
      return moderation.approve(listing.id);
    }

    Future<List<AppNotification>> matches(String phone) async {
      await login(phone);
      return [
        for (final n in await notifications.list())
          if (n.id.startsWith('alarm-')) n,
      ];
    }

    /// Demo şoför, demo firmanın ilanının süzgeciyle alarm kurar.
    Future<SavedSearch> watch() async {
      await login(_driver);
      final area = db.listings['l-1']!.area;
      return searches.create(
        SearchFilter(type: db.listings['l-1']!.type, province: area.province),
      );
    }

    setUp(() async {
      store = MemoryStore();
      wire(await openDatabase(store));
    });

    test('aynı süzgeç bir kez eklenir, en çok üç alarm olur', () async {
      await login(_driver);
      final first = await searches.create(_istanbulDrivers);
      final again = await searches.create(_istanbulDrivers);
      expect(again.id, first.id);

      await searches.create(const SearchFilter(province: 'Ankara'));
      await searches.create(const SearchFilter(province: 'İzmir'));
      await expectLater(
        searches.create(const SearchFilter(province: 'Bursa')),
        _fails('limit_reached'),
      );
      await expectLater(
        searches.create(const SearchFilter(onlyNew: true)),
        _fails('validation_error'),
      );

      await searches.delete(first.id);
      expect(await searches.list(), hasLength(2));
    });

    test('alarm uygulama yeniden açılınca korunur', () async {
      final saved = await watch();
      wire(await openDatabase(store));
      await login(_driver);
      expect((await searches.list()).single.id, saved.id);
    });

    test('onaylanınca bildirim gelir, onaydan önce gelmez', () async {
      await watch();
      final pending = await submit();
      expect(await matches(_driver), isEmpty);

      await approve(pending);

      final notification = (await matches(_driver)).single;
      expect(notification.title, 'Aramanıza uygun yeni ilan');
      expect(notification.listingId, pending.id);
    });

    test('okunmamış eşleşmeler tek bildirimde toplanır', () async {
      await watch();
      await approve(await submit());
      final second = await submit();
      await approve(second);

      final collapsed = (await matches(_driver)).single;
      expect(collapsed.title, 'Aramanıza uygun yeni ilanlar');
      expect(collapsed.listingId, second.id);

      await notifications.markRead(collapsed.id);
      await approve(await submit());
      expect(await matches(_driver), hasLength(2));
    });

    test('düzenlenip yeniden onaylanan ilan tekrar duyurulmaz', () async {
      // Yalnızca açıklaması değişmiş içerik: ilan yeniden onaya gider.
      ListingInput edited(Listing listing) => Listing.fromJson(
        listing.toJson()..['description'] = '${listing.content.description} +',
      ).content;

      await watch();

      // Demo verideki yayındaki ilan da duyurulmuş sayılır.
      await login(_company);
      final seeded = await listings.update('l-1', edited(db.listings['l-1']!));
      expect(seeded.moderation, ModerationStatus.pending);
      await approve(seeded);
      expect(await matches(_driver), isEmpty);

      final fresh = await submit();
      await approve(fresh);
      await login(_driver);
      await notifications.markAllRead();
      await login(_company);
      await approve(await listings.update(fresh.id, edited(fresh)));

      expect(await matches(_driver), hasLength(1));
    });

    test(
      'yayından kaldırılmışken onaylanan ilan yayınlanınca duyurulur',
      () async {
        await watch();
        final pending = await submit();
        await listings.unpublish(pending.id);
        await approve(pending);
        // Uygulama yeniden açılsa da unutulmaz.
        wire(await openDatabase(store));
        expect(await matches(_driver), isEmpty);

        await login(_company);
        await listings.renew(pending.id);

        expect((await matches(_driver)).single.listingId, pending.id);
      },
    );

    test('engellediği kişinin ilanı bildirilmez', () async {
      await watch();
      await blocks.block('u-company');
      await approve(await submit());
      expect(await matches(_driver), isEmpty);
    });

    test('yöneticinin ilanı yayınlanır yayınlanmaz bildirilir', () async {
      await login(_driver);
      await searches.create(const SearchFilter(province: 'İstanbul'));
      await login(_admin);
      final template = db.listings['l-1']!.content;
      final published = await listings.create(template);
      expect(published.moderation, ModerationStatus.approved);

      expect((await matches(_driver)).single.listingId, published.id);
    });

    test('hesap silinince alarmları da silinir', () async {
      await watch();
      await MockUserRepository(db).deleteAccount();
      expect(db.savedSearches.containsKey('u-driver'), isFalse);
    });
  });

  group('ekranlar', () {
    testWidgets('aramadan alarm kurulur, ayarlardan silinir', (tester) async {
      await _pumpAs(tester, 'u-driver');
      await _goTo(tester, '/search');
      expect(find.text('Bu arama için haber ver'), findsNothing);

      _container(tester)
          .read(searchFilterProvider.notifier)
          .update(_istanbulDrivers);
      await tester.pumpAndSettle();
      await tapOn(tester, find.text('Bu arama için haber ver'));
      expect(find.text('Haber vereceğiz · Yönet'), findsOneWidget);

      await tapOn(tester, find.text('Haber vereceğiz · Yönet'));
      await tester.scrollUntilVisible(
        find.text('Şoför aranıyor · İstanbul'),
        200,
        scrollable: find.byType(Scrollable).last,
      );
      await tapOn(tester, find.byTooltip('Aramayı sil'));
      expect(find.text('Şoför aranıyor · İstanbul'), findsNothing);
      expect(
        _container(tester).read(mockDatabaseProvider).savedSearches['u-driver'],
        isEmpty,
      );
    });

    testWidgets('misafir giriş penceresine yönlenir', (tester) async {
      await pumpApp(tester);
      await tapOn(tester, find.text('Üye olmadan ilanlara göz at'));
      await _goTo(tester, '/search');
      _container(tester)
          .read(searchFilterProvider.notifier)
          .update(_istanbulDrivers);
      await tester.pumpAndSettle();

      await tapOn(tester, find.text('Bu arama için haber ver'));

      expect(
        find.text('Yeni ilanlardan haber almak için giriş yapın.'),
        findsOneWidget,
      );
    });
  });
}
