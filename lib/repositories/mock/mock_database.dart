import 'dart:convert';

import '../../core/errors/app_exception.dart';
import '../../models/models.dart';
import '../../services/key_value_store.dart';
import 'mock_seed.dart';

/// Mock repository'lerin paylaştığı "sunucu". Veriler cihazda saklanır, böylece
/// uygulama yeniden açıldığında ilanlar ve oturum korunur.
class MockDatabase {
  MockDatabase._(this.store, this.clock, this.latency);

  static const _storageKey = 'mock_database_v1';

  final KeyValueStore store;
  final DateTime Function() clock;
  final Duration latency;

  final accounts = <String, Account>{};
  final listings = <String, Listing>{};
  final favorites = <String, Set<String>>{};
  final notifications = <String, List<AppNotification>>{};
  final readNotificationIds = <String>{};
  final reports = <Map<String, dynamic>>[];

  /// Yöneticinin engellediği hesapların kimlikleri.
  final blockedAccounts = <String>{};

  /// Kullanıcı engelleri: engelleyen -> (engellenen -> engelleme zamanı).
  final userBlocks = <String, Map<String, DateTime>>{};

  /// Arama alarmları: kullanıcı -> kayıtlı aramaları (en son eklenen önce).
  final savedSearches = <String, List<SavedSearch>>{};

  /// Alarmları işlenmiş ilanlar: bir ilan yalnızca bir kez duyurulur.
  final announcedListings = <String>{};
  String? sessionUserId;
  int _sequence = 0;

  static Future<MockDatabase> open({
    required KeyValueStore store,
    required DateTime Function() clock,
    Duration latency = Duration.zero,
  }) async {
    final database = MockDatabase._(store, clock, latency);
    final saved = await store.read(_storageKey);
    if (saved != null) {
      try {
        final data = jsonDecode(saved) as Map<String, dynamic>;
        database._load(data);
        // Onay özelliğinden önce kaydedilmiş veriye demo yönetici hesapları
        // eklenir; mevcut veriler korunur.
        if (!database.accounts.containsKey(demoAdminId)) {
          seedModerationDemo(database);
          await database.save();
        }
        // Alarm özelliğinden önce kaydedilmiş veri (sunucudaki göç gibi).
        if (!data.containsKey('announced')) database._markPublished();
        return database;
      } catch (_) {
        // Eski/bozuk veri: örnek verilerle yeniden başla.
        database._clear();
      }
    }
    seedDatabase(database);
    database._markPublished();
    await database.save();
    return database;
  }

  /// Zaten onaylı ilanlar duyurulmuş sayılır: düzenlenip yeniden onaylanınca
  /// "yeni ilan" bildirimi üretmesinler. Yalnızca veri ilk kurulurken çağrılır;
  /// sonradan onaylananları [announce] kaydeder.
  void _markPublished() => announcedListings.addAll([
    for (final listing in listings.values)
      if (listing.moderation == ModerationStatus.approved) listing.id,
  ]);

  /// Yayına giren ilanı, süzgeci uyan kullanıcılara bildirir (sunucudaki
  /// SavedSearchAlerts ile aynı kurallar). İlanı yayınlayan her yol çağırır.
  void announce(Listing listing) {
    final now = clock();
    if (listing.stateAt(now) != ListingState.active ||
        blockedAccounts.contains(listing.ownerId) ||
        !announcedListings.add(listing.id)) {
      return;
    }
    for (final MapEntry(key: userId, value: searches)
        in savedSearches.entries) {
      if (userId == listing.ownerId ||
          blockedAccounts.contains(userId) ||
          (userBlocks[userId]?.containsKey(listing.ownerId) ?? false) ||
          !searches.any((s) => s.filter.matches(listing, now))) {
        continue;
      }
      // Okunmamış eşleşme bildirimi varsa yenisi eklenmez, o güncellenir.
      final items = notifications[userId] ??= [];
      // Demo verideki örnek bildirim alarm bildirimi sayılmaz (kimliği farklı).
      final index = items.indexWhere(
        (n) =>
            n.id.startsWith('alarm-') &&
            !n.isRead &&
            !readNotificationIds.contains(n.id),
      );
      final previous = index < 0 ? null : items.removeAt(index);
      notify(
        userId,
        AppNotification(
          id: previous?.id ?? nextId('alarm'),
          type: NotificationType.savedSearchMatch,
          title: previous == null
              ? 'Aramanıza uygun yeni ilan'
              : 'Aramanıza uygun yeni ilanlar',
          body: previous == null
              ? '“${listing.title}” ilanı yayında.'
              : 'Birden fazla yeni ilan aramanıza uyuyor. '
                    'Sonuncusu: “${listing.title}”',
          listingId: listing.id,
          createdAt: now,
        ),
      );
    }
  }

