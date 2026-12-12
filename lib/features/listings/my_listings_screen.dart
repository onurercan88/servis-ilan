import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/listing_providers.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/form_fields.dart';
import '../../shared/widgets/listing_card.dart';
import '../../shared/widgets/moderation_widgets.dart';
import 'owner_actions.dart';
import '../../shared/widgets/tonal.dart';

class MyListingsScreen extends ConsumerStatefulWidget {
  const MyListingsScreen({super.key, this.initialFilter});

  /// null: tümü.
  final ListingState? initialFilter;

  @override
  ConsumerState<MyListingsScreen> createState() => _MyListingsScreenState();
}

class _MyListingsScreenState extends ConsumerState<MyListingsScreen> {
  late ListingState? _filter = widget.initialFilter;

  /// Yerel takvim günü; UTC kurulur ki yaz saati gün sayısını bozmasın.
  static DateTime _day(DateTime date) {
    final local = date.toLocal();
    return DateTime.utc(local.year, local.month, local.day);
  }

  String _status(Listing listing, DateTime now) {
    final state = listing.stateAt(now);
    if (state == ListingState.pending) {
      return 'Onaya gönderildi · '
          '${formatRelativeDate(listing.submittedAt, now)}';
    }
    if (state != ListingState.active) return state.label;
    // Saat farkı değil takvim günü sayılır: yeni uzatılan ilan "14 gün" der.
    final days = _day(listing.expiresAt).difference(_day(now)).inDays;
    return days < 1
        ? 'Yayında · bugün sona eriyor'
        : 'Yayında · $days gün kaldı';
  }

  Widget _card(Listing listing, DateTime now) {
    final state = listing.stateAt(now);
    final scheme = Theme.of(context).colorScheme;
    final reason = listing.rejectionReason;
    final rejected = state == ListingState.rejected;
    return ListingCard(
      listing,
      footer: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Divider(height: AppSpacing.xxl),
          // Onaylanmayan ilanda sebep durum satırının yerini alır; rozet
          // kartın üstünde zaten "Onaylanmadı" der.
          if (rejected && reason != null && reason.isNotEmpty)
            RejectionNotice(reason, maxLines: 4)
          else
            TonalLabel(
              _status(listing, now),
              tone: listingStateTone(context, state),
            ),
          const SizedBox(height: AppSpacing.xs),
          Wrap(
            spacing: AppSpacing.xs,
            children: [
              TextButton(
                onPressed: () => context.push('/listing/${listing.id}/edit'),
                child: Text(rejected ? 'Düzenle ve yeniden gönder' : 'Düzenle'),
              ),
              // Onay bekleyen ya da onaylanmayan ilan henüz yayınlanmamıştır.
              if (canRenew(listing))
                TextButton(
                  onPressed: () => renewListing(context, ref, listing),
                  child: Text(
                    state == ListingState.active
                        ? 'Süreyi uzat'
                        : 'Yeniden yayınla',
                  ),
                ),
              if (state == ListingState.active)
                TextButton(
                  onPressed: () => unpublishListing(context, ref, listing),
                  child: const Text('Yayından kaldır'),
                ),
              TextButton(
                style: TextButton.styleFrom(foregroundColor: scheme.error),
                onPressed: () => deleteListing(context, ref, listing),
                child: const Text('Sil'),
              ),
            ],
          ),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final now = ref.watch(clockProvider)();
    return Scaffold(
      appBar: AppBar(title: const Text('İlanlarım')),
      body: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          // Durum çipleri tek satırda yatay kayar: altı çip dar ekranda üç satıra
          // sarılıp listenin dörtte birini kaplıyor ve listeyle kaymıyordu.
          Padding(
            padding: const EdgeInsets.only(
              top: AppSpacing.xs,
              bottom: AppSpacing.sm,
            ),
            child: SingleChips<ListingState?>(
              scrollPadding: const EdgeInsets.symmetric(
                horizontal: AppSpacing.page,
              ),
              values: const [null, ...ListingState.values],
              labelOf: (s) => switch (s) {
                null => 'Tümü',
                ListingState.active => 'Aktif',
                ListingState.pending => 'Onay bekleyen',
                ListingState.rejected => 'Onaylanmayan',
                ListingState.expired => 'Süresi dolan',
                ListingState.unpublished => 'Kaldırılan',
              },
              selected: _filter,
              onChanged: (value) => setState(() => _filter = value),
            ),
          ),
          Expanded(
            child: PullToRefresh(
              onRefresh: () => ref.refresh(myListingsProvider.future),
              child: AsyncView(
                value: ref.watch(myListingsProvider),
                dataKey: ref.watch(accountProvider)?.user.id,
                onRetry: () => ref.invalidate(myListingsProvider),
                builder: (all) {
                  final listings = all
                      .where(
                        (l) => _filter == null || l.stateAt(now) == _filter,
                      )
                      .toList();
                  if (listings.isEmpty) {
                    return const SingleChildScrollView(
                      physics: AlwaysScrollableScrollPhysics(),
                      child: EmptyState(
                        icon: Icons.post_add,
                        title: 'Bu bölümde ilanınız yok',
                      ),
                    );
                  }
                  return ListView.separated(
                    padding: const EdgeInsets.fromLTRB(
                      AppSpacing.page,
                      AppSpacing.sm,
                      AppSpacing.page,
                      AppSpacing.xxl,
                    ),
                    itemCount: listings.length,
                    separatorBuilder: (_, _) =>
                        const SizedBox(height: AppSpacing.md),
                    itemBuilder: (_, index) => _card(listings[index], now),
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
