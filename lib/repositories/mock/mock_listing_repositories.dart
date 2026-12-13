import 'dart:convert';

import '../../core/config/app_config.dart';
import '../../core/errors/app_exception.dart';
import '../../models/models.dart';
import '../favorites_repository.dart';
import '../listing_repository.dart';
import '../notification_repository.dart';
import '../search_repository.dart';
import 'mock_database.dart';

List<Listing> _activeNewestFirst(MockDatabase db) {
  final now = db.clock();
  return db.listings.values
      .where((l) => l.stateAt(now) == ListingState.active && db.listedFor(l))
      .toList()
    ..sort((a, b) => b.publishedAt.compareTo(a.publishedAt));
}

List<Listing> _take(Iterable<Listing> items, int? limit) =>
    limit == null ? items.toList() : items.take(limit).toList();

/// İlanı onaylı hale getirir ve 14 günlük süreyi [now]'dan başlatır.
/// [reviewer] boşsa (yönetici ilanı) karar bilgisi yazılmaz.
Listing approvedAt(Listing listing, DateTime now, {String? reviewer}) =>
    listing.copyWith(
      moderation: ModerationStatus.approved,
      publishedAt: now,
      expiresAt: now.add(AppConfig.listingLifetime),
      rejectionReason: () => null,
      reviewedAt: () => reviewer == null ? null : now,
      reviewedByName: () => reviewer,
    );

bool _sameContent(ListingInput a, ListingInput b) =>
    jsonEncode(a.toJson()) == jsonEncode(b.toJson());

class MockListingRepository implements ListingRepository {
  MockListingRepository(this.db);

  final MockDatabase db;

  @override
  Future<Listing?> getById(String id) => db.run(() {
    final listing = db.listings[id];
    if (listing == null ||
        (listing.moderation == ModerationStatus.approved &&
            !db.blockedAccounts.contains(listing.ownerId))) {
      return listing;
    }
    // Onaylanmamış ilanı ve engellenen hesabın ilanını yalnızca sahibi ve
    // yetkililer görür.
    final viewer = db.viewer;
    final allowed =
        viewer != null &&
        (viewer.user.id == listing.ownerId || viewer.canModerate);
    return allowed ? listing : null;
  });

  @override
  Future<List<Listing>> latest({int? limit}) =>
      db.run(() => _take(_activeNewestFirst(db), limit));

  @override
  Future<List<Listing>> byProvince(String province, {int? limit}) => db.run(
    () => _take(
      _activeNewestFirst(db).where(
        (l) =>
            l.area.province == province || l.destination?.province == province,
      ),
      limit,
    ),
  );

  @override
  Future<List<Listing>> featured({int? limit}) => db.run(
    () => _take(_activeNewestFirst(db).where((l) => l.isFeatured), limit),
  );

  @override
  Future<List<Listing>> byCompany(String companyId) => db.run(
    () =>
        _activeNewestFirst(db).where((l) => l.companyId == companyId).toList(),
  );

  @override
  Future<List<Listing>> mine() => db.run(() {
    final userId = db.currentAccount.user.id;
    return db.listings.values.where((l) => l.ownerId == userId).toList()
      ..sort((a, b) => b.publishedAt.compareTo(a.publishedAt));
  });

  Listing _owned(String id) {
    final listing = db.listings[id];
    if (listing == null) {
      throw const AppException('İlan bulunamadı.', code: 'not_found');
    }
    if (listing.ownerId != db.currentAccount.user.id) {
      throw const AppException(
        'Bu ilan üzerinde yetkiniz yok.',
        code: 'forbidden',
      );
    }
    return listing;
  }

  void _checkAllowed(Account account, ListingType type) {
    if (!ListingType.allowedFor(account.user.role).contains(type)) {
      throw const AppException(
        'Hesap türünüz bu ilanı yayınlayamaz.',
        code: 'forbidden',
      );
    }
  }

