import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/saved_search_providers.dart';
import '../../providers/search_provider.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/listing_card.dart';
import 'filter_sheet.dart';

class SearchScreen extends ConsumerStatefulWidget {
  const SearchScreen({super.key});

  @override
  ConsumerState<SearchScreen> createState() => _SearchScreenState();
}

class _SearchScreenState extends ConsumerState<SearchScreen> {
  late final _query = TextEditingController(
    text: ref.read(searchFilterProvider).query,
  );
  final _focus = FocusNode();

  @override
  void initState() {
    super.initState();
    // Sekme ilk kez ana sayfadaki arama kutusuyla açıldıysa odaklan.
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted && ref.read(searchFocusRequestProvider) > 0) {
        _focus.requestFocus();
      }
    });
  }

  @override
  void dispose() {
    _query.dispose();
    _focus.dispose();
    super.dispose();
  }

  void _update(SearchFilter filter) =>
      ref.read(searchFilterProvider.notifier).update(filter);

  void _openFilters() {
    _focus.unfocus();
    showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      useRootNavigator: true,
      builder: (_) => const FilterSheet(),
    );
  }

  /// Etkin filtreler; her biri tek tek kaldırılabilir.
  List<(String, SearchFilter Function())> _chips(SearchFilter filter) => [
    if (filter.type != null)
      (filter.type!.label, () => filter.copyWith(type: () => null)),
    if (filter.province != null)
      (filter.province!, () => filter.copyWith(province: () => null)),
    for (final district in filter.districts)
      (
        district,
        () => filter.copyWith(
          districts: filter.districts.where((d) => d != district).toList(),
        ),
      ),
    if (filter.vehicleType != null)
      (
        filter.vehicleType!.label,
        () => filter.copyWith(vehicleType: () => null),
      ),
    if (filter.capacity != null)
      (filter.capacity!.label, () => filter.copyWith(capacity: () => null)),
    if (filter.timeBand != null)
      (filter.timeBand!.label, () => filter.copyWith(timeBand: () => null)),
    if (filter.experience != null)
      (filter.experience!.label, () => filter.copyWith(experience: () => null)),
    if (filter.onlyNew)
      ('Yeni eklenenler', () => filter.copyWith(onlyNew: false)),
    if (filter.salaryMin != null || filter.salaryMax != null)
      (
        SalaryRange(min: filter.salaryMin, max: filter.salaryMax).label,
        () => filter.copyWith(salaryMin: () => null, salaryMax: () => null),
      ),
  ];

  @override
  Widget build(BuildContext context) {
    final filter = ref.watch(searchFilterProvider);
    // Sonuçlar, yazma durana kadar önceki süzgece aittir.
    final applied = ref.watch(appliedSearchFilterProvider);
    final results = ref.watch(searchResultsProvider);
    final chips = _chips(filter);
    final theme = Theme.of(context);

    ref.listen(searchFilterProvider, (_, next) {
      if (next.query != _query.text) _query.text = next.query;
    });
    ref.listen(searchFocusRequestProvider, (_, _) => _focus.requestFocus());

    return Scaffold(
      appBar: AppBar(title: const Text('İlan Ara')),
      body: Column(
        // Az sayıda süzgeç çipi varsa yatay kaydırma alanı içeriği kadar daralıp
        // ortalanmasın: sol kenarı sonuç sayısı ve kartlarla hizalı kalır.
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(
              AppSpacing.page,
              AppSpacing.xs,
              AppSpacing.page,
              AppSpacing.md,
            ),
            child: Row(
              children: [
                Expanded(
                  child: TextField(
                    controller: _query,
                    focusNode: _focus,
                    textInputAction: TextInputAction.search,
                    // Her tuş vuruşunda istek atılmaz: sonuçlar yazma
                    // durunca gelir, klavyedeki "ara" tuşu beklemeyi atlar.
                    onChanged: (value) => _update(
                      ref.read(searchFilterProvider).copyWith(query: value),
                    ),
                    onSubmitted: (_) =>
                        ref.read(appliedSearchFilterProvider.notifier).flush(),
                    onTapOutside: (_) => _focus.unfocus(),
                    decoration: InputDecoration(
                      hintText: 'İlan, ilçe veya güzergâh',
                      prefixIcon: const Icon(Icons.search),
                      suffixIcon: filter.query.isEmpty
                          ? null
                          : IconButton(
                              tooltip: 'Aramayı temizle',
                              onPressed: () =>
                                  _update(filter.copyWith(query: '')),
                              icon: const Icon(Icons.close),
                            ),
                    ),
                  ),
                ),
                const SizedBox(width: AppSpacing.sm),
                IconButton.filledTonal(
                  tooltip: 'Filtrele',
                  onPressed: _openFilters,
                  icon: Badge(
                    isLabelVisible: filter.activeCount > 0,
                    label: Text('${filter.activeCount}'),
                    child: const Icon(Icons.tune),
                  ),
                ),
              ],
            ),
          ),
          if (chips.isNotEmpty)
            SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              padding: const EdgeInsets.symmetric(horizontal: AppSpacing.page),
              child: Row(
                children: [
                  for (final (label, remove) in chips)
                    Padding(
                      padding: const EdgeInsets.only(right: AppSpacing.sm),
                      // Etkin filtre tonal mavidir: seçili çiple aynı dil.
                      child: InputChip(
                        label: Text(label),
                        color: WidgetStatePropertyAll(
                          theme.colorScheme.secondaryContainer,
                        ),
                        // Seçili çiple aynı dil: birincil renkli ince çerçeve.
                        side: BorderSide(color: theme.colorScheme.primary),
                        labelStyle: theme.textTheme.labelLarge?.copyWith(
                          color: theme.colorScheme.onSecondaryContainer,
                        ),
                        deleteIconColor: theme.colorScheme.onSecondaryContainer,
                        onDeleted: () => _update(remove()),
                        deleteButtonTooltipMessage: '$label filtresini kaldır',
                      ),
                    ),
                  TextButton(
                    onPressed: ref
                        .read(searchFilterProvider.notifier)
                        .clearFilters,
                    child: const Text('Temizle'),
                  ),
                ],
              ),
            ),
          if (filter.canAlert) _AlertButton(filter),
          Expanded(
            child: PullToRefresh(
              onRefresh: () => ref.refresh(searchResultsProvider.future),
              child: AsyncView(
                value: results,
                dataKey: applied,
                onRetry: () => ref.invalidate(searchResultsProvider),
                builder: (listings) {
                  if (listings.isEmpty) {
                    return SingleChildScrollView(
                      physics: const AlwaysScrollableScrollPhysics(),
                      child: EmptyState(
                        icon: Icons.search_off,
                        title: 'İlan bulunamadı',
                        message: 'Aramanızı veya filtreleri değiştirin.',
                        actionLabel: filter.activeCount > 0
                            ? 'Filtreleri temizle'
                            : null,
                        onAction: ref
                            .read(searchFilterProvider.notifier)
                            .clearFilters,
                      ),
                    );
                  }
                  return ListView.separated(
                    keyboardDismissBehavior:
                        ScrollViewKeyboardDismissBehavior.onDrag,
                    padding: const EdgeInsets.fromLTRB(
                      AppSpacing.page,
                      AppSpacing.xs,
                      AppSpacing.page,
                      AppSpacing.xxl,
                    ),
                    itemCount: listings.length + 1,
                    separatorBuilder: (_, _) =>
                        const SizedBox(height: AppSpacing.md),
                    itemBuilder: (context, index) => index == 0
                        ? Text(
                            '${listings.length} ilan bulundu',
                            style: theme.textTheme.labelLarge?.copyWith(
                              color: theme.colorScheme.onSurfaceVariant,
                            ),
                          )
                        : ListingCard(listings[index - 1]),
                  );
                },
              ),
            ),
          ),
        ],
      ),
    );
  }
}

