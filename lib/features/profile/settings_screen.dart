import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../providers/listing_providers.dart';
import '../../providers/session_provider.dart';
import '../../providers/settings_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/form_fields.dart';

class SettingsScreen extends ConsumerWidget {
  const SettingsScreen({super.key});

  Future<void> _deleteAccount(BuildContext context, WidgetRef ref) async {
    final router = GoRouter.of(context);
    final session = ref.read(sessionProvider.notifier);
    final revision = ref.read(dataRevisionProvider.notifier);
    final approved = await confirm(
      context,
      title: 'Hesabımı sil',
      message:
          'Hesabınız, ilanlarınız ve favorileriniz kalıcı olarak silinecek. '
          'Bu işlem geri alınamaz.',
      confirmLabel: 'Kalıcı olarak sil',
      destructive: true,
    );
    if (!approved) return;
    try {
      await session.deleteAccount();
      revision.bump();
      router.go('/welcome');
    } catch (error) {
      if (context.mounted) showMessage(context, errorMessage(error));
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final settings = ref.watch(settingsProvider);
    final controller = ref.read(settingsProvider.notifier);
    final signedIn = ref.watch(accountProvider) != null;
    final theme = Theme.of(context);

    return Scaffold(
      appBar: AppBar(title: const Text('Hesap Ayarları')),
      body: ListView(
        padding: const EdgeInsets.fromLTRB(
          AppSpacing.page,
          AppSpacing.sm,
          AppSpacing.page,
          AppSpacing.xxl,
        ),
        children: [
          const FieldLabel('Görünüm'),
          SingleChips<ThemeMode>(
            values: ThemeMode.values,
            labelOf: (mode) => switch (mode) {
              ThemeMode.system => 'Sistem',
              ThemeMode.light => 'Açık',
              ThemeMode.dark => 'Koyu',
            },
            selected: settings.themeMode,
            onChanged: (mode) =>
                controller.update(settings.copyWith(themeMode: mode)),
          ),
          const FieldLabel('Bildirim tercihleri'),
          Card(
            child: Column(
              children: [
                SwitchListTile.adaptive(
                  title: const Text('Yeni ve aramama uygun ilanlar'),
                  value: settings.notifyNewListings,
                  onChanged: (v) => controller.update(
                    settings.copyWith(notifyNewListings: v),
                  ),
                ),
                SwitchListTile.adaptive(
                  title: const Text('İlan süresi dolmak üzere'),
                  value: settings.notifyExpiry,
                  onChanged: (v) =>
                      controller.update(settings.copyWith(notifyExpiry: v)),
                ),
                SwitchListTile.adaptive(
                  title: const Text('İlanımla ilgili iletişim'),
                  value: settings.notifyContact,
                  onChanged: (v) =>
                      controller.update(settings.copyWith(notifyContact: v)),
                ),
              ],
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(
              AppSpacing.xs,
              AppSpacing.sm,
              AppSpacing.xs,
              0,
            ),
            child: Text(
              'Anlık bildirimler ilerideki sürümde açılacak.',
              style: theme.textTheme.bodyMedium?.copyWith(
                color: theme.colorScheme.onSurfaceVariant,
              ),
            ),
          ),
          const FieldLabel('Gizlilik'),
          Card(
            child: Column(
              children: [
                ListTile(
                  title: const Text('KVKK Aydınlatma Metni'),
                  trailing: const Icon(Icons.chevron_right),
                  onTap: () => context.push('/legal/privacy'),
                ),
                ListTile(
                  title: const Text('Kullanım Koşulları'),
                  trailing: const Icon(Icons.chevron_right),
                  onTap: () => context.push('/legal/terms'),
                ),
                if (signedIn)
                  ListTile(
                    title: Text(
                      'Hesabımı sil',
                      style: TextStyle(color: theme.colorScheme.error),
                    ),
                    onTap: () => _deleteAccount(context, ref),
                  ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