  @override
  Future<Listing> create(ListingInput input) => db.write(() {
    final account = db.currentAccount;
    _checkAllowed(account, input.type);
    final now = db.clock();
    // Onay beklerken süre işlemez: tarihler onay anında yeniden yazılır.
    final submitted = Listing(
      id: db.nextId('l'),
      ownerId: account.user.id,
      ownerName: account.company?.name ?? account.user.publicName,
      ownerImageUrl: account.imageUrl,
      companyId: account.company?.id,
      content: input,
      createdAt: now,
      publishedAt: now,
      expiresAt: now.add(AppConfig.listingLifetime),
      moderation: ModerationStatus.pending,
    );
    // Yöneticinin ilanı doğrudan yayınlanır.
    final listing = account.isAdmin ? approvedAt(submitted, now) : submitted;
    db.listings[listing.id] = listing;
    db.announce(listing);
    return listing;
  });

  @override
  Future<Listing> update(String id, ListingInput input) => db.write(() {
    final listing = _owned(id);
    if (listing.type != input.type) {
      throw const AppException('İlan türü değiştirilemez.');
    }
    final now = db.clock();
    if (db.currentAccount.isAdmin) {
      final edited = listing.copyWith(content: input);
      final result = db.listings[id] =
          listing.moderation == ModerationStatus.approved
          ? edited
          : approvedAt(edited, now);
      db.announce(result);
      return result;
    }
    // İçerik değişmediyse onay durumu korunur; reddedilmiş ilan ise değişmese
    // de yeniden gönderilebilir.
    if (listing.moderation != ModerationStatus.rejected &&
        _sameContent(listing.content, input)) {
      return listing;
    }
    // Düzenleme (ya da yeniden gönderme) ilanı yeniden onaya yollar.
    return db.listings[id] = listing.copyWith(
      content: input,
      status: ListingStatus.published,
      moderation: ModerationStatus.pending,
      rejectionReason: () => null,
      reviewedAt: () => null,
      reviewedByName: () => null,
      submittedAt: now,
    );
  });

  @override
  Future<void> delete(String id) => db.write(() {
    _owned(id);
    db.listings.remove(id);
    for (final ids in db.favorites.values) {
      ids.remove(id);
    }
  });

  @override
  Future<Listing> unpublish(String id) => db.write(
    () =>
        db.listings[id] = _owned(id)
            .copyWith(status: ListingStatus.unpublished),
  );

  @override
  Future<Listing> renew(String id) => db.write(() {
    final listing = _owned(id);
    switch (listing.moderation) {
      case ModerationStatus.pending:
        throw const AppException(
          'İlan onay beklerken süresi uzatılamaz.',
          code: 'invalid_state',
        );
      case ModerationStatus.rejected:
        throw const AppException(
          'Onaylanmayan ilanın süresi uzatılamaz. '
          'İlanı düzenleyip yeniden gönderin.',
          code: 'invalid_state',
        );
      case ModerationStatus.approved:
        break;
    }
    final now = db.clock();
    // Süre bitmeden yenilemede sıralama değişmez; yeniden yayınlamada
    // ilan listenin başına döner.
    final republished = listing.stateAt(now) != ListingState.active;
    final renewed = db.listings[id] = listing.copyWith(
      status: ListingStatus.published,
      publishedAt: republished ? now : null,
      expiresAt: now.add(AppConfig.listingLifetime),
    );
    db.announce(renewed);
    return renewed;
  });

  @override
  Future<ContactInfo> revealContact(String id) => db.write(() {
    final viewer = db.currentAccount;
    final listing = db.listings[id];
    if (listing == null ||
        listing.stateAt(db.clock()) != ListingState.active ||
        db.blockedAccounts.contains(listing.ownerId)) {
      throw const AppException('İlan yayında değil.', code: 'not_found');
    }
    final preference = listing.content.contact;
    final owner = db.accounts[listing.ownerId];
    if (!preference.sharesPhone || owner == null) {
      throw const AppException(
        'İlan sahibi telefon numarasını paylaşmıyor.',
        code: 'phone_hidden',
      );
    }
    if (owner.user.id != viewer.user.id) {
      final notificationId = 'contact-$id-${viewer.user.id}';
      final existing = db.notifications[owner.user.id] ?? const [];
      if (existing.every((n) => n.id != notificationId)) {
        db.notify(
          owner.user.id,
          AppNotification(
            id: notificationId,
            type: NotificationType.contactReceived,
            title: 'İlanınızla ilgilenen var',
            body: '"${listing.title}" ilanının iletişim bilgisi görüntülendi.',
            listingId: id,
            createdAt: db.clock(),
          ),
        );
      }
    }
    return ContactInfo(
      phone: owner.user.phone,
      allowCall: preference.allowCall,
      allowWhatsApp: preference.allowWhatsApp,
    );
  });

