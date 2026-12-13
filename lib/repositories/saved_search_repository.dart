import '../models/models.dart';

/// Oturum sahibinin arama alarmları. Uyan yeni ilan yayına girince sunucu
/// uygulama içi bildirim yazar.
abstract class SavedSearchRepository {
  /// En son eklenen önce.
  Future<List<SavedSearch>> list();

  /// Aynı süzgeç zaten kayıtlıysa onu döndürür. En az bir süzgeç gerekir;
  /// en çok [maxSavedSearches] kayıt tutulur.
  Future<SavedSearch> create(SearchFilter filter);

  Future<void> delete(String id);
}
