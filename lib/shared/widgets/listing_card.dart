import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import 'common.dart';
import 'moderation_widgets.dart';
import 'tonal.dart';

IconData listingTypeIcon(ListingType type) => switch (type) {
  ListingType.vehicleWanted => Icons.airport_shuttle_outlined,
  ListingType.driverWanted => Icons.person_search_outlined,
  ListingType.hostessWanted => Icons.group_add_outlined,
  ListingType.vehicleSeeking => Icons.directions_bus_filled_outlined,
  ListingType.driverSeeking => Icons.badge_outlined,
  ListingType.hostessSeeking => Icons.support_agent_outlined,
};

/// Arayan ilanlar mavi, iş arayan ilanlar yeşilimsi (tertiary) tonda. Simge ve
/// yazı rengi olarak yüzeyin üstünde okunur (>= 4,5:1).
Color listingTypeColor(BuildContext context, ListingType type) {
  final scheme = Theme.of(context).colorScheme;
  return type.isWanted ? scheme.primary : scheme.tertiary;
}

class TypeBadge extends StatelessWidget {
  const TypeBadge(this.type, {super.key});

  final ListingType type;

  @override
  Widget build(BuildContext context) {
    final tone = listingTypeTone(context, type);
    return Container(
      padding: BadgeMetrics.padding,
      decoration: BoxDecoration(
        color: tone.container,
        borderRadius: AppRadius.pillBorder,
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(
            listingTypeIcon(type),
            size: BadgeMetrics.iconSize,
            color: tone.onContainer,
          ),
          const SizedBox(width: 6),
          Flexible(
            child: Text(
              type.label,
              style: Theme.of(context).textTheme.labelMedium
                  ?.copyWith(color: tone.onContainer),
            ),
          ),
        ],
      ),
    );
  }
}

/// İkon + metin satırı.
class MetaLine extends StatelessWidget {
  const MetaLine(this.icon, this.text, {super.key});

  final IconData icon;
  final String text;

  @override
  Widget build(BuildContext context) {
    final color = Theme.of(context).colorScheme.onSurfaceVariant;
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(icon, size: 16, color: color),
        const SizedBox(width: AppSpacing.sm),
        Flexible(
          child: Text(
            text,
            maxLines: 2,
            overflow: TextOverflow.ellipsis,
            style: Theme.of(context).textTheme.bodyMedium
                ?.copyWith(color: color),
          ),
        ),
      ],
    );
  }
}

class ListingCard extends ConsumerWidget {
  const ListingCard(this.listing, {super.key, this.footer, this.onTap});

  final Listing listing;

  /// İlanlarım ekranındaki yönetim düğmeleri gibi ek alan.
  final Widget? footer;

  /// Verilmezse ilan detayı açılır.
  final VoidCallback? onTap;

  /// Rozetler, öne çıkan simgesi ve tarih. Büyük yazıda tarih rozetlerin
  /// altına iner: yan yana sığmaz.
  Widget _header(BuildContext context, ThemeData theme, DateTime now) {
    final badges = Wrap(
      spacing: AppSpacing.sm,
      runSpacing: AppSpacing.sm,
      children: [
        TypeBadge(listing.type),
        if (listing.moderation != ModerationStatus.approved)
          ModerationBadge.listing(listing),
      ],
    );
    // Öne çıkan simgesi pastel şeftali bir dairenin içinde; koyu temada da
    // tonal çift sayesinde okunur (düz AppColors.featured koyuda sönük kalır).
    final featuredTone = context.tones.featured;
    final star = listing.isFeatured
        ? BadgeRowSlot(
            child: DecoratedBox(
              decoration: BoxDecoration(
                color: featuredTone.container,
                shape: BoxShape.circle,
              ),
              child: Padding(
                padding: const EdgeInsets.all(4),
                child: Icon(
                  Icons.star_rounded,
                  size: 16,
                  color: featuredTone.onContainer,
                  semanticLabel: 'Öne çıkan',
                ),
              ),
            ),
          )
        : null;
    final date = Text(
      // Onay beklerken yayın tarihi yoktur: gönderilme günü.
      formatRelativeDate(
        listing.moderation == ModerationStatus.approved
            ? listing.publishedAt
            : listing.submittedAt,
        now,
      ),
      style: theme.textTheme.labelMedium?.copyWith(
        color: theme.colorScheme.onSurfaceVariant,
      ),
    );
    if (isLargeText(context)) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Expanded(child: badges),
              if (star != null) ...[const SizedBox(width: AppSpacing.sm), star],
            ],
          ),
          const SizedBox(height: AppSpacing.sm),
          date,
        ],
      );
    }
    return Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Expanded(child: badges),
        if (star != null) ...[star, const SizedBox(width: AppSpacing.sm)],
        // Tarih, rozetin (ilk satırının) dikey ortasında durur.
        BadgeRowSlot(child: date),
      ],
    );
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final now = ref.watch(clockProvider)();
    final route = listing.route;
    final vehicle = listing.details.vehicleType;

    // Kenarlık yok: kart tema gölgesi (açık) ya da bir ton açık yüzey (koyu)
    // ile ayrışır.
    return Card(
      child: InkWell(
        borderRadius: AppRadius.cardBorder,
        onTap: onTap ?? () => context.push('/listing/${listing.id}'),
        child: Padding(
          padding: const EdgeInsets.all(AppSpacing.lg + 2),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              _header(context, theme, now),
              const SizedBox(height: AppSpacing.md),
              Text(
                listing.title,
                maxLines: 2,
                overflow: TextOverflow.ellipsis,
                style: theme.textTheme.titleMedium,
              ),
              const SizedBox(height: AppSpacing.sm),
              MetaLine(
                listing.companyId != null
                    ? Icons.business_outlined
                    : Icons.person_outline,
                listing.ownerName,
              ),
              const SizedBox(height: AppSpacing.xs + 2),
              MetaLine(Icons.place_outlined, listing.area.summary),
              if (route != null) ...[
                const SizedBox(height: AppSpacing.xs + 2),
                MetaLine(Icons.alt_route, route),
              ],
              const SizedBox(height: AppSpacing.xs + 2),
              Wrap(
                spacing: AppSpacing.lg,
                runSpacing: AppSpacing.xs + 2,
                children: [
                  MetaLine(
                    Icons.schedule,
                    formatTimeRange(
                      listing.content.startMinute,
                      listing.content.endMinute,
                    ),
                  ),
                  if (vehicle != null)
                    MetaLine(Icons.directions_bus_outlined, vehicle.label),
                ],
              ),
              ?footer,
            ],
          ),
        ),
      ),
    );
  }
}

/// Aralarında boşluk olan ilan kartları.
class ListingColumn extends StatelessWidget {
  const ListingColumn(this.listings, {super.key});

  final List<Listing> listings;

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      for (final listing in listings)
        Padding(
          padding: const EdgeInsets.only(bottom: AppSpacing.md),
          child: ListingCard(listing),
        ),
    ],
  );
}
