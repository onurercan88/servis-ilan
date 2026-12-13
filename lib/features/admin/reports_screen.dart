import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/moderation_providers.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/listing_card.dart';
import 'reject_sheet.dart';

/// Açık şikâyeti olan onaylı ilanlar, en uzun süredir bekleyen önce.
/// Yetkili ilanı yayından kaldırır ya da şikâyeti kapatır. Şikâyet edenin
/// kimliği gösterilmez.
class ReportsScreen extends ConsumerWidget {
  const ReportsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return Scaffold(
      appBar: AppBar(title: const Text('Şikâyetler')),
      body: PullToRefresh(
        // Rozet de aynı listeyi sayar: ikisi birlikte yenilenir.
        onRefresh: () => Future.wait([
          ref.refresh(reportedListingsProvider.future),
          ref.refresh(reportedCountProvider.future),
        ]),
        child: AsyncView(
          value: ref.watch(reportedListingsProvider),
          dataKey: ref.watch(accountProvider)?.user.id,
          onRetry: () => ref.invalidate(reportedListingsProvider),
          builder: (rows) {
            if (rows.isEmpty) {
              return const SingleChildScrollView(
                physics: AlwaysScrollableScrollPhysics(),
                child: EmptyState(
                  icon: Icons.task_alt,
                  title: 'Açık şikâyet yok.',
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
              itemCount: rows.length,
              separatorBuilder: (_, _) => const SizedBox(height: AppSpacing.lg),
              itemBuilder: (_, index) => _ReportCard(
                rows[index],
                key: ValueKey(rows[index].listing.id),
              ),
            );
          },
        ),
      ),
    );
  }
}

class _ReportCard extends ConsumerStatefulWidget {
  const _ReportCard(this.row, {super.key});

  final ReportedListing row;

  @override
  ConsumerState<_ReportCard> createState() => _ReportCardState();
}

class _ReportCardState extends ConsumerState<_ReportCard> {
  /// İşlem sürerken çift dokunuşa karşı.
  var _busy = false;

  Future<void> _remove() async {
    final result = await showRemoveSheet(context, widget.row.listing);
    if (result == null || !mounted) return;
    if (result == true) {
      showMessage(context, 'İlan yayından kaldırıldı.');
      return;
    }
    // Başkası ilgilenmiş ya da ilan değişmiş: liste yenilenir.
    showMessage(context, errorMessage(result));
    ref.invalidate(reportedListingsProvider);
  }

  Future<void> _dismiss() async {
    final approved = await confirm(
      context,
      title: 'Şikâyeti kapat',
      message: 'İlan yayında kalır ve şikâyetler listeden çıkar.',
      confirmLabel: 'Kapat',
    );
    if (!approved || !mounted) return;
    setState(() => _busy = true);
    try {
      // Yalnızca ekranda görülenler kapanır: sonradan gelen açık kalır.
      await ref
          .read(moderationActionsProvider)
          .dismissReports(
            widget.row.listing.id,
            until: widget.row.reports.firstOrNull?.createdAt,
          );
      if (mounted) showMessage(context, 'Şikâyet kapatıldı.');
    } catch (error) {
      if (mounted) showMessage(context, errorMessage(error));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;
    final listing = widget.row.listing;
    final muted = theme.textTheme.bodySmall?.copyWith(
      color: scheme.onSurfaceVariant,
    );
    final hidden = widget.row.reportCount - widget.row.reports.length;

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppSpacing.xl),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Align(
              alignment: Alignment.centerLeft,
              child: TypeBadge(listing.type),
            ),
            const SizedBox(height: AppSpacing.md),
            Text(listing.title, style: theme.textTheme.titleMedium),
            const SizedBox(height: AppSpacing.xs),
            Text(
              '${listing.ownerName} · ${widget.row.reportCount} şikâyet',
              style: muted,
            ),
            for (final report in widget.row.reports) ...[
              const SizedBox(height: AppSpacing.md),
              Text(report.reason.label, style: theme.textTheme.titleSmall),
              if (report.note.isNotEmpty) Text(report.note),
              Text(formatDate(report.createdAt), style: muted),
            ],
            if (hidden > 0) ...[
              const SizedBox(height: AppSpacing.md),
              Text('$hidden şikâyet daha', style: muted),
            ],
            const SizedBox(height: AppSpacing.lg),
            FilledButton(
              style: FilledButton.styleFrom(
                backgroundColor: scheme.error,
                foregroundColor: scheme.onError,
              ),
              onPressed: _busy ? null : _remove,
              child: const ButtonLabel('Yayından kaldır'),
            ),
            const SizedBox(height: AppSpacing.sm),
            OutlinedButton(
              onPressed: () => context.push('/listing/${listing.id}'),
              child: const ButtonLabel('İlanı aç'),
            ),
            const SizedBox(height: AppSpacing.xs),
            TextButton(
              onPressed: _busy ? null : _dismiss,
              child: const ButtonLabel('Şikâyeti kapat'),
            ),
          ],
        ),
      ),
    );
  }
}