  @override
  Future<void> report(String id, ReportReason reason, String note) =>
      db.write(() {
        final userId = db.currentAccount.user.id;
        final listing = db.listings[id];
        if (listing == null ||
            listing.moderation != ModerationStatus.approved ||
            db.blockedAccounts.contains(listing.ownerId)) {
          throw const AppException('İlan bulunamadı.', code: 'not_found');
        }
        if (listing.ownerId == userId) {
          throw const AppException(
            'Kendi ilanınızı şikâyet edemezsiniz.',
            code: 'forbidden',
          );
        }
        // Bir kullanıcı bir ilanı bir kez şikâyet eder; tekrarı sessizce geçer.
        if (db.reports.any(
          (r) => r['listingId'] == id && r['userId'] == userId,
        )) {
          return;
        }
        db.reports.add({
          'listingId': id,
          'userId': userId,
          'reason': reason.name,
          'note': note.trim(),
          'createdAt': db.clock().toIso8601String(),
        });
      });
}

class MockSearchRepository implements SearchRepository {
  MockSearchRepository(this.db);

  final MockDatabase db;

  @override
  Future<List<Listing>> search(SearchFilter filter) => db.run(() {
    final now = db.clock();
    return _activeNewestFirst(db).where((l) => filter.matches(l, now)).toList();
  });
}

class MockFavoritesRepository implements FavoritesRepository {
  MockFavoritesRepository(this.db);

  final MockDatabase db;

  Set<String> get _ids => db.favorites[db.currentAccount.user.id] ??= {};

  @override
  Future<Set<String>> favoriteIds() => db.run(
    () => {
      for (final id in _ids)
        if (db.listings[id] case final listing? when db.listedFor(listing)) id,
    },
  );

  /// Süresi dolan ve yayından kaldırılan ilanlar durum etiketiyle gelir;
  /// onaylanmamış ilan hiç gelmez.
  @override
  Future<List<Listing>> favorites() => db.run(
    () => [
      for (final id in _ids)
        ?switch (db.listings[id]) {
          final listing?
              when listing.moderation == ModerationStatus.approved &&
                  db.listedFor(listing) =>
            listing,
          _ => null,
        },
    ],
  );

  @override
  Future<void> setFavorite(String listingId, {required bool isFavorite}) =>
      db.write(() {
        isFavorite ? _ids.add(listingId) : _ids.remove(listingId);
      });
}

class MockNotificationRepository implements NotificationRepository {
  MockNotificationRepository(this.db);

  final MockDatabase db;

  /// Saklanan bildirimler + süresi dolmak üzere olan ilanlar için üretilenler.
  List<AppNotification> _all() {
    final userId = db.currentAccount.user.id;
    final now = db.clock();
    final expiring = [
      for (final listing in db.listings.values)
        if (listing.ownerId == userId &&
            listing.stateAt(now) == ListingState.active &&
            listing.expiresAt.difference(now) <= const Duration(days: 2))
          AppNotification(
            id: 'expiring-${listing.id}-${listing.expiresAt.toIso8601String()}',
            type: NotificationType.expiringSoon,
            title: 'İlanınızın süresi dolmak üzere',
            body: listing.title,
            listingId: listing.id,
            createdAt: listing.expiresAt.subtract(const Duration(days: 2)),
          ),
    ];
    return [
      for (final n in [...expiring, ...?db.notifications[userId]])
        db.readNotificationIds.contains(n.id) ? n.markRead() : n,
    ]..sort((a, b) => b.createdAt.compareTo(a.createdAt));
  }

  @override
  Future<List<AppNotification>> list() => db.run(_all);

  @override
  Future<void> markRead(String id) =>
      db.write(() => db.readNotificationIds.add(id));

  @override
  Future<void> markAllRead() => db.write(
    () => db.readNotificationIds.addAll([for (final n in _all()) n.id]),
  );
}
