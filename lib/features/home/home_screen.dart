import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/config/app_config.dart';
import '../../models/models.dart';
import '../../providers/listing_providers.dart';
import '../../providers/notification_provider.dart';
import '../../providers/search_provider.dart';
import '../../providers/session_provider.dart';
import '../../providers/settings_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/form_fields.dart';
import '../../shared/widgets/listing_card.dart';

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
                padding: const EdgeInsets.symmetric(vertical: 12),
                child: Text(emptyText),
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
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 24),
            children: [
              Row(
                children: [
                  const AppLogo(),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          AppConfig.appName,
                          style: theme.textTheme.titleLarge?.copyWith(
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                        InkWell(
                          onTap: () => _pickCity(context, ref),
                          child: Padding(
                            padding: const EdgeInsets.symmetric(vertical: 4),
                            child: Row(
                              mainAxisSize: MainAxisSize.min,
                              children: [
                                Icon(
                                  Icons.place,
                                  size: 16,
                                  color: theme.colorScheme.primary,
                                ),
                                const SizedBox(width: 2),
                                Flexible(
                                  child: Text(
                                    city,
                                    style: theme.textTheme.labelLarge?.copyWith(
                                      color: theme.colorScheme.primary,
                                    ),
                                  ),
                                ),
                                Icon(
                                  Icons.expand_more,
                                  size: 18,
                                  color: theme.colorScheme.primary,
                                  semanticLabel: 'Şehri değiştir',
                                ),
                              ],
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                  IconButton(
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
              const SizedBox(height: 12),
              _SearchBox(
                onTap: () {
                  _openSearch(context, ref, const SearchFilter());
                  ref.read(searchFocusRequestProvider.notifier).request();
                },
              ),
              const SizedBox(height: 16),
              _CategoryGrid(
                onSelected: (type) =>
                    _openSearch(context, ref, SearchFilter(type: type)),
              ),
              _section(
                ref,
                title: 'Yeni eklenen ilanlar',
                provider: latestListingsProvider,
                emptyText: 'Henüz ilan yok.',
                onSeeAll: () => _openSearch(context, ref, const SearchFilter()),
              ),
              _section(
                ref,
                title: 'Bulunduğun bölgedeki ilanlar',
                provider: cityListingsProvider,
                dataKey: city,
                emptyText: '$city için henüz ilan yok.',
                onSeeAll: () =>
                    _openSearch(context, ref, SearchFilter(province: city)),
              ),
              _section(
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

class _SearchBox extends StatelessWidget {
  const _SearchBox({required this.onTap});

  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Semantics(
      button: true,
      child: Card(
        child: InkWell(
          onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Row(
              children: [
                Icon(Icons.search, color: scheme.onSurfaceVariant),
                const SizedBox(width: 10),
                Expanded(
                  child: Text(
                    'İlan, ilçe veya güzergâh ara',
                    style: TextStyle(color: scheme.onSurfaceVariant),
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
            padding: const EdgeInsets.only(bottom: 8),
            child: IntrinsicHeight(
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  for (var i = start; i < start + columns; i++) ...[
                    if (i > start) const SizedBox(width: 8),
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
    final color = listingTypeColor(context, type);
    return Card(
      child: InkWell(
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 14),
          child: Column(
            mainAxisAlignment: MainAxisAlignment.center,
            children: [
              Icon(listingTypeIcon(type), color: color, size: 30),
              const SizedBox(height: 8),
              Text(
                type.label,
                textAlign: TextAlign.center,
                style: Theme.of(context).textTheme.labelMedium
                    ?.copyWith(fontWeight: FontWeight.w700),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
