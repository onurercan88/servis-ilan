import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/config/app_config.dart';
import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/listing_providers.dart';
import '../../providers/moderation_providers.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/listing_card.dart';
import '../../shared/widgets/tonal.dart';
import '../listings/listing_info.dart';
import 'admin_format.dart';
import 'reject_sheet.dart';

/// Yetkilinin ilanı incelediği, onayladığı ya da reddettiği ekran. İlan sahibinin
/// telefon numarası bilerek gösterilmez; yalnızca iletişim tercihi görünür.
class ListingReviewScreen extends ConsumerStatefulWidget {
  const ListingReviewScreen({super.key, required this.listingId});

  final String listingId;

  @override
  ConsumerState<ListingReviewScreen> createState() =>
      _ListingReviewScreenState();
}

class _ListingReviewScreenState extends ConsumerState<ListingReviewScreen> {
  var _busy = false;

  /// Karar verildi, ekran kapanıyor. İlan yenilenip durumu değişse bile alt
  /// çubuk bu sürede yerinde ve pasif kalır.
  var _finished = false;

  /// Listeye döner; ekrana doğrudan adresle gelindiyse liste açılır.
  void _backToList() {
    final router = GoRouter.of(context);
    if (router.canPop()) {
      router.pop();
    } else {
      router.go('/yonetim/onaylar');
    }
  }

  void _finish(String message) {
    setState(() => _finished = true);
    showMessage(context, message);
    _backToList();
  }

  /// Karar verilemeyen ilan: kuyruk yenilenir ve listeye dönülür.
  void _leave(Object error) {
    ref
      ..invalidate(pendingListingsProvider)
      ..invalidate(pendingCountProvider)
      ..invalidate(listingProvider(widget.listingId));
    showMessage(context, errorMessage(error));
    _backToList();
  }

  /// İlan bu arada değişmiş: güncel hali getirilir, karar yeniden verilir.
  void _reload(Object error) {
    ref
      ..invalidate(pendingListingsProvider)
      ..invalidate(listingProvider(widget.listingId));
    showMessage(context, errorMessage(error));
  }

  Future<void> _approve(Listing listing) async {
    final approved = await confirm(
      context,
      title: 'İlanı onayla',
      message:
          '“${listing.title}” yayına alınacak ve sahibine bildirim '
          'gidecek. İlan ${AppConfig.listingLifetime.inDays} gün yayında '
          'kalır.',
      confirmLabel: 'Onayla',
    );
    if (!approved || !mounted) return;
    setState(() => _busy = true);
    try {
      await ref
          .read(moderationActionsProvider)
          .approve(listing.id, submittedAt: listing.submittedAt);
    } catch (error) {
      if (!mounted) return;
      if (isFinalReviewError(error)) {
        _leave(error);
      } else {
        setState(() => _busy = false);
        if (isStaleReviewError(error)) {
          _reload(error);
        } else {
          showMessage(context, errorMessage(error));
        }
      }
      return;
    }
    if (mounted) _finish('İlan onaylandı; sahibine bildirim gönderildi.');
  }

  Future<void> _reject(Listing listing) async {
    final result = await showRejectSheet(context, listing);
    if (!mounted) return;
    if (result == true) {
      _finish('İlan reddedildi; sebep sahibine iletildi.');
    } else if (result is AppException) {
      isStaleReviewError(result) ? _reload(result) : _leave(result);
    }
  }

  Widget _ownerCard(Listing listing) => Card(
    child: ListTile(
      leading: UserAvatar(
        name: listing.ownerName,
        imageUrl: listing.ownerImageUrl,
        isCompany: listing.companyId != null,
      ),
      title: Text(listing.ownerName),
      subtitle: Text(ownerRole(listing).label),
    ),
  );

  Widget _contactCard(Listing listing) => Card(
    child: ListTile(
      leading: const TonalIcon(Icons.shield_outlined),
      title: const Text('İletişim tercihi'),
      subtitle: Text(
        '${contactSummary(listing.content.contact)}. '
        'Telefon numarası bu ekranda gösterilmez.',
      ),
    ),
  );

  /// Sabit alt çubuk: üstü yuvarlak, yumuşak gölgeli ortak çubuk.
  Widget _reviewBar({required List<Widget> children}) =>
      SoftBottomBar(child: Row(children: children));

