import 'search_filter.dart';

/// Kullanıcı başına en çok alarm (sunucu: Abuse:Listings:MaxSavedSearches).
const maxSavedSearches = 3;

/// Arama alarmı: bu süzgece uyan yeni ilan yayına girince bildirim gelir.
class SavedSearch {
  const SavedSearch({
    required this.id,
    required this.filter,
    required this.createdAt,
  });

  factory SavedSearch.fromJson(Map<String, dynamic> json) => SavedSearch(
    id: json['id'] as String,
    filter: SearchFilter.fromQuery(json['criteria'] as Map<String, dynamic>),
    createdAt: DateTime.parse(json['createdAt'] as String),
  );

  final String id;
  final SearchFilter filter;
  final DateTime createdAt;

  Map<String, dynamic> toJson() => {
    'id': id,
    'criteria': filter.toQuery(),
    'createdAt': createdAt.toIso8601String(),
  };
}
