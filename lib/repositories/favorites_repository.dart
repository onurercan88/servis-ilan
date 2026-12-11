import '../models/models.dart';

/// Favorites servisi.
abstract class FavoritesRepository {
  Future<Set<String>> favoriteIds();
  Future<List<Listing>> favorites();
  Future<void> setFavorite(String listingId, {required bool isFavorite});
}
