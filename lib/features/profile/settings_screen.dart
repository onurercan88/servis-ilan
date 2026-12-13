import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../models/models.dart';
import '../../core/theme/app_theme.dart';
import '../../providers/listing_providers.dart';
import '../../providers/saved_search_providers.dart';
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
          if (signedIn) ...[
            const FieldLabel('Haber verilecek aramalar'),
            const _SavedSearches(),
          ],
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

class _SavedSearches extends ConsumerWidget {
  const _SavedSearches();

  Future<void> _delete(BuildContext context, WidgetRef ref, String id) async {
    try {
      await ref.read(savedSearchActionsProvider).delete(id);
    } catch (error) {
      if (context.mounted) showMessage(context, errorMessage(error));
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final searches = ref.watch(savedSearchesProvider);
    final enabled = ref.watch(
      settingsProvider.select((s) => s.notifyNewListings),
    );
    final theme = Theme.of(context);
    Widget note(String text) => Padding(
      padding: const EdgeInsets.fromLTRB(
        AppSpacing.xs,
        AppSpacing.sm,
        AppSpacing.xs,
        0,
      ),
      child: Text(
        text,
        style: theme.textTheme.bodyMedium?.copyWith(
          color: theme.colorScheme.onSurfaceVariant,
        ),
      ),
    );

    if (searches.hasError) return note(errorMessage(searches.error!));
    final items = searches.value;
    if (items == null) return const LinearProgressIndicator();
    if (items.isEmpty) {
      return note(
        'İlan Ara ekranında süzgeç seçip “Bu arama için haber ver” '
        'düğmesine basın. En fazla $maxSavedSearches arama kaydedilir.',
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Card(
          child: Column(
            children: [
              for (final search in items)
                ListTile(
                  key: ValueKey(search.id),
                  title: Text(search.filter.summary),
                  trailing: IconButton(
                    tooltip: 'Aramayı sil',
                    icon: const Icon(Icons.delete_outline),
                    onPressed: () => _delete(context, ref, search.id),
                  ),
                ),
            ],
          ),
        ),
        if (!enabled)
          note(
            'Bildirimleri görmek için “Yeni ve aramama uygun ilanlar” '
            'açık olmalı.',
          ),
      ],
    );
  }
}
