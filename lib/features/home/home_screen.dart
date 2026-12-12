import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/config/app_config.dart';
import '../../core/theme/app_theme.dart';
import '../../models/models.dart';
import '../../providers/listing_providers.dart';
import '../../providers/notification_provider.dart';
import '../../providers/search_provider.dart';
import '../../providers/session_provider.dart';
import '../../providers/settings_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/form_fields.dart';
import '../../shared/widgets/listing_card.dart';
import '../../shared/widgets/tonal.dart';

class HomeScreen extends ConsumerWidget {
  const HomeScreen({super.key});

  void _openSearch(BuildContext context, WidgetRef ref, SearchFilter filter) {
    ref.read(searchFilterProvider.notifier).start(filter);
    context.go('/search');
  }

  Future<void> _pickCity(BuildContext context, WidgetRef ref) async {
    final result = await showSelectionSheet(
      context,
      title: 'Şehir seçin',
      items: sortedProvinces,
      selected: {ref.read(selectedCityProvider)},
    );
    if (result == null || result.isEmpty) return;
    await ref
        .read(settingsProvider.notifier)
        .update(ref.read(settingsProvider).copyWith(city: result.first));
  }

  Widget _section(
    BuildContext context,
    WidgetRef ref, {
    required String title,
    required FutureProvider<List<Listing>> provider,
    required String emptyText,
    VoidCallback? onSeeAll,
    String? dataKey,
  }) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      SectionHeader(title, onSeeAll: onSeeAll),
      AsyncView(
        value: ref.watch(provider),
        dataKey: dataKey,
        onRetry: () => ref.invalidate(provider),
        builder: (listings) => listings.isEmpty
            ? Padding(
                padding: const EdgeInsets.symmetric(vertical: AppSpacing.md),
                child: Text(
                  emptyText,
                  style: Theme.of(context).textTheme.bodyMedium?.copyWith(
                    color: Theme.of(context).colorScheme.onSurfaceVariant,
                  ),
                ),
              )
            : ListingColumn(listings),
      ),
    ],
  );

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final city = ref.watch(selectedCityProvider);
    final unread = ref.watch(unreadCountProvider);

    return Scaffold(
      body: SafeArea(
        child: PullToRefresh(
          onRefresh: () {
            ref.read(dataRevisionProvider.notifier).bump();
            return ref.read(latestListingsProvider.future);
          },
          child: ListView(
            padding: const EdgeInsets.fromLTRB(
              AppSpacing.page,
              AppSpacing.sm,
              AppSpacing.page,
              AppSpacing.xxl,
            ),
            children: [
              Row(
                children: [
                  const AppLogo(),
                  const SizedBox(width: AppSpacing.md),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          AppConfig.appName,
                          style: theme.textTheme.titleLarge,
                        ),
                        const SizedBox(height: AppSpacing.xs),
                        _CityPicker(
                          city: city,
                          onTap: () => _pickCity(context, ref),
                        ),
                      ],
                    ),
                  ),
                  IconButton.filledTonal(
                    tooltip: 'Bildirimler',
                    onPressed: () => ref.read(sessionProvider).isSignedIn
                        ? context.push('/notifications')
                        : showLoginSheet(
                            context,
                            'Bildirimler için giriş yapın.',
                          ),
                    icon: Badge(
                      isLabelVisible: unread > 0,
                      label: Text('$unread'),
                      child: const Icon(Icons.notifications_outlined),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: AppSpacing.lg),
              _SearchBox(
                onTap: () {
                  _openSearch(context, ref, const SearchFilter());
                  ref.read(searchFocusRequestProvider.notifier).request();
                },
              ),
              const SizedBox(height: AppSpacing.xl),
              _CategoryGrid(
                onSelected: (type) =>
                    _openSearch(context, ref, SearchFilter(type: type)),
              ),
              _section(
                context,
                ref,
                title: 'Yeni eklenen ilanlar',
                provider: latestListingsProvider,
                emptyText: 'Henüz ilan yok.',
                onSeeAll: () => _openSearch(context, ref, const SearchFilter()),
              ),
              _section(
                context,
                ref,
                title: 'Bulunduğun bölgedeki ilanlar',
                provider: cityListingsProvider,
                dataKey: city,
                emptyText: '$city için henüz ilan yok.',
                onSeeAll: () =>
                    _openSearch(context, ref, SearchFilter(province: city)),
              ),
              _section(
                context,
                ref,
                title: 'Öne çıkan ilanlar',
                provider: featuredListingsProvider,
                emptyText: 'Öne çıkan ilan bulunmuyor.',
              ),
            ],
          ),
        ),
      ),
    );
  }
}

