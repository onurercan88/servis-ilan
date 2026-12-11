import '../models/models.dart';

/// Search servisi. Sonuçlar en yeniden eskiye sıralıdır.
abstract class SearchRepository {
  Future<List<Listing>> search(SearchFilter filter);
}