/// Geçerli süzgeç için alarm kurar; kuruluysa ayarlardaki listeye götürür.
class _AlertButton extends ConsumerWidget {
  const _AlertButton(this.filter);

  final SearchFilter filter;

  /// Çift dokunuş ikinci kayıt isteği ya da ikinci giriş penceresi açmaz.
  Future<void> _save(BuildContext context, WidgetRef ref) =>
      ref.read(inFlightProvider).run(() async {
        if (ref.read(accountProvider) == null) {
          await showLoginSheet(
            context,
            'Yeni ilanlardan haber almak için giriş yapın.',
          );
          return;
        }
        try {
          await ref.read(savedSearchActionsProvider).create(filter);
          if (context.mounted) {
            showMessage(
              context,
              'Uyan yeni ilan yayınlanınca haber vereceğiz.',
            );
          }
        } catch (error) {
          if (context.mounted) showMessage(context, errorMessage(error));
        }
      }, key: 'saved-search:create');

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final saved =
        ref
            .watch(savedSearchesProvider)
            .value
            ?.any((s) => s.filter.sameAlert(filter)) ??
        false;
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: AppSpacing.sm),
      child: Align(
        alignment: AlignmentDirectional.centerStart,
        child: saved
            ? TextButton.icon(
                onPressed: () => context.push('/account/settings'),
                icon: const Icon(Icons.notifications_active),
                label: const Text('Haber vereceğiz · Yönet'),
              )
            : TextButton.icon(
                onPressed: () => _save(context, ref),
                icon: const Icon(Icons.notification_add_outlined),
                label: const Text('Bu arama için haber ver'),
              ),
      ),
    );
  }
}
