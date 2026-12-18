import '../../core/config/app_config.dart';
import '../../core/errors/app_exception.dart';
import '../../core/utils/turkish.dart';
import '../../core/utils/validators.dart';
import '../../models/models.dart';
import '../moderation_repository.dart';
import 'mock_database.dart';
import 'mock_listing_repositories.dart';

const _forbidden = AppException(
  'Bu işlem için yetkiniz yok.',
  code: 'forbidden',
);

/// Arama sonucu üst sınırı.
const _searchLimit = 20;

/// Şikâyet listesinde ilan başına taşınan en yeni şikâyet sayısı.
const _reportsPerListing = 20;

/// Sunucu kurallarını taklit eder: yetki kontrolü arayüzden bağımsız burada
/// yapılır.
class MockModerationRepository implements ModerationRepository {
  MockModerationRepository(this.db);

  final MockDatabase db;

  Account _moderator() {
    final account = db.currentAccount;
    if (!account.canModerate) throw _forbidden;
    return account;
  }

  Account _admin() {
    final account = db.currentAccount;
    if (!account.isAdmin) throw _forbidden;
    return account;
  }

  /// Yetkilinin değerlendirebileceği ilanlar: yayında (geri çekilmemiş) onay
  /// bekleyenler; kendi ilanları hariç.
  List<Listing> _queue(Account moderator) =>
      db.listings.values
          .where(
            (l) =>
                l.moderation == ModerationStatus.pending &&
                l.status == ListingStatus.published &&
                l.ownerId != moderator.user.id &&
                !db.blockedAccounts.contains(l.ownerId),
          )
          .toList()
        ..sort((a, b) => a.submittedAt.compareTo(b.submittedAt));

  @override
  Future<List<Listing>> pending() => db.run(() => _queue(_moderator()));

  @override
  Future<int> pendingCount() => db.run(() => _queue(_moderator()).length);

  /// Karar verilebilecek ilanı döner; değilse anlamlı hata fırlatır.
  Listing _reviewable(
    String listingId,
    Account reviewer,
    DateTime? submittedAt,
  ) {
    final listing = db.listings[listingId];
    if (listing == null) {
      throw const AppException('İlan bulunamadı.', code: 'not_found');
    }
    if (listing.ownerId == reviewer.user.id) {
      throw const AppException(
        'Kendi ilanınızı onaylayamaz ya da reddedemezsiniz.',
        code: 'forbidden',
      );
    }
    if (listing.moderation != ModerationStatus.pending) {
      throw const AppException(
        'Bu ilan zaten değerlendirildi.',
        code: 'invalid_state',
      );
    }
    _checkSeenVersion(listing, submittedAt);
    return listing;
  }

  /// Yetkilinin ekranda gördüğü sürüm eskiyse karar verilmez.
  void _checkSeenVersion(Listing listing, DateTime? submittedAt) {
    if (submittedAt != null &&
        !submittedAt.isAtSameMomentAs(listing.submittedAt)) {
      throw const AppException(
        'İlan siz incelerken güncellendi. Lütfen ilanı yeniden inceleyin.',
        code: 'conflict',
      );
    }
  }

  void _notifyOwner(
    Listing listing,
    NotificationType type,
    String title,
    String body,
  ) {
    if (!db.accounts.containsKey(listing.ownerId)) return;
    db.notify(
      listing.ownerId,
      AppNotification(
        id: db.nextId('n'),
        type: type,
        title: title,
        body: body,
        listingId: listing.id,
        createdAt: db.clock(),
      ),
    );
  }

  @override
  Future<Listing> approve(String listingId, {DateTime? submittedAt}) =>
      db.write(() {
        final reviewer = _moderator();
        final listing = _reviewable(listingId, reviewer, submittedAt);
        final approved = db.listings[listingId] = approvedAt(
          listing,
          db.clock(),
          reviewer: reviewer.user.publicName,
        );
        _notifyOwner(
          approved,
          NotificationType.listingApproved,
          'İlanınız onaylandı',
          '“${approved.title}” ilanınız yayına alındı. '
              '${AppConfig.listingLifetime.inDays} gün görünecek.',
        );
        db.announce(approved);
        return approved;
      });

  @override
  Future<Listing> reject(
    String listingId,
    String reason, {
    DateTime? submittedAt,
  }) => db.write(() {
    final reviewer = _moderator();
    final problem = validateRejectionReason(reason);
    if (problem != null) {
      throw AppException(problem, code: 'invalid_reason');
    }
    final listing = _reviewable(listingId, reviewer, submittedAt);
    final cleanReason = reason.trim();
    final rejected = _markRejected(listing, cleanReason, reviewer);
    // Onay kapatmaz; yayından kalkan içeriğin açık şikâyetleri kapanır.
    _resolveReports(listingId);
    _notifyOwner(
      rejected,
      NotificationType.listingRejected,
      'İlanınız onaylanmadı',
      '“${rejected.title}” ilanınız onaylanmadı. Sebep: $cleanReason',
    );
    return rejected;
  });

