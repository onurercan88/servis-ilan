import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/moderation_providers.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/listing_card.dart';
import '../../shared/widgets/tonal.dart';
import 'admin_format.dart';

/// Onay bekleyen ilanlar, en eskiden yeniye.
class PendingListingsScreen extends ConsumerWidget {
  const PendingListingsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final now = ref.watch(clockProvider)();
    final theme = Theme.of(context);

    return Scaffold(
      appBar: AppBar(title: const Text('İlan onayları')),
      body: PullToRefresh(
        // Rozet de aynı kuyruğu sayar: ikisi birlikte yenilenir.
        onRefresh: () => Future.wait([
          ref.refresh(pendingListingsProvider.future),
          ref.refresh(pendingCountProvider.future),
        ]),
        child: AsyncView(
          value: ref.watch(pendingListingsProvider),
          dataKey: ref.watch(accountProvider)?.user.id,
          onRetry: () => ref.invalidate(pendingListingsProvider),
          builder: (listings) {
            if (listings.isEmpty) {
              return const SingleChildScrollView(
                physics: AlwaysScrollableScrollPhysics(),
                child: EmptyState(
                  icon: Icons.task_alt,
                  title: 'Bekleyen ilan yok. Hepsi incelendi.',
                ),
              );
            }
            return ListView.separated(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.fromLTRB(
                AppSpacing.page,
                AppSpacing.sm,
                AppSpacing.page,
                AppSpacing.xxl,
              ),
              // Üstteki özet satırı + ilanlar.
              itemCount: listings.length + 1,
              separatorBuilder: (_, _) => const SizedBox(height: AppSpacing.lg),
              itemBuilder: (_, index) {
                if (index == 0) {
                  return Padding(
                    padding: const EdgeInsets.symmetric(
                      horizontal: AppSpacing.xs,
                    ),
                    child: Text(
                      '${listings.length} ilan onay bekliyor · '
                      'en eski gönderim en üstte',
                      style: theme.textTheme.bodyMedium?.copyWith(
                        color: theme.colorScheme.onSurfaceVariant,
                      ),
                    ),
                  );
                }
                return _PendingCard(listings[index - 1], now: now);
              },
            );
          },
        ),
      ),
    );
  }
}

class _PendingCard extends StatelessWidget {
  const _PendingCard(this.listing, {required this.now});

  final Listing listing;
  final DateTime now;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Card(
      child: InkWell(
        onTap: () => context.push('/yonetim/onaylar/${listing.id}'),
        child: Padding(
          padding: const EdgeInsets.all(AppSpacing.xl),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Align(
                alignment: Alignment.centerLeft,
                child: TypeBadge(listing.type),
              ),
              const SizedBox(height: AppSpacing.md),
              Text(
                listing.title,
                maxLines: 3,
                overflow: TextOverflow.ellipsis,
                style: theme.textTheme.titleMedium,
              ),
              const SizedBox(height: AppSpacing.md),
              MetaLine(
                listing.companyId != null
                    ? Icons.business_outlined
                    : Icons.person_outline,
                'Gönderen: ${listing.ownerName}',
              ),
              const SizedBox(height: AppSpacing.xs),
              MetaLine(Icons.place_outlined, listing.area.summary),
              const SizedBox(height: AppSpacing.lg),
              // Bekleme süresi tonal etiketle; ayırıcı çizgi yerine boşluk.
              Row(
                children: [
                  Expanded(
                    child: Align(
                      alignment: Alignment.centerLeft,
                      child: TonalLabel(
                        formatSubmitted(listing.submittedAt, now),
                        tone: context.tones.pending,
                        icon: Icons.schedule_rounded,
                      ),
                    ),
                  ),
                  const SizedBox(width: AppSpacing.sm),
                  Icon(
                    Icons.chevron_right,
                    color: theme.colorScheme.onSurfaceVariant,
                    semanticLabel: 'İncele',
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}
