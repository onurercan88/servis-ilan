import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/models.dart';
import 'listing_providers.dart';
import 'repository_providers.dart';
import 'session_provider.dart';
import 'settings_provider.dart';

final notificationsProvider = FutureProvider<List<AppNotification>>((
  ref,
) async {
  ref.watch(dataRevisionProvider);
  final userId = ref.watch(sessionProvider.select((s) => s.account?.user.id));
  if (userId == null) return const [];
  final settings = ref.watch(settingsProvider);
  final all = await ref.watch(notificationRepositoryProvider).list();
  // Kapatılan bildirim türleri listede de gösterilmez.
  return all
      .where(
        (n) => switch (n.type) {
          NotificationType.newListing ||
          NotificationType.savedSearchMatch => settings.notifyNewListings,
          NotificationType.expiringSoon => settings.notifyExpiry,
          NotificationType.contactReceived => settings.notifyContact,
        },
      )
      .toList();
});

final unreadCountProvider = Provider<int>(
  (ref) =>
      ref.watch(notificationsProvider).value?.where((n) => !n.isRead).length ??
      0,
);