  Widget? _bottomBar(Listing listing, bool isOwner) {
    final scheme = Theme.of(context).colorScheme;
    // İşlem sürerken ilan yenilenip durumu değişse de düğmeler yerinde kalır.
    if (_finished || _busy || listing.moderation == ModerationStatus.pending) {
      if (isOwner && !_finished) {
        return _reviewBar(
          children: [
            Expanded(
              child: _Notice('Kendi ilanınızı başka bir yetkili onaylamalı.'),
            ),
          ],
        );
      }
      return _reviewBar(
        children: [
          Expanded(
            child: OutlinedButton.icon(
              style: OutlinedButton.styleFrom(
                foregroundColor: scheme.error,
                // Yıkıcı eylemin çerçevesi de hata renginde (tema çerçevesi mavi).
                side: BorderSide(
                  color: scheme.error.withValues(alpha: 0.45),
                  width: 1.5,
                ),
              ),
              onPressed: _busy || _finished ? null : () => _reject(listing),
              icon: const Icon(Icons.close),
              label: const ButtonLabel('Reddet'),
            ),
          ),
          const SizedBox(width: AppSpacing.md),
          Expanded(
            child: FilledButton.icon(
              onPressed: _busy || _finished ? null : () => _approve(listing),
              icon: const Icon(Icons.check),
              label: const ButtonLabel('Onayla'),
            ),
          ),
        ],
      );
    }
    // Başka bir yetkili ya da sahibi bu arada işlemi bitirmiş.
    return _reviewBar(
      children: [
        Expanded(
          child: FilledButton(
            onPressed: _backToList,
            child: const ButtonLabel('Listeye dön'),
          ),
        ),
      ],
    );
  }

  @override
  Widget build(BuildContext context) {
    final value = ref.watch(listingProvider(widget.listingId));
    final listing = value.value;
    final accountId = ref.watch(accountProvider)?.user.id;
    final now = ref.watch(clockProvider)();
    final theme = Theme.of(context);
    final isOwner = listing != null && listing.ownerId == accountId;

    return Scaffold(
      appBar: AppBar(title: const Text('İlanı incele')),
      body: AsyncView(
        value: value,
        onRetry: () => ref.invalidate(listingProvider(widget.listingId)),
        builder: (item) {
          if (item == null) {
            return EmptyState(
              icon: Icons.search_off,
              title: 'İlan bulunamadı',
              message: 'İlan silinmiş ya da geri çekilmiş olabilir.',
              actionLabel: 'Listeye dön',
              onAction: _backToList,
            );
          }
          final decided = item.moderation != ModerationStatus.pending;
          return SingleChildScrollView(
            padding: const EdgeInsets.fromLTRB(
              AppSpacing.page,
              AppSpacing.sm,
              AppSpacing.page,
              AppSpacing.xxl,
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (decided && !_finished && !_busy) ...[
                  InfoBanner(
                    icon: Icons.info_outline,
                    text:
                        'Bu ilan zaten değerlendirildi: '
                        '${item.moderation.label}'
                        '${item.reviewedByName == null ? '' : ' (${item.reviewedByName})'}.',
                  ),
                  const SizedBox(height: AppSpacing.lg),
                ],
                Align(
                  alignment: Alignment.centerLeft,
                  child: TypeBadge(item.type),
                ),
                const SizedBox(height: AppSpacing.md),
                Text(item.title, style: theme.textTheme.titleLarge),
                const SizedBox(height: AppSpacing.sm),
                Text(
                  formatSubmitted(item.submittedAt, now),
                  style: theme.textTheme.bodyMedium?.copyWith(
                    color: theme.colorScheme.onSurfaceVariant,
                  ),
                ),
                const SizedBox(height: AppSpacing.lg),
                _ownerCard(item),
                const SizedBox(height: AppSpacing.lg),
                ListingInfo(item),
                const SizedBox(height: AppSpacing.lg),
                _contactCard(item),
              ],
            ),
          );
        },
      ),
      bottomNavigationBar: listing == null
          ? null
          : _bottomBar(listing, isOwner),
    );
  }
}

/// Düğmelerin yerine geçen açıklama: yumuşak, bilgi tonlu kutu.
class _Notice extends StatelessWidget {
  const _Notice(this.text);

  final String text;

  @override
  Widget build(BuildContext context) {
    final tone = context.tones.info;
    return Semantics(
      liveRegion: true,
      child: DecoratedBox(
        decoration: BoxDecoration(
          color: tone.container,
          borderRadius: AppRadius.inputBorder,
        ),
        child: Padding(
          padding: const EdgeInsets.all(AppSpacing.lg),
          child: Row(
            children: [
              Icon(Icons.info_outline, color: tone.onContainer),
              const SizedBox(width: AppSpacing.md),
              Expanded(
                child: Text(
                  text,
                  style: Theme.of(context).textTheme.bodyMedium
                      ?.copyWith(color: tone.onContainer),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
