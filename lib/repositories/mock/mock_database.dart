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
        database._load(jsonDecode(saved) as Map<String, dynamic>);
        // Onay özelliğinden önce kaydedilmiş veriye demo yönetici hesapları
        // eklenir; mevcut veriler korunur.
        if (!database.accounts.containsKey(demoAdminId)) {
          seedModerationDemo(database);
          await database.save();
        }
        return database;
      } catch (_) {
        // Eski/bozuk veri: örnek verilerle yeniden başla.
        database._clear();
      }
    }
    seedDatabase(database);
    await database.save();
    return database;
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
    sessionUserId = null;
  }
}