/// Şehir seçici: tonal hap. Asgari 44 yükseklik dokunma hedefidir; yazı
/// büyüyünce hap de büyür.
class _CityPicker extends StatelessWidget {
  const _CityPicker({required this.city, required this.onTap});

  final String city;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final color = theme.colorScheme.onSecondaryContainer;
    return Material(
      color: theme.colorScheme.secondaryContainer,
      shape: const StadiumBorder(),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: ConstrainedBox(
          constraints: const BoxConstraints(minHeight: 44),
          child: Padding(
            padding: const EdgeInsets.symmetric(
              horizontal: AppSpacing.md + 2,
              vertical: AppSpacing.xs,
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(Icons.place, size: 16, color: color),
                const SizedBox(width: AppSpacing.xs),
                Flexible(
                  child: Text(
                    city,
                    style: theme.textTheme.labelLarge?.copyWith(color: color),
                  ),
                ),
                const SizedBox(width: 2),
                Icon(
                  Icons.expand_more,
                  size: 18,
                  color: color,
                  semanticLabel: 'Şehri değiştir',
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _SearchBox extends StatelessWidget {
  const _SearchBox({required this.onTap});

  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;
    return Semantics(
      button: true,
      child: Card(
        child: InkWell(
          onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.symmetric(
              horizontal: AppSpacing.xl,
              vertical: AppSpacing.lg,
            ),
            child: Row(
              children: [
                Icon(Icons.search, color: scheme.primary),
                const SizedBox(width: AppSpacing.md),
                Expanded(
                  child: Text(
                    'İlan, ilçe veya güzergâh ara',
                    style: theme.textTheme.bodyLarge?.copyWith(
                      color: scheme.onSurfaceVariant,
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _CategoryGrid extends StatelessWidget {
  const _CategoryGrid({required this.onSelected});

  final ValueChanged<ListingType> onSelected;

  @override
  Widget build(BuildContext context) {
    // Büyük yazı boyutunda iki sütuna düş.
    final columns = MediaQuery.textScalerOf(context).scale(10) > 13 ? 2 : 3;
    const types = ListingType.values;

    return Column(
      children: [
        for (var start = 0; start < types.length; start += columns)
          Padding(
            padding: const EdgeInsets.only(bottom: AppSpacing.md),
            child: IntrinsicHeight(
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  for (var i = start; i < start + columns; i++) ...[
                    if (i > start) const SizedBox(width: AppSpacing.md),
                    Expanded(
                      child: i < types.length
                          ? _CategoryTile(
                              type: types[i],
                              onTap: () => onSelected(types[i]),
                            )
                          : const SizedBox(),
                    ),
                  ],
                ],
              ),
            ),
          ),
      ],
    );
  }
}

class _CategoryTile extends StatelessWidget {
  const _CategoryTile({required this.type, required this.onTap});

  final ListingType type;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: InkWell(
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.symmetric(
            horizontal: AppSpacing.sm,
            vertical: AppSpacing.lg,
          ),
          child: Column(
            mainAxisAlignment: MainAxisAlignment.center,
            children: [
              TonalIcon(
                listingTypeIcon(type),
                tone: listingTypeTone(context, type),
                iconSize: 28,
              ),
              const SizedBox(height: AppSpacing.md),
              Text(
                type.label,
                textAlign: TextAlign.center,
                style: Theme.of(context).textTheme.labelMedium,
              ),
            ],
          ),
        ),
      ),
    );
  }
}