  Listing _markRejected(Listing listing, String reason, Account reviewer) =>
      db.listings[listing.id] = listing.copyWith(
        moderation: ModerationStatus.rejected,
        rejectionReason: () => reason,
        reviewedAt: () => db.clock(),
        reviewedByName: () => reviewer.user.publicName,
      );

  @override
  Future<Listing> remove(
    String listingId,
    String reason, {
    DateTime? submittedAt,
  }) => db.write(() {
    final reviewer = _moderator();
    final problem = validateRejectionReason(reason);
    if (problem != null) {
      throw AppException(problem, code: 'invalid_reason');
    }
    final listing = db.listings[listingId];
    if (listing == null) {
      throw const AppException('İlan bulunamadı.', code: 'not_found');
    }
    if (listing.ownerId == reviewer.user.id) {
      throw const AppException(
        'Kendi ilanınızı bu yolla kaldıramazsınız.',
        code: 'forbidden',
      );
    }
    if (listing.moderation != ModerationStatus.approved) {
      throw const AppException(
        'Yalnızca onaylanmış ilan yayından kaldırılabilir.',
        code: 'invalid_state',
      );
    }
    _checkSeenVersion(listing, submittedAt);
    final cleanReason = reason.trim();
    final removed = _markRejected(listing, cleanReason, reviewer);
    _resolveReports(listingId);
    _notifyOwner(
      removed,
      NotificationType.listingRejected,
      'İlanınız yayından kaldırıldı',
      '“${removed.title}” ilanınız yayından kaldırıldı. Sebep: $cleanReason',
    );
    return removed;
  });

  /// Açık şikâyetler; [until] doluysa yalnızca o zamana kadar gelenler.
  void _resolveReports(String listingId, {DateTime? until}) {
    for (final report in db.reports) {
      if (report['listingId'] != listingId || report['resolvedAt'] != null) {
        continue;
      }
      if (until != null &&
          DateTime.parse(report['createdAt'] as String).isAfter(until)) {
        continue;
      }
      report['resolvedAt'] = db.clock().toIso8601String();
    }
  }

  /// Açık şikâyeti olan yayınlanmış ilanlar, en uzun süredir bekleyen önce.
  List<ReportedListing> _reported(Account moderator) {
    final open = <String, List<ReportEntry>>{};
    for (final report in db.reports) {
      if (report['resolvedAt'] != null) continue;
      (open[report['listingId'] as String] ??= []).add(
        ReportEntry.fromJson(report),
      );
    }
    final rows = <(DateTime, ReportedListing)>[];
    for (final MapEntry(key: id, value: entries) in open.entries) {
      final listing = db.listings[id];
      if (listing == null ||
          listing.moderation != ModerationStatus.approved ||
          listing.ownerId == moderator.user.id ||
          db.blockedAccounts.contains(listing.ownerId)) {
        continue;
      }
      entries.sort((a, b) => b.createdAt.compareTo(a.createdAt));
      rows.add((
        entries.last.createdAt,
        ReportedListing(
          listing: listing,
          reportCount: entries.length,
          reports: entries.take(_reportsPerListing).toList(),
        ),
      ));
    }
    rows.sort((a, b) => a.$1.compareTo(b.$1));
    return [for (final (_, row) in rows) row];
  }

  @override
  Future<List<ReportedListing>> reports() =>
      db.run(() => _reported(_moderator()));

  @override
  Future<int> reportedCount() => db.run(() => _reported(_moderator()).length);

  @override
  Future<void> dismissReports(String listingId, {DateTime? until}) =>
      db.write(() {
        final reviewer = _moderator();
        final listing = db.listings[listingId];
        if (listing == null) {
          throw const AppException('İlan bulunamadı.', code: 'not_found');
        }
        if (listing.ownerId == reviewer.user.id) {
          throw const AppException(
            'Kendi ilanınıza gelen şikâyeti kapatamazsınız.',
            code: 'forbidden',
          );
        }
        _resolveReports(listingId, until: until);
      });

  @override
  Future<List<User>> blockedAccounts() => db.run(() {
    _admin();
    return [
      for (final id in db.blockedAccounts)
        if (db.accounts[id] case final account?) account.user,
    ]..sort((a, b) => compareTurkish(a.fullName, b.fullName));
  });

