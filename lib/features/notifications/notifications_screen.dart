import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/listing_providers.dart';
import '../../providers/notification_provider.dart';
import '../../providers/repository_providers.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';

class NotificationsScreen extends ConsumerWidget {
  const NotificationsScreen({super.key});

  static IconData _icon(NotificationType type) => switch (type) {
    NotificationType.newListing => Icons.campaign_outlined,
    NotificationType.savedSearchMatch => Icons.manage_search,
    NotificationType.expiringSoon => Icons.hourglass_bottom,
    NotificationType.contactReceived => Icons.call_received,
  };

  Future<void> _open(
    BuildContext context,
    WidgetRef ref,
    AppNotification notification,
  ) async {
    final router = GoRouter.of(context);
    final revision = ref.read(dataRevisionProvider.notifier);
    if (!notification.isRead) {
      // Okundu işareti kaydedilemese de ilan açılır.
      try {
        await ref
            .read(notificationRepositoryProvider)
            .markRead(notification.id);
        revision.bump();
      } catch (error) {
        if (context.mounted) showMessage(context, errorMessage(error));
      }
    }
    final listingId = notification.listingId;
    if (listingId != null) router.push('/listing/$listingId');
  }

  Future<void> _markAllRead(BuildContext context, WidgetRef ref) async {
    final revision = ref.read(dataRevisionProvider.notifier);
    try {
      await ref.read(notificationRepositoryProvider).markAllRead();
      revision.bump();
    } catch (error) {
      if (context.mounted) showMessage(context, errorMessage(error));
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final now = ref.watch(clockProvider)();
    final unread = ref.watch(unreadCountProvider);

    return Scaffold(
      appBar: AppBar(
        title: const Text('Bildirimlerim'),
        actions: [
          if (unread > 0)
            IconButton(
              tooltip: 'Tümünü okundu say',
              icon: const Icon(Icons.done_all),
              onPressed: () => _markAllRead(context, ref),
            ),
        ],
      ),
      body: PullToRefresh(
        onRefresh: () => ref.refresh(notificationsProvider.future),
        child: AsyncView(
          value: ref.watch(notificationsProvider),
          dataKey: ref.watch(accountProvider)?.user.id,
          onRetry: () => ref.invalidate(notificationsProvider),
          builder: (items) => items.isEmpty
              ? const SingleChildScrollView(
                  physics: AlwaysScrollableScrollPhysics(),
                  child: EmptyState(
                    icon: Icons.notifications_none,
                    title: 'Bildiriminiz yok',
                  ),
                )
              : ListView.separated(
                  itemCount: items.length,
                  separatorBuilder: (_, _) => const Divider(),
                  itemBuilder: (context, index) {
                    final item = items[index];
                    return ListTile(
                      // Nokta ve kalın yazı ekran okuyucuda duyulmaz.
                      leading: Semantics(
                        label: item.isRead ? null : 'Okunmadı',
                        child: Badge(
                          isLabelVisible: !item.isRead,
                          smallSize: 10,
                          child: Icon(_icon(item.type)),
                        ),
                      ),
                      title: Text(
                        item.title,
                        style: TextStyle(
                          fontWeight: item.isRead
                              ? FontWeight.w400
                              : FontWeight.w700,
                        ),
                      ),
                      subtitle: Text(
                        '${item.body}\n'
                        '${formatRelativeDate(item.createdAt, now)}',
                        style: theme.textTheme.bodySmall,
                      ),
                      isThreeLine: true,
                      onTap: () => _open(context, ref, item),
                    );
                  },
                ),
        ),
      ),
    );
  }
}