  /// Ağ gecikmesini taklit eder.
  Future<T> run<T>(T Function() action) async {
    if (latency > Duration.zero) await Future<void>.delayed(latency);
    return action();
  }

  /// Değişiklik yapan istekler.
  Future<T> write<T>(T Function() action) async {
    final result = await run(action);
    await save();
    return result;
  }

  String nextId(String prefix) =>
      '$prefix-${clock().microsecondsSinceEpoch}-${_sequence++}';

  Account get currentAccount {
    final account = accounts[sessionUserId];
    if (account == null) {
      throw const AppException(
        'Bu işlem için giriş yapmalısınız.',
        code: 'unauthorized',
      );
    }
    return account;
  }

  /// Oturumdaki hesap; giriş yapılmamışsa null (herkese açık sorgular için).
  Account? get viewer => accounts[sessionUserId];

  /// Herkese açık listelerde görünür mü: sahibi yönetici tarafından
  /// engellenmemiş ve bakan kullanıcının engellediği biri değil.
  bool listedFor(Listing listing) =>
      !blockedAccounts.contains(listing.ownerId) &&
      !(userBlocks[sessionUserId]?.containsKey(listing.ownerId) ?? false);

  Account? accountByPhone(String phone) {
    for (final account in accounts.values) {
      if (account.user.phone == phone) return account;
    }
    return null;
  }

  void notify(String userId, AppNotification notification) =>
      (notifications[userId] ??= []).insert(0, notification);

  Future<void> save() => store.write(
    _storageKey,
    jsonEncode({
      'accounts': [for (final a in accounts.values) a.toJson()],
      'listings': [for (final l in listings.values) l.toJson()],
      'favorites': favorites.map((k, v) => MapEntry(k, v.toList())),
      'notifications': notifications.map(
        (k, v) => MapEntry(k, [for (final n in v) n.toJson()]),
      ),
      'read': readNotificationIds.toList(),
      'reports': reports,
      'blockedAccounts': blockedAccounts.toList(),
      'userBlocks': userBlocks.map(
        (k, v) =>
            MapEntry(k, v.map((id, at) => MapEntry(id, at.toIso8601String()))),
      ),
      'savedSearches': savedSearches.map(
        (k, v) => MapEntry(k, [for (final s in v) s.toJson()]),
      ),
      'announced': announcedListings.toList(),
      'session': sessionUserId,
    }),
  );

  void _load(Map<String, dynamic> json) {
    for (final item in json['accounts'] as List) {
      final account = Account.fromJson(item as Map<String, dynamic>);
      accounts[account.user.id] = account;
    }
    for (final item in json['listings'] as List) {
      final listing = Listing.fromJson(item as Map<String, dynamic>);
      listings[listing.id] = listing;
    }
    (json['favorites'] as Map<String, dynamic>).forEach((userId, ids) {
      favorites[userId] = {...(ids as List).cast<String>()};
    });
    (json['notifications'] as Map<String, dynamic>).forEach((userId, items) {
      notifications[userId] = [
        for (final item in items as List)
          AppNotification.fromJson(item as Map<String, dynamic>),
      ];
    });
    readNotificationIds.addAll((json['read'] as List).cast<String>());
    reports.addAll((json['reports'] as List).cast<Map<String, dynamic>>());
    // Engel özelliğinden önce kaydedilmiş veride bu alanlar yoktur.
    blockedAccounts.addAll(
      (json['blockedAccounts'] as List? ?? const []).cast<String>(),
    );
    (json['userBlocks'] as Map<String, dynamic>? ?? const {}).forEach((
      userId,
      blocks,
    ) {
      userBlocks[userId] = (blocks as Map<String, dynamic>).map(
        (id, at) => MapEntry(id, DateTime.parse(at as String)),
      );
    });
    (json['savedSearches'] as Map<String, dynamic>? ?? const {}).forEach((
      userId,
      items,
    ) {
      savedSearches[userId] = [
        for (final item in items as List)
          SavedSearch.fromJson(item as Map<String, dynamic>),
      ];
    });
    announcedListings.addAll(
      (json['announced'] as List? ?? const []).cast<String>(),
    );
    sessionUserId = json['session'] as String?;
  }

  void _clear() {
    accounts.clear();
    listings.clear();
    favorites.clear();
    notifications.clear();
    readNotificationIds.clear();
    reports.clear();
    blockedAccounts.clear();
    userBlocks.clear();
    savedSearches.clear();
    announcedListings.clear();
    sessionUserId = null;
  }
}
