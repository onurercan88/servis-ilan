import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/listing_providers.dart';
import '../../providers/notification_provider.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';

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

    Widget item(IconData icon, String title, String path, {String? trailing}) =>
        ListTile(
          leading: Icon(icon),
          title: Text(title),
          // Büyük yazıda sağdaki bilgi başlığı sıkıştırıp kelimeyi bölmesin.
          subtitle: trailing != null && isLargeText(context)
              ? Text(trailing)
              : null,
          trailing: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (trailing != null && !isLargeText(context)) Text(trailing),
              const Icon(Icons.chevron_right),
            ],
          ),
          onTap: () => context.push(path),
        );

    Widget group(List<Widget> children) => Padding(
      padding: const EdgeInsets.only(bottom: 12),
      child: Card(child: Column(children: children)),
    );

    if (account == null) {
      return Scaffold(
        appBar: AppBar(title: const Text('Hesabım')),
        body: ListView(
          padding: const EdgeInsets.all(16),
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

    return Scaffold(
      appBar: AppBar(title: const Text('Hesabım')),
      body: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          Card(
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: Row(
                children: [
                  UserAvatar(
                    name: account.displayName,
                    imageUrl: account.imageUrl,
                    radius: 30,
                    isCompany: account.company != null,
                  ),
                  const SizedBox(width: 14),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          account.displayName,
                          style: theme.textTheme.titleMedium?.copyWith(
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        Text(account.user.role.label),
                        Text(
                          formatPhone(account.user.phone),
                          style: theme.textTheme.bodySmall,
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            ),
          ),
          const SizedBox(height: 12),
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
              leading: Icon(Icons.logout, color: theme.colorScheme.error),
              title: Text(
                'Çıkış yap',
                style: TextStyle(color: theme.colorScheme.error),
              ),
              onTap: () => _logout(context, ref),
            ),
          ]),
        ],
      ),
    );
  }
}
