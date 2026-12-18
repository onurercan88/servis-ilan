import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../core/config/app_config.dart';
import '../core/utils/in_flight.dart';
import '../repositories/mock/mock_database.dart';
import '../services/api_client.dart';
import '../services/contact_launcher.dart';
import '../services/key_value_store.dart';
import '../services/photo_picker.dart';
import '../services/token_storage.dart';

final appConfigProvider = Provider<AppConfig>((ref) => const AppConfig());

final clockProvider = Provider<DateTime Function()>((ref) => DateTime.now);

/// Ekrandan bağımsız eylemlerin (süreyi uzat, sil, alarm kur...) çift
/// dokunuşa karşı ortak koruması. Anahtar eylemi ve hedefini tanımlar:
/// `'renew:$listingId'`.
final inFlightProvider = Provider<InFlight>((ref) => InFlight());

/// `main` içinde (testlerde bellek deposuyla) geçersiz kılınır.
final keyValueStoreProvider = Provider<KeyValueStore>(
  (ref) => throw UnimplementedError('keyValueStoreProvider'),
);

/// Yalnızca mock modda açılır ve `main` içinde sağlanır.
final mockDatabaseProvider = Provider<MockDatabase>(
  (ref) => throw UnimplementedError('mockDatabaseProvider'),
);

final tokenStorageProvider = Provider<TokenStorage>(
  (ref) => SecureTokenStorage(),
);

/// Sunucu oturum anahtarını reddettikçe artar; oturum buna bakıp kapanır.
class SessionExpiry extends Notifier<int> {
  @override
  int build() => 0;

  void expire() => state++;
}

final sessionExpiryProvider = NotifierProvider<SessionExpiry, int>(
  SessionExpiry.new,
);

final apiClientProvider = Provider<ApiClient>(
  (ref) => ApiClient(
    baseUrl: ref.watch(appConfigProvider).apiBaseUrl,
    tokens: ref.watch(tokenStorageProvider),
    onUnauthorized: () => ref.read(sessionExpiryProvider.notifier).expire(),
  ),
);

final contactLauncherProvider = Provider<ContactLauncher>(
  (ref) => const ContactLauncher(),
);

final photoPickerProvider = Provider<PhotoPicker>((ref) => const PhotoPicker());
