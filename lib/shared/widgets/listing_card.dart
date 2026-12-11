import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';

IconData listingTypeIcon(ListingType type) => switch (type) {
  ListingType.vehicleWanted => Icons.airport_shuttle_outlined,
  ListingType.driverWanted => Icons.person_search_outlined,
  ListingType.hostessWanted => Icons.group_add_outlined,
  ListingType.vehicleSeeking => Icons.directions_bus_filled_outlined,
  ListingType.driverSeeking => Icons.badge_outlined,
  ListingType.hostessSeeking => Icons.support_agent_outlined,
};

/// Arayan ilanlar mavi, iş arayan ilanlar yeşil tonda.
Color listingTypeColor(BuildContext context, ListingType type) {
  final isDark = Theme.of(context).brightness == Brightness.dark;
  if (type.isWanted) return Theme.of(context).colorScheme.primary;
  return isDark ? const Color(0xFF63D3B4) : const Color(0xFF0B6E5A);
}

class TypeBadge extends StatelessWidget {
  const TypeBadge(this.type, {super.key});

  final ListingType type;

  @override
  Widget build(BuildContext context) {
    final color = listingTypeColor(context, type);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.12),
        borderRadius: BorderRadius.circular(8),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(listingTypeIcon(type), size: 16, color: color),
          const SizedBox(width: 5),
          Flexible(
            child: Text(
              type.label,
              style: Theme.of(context).textTheme.labelMedium
                  ?.copyWith(color: color, fontWeight: FontWeight.w700),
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
        const SizedBox(width: 6),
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

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final now = ref.watch(clockProvider)();
    final route = listing.route;
    final vehicle = listing.details.vehicleType;

    return Card(
      child: InkWell(
        onTap: onTap ?? () => context.push('/listing/${listing.id}'),
        child: Padding(
          padding: const EdgeInsets.all(14),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    child: Align(
                      alignment: Alignment.centerLeft,
                      child: TypeBadge(listing.type),
                    ),
                  ),
                  if (listing.isFeatured) ...[
                    const Icon(
                      Icons.star_rounded,
                      size: 18,
                      color: AppColors.featured,
                      semanticLabel: 'Öne çıkan',
                    ),
                    const SizedBox(width: 6),
                  ],
                  Text(
                    formatRelativeDate(listing.publishedAt, now),
                    style: theme.textTheme.labelMedium?.copyWith(
                      color: theme.colorScheme.onSurfaceVariant,
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              Text(
                listing.title,
                maxLines: 2,
                overflow: TextOverflow.ellipsis,
                style: theme.textTheme.titleMedium?.copyWith(
                  fontWeight: FontWeight.w700,
                ),
              ),
              const SizedBox(height: 8),
              MetaLine(
                listing.companyId != null
                    ? Icons.business_outlined
                    : Icons.person_outline,
                listing.ownerName,
              ),
              const SizedBox(height: 4),
              MetaLine(Icons.place_outlined, listing.area.summary),
              if (route != null) ...[
                const SizedBox(height: 4),
                MetaLine(Icons.alt_route, route),
              ],
              const SizedBox(height: 4),
              Wrap(
                spacing: 16,
                runSpacing: 4,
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
          padding: const EdgeInsets.only(bottom: 10),
          child: ListingCard(listing),
        ),
    ],
  );
}
