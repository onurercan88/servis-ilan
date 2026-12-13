import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/models.dart';
import 'listing_providers.dart';
import 'repository_providers.dart';

class SearchFilterController extends Notifier<SearchFilter> {
  @override
  SearchFilter build() => const SearchFilter();

  void update(SearchFilter filter) => state = filter;

  /// Ana sayfadan gelen kısayollar: önceki filtreler temizlenir.
  void start(SearchFilter filter) => state = filter;

  /// Arama metnini koruyarak tüm filtreleri temizler.
  void clearFilters() => state = SearchFilter(query: state.query);
}

final searchFilterProvider =
    NotifierProvider<SearchFilterController, SearchFilter>(
      SearchFilterController.new,
    );

/// Ana sayfadaki arama kutusu, arama sekmesindeki alanı odaklamak için artırır.
class SearchFocusRequest extends Notifier<int> {
  @override
  int build() => 0;

  void request() => state++;
}

final searchFocusRequestProvider = NotifierProvider<SearchFocusRequest, int>(
  SearchFocusRequest.new,
);

final searchResultsProvider = FutureProvider<List<Listing>>((ref) {
  ref.watch(dataRevisionProvider);
  watchUserId(ref);
  return ref
      .watch(searchRepositoryProvider)
      .search(ref.watch(searchFilterProvider));
});
