import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/models.dart';
import 'core_providers.dart';
import 'repository_providers.dart';
import 'session_provider.dart';
import 'settings_provider.dart';

/// Veri değiştiğinde artırılır; ilan sorguları yeniden çalışır.
class DataRevision extends Notifier<int> {
  @override
  int build() => 0;

  void bump() => state++;
}

final dataRevisionProvider = NotifierProvider<DataRevision, int>(
  DataRevision.new,
);

/// Şikâyet gönderilince artırılır: yalnızca yetkilinin şikâyet rozeti ve
/// listesi yenilenir, açık ilan ekranı yeniden yüklenmez.
final reportRevisionProvider = NotifierProvider<DataRevision, int>(
  DataRevision.new,
);

/// İlan listeleri bakana göre değişir (engellediği kişiler süzülür): giriş ve
/// çıkışta yeniden istenmeleri için listeler de bunu izler.
String? watchUserId(Ref ref) =>
    ref.watch(sessionProvider.select((s) => s.account?.user.id));

/// `autoDispose` sağlayıcılar için. API modunda veriler başka cihazlardan da
/// değişir: ekran kapanınca sonuç atılır, yeniden açılınca sunucudan alınır.
/// Mock modda saklanır.
void keepInMock(Ref ref) {
  if (!ref.watch(appConfigProvider).useApi) ref.keepAlive();
}

const homeSectionLimit = 3;

final latestListingsProvider = FutureProvider<List<Listing>>((ref) {
  ref.watch(dataRevisionProvider);
  watchUserId(ref);
  return ref.watch(listingRepositoryProvider).latest(limit: homeSectionLimit);
});

final cityListingsProvider = FutureProvider<List<Listing>>((ref) {
  ref.watch(dataRevisionProvider);
  watchUserId(ref);
  return ref
      .watch(listingRepositoryProvider)
      .byProvince(ref.watch(selectedCityProvider), limit: homeSectionLimit);
});

final featuredListingsProvider = FutureProvider<List<Listing>>((ref) {
  ref.watch(dataRevisionProvider);
  watchUserId(ref);
  return ref.watch(listingRepositoryProvider).featured(limit: homeSectionLimit);
});

final listingProvider = FutureProvider.autoDispose.family<Listing?, String>((
  ref,
  id,
) {
  keepInMock(ref);
  ref.watch(dataRevisionProvider);
  return ref.watch(listingRepositoryProvider).getById(id);
});

final myListingsProvider = FutureProvider<List<Listing>>((ref) async {
  ref.watch(dataRevisionProvider);
  if (watchUserId(ref) == null) return const [];
  return ref.watch(listingRepositoryProvider).mine();
});

final companyProvider = FutureProvider.autoDispose.family<Company?, String>((
  ref,
  id,
) {
  keepInMock(ref);
  ref.watch(dataRevisionProvider);
  return ref.watch(companyRepositoryProvider).getCompany(id);
});

final companyListingsProvider = FutureProvider.autoDispose
    .family<List<Listing>, String>((ref, companyId) {
      keepInMock(ref);
      ref.watch(dataRevisionProvider);
      watchUserId(ref);
      return ref.watch(listingRepositoryProvider).byCompany(companyId);
    });

/// İlan üzerinde değişiklik yapan işlemler.
class ListingActions {
  ListingActions(this._ref);

  final Ref _ref;

  Future<T> _change<T>(Future<T> Function() action) async {
    final result = await action();
    _ref.read(dataRevisionProvider.notifier).bump();
    return result;
  }

  Future<Listing> save(ListingInput input, {String? id}) => _change(() {
    final repository = _ref.read(listingRepositoryProvider);
    return id == null ? repository.create(input) : repository.update(id, input);
  });

  Future<void> delete(String id) =>
      _change(() => _ref.read(listingRepositoryProvider).delete(id));

  Future<Listing> unpublish(String id) =>
      _change(() => _ref.read(listingRepositoryProvider).unpublish(id));

  Future<Listing> renew(String id) =>
      _change(() => _ref.read(listingRepositoryProvider).renew(id));

  Future<ContactInfo> revealContact(String id) =>
      _ref.read(listingRepositoryProvider).revealContact(id);

  Future<void> report(String id, ReportReason reason, String note) async {
    await _ref.read(listingRepositoryProvider).report(id, reason, note);
    _ref.read(reportRevisionProvider.notifier).bump();
  }
}

final listingActionsProvider = Provider<ListingActions>(ListingActions.new);
