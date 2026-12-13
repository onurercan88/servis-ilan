import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/models.dart';
import 'listing_providers.dart';
import 'repository_providers.dart';
import 'settings_provider.dart';

/// Oturum sahibinin arama alarmları; giriş yapılmamışsa boş.
final savedSearchesProvider = FutureProvider.autoDispose<List<SavedSearch>>((
  ref,
) async {
  keepInMock(ref);
  ref.watch(dataRevisionProvider);
  if (watchUserId(ref) == null) return const [];
  return ref.watch(savedSearchRepositoryProvider).list();
});

class SavedSearchActions {
  SavedSearchActions(this._ref);

  final Ref _ref;

  Future<void> create(SearchFilter filter) async {
    await _ref.read(savedSearchRepositoryProvider).create(filter);
    // Alarm kuran kişi bildirimini görmek ister: tercih kapalıysa açılır.
    final settings = _ref.read(settingsProvider);
    if (!settings.notifyNewListings) {
      await _ref
          .read(settingsProvider.notifier)
          .update(settings.copyWith(notifyNewListings: true));
    }
    _ref.invalidate(savedSearchesProvider);
  }

  Future<void> delete(String id) async {
    await _ref.read(savedSearchRepositoryProvider).delete(id);
    _ref.invalidate(savedSearchesProvider);
  }
}

final savedSearchActionsProvider = Provider<SavedSearchActions>(
  SavedSearchActions.new,
);
