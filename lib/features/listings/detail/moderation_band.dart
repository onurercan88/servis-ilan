import 'package:material_ui/material_ui.dart';

import '../../../core/config/app_config.dart';
import '../../../core/theme/app_theme.dart';
import '../../../core/utils/formatters.dart';
import '../../../models/models.dart';
import '../../../shared/widgets/common.dart';
import '../../../shared/widgets/moderation_widgets.dart';
import '../../../shared/widgets/tonal.dart';

/// İlan detayının üstündeki onay durumu bandı. Onaylanmamış ilanı yalnızca
/// sahibi ve yetkililer görebilir; bu yüzden herkese açık eylemler yoktur.
/// Beyaz yumuşak kart; durum, üstteki tonal etiketle (pastel zemin + simge +
/// metin) anlatılır.
class ModerationBand extends StatelessWidget {
  const ModerationBand({
    super.key,
    required this.listing,
    required this.isOwner,
    this.onResubmit,
  });

  final Listing listing;
  final bool isOwner;

  /// Onaylanmayan ilanda sahibine "Düzenle ve yeniden gönder" düğmesi çıkar.
  final VoidCallback? onResubmit;

  String get _reviewCaption {
    final reviewedAt = listing.reviewedAt;
    final reviewer = listing.reviewedByName;
    return [
      ?reviewer,
      if (reviewedAt != null) formatDate(reviewedAt),
    ].join(' · ');
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final status = listing.moderation;
    final reason = listing.rejectionReason;
    final caption = _reviewCaption;
    final days = AppConfig.listingLifetime.inDays;

    final children = <Widget>[
      Align(
        alignment: AlignmentDirectional.centerStart,
        child: TonalLabel(
          status.label,
          tone: moderationTone(context, status),
          icon: moderationIcon(status),
          style: theme.textTheme.titleMedium,
        ),
      ),
      const SizedBox(height: AppSpacing.md),
    ];

    switch (status) {
      case ModerationStatus.pending:
        children.addAll([
          Text(
            isOwner
                ? 'Ekibimiz ilanınızı inceliyor. Onaylanınca yayına girer ve '
                      '$days gün görünür.'
                : 'Bu ilan onay bekliyor. Yalnızca ilan sahibi ve yetkililer '
                      'görebilir.',
          ),
          const SizedBox(height: AppSpacing.sm),
          Text(
            'Onaya gönderildi: ${formatDate(listing.submittedAt)}',
            style: theme.textTheme.bodySmall?.copyWith(
              color: theme.colorScheme.onSurfaceVariant,
            ),
          ),
        ]);
      case ModerationStatus.rejected:
        children.addAll([
          if (reason != null && reason.isNotEmpty)
            RejectionNotice(reason, caption: caption.isEmpty ? null : caption),
          if (isOwner) ...[
            const SizedBox(height: AppSpacing.md),
            const Text('İlanı düzenleyip yeniden gönderebilirsiniz.'),
            if (onResubmit != null) ...[
              const SizedBox(height: AppSpacing.lg),
              FilledButton(
                onPressed: onResubmit,
                child: const ButtonLabel('Düzenle ve yeniden gönder'),
              ),
            ],
          ] else
            const Padding(
              padding: EdgeInsets.only(top: AppSpacing.md),
              child: Text(
                'Bu ilan yayında değil; yalnızca ilan sahibi ve yetkililer '
                'görebilir.',
              ),
            ),
        ]);
      case ModerationStatus.approved:
        return const SizedBox.shrink();
    }

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppSpacing.xl),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: children,
        ),
      ),
    );
  }
}
