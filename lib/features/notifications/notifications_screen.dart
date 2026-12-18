import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/listing_providers.dart';
import '../../providers/notification_provider.dart';
import '../../providers/repository_providers.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/tonal.dart';

class NotificationsScreen extends ConsumerWidget {
  const NotificationsScreen({super.key});

  static IconData _icon(NotificationType type) => switch (type) {
    NotificationType.newListing => Icons.campaign_outlined,
    NotificationType.savedSearchMatch => Icons.manage_search,
    NotificationType.expiringSoon => Icons.hourglass_bottom,
    NotificationType.contactReceived => Icons.call_received,
    NotificationType.listingApproved => Icons.check_circle_outline,
    NotificationType.listingRejected => Icons.highlight_off,
    NotificationType.staffRoleChanged => Icons.admin_panel_settings_outlined,
  };

  /// Bildirim türünün pastel tonu: karar bildirimleri durum tonuyla, diğerleri
  /// bilgi ya da nötr tonla ayrışır. Anlam yalnızca renkte değildir; simge ve
  /// başlık yanında durur.
  static AppTone _tone(BuildContext context, NotificationType type) {
    final tones = context.tones;
    return switch (type) {
      NotificationType.newListing ||
      NotificationType.savedSearchMatch ||
      NotificationType.staffRoleChanged => tones.info,
      NotificationType.expiringSoon => tones.pending,
      NotificationType.contactReceived => tones.neutral,
      NotificationType.listingApproved => tones.approved,
      NotificationType.listingRejected => tones.rejected,
    };
  }

  /// Okundu işareti sürerken gelen ikinci dokunuş yok sayılır: ilan ekranı
  /// üst üste iki kez açılmaz.
  Future<void> _open(
    BuildContext context,
    WidgetRef ref,
    AppNotification notification,
  ) => ref.read(inFlightProvider).run(() async {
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
  }, key: 'notification');

  Future<void> _markAllRead(BuildContext context, WidgetRef ref) =>
      ref.read(inFlightProvider).run(() async {
        final revision = ref.read(dataRevisionProvider.notifier);
        try {
          await ref.read(notificationRepositoryProvider).markAllRead();
          revision.bump();
        } catch (error) {
          if (context.mounted) showMessage(context, errorMessage(error));
        }
      }, key: 'notification');

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;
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
                  padding: const EdgeInsets.fromLTRB(
                    AppSpacing.page,
                    AppSpacing.sm,
                    AppSpacing.page,
                    AppSpacing.xxl,
                  ),
                  itemCount: items.length,
                  separatorBuilder: (_, _) =>
                      const SizedBox(height: AppSpacing.md),
                  itemBuilder: (context, index) {
                    final item = items[index];
                    // Okunmuş bildirim düzleşir (gölgesiz, bir ton sönük);
                    // okunmamış kart yüzeyde yükselir.
                    return Card(
                      elevation: item.isRead ? 0 : null,
                      color: item.isRead ? scheme.surfaceContainerLow : null,
                      child: ListTile(
                        shape: const RoundedRectangleBorder(
                          borderRadius: AppRadius.cardBorder,
                        ),
                        contentPadding: const EdgeInsets.symmetric(
                          horizontal: AppSpacing.lg,
                          vertical: AppSpacing.xs,
                        ),
                        // Nokta ve kalın yazı ekran okuyucuda duyulmaz.
                        leading: Semantics(
                          label: item.isRead ? null : 'Okunmadı',
                          child: Badge(
                            isLabelVisible: !item.isRead,
                            smallSize: 10,
                            backgroundColor: scheme.primary,
                            child: TonalIcon(
                              _icon(item.type),
                              tone: _tone(context, item.type),
                            ),
                          ),
                        ),
                        title: Text(
                          item.title,
                          style: TextStyle(
                            fontWeight: item.isRead
                                ? FontWeight.w600
                                : FontWeight.w800,
                          ),
                        ),
                        subtitle: Text(
                          '${item.body}\n'
                          '${formatRelativeDate(item.createdAt, now)}',
                        ),
                        isThreeLine: true,
                        onTap: () => _open(context, ref, item),
                      ),
                    );
                  },
                ),
        ),
      ),
    );
  }
}
