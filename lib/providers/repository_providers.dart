import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../repositories/api/api_account_repositories.dart';
import '../repositories/api/api_listing_repositories.dart';
import '../repositories/api/api_moderation_repository.dart';
import '../repositories/auth_repository.dart';
import '../repositories/block_repository.dart';
import '../repositories/company_repository.dart';
import '../repositories/favorites_repository.dart';
import '../repositories/file_upload_repository.dart';
import '../repositories/listing_repository.dart';
import '../repositories/mock/mock_account_repositories.dart';
import '../repositories/mock/mock_listing_repositories.dart';
import '../repositories/mock/mock_moderation_repository.dart';
import '../repositories/moderation_repository.dart';
import '../repositories/notification_repository.dart';
import '../repositories/saved_search_repository.dart';
import '../repositories/search_repository.dart';
import '../repositories/user_repository.dart';
import 'core_providers.dart';

/// Mock ↔ API geçişi yalnızca bu dosyada yapılır.
bool _useApi(Ref ref) => ref.watch(appConfigProvider).useApi;

final authRepositoryProvider = Provider<AuthRepository>(
  (ref) => _useApi(ref)
      ? ApiAuthRepository(ref.watch(apiClientProvider))
      : MockAuthRepository(ref.watch(mockDatabaseProvider)),
);

final userRepositoryProvider = Provider<UserRepository>(
  (ref) => _useApi(ref)
      ? ApiUserRepository(ref.watch(apiClientProvider))
      : MockUserRepository(ref.watch(mockDatabaseProvider)),
);

final blockRepositoryProvider = Provider<BlockRepository>(
  (ref) => _useApi(ref)
      ? ApiBlockRepository(ref.watch(apiClientProvider))
      : MockBlockRepository(ref.watch(mockDatabaseProvider)),
);

final savedSearchRepositoryProvider = Provider<SavedSearchRepository>(
  (ref) => _useApi(ref)
      ? ApiSavedSearchRepository(ref.watch(apiClientProvider))
      : MockSavedSearchRepository(ref.watch(mockDatabaseProvider)),
);

final companyRepositoryProvider = Provider<CompanyRepository>(
  (ref) => _useApi(ref)
      ? ApiCompanyRepository(ref.watch(apiClientProvider))
      : MockCompanyRepository(ref.watch(mockDatabaseProvider)),
);

final listingRepositoryProvider = Provider<ListingRepository>(
  (ref) => _useApi(ref)
      ? ApiListingRepository(ref.watch(apiClientProvider))
      : MockListingRepository(ref.watch(mockDatabaseProvider)),
);

final searchRepositoryProvider = Provider<SearchRepository>(
  (ref) => _useApi(ref)
      ? ApiSearchRepository(ref.watch(apiClientProvider))
      : MockSearchRepository(ref.watch(mockDatabaseProvider)),
);

final favoritesRepositoryProvider = Provider<FavoritesRepository>(
  (ref) => _useApi(ref)
      ? ApiFavoritesRepository(ref.watch(apiClientProvider))
      : MockFavoritesRepository(ref.watch(mockDatabaseProvider)),
);

final notificationRepositoryProvider = Provider<NotificationRepository>(
  (ref) => _useApi(ref)
      ? ApiNotificationRepository(ref.watch(apiClientProvider))
      : MockNotificationRepository(ref.watch(mockDatabaseProvider)),
);

final fileUploadRepositoryProvider = Provider<FileUploadRepository>(
  (ref) => _useApi(ref)
      ? ApiFileUploadRepository(ref.watch(apiClientProvider))
      : MockFileUploadRepository(ref.watch(mockDatabaseProvider)),
);

final moderationRepositoryProvider = Provider<ModerationRepository>(
  (ref) => _useApi(ref)
      ? ApiModerationRepository(ref.watch(apiClientProvider))
      : MockModerationRepository(ref.watch(mockDatabaseProvider)),
);
