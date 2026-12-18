import 'package:dio/dio.dart';

import '../../core/errors/app_exception.dart';
import '../../models/models.dart';
import '../../services/api_client.dart';
import '../favorites_repository.dart';
import '../listing_repository.dart';
import '../notification_repository.dart';
import '../search_repository.dart';

typedef _Json = Map<String, dynamic>;

List<Listing> _listings(dynamic data) => [
  for (final item in data as List) Listing.fromJson(item as _Json),
];

class ApiListingRepository implements ListingRepository {
  ApiListingRepository(this.api);

  final ApiClient api;

  Listing _one(dynamic data) => Listing.fromJson(data as _Json);

  @override
  Future<Listing?> getById(String id) async {
    try {
      return _one(await api.get('/api/listings/$id'));
    } on AppException catch (error) {
      if (error.code == 'not_found') return null;
      rethrow;
    }
  }

  @override
  Future<List<Listing>> latest({int? limit}) async =>
      _listings(await api.get('/api/listings', query: {'limit': ?limit}));

  @override
  Future<List<Listing>> byProvince(String province, {int? limit}) async =>
      _listings(
        await api.get(
          '/api/listings',
          query: {'province': province, 'limit': ?limit},
        ),
      );

  @override
  Future<List<Listing>> featured({int? limit}) async => _listings(
    await api.get('/api/listings', query: {'featured': true, 'limit': ?limit}),
  );

  @override
  Future<List<Listing>> byCompany(String companyId) async =>
      _listings(await api.get('/api/companies/$companyId/listings'));

  @override
  Future<List<Listing>> mine() async =>
      _listings(await api.get('/api/listings/mine'));

  @override
  Future<Listing> create(ListingInput input) async =>
      _one(await api.post('/api/listings', data: input.toJson()));

  @override
  Future<Listing> update(String id, ListingInput input) async =>
      _one(await api.put('/api/listings/$id', data: input.toJson()));

  @override
  Future<void> delete(String id) => api.delete('/api/listings/$id');

  @override
  Future<Listing> unpublish(String id) async =>
      _one(await api.post('/api/listings/$id/unpublish'));

  @override
  Future<Listing> renew(String id) async =>
      _one(await api.post('/api/listings/$id/renew'));

  @override
  Future<ContactInfo> revealContact(String id) async =>
      ContactInfo.fromJson(await api.get('/api/listings/$id/contact') as _Json);

  @override
  Future<void> report(String id, ReportReason reason, String note) => api.post(
    '/api/listings/$id/reports',
    data: {'reason': reason.name, 'note': note},
  );
}

class ApiSearchRepository implements SearchRepository {
  ApiSearchRepository(this.api);

  final ApiClient api;

  /// Sürmekte olan arama; yenisi başlayınca iptal edilir.
  CancelToken? _inFlight;

  /// Son aramanın yanıtı önemlidir: önceki arama bitmemişse yarıda kesilir,
  /// sunucu ve ağ eski süzgeç için boşuna çalışmaz.
  @override
  Future<List<Listing>> search(SearchFilter filter) async {
    _inFlight?.cancel();
    final cancel = _inFlight = CancelToken();
    try {
      return _listings(
        await api.get(
          '/api/search/listings',
          query: filter.toQuery(),
          cancel: cancel,
        ),
      );
    } finally {
      if (identical(_inFlight, cancel)) _inFlight = null;
    }
  }
}

class ApiFavoritesRepository implements FavoritesRepository {
  ApiFavoritesRepository(this.api);

  final ApiClient api;

  @override
  Future<Set<String>> favoriteIds() async => {
    ...(await api.get('/api/favorites/ids') as List).cast<String>(),
  };

  @override
  Future<List<Listing>> favorites() async =>
      _listings(await api.get('/api/favorites'));

  @override
  Future<void> setFavorite(String listingId, {required bool isFavorite}) =>
      isFavorite
      ? api.put('/api/favorites/$listingId')
      : api.delete('/api/favorites/$listingId');
}

class ApiNotificationRepository implements NotificationRepository {
  ApiNotificationRepository(this.api);

  final ApiClient api;

  @override
  Future<List<AppNotification>> list() async => [
    for (final item in await api.get('/api/notifications') as List)
      AppNotification.fromJson(item as _Json),
  ];

  @override
  Future<void> markRead(String id) => api.post('/api/notifications/$id/read');

  @override
  Future<void> markAllRead() => api.post('/api/notifications/read-all');
}