  @override
  Future<User> setBlocked(String userId, bool blocked) => db.write(() {
    _admin();
    final target = db.accounts[userId];
    if (target == null) {
      throw const AppException('Kullanıcı bulunamadı.', code: 'not_found');
    }
    if (target.isAdmin) {
      throw const AppException(
        'Yönetici hesabı engellenemez.',
        code: 'forbidden',
      );
    }
    if (!blocked) {
      db.blockedAccounts.remove(userId);
      return target.user;
    }
    if (!db.blockedAccounts.add(userId)) return target.user;
    // Engel kalkınca sessizce yetkili olmasın.
    final updated = db.accounts[userId] = target.withStaffRole(StaffRole.none);
    return updated.user;
  });

  @override
  Future<List<User>> moderators() => db.run(() {
    _admin();
    return [
      for (final account in db.accounts.values)
        if (account.canModerate) account.user,
    ]..sort((a, b) {
      // Yönetici(ler) önce, sonra ada göre.
      if (a.staffRole.isAdmin != b.staffRole.isAdmin) {
        return a.staffRole.isAdmin ? -1 : 1;
      }
      return compareTurkish(a.fullName, b.fullName);
    });
  });

  /// Sunucudaki gibi: telefon yalnızca tam (10 haneli) numara sorgusunda açık
  /// döner; ad ya da numara parçası aramasında "5** *** ** 67" olarak maskelidir.
  /// Arama sonuçlarından numaralar toplu çıkarılamasın.
  @override
  Future<List<Account>> searchUsers(String query) => db.run(() {
    _admin();
    final text = query.trim();
    if (text.isEmpty) return const <Account>[];

    bool Function(Account) matches;
    var exactPhone = false;
    if (RegExp(r'\p{L}', unicode: true).hasMatch(text)) {
      final key = searchKey(text);
      matches = (a) =>
          searchKey('${a.user.fullName} ${a.company?.name ?? ''}')
              .contains(key);
    } else {
      // Yalnızca rakam: telefon parçası. Kayıtlı numara 5XXXXXXXXX biçimindedir.
      var digits = text.replaceAll(RegExp(r'\D'), '');
      if (digits.startsWith('90') && digits.length > 10) {
        digits = digits.substring(2);
      }
      if (digits.startsWith('0')) digits = digits.substring(1);
      if (digits.isEmpty) return const <Account>[];
      exactPhone = digits.length == 10;
      matches = (a) => a.user.phone.contains(digits);
    }
    final found =
        (db.accounts.values
                .where(
                  (a) => !db.blockedAccounts.contains(a.user.id) && matches(a),
                )
                .toList()
              ..sort(
                (a, b) => compareTurkish(a.user.fullName, b.user.fullName),
              ))
            .take(_searchLimit);
    return [
      for (final account in found)
        exactPhone
            ? account
            : account.withPhone(_displayPhone(account.user.phone)),
    ];
  });

  /// "5** *** ** 67": ilk hane ve son iki hane görünür (sunucudaki
  /// `PhoneMask.Display`). 10 rakam değilse hiçbir hane gösterilmez.
  static String _displayPhone(String phone) =>
      RegExp(r'^\d{10}$').hasMatch(phone)
      ? '${phone[0]}** *** ** ${phone.substring(8)}'
      : '*** *** ** **';

  @override
  Future<User> setModerator(String userId, bool enabled) => db.write(() {
    _admin();
    final target = db.accounts[userId];
    if (target == null) {
      throw const AppException('Kullanıcı bulunamadı.', code: 'not_found');
    }
    if (target.isAdmin) {
      throw const AppException(
        'Yönetici hesabında yetki değişikliği yapılamaz.',
        code: 'forbidden',
      );
    }
    final role = enabled ? StaffRole.moderator : StaffRole.none;
    if (target.staffRole == role) return target.user;
    if (enabled && db.blockedAccounts.contains(userId)) {
      throw const AppException(
        'Engellenmiş bir hesaba yetki verilemez.',
        code: 'invalid_state',
      );
    }

    final updated = db.accounts[userId] = target.withStaffRole(role);
    db.notify(
      userId,
      AppNotification(
        id: db.nextId('n'),
        type: NotificationType.staffRoleChanged,
        title: enabled
            ? 'Moderatör yetkisi verildi'
            : 'Moderatör yetkiniz kaldırıldı',
        body: enabled
            ? 'Artık bekleyen ilanları onaylayabilir ya da reddedebilirsiniz. '
                  'Hesabım ekranında Yönetim bölümü açıldı.'
            : 'Hesabınızdaki moderatör yetkisi bir yönetici tarafından '
                  'kaldırıldı.',
        createdAt: db.clock(),
      ),
    );
    return updated.user;
  });
}
