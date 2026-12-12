import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/listing_providers.dart';
import '../../providers/moderation_providers.dart';
import '../../providers/notification_provider.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/tonal.dart';

class ProfileScreen extends ConsumerWidget {
  const ProfileScreen({super.key});

  Future<void> _logout(BuildContext context, WidgetRef ref) async {
    final router = GoRouter.of(context);
    final session = ref.read(sessionProvider.notifier);
    final approved = await confirm(
      context,
      title: 'Çıkış yap',
      message: 'Hesabınızdan çıkmak istiyor musunuz?',
      confirmLabel: 'Çıkış yap',
    );
    if (!approved) return;
    await session.logout();
    router.go('/welcome');
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final account = ref.watch(accountProvider);
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;
    final tones = context.tones;

    Widget item(
      IconData icon,
      String title,
      String path, {
      String? trailing,
      AppTone? trailingTone,
    }) => ListTile(
      leading: TonalIcon(icon, iconSize: 20, padding: AppSpacing.sm),
      title: Text(title),
      // Büyük yazıda sağdaki bilgi başlığı sıkıştırıp kelimeyi bölmesin.
      subtitle: trailing != null && isLargeText(context)
          ? Text(trailing)
          : null,
      trailing: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (trailing != null && !isLargeText(context)) ...[
            TonalLabel(trailing, tone: trailingTone ?? tones.neutral),
            const SizedBox(width: AppSpacing.sm),
          ],
          const Icon(Icons.chevron_right),
        ],
      ),
      onTap: () => context.push(path),
    );

    Widget group(List<Widget> children) => Padding(
      padding: const EdgeInsets.only(bottom: AppSpacing.lg),
      child: Card(child: Column(children: children)),
    );

    const pagePadding = EdgeInsets.fromLTRB(
      AppSpacing.page,
      AppSpacing.sm,
      AppSpacing.page,
      AppSpacing.xxl,
    );

    if (account == null) {
      return Scaffold(
        appBar: AppBar(title: const Text('Hesabım')),
        body: ListView(
          padding: pagePadding,
          children: [
            const LoginPrompt(message: 'Hesabınızı yönetmek için giriş yapın.'),
            group([
              item(
                Icons.settings_outlined,
                'Hesap ayarları',
                '/account/settings',
              ),
              item(Icons.help_outline, 'Yardım ve destek', '/account/help'),
            ]),
          ],
        ),
      );
    }

    final now = ref.watch(clockProvider)();
    final mine = ref.watch(myListingsProvider).value ?? const <Listing>[];
    int count(ListingState state) =>
        mine.where((l) => l.stateAt(now) == state).length;
    final unread = ref.watch(unreadCountProvider);
    // Yalnızca yetkililere sorulur; yetkisiz hesapta sunucuya gidilmez. Sayı
    // gelene kadar ve hata durumunda bilinmez (null): "Bekleyen ilan yok"
    // denmez.
    final pending = account.canModerate
        ? ref.watch(pendingCountProvider)
        : null;

    return Scaffold(
      appBar: AppBar(title: const Text('Hesabım')),
      body: ListView(
        padding: pagePadding,
        children: [
          Card(
            child: Padding(
              padding: const EdgeInsets.all(AppSpacing.xl),
              child: Row(
                children: [
                  UserAvatar(
                    name: account.displayName,
                    imageUrl: account.imageUrl,
                    radius: 32,
                    isCompany: account.company != null,
                  ),
                  const SizedBox(width: AppSpacing.lg),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          account.displayName,
                          style: theme.textTheme.titleLarge,
                        ),
                        const SizedBox(height: AppSpacing.sm),
                        TonalLabel(account.user.role.label, tone: tones.info),
                        const SizedBox(height: AppSpacing.sm),
                        Text(
                          formatPhone(account.user.phone),
                          style: theme.textTheme.bodyMedium?.copyWith(
                            color: scheme.onSurfaceVariant,
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            ),
          ),
          if (account.canModerate) ...[
            const SectionHeader('Yönetim'),
            group([
              _PendingTile(
                count: pending?.value,
                failed: pending?.hasError ?? false,
              ),
              if (account.isAdmin)
                item(
                  Icons.admin_panel_settings_outlined,
                  'Moderatörler',
                  '/yonetim/moderatorler',
                ),
            ]),
          ] else
            const SizedBox(height: AppSpacing.lg),
          group([
            item(Icons.person_outline, 'Profil bilgilerim', '/account/profile'),
          ]),
          group([
            item(
              Icons.list_alt,
              'İlanlarım',
              '/my-listings',
              trailing: '${mine.length}',
            ),
            item(
              Icons.check_circle_outline,
              'Aktif ilanlarım',
              '/my-listings?filter=active',
              trailing: '${count(ListingState.active)}',
            ),
            item(
              Icons.history,
              'Süresi dolan ilanlarım',
              '/my-listings?filter=expired',
              trailing: '${count(ListingState.expired)}',
            ),
          ]),
          group([
            item(Icons.favorite_border, 'Favorilerim', '/favorites'),
            item(
              Icons.notifications_outlined,
              'Bildirimlerim',
              '/notifications',
              trailing: unread > 0 ? '$unread yeni' : null,
              trailingTone: tones.info,
            ),
          ]),
          group([
            item(
              Icons.settings_outlined,
              'Hesap ayarları',
              '/account/settings',
            ),
            item(Icons.help_outline, 'Yardım ve destek', '/account/help'),
            ListTile(
              leading: TonalIcon(
                Icons.logout,
                tone: tones.error,
                iconSize: 20,
                padding: AppSpacing.sm,
              ),
              title: Text('Çıkış yap', style: TextStyle(color: scheme.error)),
              onTap: () => _logout(context, ref),
            ),
          ]),
        ],
      ),
    );
  }
}

/// "İlan onayları" satırı; bekleyen ilan sayısı rozet olarak görünür.
class _PendingTile extends StatelessWidget {
  const _PendingTile({required this.count, required this.failed});

  /// Null: sayı henüz gelmedi ya da alınamadı.
  final int? count;
  final bool failed;

  @override
  Widget build(BuildContext context) {
    final large = isLargeText(context);
    final count = this.count;
    final summary = count == null
        ? (failed ? 'Sayı alınamadı' : null)
        : count > 0
        ? '$count ilan bekliyor'
        : 'Bekleyen ilan yok';
    return ListTile(
      leading: const TonalIcon(
        Icons.fact_check_outlined,
        iconSize: 20,
        padding: AppSpacing.sm,
      ),
      title: const Text('İlan onayları'),
      // Büyük yazıda rozet başlığı sıkıştırmasın: bilgi alt satıra geçer.
      subtitle: large && summary != null ? Text(summary) : null,
      trailing: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (count != null && count > 0 && !large) ...[
            Semantics(
              label: '$count bekleyen ilan',
              excludeSemantics: true,
              child: TonalLabel('$count', tone: context.tones.pending),
            ),
            const SizedBox(width: AppSpacing.sm),
          ],
          const Icon(Icons.chevron_right),
        ],
      ),
      onTap: () => context.push('/yonetim/onaylar'),
    );
  }
}
