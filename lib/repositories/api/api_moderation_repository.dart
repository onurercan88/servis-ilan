import '../../models/models.dart';
import '../../services/api_client.dart';
import '../moderation_repository.dart';

typedef _Json = Map<String, dynamic>;

/// Yetki kontrolü sunucudadır; yetkisiz istek `403` (`forbidden`) döner.
class ApiModerationRepository implements ModerationRepository {
  ApiModerationRepository(this.api);

  final ApiClient api;

  @override
  Future<List<Listing>> pending() async => [
    for (final item in await api.get(
      '/api/moderation/listings',
      query: {'status': 'pending'},
    ) as List)
      Listing.fromJson(item as _Json),
  ];

  /// Yanıt: `{ "count": 3 }`
  @override
  Future<int> pendingCount() async =>
      ((await api.get('/api/moderation/count') as _Json)['count'] as num)
          .toInt();

  @override
  Future<Listing> approve(String listingId, {DateTime? submittedAt}) async =>
      Listing.fromJson(
        await api.post(
          '/api/moderation/listings/$listingId/approve',
          data: submittedAt == null
              ? null
              : {'submittedAt': submittedAt.toUtc().toIso8601String()},
        ) as _Json,
      );

  @override
  Future<Listing> reject(
    String listingId,
    String reason, {
    DateTime? submittedAt,
  }) async => Listing.fromJson(
    await api.post(
      '/api/moderation/listings/$listingId/reject',
      data: {
        'reason': reason.trim(),
        'submittedAt': ?submittedAt?.toUtc().toIso8601String(),
      },
    ) as _Json,
  );

  @override
  Future<Listing> remove(
    String listingId,
    String reason, {
    DateTime? submittedAt,
  }) async => Listing.fromJson(
    await api.post(
      '/api/moderation/listings/$listingId/remove',
      data: {
        'reason': reason.trim(),
        'submittedAt': ?submittedAt?.toUtc().toIso8601String(),
      },
    ) as _Json,
  );

  @override
  Future<List<ReportedListing>> reports() async => [
    for (final item in await api.get('/api/moderation/reports') as List)
      ReportedListing.fromJson(item as _Json),
  ];

  /// Yanıt: `{ "count": 2 }`
  @override
  Future<int> reportedCount() async =>
      ((await api.get('/api/moderation/reports/count') as _Json)['count']
              as num)
          .toInt();

  @override
  Future<void> dismissReports(String listingId, {DateTime? until}) => api.post(
    '/api/moderation/listings/$listingId/reports/dismiss',
    data: {'until': ?until?.toUtc().toIso8601String()},
  );

  @override
  Future<List<User>> blockedAccounts() async => [
    for (final item in await api.get('/api/admin/users/blocked') as List)
      User.fromJson(item as _Json),
  ];

  @override
  Future<User> setBlocked(String userId, bool blocked) async => User.fromJson(
    await api.put(
      '/api/admin/users/$userId/blocked',
      data: {'enabled': blocked},
    ) as _Json,
  );

  @override
  Future<List<User>> moderators() async => [
    for (final item in await api.get('/api/admin/moderators') as List)
      User.fromJson(item as _Json),
  ];

  @override
  Future<List<Account>> searchUsers(String query) async {
    if (query.trim().isEmpty) return const [];
    return [
      for (final item in await api.get(
        '/api/admin/users',
        query: {'query': query.trim()},
      ) as List)
        Account.fromJson(item as _Json),
    ];
  }

  @override
  Future<User> setModerator(String userId, bool enabled) async => User.fromJson(
    await api.put(
      '/api/admin/users/$userId/moderator',
      data: {'enabled': enabled},
    ) as _Json,
  );
}
