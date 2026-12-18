import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../core/utils/in_flight.dart';
import '../models/models.dart';
import 'listing_providers.dart';
import 'repository_providers.dart';
import 'session_provider.dart';

class FavoritesController extends AsyncNotifier<Set<String>> {
  @override
  Future<Set<String>> build() async {
    final userId = ref.watch(sessionProvider.select((s) => s.account?.user.id));
    ref.watch(dataRevisionProvider);
    if (userId == null) return {};
    return ref.watch(favoritesRepositoryProvider).favoriteIds();
  }

  final _flight = InFlight();

  /// Arayüzü hemen günceller; istek başarısız olursa bu ilanı geri alır.
  /// Aynı ilanın önceki isteği sürerken gelen dokunuş yok sayılır: ardışık
  /// istekler sunucuda sıra değiştirip kalbi sunucudan ayrıştırabilirdi.
  Future<void> toggle(String listingId) async {
    await _flight.run(() async {
      // Beklerken başka bir ilanın dokunuşu durumu güncellemiş olabilir:
      // eski görüntüden değil, en son durumdan devam edilir.
      final loaded = await future;
      final current = state.value ?? loaded;
      final add = !current.contains(listingId);
      state = AsyncData(_with(current, listingId, add));
      try {
        await ref
            .read(favoritesRepositoryProvider)
            .setFavorite(listingId, isFavorite: add);
      } catch (_) {
        // Yalnızca bu ilan geri alınır: bu arada yenilenen liste korunur.
        state = AsyncData(_with(state.value ?? current, listingId, !add));
        rethrow;
      }
    }, key: listingId);
  }

  static Set<String> _with(Set<String> ids, String listingId, bool add) =>
      add ? {...ids, listingId} : ids.where((id) => id != listingId).toSet();
}

final favoriteIdsProvider =
    AsyncNotifierProvider<FavoritesController, Set<String>>(
      FavoritesController.new,
    );

final favoriteListingsProvider = FutureProvider.autoDispose<List<Listing>>((
  ref,
) async {
  keepInMock(ref);
  // Beklemeden önce: ekran bu arada kapanırsa `ref` kullanılamaz.
  final repository = ref.watch(favoritesRepositoryProvider);
  final ids = await ref.watch(favoriteIdsProvider.future);
  if (ids.isEmpty) return const [];
  return repository.favorites();
});
