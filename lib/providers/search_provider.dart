import 'dart:async';
import 'dart:convert';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/models.dart';
import 'listing_providers.dart';
import 'repository_providers.dart';

class SearchFilterController extends Notifier<SearchFilter> {
  @override
  SearchFilter build() => const SearchFilter();

  void update(SearchFilter filter) => state = filter;

  /// Ana sayfadan gelen kısayollar: önceki filtreler temizlenir.
  void start(SearchFilter filter) {
    state = filter;
    _applyNow();
  }

  /// Arama metnini koruyarak tüm filtreleri temizler.
  void clearFilters() {
    state = SearchFilter(query: state.query);
    _applyNow();
  }

  /// Tek dokunuşluk eylemlerde (kısayol, "Temizle") yazma beklemesi olmaz:
  /// yalnızca metin ya da ücret değişmiş olsa da sonuçlar eski aramada
  /// kalmasın. [AppliedSearchFilter] bu sağlayıcıyı dinlediği için ona doğrudan
  /// erişilmez (döngüsel bağımlılık olurdu); istek ayrı bir sayaçla iletilir.
  void _applyNow() => ref.read(searchApplyNowProvider.notifier).request();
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

/// Bekleyen yazımın hemen uygulanmasını ister (bkz.
/// [SearchFilterController.start]).
class SearchApplyNowRequest extends Notifier<int> {
  @override
  int build() => 0;

  void request() => state++;
}

final searchApplyNowProvider = NotifierProvider<SearchApplyNowRequest, int>(
  SearchApplyNowRequest.new,
);

/// Yazmayı bıraktıktan sonra aramanın başlaması için bekleme.
const searchDebounce = Duration(milliseconds: 350);

/// Sonuçların aranacağı süzgeç. Çip ve anahtar seçimleri anında uygulanır;
/// arama metni ile ücret yazılırken ise her tuş vuruşu ayrı bir istek olmasın
/// diye yazma durduktan [searchDebounce] sonra uygulanır. Ekrandaki süzgeç
/// ([searchFilterProvider]) hemen güncellenir, yazılan hiçbir şey kaybolmaz.
class AppliedSearchFilter extends Notifier<SearchFilter> {
  Timer? _timer;

  @override
  SearchFilter build() {
    ref.onDispose(() => _timer?.cancel());
    ref.listen(searchApplyNowProvider, (_, _) => flush());
    ref.listen(searchFilterProvider, (previous, next) {
      // Sunucuya giden istek değişmediyse (ör. sondaki boşluk) bekleyen
      // yazım olduğu gibi sürer.
      if (previous != null && _sameRequest(previous, next)) return;
      _timer?.cancel();
      if (previous != null && _onlyTyping(previous, next)) {
        _timer = Timer(searchDebounce, () => _apply(next));
      } else {
        _apply(next);
      }
    });
    return ref.read(searchFilterProvider);
  }

  /// Bekleyen yazımı hemen uygular (klavyedeki "ara" tuşu).
  void flush() {
    _timer?.cancel();
    _apply(ref.read(searchFilterProvider));
  }

  /// Sunucuya aynı istek gidecekse yeni arama başlatılmaz.
  void _apply(SearchFilter filter) {
    if (_sameRequest(state, filter)) return;
    state = filter;
  }

  static bool _sameRequest(SearchFilter a, SearchFilter b) =>
      jsonEncode(a.toQuery()) == jsonEncode(b.toQuery());

  /// Yalnızca arama metni ya da ücret alanları mı değişti.
  static bool _onlyTyping(SearchFilter previous, SearchFilter next) =>
      _sameRequest(
        previous.copyWith(
          query: next.query,
          salaryMin: () => next.salaryMin,
          salaryMax: () => next.salaryMax,
        ),
        next,
      );
}

final appliedSearchFilterProvider =
    NotifierProvider<AppliedSearchFilter, SearchFilter>(
      AppliedSearchFilter.new,
    );

final searchResultsProvider = FutureProvider<List<Listing>>((ref) {
  ref.watch(dataRevisionProvider);
  watchUserId(ref);
  return ref
      .watch(searchRepositoryProvider)
      .search(ref.watch(appliedSearchFilterProvider));
});
