import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../core/errors/app_exception.dart';
import '../models/models.dart';
import 'listing_providers.dart';
import 'repository_providers.dart';
import 'session_provider.dart';

String? _userId(Ref ref) =>
    ref.watch(sessionProvider.select((s) => s.account?.user.id));

/// Sunucu yetkiyi reddettiyse (`forbidden`) oturumdaki yetki eskimiştir:
/// başka cihazdan alınmış olabilir. Hesap yenilenir; yetki gerçekten
/// kalkmışsa Yönetim bölümü ve yönetim yolları kapanır.
Future<T> _checked<T>(Ref ref, Future<T> Function() request) async {
  try {
    return await request();
  } on AppException catch (error) {
    if (error.code == 'forbidden' && ref.mounted) {
      unawaited(ref.read(sessionProvider.notifier).refreshAccount());
    }
    rethrow;
  }
}

/// Onay bekleyen ilan sayısı (rozet). Yetkisiz hesapta sunucuya sorulmaz: 0.
final pendingCountProvider = FutureProvider.autoDispose<int>((ref) async {
  keepInMock(ref);
  ref.watch(dataRevisionProvider);
  _userId(ref);
  if (!ref.watch(canModerateProvider)) return 0;
  final repository = ref.watch(moderationRepositoryProvider);
  return _checked(ref, repository.pendingCount);
});

/// Onay bekleyen ilanlar, en eskiden yeniye.
final pendingListingsProvider = FutureProvider.autoDispose<List<Listing>>((
  ref,
) async {
  keepInMock(ref);
  ref.watch(dataRevisionProvider);
  _userId(ref);
  if (!ref.watch(canModerateProvider)) return const [];
  final repository = ref.watch(moderationRepositoryProvider);
  return _checked(ref, repository.pending);
});

/// Açık şikâyeti olan ilan sayısı (rozet). Yetkisiz hesapta sunucuya
/// sorulmaz: 0.
final reportedCountProvider = FutureProvider.autoDispose<int>((ref) async {
  keepInMock(ref);
  ref.watch(dataRevisionProvider);
  ref.watch(reportRevisionProvider);
  _userId(ref);
  if (!ref.watch(canModerateProvider)) return 0;
  final repository = ref.watch(moderationRepositoryProvider);
  return _checked(ref, repository.reportedCount);
});

/// Açık şikâyeti olan ilanlar, en uzun süredir bekleyen önce.
final reportedListingsProvider =
    FutureProvider.autoDispose<List<ReportedListing>>((ref) async {
      keepInMock(ref);
      ref.watch(dataRevisionProvider);
      ref.watch(reportRevisionProvider);
      _userId(ref);
      if (!ref.watch(canModerateProvider)) return const [];
      final repository = ref.watch(moderationRepositoryProvider);
      return _checked(ref, repository.reports);
    });

/// Engellenen hesaplar; yalnızca yönetici için.
final blockedAccountsProvider = FutureProvider.autoDispose<List<User>>((
  ref,
) async {
  keepInMock(ref);
  ref.watch(dataRevisionProvider);
  _userId(ref);
  if (!ref.watch(isAdminProvider)) return const [];
  final repository = ref.watch(moderationRepositoryProvider);
  return _checked(ref, repository.blockedAccounts);
});

/// Yetkili hesaplar (yönetici + moderatörler); yalnızca yönetici için.
final moderatorsProvider = FutureProvider.autoDispose<List<User>>((ref) async {
  keepInMock(ref);
  ref.watch(dataRevisionProvider);
  _userId(ref);
  if (!ref.watch(isAdminProvider)) return const [];
  final repository = ref.watch(moderationRepositoryProvider);
  return _checked(ref, repository.moderators);
});

/// Moderatör eklemek için kullanıcı arama (telefon ya da ad); yalnızca
/// yönetici için. Boş sorguda sunucuya sorulmaz.
final userSearchProvider = FutureProvider.autoDispose
    .family<List<Account>, String>((ref, query) async {
      ref.watch(dataRevisionProvider);
      _userId(ref);
      if (!ref.watch(isAdminProvider) || query.trim().isEmpty) {
        return const [];
      }
      final repository = ref.watch(moderationRepositoryProvider);
      return _checked(ref, () => repository.searchUsers(query));
    });

/// Onay, şikâyet ve yönetici işlemleri. Başarılı işlemden sonra ilan listeleri,
/// rozetler, yönetim listeleri ve bildirimler yenilenir.
class ModerationActions {
  ModerationActions(this._ref);

  final Ref _ref;

  Future<T> _change<T>(Future<T> Function() action) async {
    final result = await _checked(_ref, action);
    _ref.read(dataRevisionProvider.notifier).bump();
    return result;
  }

  Future<Listing> approve(String listingId, {DateTime? submittedAt}) => _change(
    () => _ref
        .read(moderationRepositoryProvider)
        .approve(listingId, submittedAt: submittedAt),
  );

  Future<Listing> reject(
    String listingId,
    String reason, {
    DateTime? submittedAt,
  }) => _change(
    () => _ref
        .read(moderationRepositoryProvider)
        .reject(listingId, reason, submittedAt: submittedAt),
  );

  Future<Listing> remove(
    String listingId,
    String reason, {
    DateTime? submittedAt,
  }) => _change(
    () => _ref
        .read(moderationRepositoryProvider)
        .remove(listingId, reason, submittedAt: submittedAt),
  );

  Future<void> dismissReports(String listingId, {DateTime? until}) => _change(
    () => _ref
        .read(moderationRepositoryProvider)
        .dismissReports(listingId, until: until),
  );

  Future<User> setBlocked(String userId, {required bool blocked}) => _change(
    () => _ref.read(moderationRepositoryProvider).setBlocked(userId, blocked),
  );

  Future<User> setModerator(String userId, {required bool enabled}) => _change(
    () => _ref.read(moderationRepositoryProvider).setModerator(userId, enabled),
  );
}

final moderationActionsProvider = Provider<ModerationActions>(
  ModerationActions.new,
);
