import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_riverpod/misc.dart' show Override;
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/core/config/app_config.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/core/theme/app_theme.dart';
import 'package:servis_ilan/features/favorites/favorites_screen.dart';
import 'package:servis_ilan/features/listings/detail/company_profile_screen.dart';
import 'package:servis_ilan/features/listings/detail/listing_detail_screen.dart';
import 'package:servis_ilan/features/listings/my_listings_screen.dart';
import 'package:servis_ilan/features/notifications/notifications_screen.dart';
import 'package:servis_ilan/features/search/search_screen.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/listing_providers.dart';
import 'package:servis_ilan/providers/repository_providers.dart';
import 'package:servis_ilan/providers/search_provider.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/repositories/favorites_repository.dart';
import 'package:servis_ilan/repositories/mock/mock_account_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/repositories/mock/mock_listing_repositories.dart';
import 'package:servis_ilan/repositories/notification_repository.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/shared/widgets/listing_card.dart';

import 'helpers.dart';

const _offline = AppException('Bağlantı kurulamadı.');
const _number = '0500 000 00 01';

/// Tek ekranı uygulama temasıyla açar; altında geri dönülecek bir sayfa vardır.
Future<FakeContactLauncher> _open(
  WidgetTester tester,
  Widget screen,
  MockDatabase db, {
  required String userId,
  DateTime Function()? clock,
  Size size = iPhone,
  List<Override> overrides = const [],
}) async {
  tester.view.physicalSize = size * 3;
  tester.view.devicePixelRatio = 3;
  addTearDown(tester.view.reset);

  db.sessionUserId = userId;
  final launcher = FakeContactLauncher();
  final router = GoRouter(
    routes: [
      GoRoute(
        path: '/',
        builder: (_, _) => const Scaffold(body: Text('alt sayfa')),
      ),
      GoRoute(path: '/screen', builder: (_, _) => screen),
      GoRoute(
        path: '/listing/:id',
        builder: (_, state) =>
            Scaffold(body: Text('ilan ${state.pathParameters['id']}')),
      ),
    ],
  );
  addTearDown(router.dispose);

  await tester.pumpWidget(
    ProviderScope(
      retry: (_, _) => null,
      overrides: [
        clockProvider.overrideWithValue(clock ?? () => testNow),
        keyValueStoreProvider.overrideWithValue(db.store),
        mockDatabaseProvider.overrideWithValue(db),
        initialAccountProvider.overrideWithValue(db.accounts[userId]),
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
  return launcher;
}

/// Ekrandaki (önbellekteki) ilan habersizken sunucudaki onayı değiştirir.
void _setContact(MockDatabase db, ContactPreference contact) {
  final listing = db.listings['l-1']!;
  db.listings['l-1'] = listing.copyWith(
    content: listing.content.copyWith(contact: contact),
  );
}

bool _enabled(WidgetTester tester, String label) =>
    tester
        .widget<FilledButton>(find.widgetWithText(FilledButton, label))
        .onPressed !=
    null;

class _FlakyFavorites implements FavoritesRepository {
  _FlakyFavorites(this.listing);

  final Listing listing;
  var offline = true;

  @override
  Future<Set<String>> favoriteIds() async {
    if (offline) throw _offline;
    return {listing.id};
  }

  @override
  Future<List<Listing>> favorites() async => [listing];

  @override
  Future<void> setFavorite(
    String listingId, {
    required bool isFavorite,
  }) async {}
}

class _FlakyCompanies extends MockCompanyRepository {
  _FlakyCompanies(super.db);

  var offline = true;

  @override
  Future<Company?> getCompany(String id) async {
    if (offline) throw _offline;
    return super.getCompany(id);
  }
}

class _FlakyListings extends MockListingRepository {
  _FlakyListings(super.db);

  var offline = true;

  @override
  Future<List<Listing>> byCompany(String companyId) async {
    if (offline) throw _offline;
    return super.byCompany(companyId);
  }

  @override
  Future<Listing?> getById(String id) async {
    if (offline) throw _offline;
    return super.getById(id);
  }

  @override
  Future<List<Listing>> mine() async {
    if (offline) throw _offline;
    return super.mine();
  }
}

class _FlakySearch extends MockSearchRepository {
  _FlakySearch(super.db);

  var offline = false;

  @override
  Future<List<Listing>> search(SearchFilter filter) async {
    if (offline) throw _offline;
    return super.search(filter);
  }
}

ProviderContainer _container(WidgetTester tester) =>
    ProviderScope.containerOf(tester.element(find.byType(MaterialApp)));

/// Arka plandan dönüşteki gibi bütün verileri yeniden ister.
Future<void> _reload(WidgetTester tester) async {
  _container(tester).read(dataRevisionProvider.notifier).bump();
  await tester.pumpAndSettle();
}

Future<void> _pull(WidgetTester tester, Finder finder) async {
  await tester.fling(finder, const Offset(0, 300), 1000);
  await tester.pumpAndSettle();
}

/// Liste gelir, okundu işaretleme istekleri başarısız olur.
class _OfflineNotifications implements NotificationRepository {
  AppNotification _item(String id, String title, {bool isRead = false}) =>
      AppNotification(
        id: id,
        type: NotificationType.newListing,
        title: title,
        body: 'Ayrıntı',
        createdAt: testNow,
        listingId: 'l-1',
        isRead: isRead,
      );

  @override
  Future<List<AppNotification>> list() async => [
    _item('n-1', 'Yeni bildirim'),
    _item('n-2', 'Eski bildirim', isRead: true),
  ];

  @override
  Future<void> markRead(String id) async => throw _offline;

  @override
  Future<void> markAllRead() async => throw _offline;
}

void main() {
  for (final scale in [2.0, 3.1]) {
    testWidgets('büyük yazıda telefon kartı sıkışmaz (x$scale)', (
      tester,
    ) async {
      tester.platformDispatcher.textScaleFactorTestValue = scale;
      addTearDown(tester.platformDispatcher.clearAllTestValues);
      await _open(
        tester,
        const ListingDetailScreen(listingId: 'l-1'),
        await openDatabase(),
        userId: 'u-hostess',
        size: const Size(375, 667),
      );

      expect(tester.takeException(), isNull);
      expect(find.text('Numarayı göster'), findsOneWidget);
      expect(
        tester.getSize(find.text('Telefon gizli')).width,
        greaterThan(200),
      );
    });
  }

  testWidgets('yalnız WhatsApp onayında numara ekrana yazılmaz', (
    tester,
  ) async {
    final db = await openDatabase();
    _setContact(db, const ContactPreference(allowWhatsApp: true));
    final launcher = await _open(
      tester,
      const ListingDetailScreen(listingId: 'l-1'),
      db,
      userId: 'u-hostess',
    );
    expect(find.text('Numarayı göster'), findsNothing);
    expect(find.textContaining('yalnızca WhatsApp'), findsOneWidget);

    await tapOn(tester, find.widgetWithText(FilledButton, 'WhatsApp'));
    expect(launcher.opened, ['whatsapp:5000000001']);
    expect(find.text(_number), findsNothing);
    expect(find.text('Telefon gizli'), findsOneWidget);
  });

  testWidgets('geri alınan arama onayıyla arama başlatılmaz', (tester) async {
    final db = await openDatabase();
    final launcher = await _open(
      tester,
      const ListingDetailScreen(listingId: 'l-1'),
      db,
      userId: 'u-hostess',
    );
    _setContact(db, const ContactPreference(allowWhatsApp: true));

    await tapOn(tester, find.widgetWithText(FilledButton, 'Ara'));
    expect(launcher.opened, isEmpty);
    expect(find.textContaining('aranmayı onaylamıyor'), findsOneWidget);
    expect(find.text(_number), findsNothing);
    // İlan yenilendi.
    expect(_enabled(tester, 'Ara'), isFalse);
    expect(_enabled(tester, 'WhatsApp'), isTrue);
  });

  testWidgets('geri alınan WhatsApp onayıyla yazışma açılmaz', (tester) async {
    final db = await openDatabase();
    final launcher = await _open(
      tester,
      const ListingDetailScreen(listingId: 'l-1'),
      db,
      userId: 'u-hostess',
    );
    _setContact(db, const ContactPreference(allowCall: true));

    await tapOn(tester, find.widgetWithText(FilledButton, 'WhatsApp'));
    expect(launcher.opened, isEmpty);
    expect(find.textContaining('yazılmasını onaylamıyor'), findsOneWidget);
    expect(_enabled(tester, 'WhatsApp'), isFalse);
    expect(_enabled(tester, 'Ara'), isTrue);
  });

  testWidgets('"Numarayı göster" geri alınan onayı bildirir', (tester) async {
    final db = await openDatabase();
    await _open(
      tester,
      const ListingDetailScreen(listingId: 'l-1'),
      db,
      userId: 'u-hostess',
    );
    _setContact(db, const ContactPreference(allowWhatsApp: true));

    await tapOn(tester, find.text('Numarayı göster'));
    expect(find.textContaining('aranmayı onaylamıyor'), findsOneWidget);
    expect(find.text(_number), findsNothing);
    expect(find.text('Numarayı göster'), findsNothing);
  });

  testWidgets('Favorilerim "Tekrar dene" kimlikleri de yeniden ister', (
    tester,
  ) async {
    final db = await openDatabase();
    final favorites = _FlakyFavorites(db.listings['l-1']!);
    await _open(
      tester,
      const FavoritesScreen(),
      db,
      userId: 'u-hostess',
      overrides: [favoritesRepositoryProvider.overrideWithValue(favorites)],
    );

    favorites.offline = false;
    await tapOn(tester, find.text('Tekrar dene'));
    expect(find.byType(ListingCard), findsOneWidget);
  });

  testWidgets('firma profilinde hatalar yeniden denenebilir', (tester) async {
    final db = await openDatabase();
    final companies = _FlakyCompanies(db);
    final listings = _FlakyListings(db);
    await _open(
      tester,
      const CompanyProfileScreen(companyId: 'c-u-company'),
      db,
      userId: 'u-hostess',
      overrides: [
        companyRepositoryProvider.overrideWithValue(companies),
        listingRepositoryProvider.overrideWithValue(listings),
      ],
    );

    companies.offline = false;
    await tapOn(tester, find.text('Tekrar dene'));
    expect(find.text('Yıldız Turizm Taşımacılık'), findsWidgets);

    // İlan listesinin kendi hatası da yeniden denenir.
    listings.offline = false;
    await tapOn(tester, find.text('Tekrar dene'));
    expect(find.byType(ListingCard), findsWidgets);
  });

  testWidgets('yenileme başarısız olursa açık ilan ekranda kalır', (
    tester,
  ) async {
    final db = await openDatabase();
    final listings = _FlakyListings(db)..offline = false;
    await _open(
      tester,
      const ListingDetailScreen(listingId: 'l-1'),
      db,
      userId: 'u-hostess',
      overrides: [listingRepositoryProvider.overrideWithValue(listings)],
    );

    listings.offline = true;
    await _reload(tester);
    expect(find.text(db.listings['l-1']!.title), findsOneWidget);
    expect(find.text(_offline.message), findsNothing);
  });

  testWidgets('arama yenilenemezse sonuçlar kalır, filtre değişince hata', (
    tester,
  ) async {
    final db = await openDatabase();
    final search = _FlakySearch(db);
    await _open(
      tester,
      const SearchScreen(),
      db,
      userId: 'u-hostess',
      overrides: [searchRepositoryProvider.overrideWithValue(search)],
    );

    search.offline = true;
    await _reload(tester);
    expect(find.byType(ListingCard), findsWidgets);
    expect(find.text(_offline.message), findsNothing);

    // Eski sonuçlar yeni aramaya ait değil.
    await tester.enterText(find.byType(TextField), 'minibüs');
    await tester.pump(searchDebounce);
    await tester.pumpAndSettle();
    expect(find.byType(ListingCard), findsNothing);
    expect(find.text(_offline.message), findsOneWidget);
  });

  testWidgets('hesap değişince önceki hesabın ilanları gösterilmez', (
    tester,
  ) async {
    final db = await openDatabase();
    final listings = _FlakyListings(db)..offline = false;
    await _open(
      tester,
      const MyListingsScreen(),
      db,
      userId: 'u-hostess',
      overrides: [listingRepositoryProvider.overrideWithValue(listings)],
    );
    expect(find.byType(ListingCard), findsWidgets);

    listings.offline = true;
    await _container(tester)
        .read(sessionProvider.notifier)
        .login('5000000002', AppConfig.mockOtp);
    await tester.pumpAndSettle();
    expect(find.byType(ListingCard), findsNothing);
    expect(find.text(_offline.message), findsOneWidget);
  });

  testWidgets('İlanlarım aşağı çekilince yenilenir, hatada liste kalır', (
    tester,
  ) async {
    final db = await openDatabase();
    final own = [...db.listings.values.where((l) => l.ownerId == 'u-hostess')];
    for (final listing in own) {
      db.listings.remove(listing.id);
    }
    final listings = _FlakyListings(db)..offline = false;
    await _open(
      tester,
      const MyListingsScreen(),
      db,
      userId: 'u-hostess',
      overrides: [listingRepositoryProvider.overrideWithValue(listings)],
    );
    expect(find.byType(ListingCard), findsNothing);

    // İlan başka bir cihazdan eklenmiş gibi.
    for (final listing in own) {
      db.listings[listing.id] = listing;
    }
    // Boş durumun kaydırma alanı (üstteki durum çipleri de yatay bir
    // SingleChildScrollView'dur; yalnızca boş durumu hedefle).
    await _pull(
      tester,
      find.ancestor(
        of: find.text('Bu bölümde ilanınız yok'),
        matching: find.byType(SingleChildScrollView),
      ),
    );
    expect(find.byType(ListingCard), findsWidgets);

    listings.offline = true;
    await _pull(tester, find.byType(ListingCard).first);
    expect(find.byType(ListingCard), findsWidgets);
    expect(find.text(_offline.message), findsOneWidget);
  });

  testWidgets('favorilerde yayında olmayan ilanlar belirtilir', (tester) async {
    final db = await openDatabase();
    // l-8'in süresi örnek veride dolmuştur.
    db.favorites['u-driver'] = {'l-1', 'l-2', 'l-8'};
    db.listings['l-2'] = db.listings['l-2']!.copyWith(
      status: ListingStatus.unpublished,
    );
    await _open(tester, const FavoritesScreen(), db, userId: 'u-driver');

    expect(find.byType(ListingCard), findsNWidgets(3));
    expect(find.text('Süresi doldu'), findsOneWidget);
    expect(find.text('Yayından kaldırıldı'), findsOneWidget);
    expect(find.text('Yayında'), findsNothing);
  });

  testWidgets('silme başarısızsa detay ekranı kapanmaz', (tester) async {
    final db = await openDatabase();
    final id = db.listings.values
        .firstWhere((l) => l.ownerId == 'u-hostess')
        .id;
    await _open(
      tester,
      ListingDetailScreen(listingId: id),
      db,
      userId: 'u-hostess',
    );

    Future<void> delete() async {
      await tapOn(tester, find.byTooltip('Diğer işlemler'));
      await tapOn(tester, find.text('İlanı sil'));
      await tapOn(tester, find.widgetWithText(TextButton, 'Sil'));
    }

    // Sunucu isteği reddeder.
    db.sessionUserId = null;
    await delete();
    expect(find.byType(ListingDetailScreen), findsOneWidget);
    expect(find.text('Bu işlem için giriş yapmalısınız.'), findsOneWidget);

    db.sessionUserId = 'u-hostess';
    await delete();
    expect(find.text('alt sayfa'), findsOneWidget);
  });

  testWidgets('uzatılan ilanda kalan gün eksik görünmez', (tester) async {
    // Gerçek saat gibi her okumada ilerler.
    var now = testNow;
    DateTime tick() => now = now.add(const Duration(seconds: 1));
    final db = await MockDatabase.open(store: MemoryStore(), clock: tick);
    await _open(
      tester,
      const MyListingsScreen(),
      db,
      userId: 'u-hostess',
      clock: tick,
    );

    await tapOn(tester, find.text('Süreyi uzat'));
    expect(find.text('Yayında · 14 gün kaldı'), findsOneWidget);
  });

  for (final (expiresAt, status) in [
    (DateTime(2026, 12, 12, 8), 'Yayında · 1 gün kaldı'),
    (DateTime(2026, 12, 11, 18), 'Yayında · bugün sona eriyor'),
  ]) {
    testWidgets('kalan süre takvim günüyle yazılır: $status', (tester) async {
      final db = await openDatabase();
      final listing = db.listings.values.firstWhere(
        (l) => l.ownerId == 'u-hostess',
      );
      db.listings[listing.id] = listing.copyWith(expiresAt: expiresAt);
      await _open(tester, const MyListingsScreen(), db, userId: 'u-hostess');

      expect(find.text(status), findsOneWidget);
    });
  }

  testWidgets('okundu işaretlenemese de bildirim açılır, hata gösterilir', (
    tester,
  ) async {
    await _open(
      tester,
      const NotificationsScreen(),
      await openDatabase(),
      userId: 'u-hostess',
      overrides: [
        notificationRepositoryProvider.overrideWithValue(
          _OfflineNotifications(),
        ),
      ],
    );

    await tapOn(tester, find.byTooltip('Tümünü okundu say'));
    expect(find.text(_offline.message), findsOneWidget);

    await tapOn(tester, find.text('Yeni bildirim'));
    expect(find.text('ilan l-1'), findsOneWidget);
    expect(find.text(_offline.message), findsOneWidget);
  });

  testWidgets('okunmamış bildirim ekran okuyucuya söylenir', (tester) async {
    final semantics = tester.ensureSemantics();
    await _open(
      tester,
      const NotificationsScreen(),
      await openDatabase(),
      userId: 'u-hostess',
      overrides: [
        notificationRepositoryProvider.overrideWithValue(
          _OfflineNotifications(),
        ),
      ],
    );
    String label(String title) =>
        tester.getSemantics(find.text(title)).getSemanticsData().label;

    expect(label('Yeni bildirim'), contains('Okunmadı'));
    expect(label('Eski bildirim'), isNot(contains('Okunmadı')));
    semantics.dispose();
  });
}
