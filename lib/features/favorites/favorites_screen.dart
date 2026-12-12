import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/favorites_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/listing_card.dart';
import '../../shared/widgets/tonal.dart';

class FavoritesScreen extends ConsumerWidget {
  const FavoritesScreen({super.key});

  /// Süresi dolan ya da kaldırılan ilan yayındaymış gibi görünmesin.
  Widget? _inactiveNote(BuildContext context, Listing listing, DateTime now) {
    final state = listing.stateAt(now);
    if (state == ListingState.active) return null;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const SizedBox(height: AppSpacing.md),
        TonalLabel(state.label, tone: listingStateTone(context, state)),
      ],
    );
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final now = ref.watch(clockProvider)();
    return Scaffold(
      appBar: AppBar(title: const Text('Favorilerim')),
      body: PullToRefresh(
        onRefresh: () {
          ref.invalidate(favoriteIdsProvider);
          return ref.refresh(favoriteListingsProvider.future);
        },
        child: AsyncView(
          value: ref.watch(favoriteListingsProvider),
          onRetry: () {
            // Hata favori kimliklerinden geliyorsa onlar da yeniden istenir.
            ref.invalidate(favoriteIdsProvider);
            ref.invalidate(favoriteListingsProvider);
          },
          builder: (listings) => listings.isEmpty
              ? const SingleChildScrollView(
                  physics: AlwaysScrollableScrollPhysics(),
                  child: EmptyState(
                    icon: Icons.favorite_border,
                    title: 'Henüz favoriniz yok',
                    message: 'İlan detayındaki kalp simgesine dokunun.',
                  ),
                )
              : SingleChildScrollView(
                  physics: const AlwaysScrollableScrollPhysics(),
                  padding: const EdgeInsets.fromLTRB(
                    AppSpacing.page,
                    AppSpacing.sm,
                    AppSpacing.page,
                    AppSpacing.xxl,
                  ),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      for (final listing in listings)
                        Padding(
                          padding: const EdgeInsets.only(bottom: AppSpacing.md),
                          child: ListingCard(
                            listing,
                            footer: _inactiveNote(context, listing, now),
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
