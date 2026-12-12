import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../models/models.dart';
import 'tonal.dart';

/// Onay durumunun yazı ve simge rengi. Hem pastel zeminin hem de düz yüzeyin
/// üstünde okunur (>= 4,5:1).
Color moderationColor(BuildContext context, ModerationStatus status) =>
    moderationTone(context, status).onContainer;

IconData moderationIcon(ModerationStatus status) => switch (status) {
  ModerationStatus.pending => Icons.hourglass_top_rounded,
  ModerationStatus.approved => Icons.check_circle_outline,
  ModerationStatus.rejected => Icons.cancel_outlined,
};

/// "Onay bekliyor" / "Onaylanmadı" rozeti. Onaylı ve yayın durumuna bağlı
/// diğer durumlarda (yayında, süresi doldu...) hiçbir şey çizmez.
class ModerationBadge extends StatelessWidget {
  const ModerationBadge(this.state, {super.key});

  /// İlanın onay durumundan: onaylıysa rozet çizilmez.
  ModerationBadge.listing(Listing listing, {super.key})
    : state = switch (listing.moderation) {
        ModerationStatus.pending => ListingState.pending,
        ModerationStatus.rejected => ListingState.rejected,
        ModerationStatus.approved => null,
      };

  final ListingState? state;

  ModerationStatus? get _status => switch (state) {
    ListingState.pending => ModerationStatus.pending,
    ListingState.rejected => ModerationStatus.rejected,
    _ => null,
  };

  @override
  Widget build(BuildContext context) {
    final status = _status;
    if (status == null) return const SizedBox.shrink();
    final tone = moderationTone(context, status);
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
            moderationIcon(status),
            size: BadgeMetrics.iconSize,
            color: tone.onContainer,
          ),
          const SizedBox(width: 6),
          Flexible(
            child: Text(
              status.label,
              style: Theme.of(context).textTheme.labelMedium
                  ?.copyWith(color: tone.onContainer),
            ),
          ),
        ],
      ),
    );
  }
}

/// Onaylanmama sebebi. İlan sahibine ve yetkililere gösterilir.
class RejectionNotice extends StatelessWidget {
  const RejectionNotice(this.reason, {super.key, this.caption, this.maxLines});

  final String reason;

  /// Sebebin altındaki küçük not (kararı veren, tarih).
  final String? caption;

  /// Verilirse sebep bu kadar satırda kesilir (liste kartlarında).
  final int? maxLines;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    // Pastel kırmızı zemin: sebep metni de zeminin koyu yazı rengindedir, bu
    // yüzden her iki temada >= 4,5:1 kalır.
    final tone = context.tones.rejected;
    return Container(
      width: double.infinity,
      padding: const EdgeInsets.all(AppSpacing.lg),
      decoration: BoxDecoration(
        color: tone.container,
        borderRadius: AppRadius.inputBorder,
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            'Onaylanmama sebebi',
            style: theme.textTheme.labelMedium?.copyWith(
              color: tone.onContainer,
            ),
          ),
          const SizedBox(height: AppSpacing.xs),
          Text(
            reason,
            maxLines: maxLines,
            overflow: maxLines == null ? null : TextOverflow.ellipsis,
            style: theme.textTheme.bodyMedium?.copyWith(
              color: tone.onContainer,
            ),
          ),
          if (caption != null) ...[
            const SizedBox(height: AppSpacing.sm),
            Text(
              caption!,
              style: theme.textTheme.bodySmall?.copyWith(
                color: tone.onContainer,
              ),
            ),
          ],
        ],
      ),
    );
  }
}
