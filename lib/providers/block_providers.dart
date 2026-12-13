import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/models.dart';
import 'listing_providers.dart';
import 'repository_providers.dart';
import 'session_provider.dart';

/// Oturum sahibinin engellediği kullanıcılar; giriş yapılmamışsa boş.
final blockedUsersProvider = FutureProvider.autoDispose<List<BlockedUser>>((
  ref,
) async {
  keepInMock(ref);
  ref.watch(dataRevisionProvider);
  final userId = ref.watch(sessionProvider.select((s) => s.account?.user.id));
  if (userId == null) return const [];
  return ref.watch(blockRepositoryProvider).blocked();
});

/// Engelleme ve engeli kaldırma. Sonrasında ilan listeleri, arama ve
/// favoriler yeniden istenir.
class BlockActions {
  BlockActions(this._ref);

  final Ref _ref;

  Future<void> block(String userId) async {
    await _ref.read(blockRepositoryProvider).block(userId);
    _ref.read(dataRevisionProvider.notifier).bump();
  }

  Future<void> unblock(String userId) async {
    await _ref.read(blockRepositoryProvider).unblock(userId);
    _ref.read(dataRevisionProvider.notifier).bump();
  }
}

final blockActionsProvider = Provider<BlockActions>(BlockActions.new);
