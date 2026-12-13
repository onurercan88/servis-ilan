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
                l.ownerId != moderator.user.id,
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
    if (submittedAt != null &&
        !submittedAt.isAtSameMomentAs(listing.submittedAt)) {
      throw const AppException(
        'İlan siz incelerken güncellendi. Lütfen ilanı yeniden inceleyin.',
        code: 'conflict',
      );
    }
    return listing;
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
    final rejected = db.listings[listingId] = listing.copyWith(
      moderation: ModerationStatus.rejected,
      rejectionReason: () => cleanReason,
      reviewedAt: () => db.clock(),
      reviewedByName: () => reviewer.user.publicName,
    );
    _notifyOwner(
      rejected,
      NotificationType.listingRejected,
      'İlanınız onaylanmadı',
      '“${rejected.title}” ilanınız onaylanmadı. Sebep: $cleanReason',
    );
    return rejected;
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

  @override
  Future<List<Account>> searchUsers(String query) => db.run(() {
    _admin();
    final text = query.trim();
    if (text.isEmpty) return const <Account>[];

    bool Function(Account) matches;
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
      matches = (a) => a.user.phone.contains(digits);
    }
    return (db.accounts.values.where(matches).toList()
          ..sort((a, b) => compareTurkish(a.user.fullName, b.user.fullName)))
        .take(_searchLimit)
        .toList();
  });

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
