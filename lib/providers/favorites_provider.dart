import 'package:flutter_riverpod/flutter_riverpod.dart';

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

  /// Arayüzü hemen günceller; istek başarısız olursa geri alır.
  Future<void> toggle(String listingId) async {
    final current = await future;
    final add = !current.contains(listingId);
    state = AsyncData(
      add
          ? {...current, listingId}
          : current.where((id) => id != listingId).toSet(),
    );
    try {
      await ref
          .read(favoritesRepositoryProvider)
          .setFavorite(listingId, isFavorite: add);
    } catch (_) {
      state = AsyncData(current);
      rethrow;
    }
  }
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
