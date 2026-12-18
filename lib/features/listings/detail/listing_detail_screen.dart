import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../core/errors/app_exception.dart';
import '../../../core/theme/app_theme.dart';
import '../../../core/utils/formatters.dart';
import '../../../core/utils/in_flight.dart';
import '../../../models/models.dart';
import '../../../providers/block_providers.dart';
import '../../../providers/core_providers.dart';
import '../../../providers/favorites_provider.dart';
import '../../../providers/listing_providers.dart';
import '../../../providers/moderation_providers.dart';
import '../../../providers/session_provider.dart';
import '../../../shared/widgets/common.dart';
import '../../../shared/widgets/listing_card.dart';
import '../../admin/reject_sheet.dart';
import '../listing_info.dart';
import '../owner_actions.dart';
import '../../../shared/widgets/tonal.dart';
import 'moderation_band.dart';
import 'report_sheet.dart';

class ListingDetailScreen extends ConsumerStatefulWidget {
  const ListingDetailScreen({super.key, required this.listingId});

  final String listingId;

  @override
  ConsumerState<ListingDetailScreen> createState() =>
      _ListingDetailScreenState();
}

class _ListingDetailScreenState extends ConsumerState<ListingDetailScreen> {
  /// Yalnızca kullanıcı istediğinde alınır.
  ContactInfo? _contact;

  /// Çift dokunuşa karşı: iletişim eylemleri ('contact') ve ilan sahibine ya
  /// da ilana yönelik yönetim eylemleri ('owner') kendi aralarında tek tek
  /// çalışır.
  final _flight = InFlight();

  /// Ara, WhatsApp ve "Numarayı göster" her dokunuşta ayrı bir iletişim açma
  /// isteğidir (kotadan düşer); biri sürerken diğer dokunuşlar yok sayılır.
  Future<void> _contactAction(Future<void> Function() action) =>
      _flight.run(action, key: 'contact');

  Future<ContactInfo?> _reveal() async {
    if (!ref.read(sessionProvider).isSignedIn) {
      await showLoginSheet(context, 'İletişime geçmek için giriş yapın.');
      return null;
    }
    try {
      final contact = await ref
          .read(listingActionsProvider)
          .revealContact(widget.listingId);
      if (mounted) setState(() => _contact = contact);
      return contact;
    } catch (error) {
      if (mounted) showMessage(context, errorMessage(error));
      return null;
    }
  }

  /// Numarayı alır; arama onayı bu arada geri alınmışsa uyarır.
  Future<ContactInfo?> _revealForCall() async {
    final contact = await _reveal();
    if (contact == null || contact.allowCall) return contact;
    _consentWithdrawn('İlan sahibi artık telefonla aranmayı onaylamıyor.');
    return null;
  }

  /// Onay, ilan yüklendikten sonra geri alınmış: uyarılır ve ilan yenilenir.
  void _consentWithdrawn(String message) {
    if (!mounted) return;
    showMessage(context, message);
    ref.invalidate(listingProvider(widget.listingId));
  }

  Future<void> _call() async {
    final contact = await _revealForCall();
    if (contact == null) return;
    final opened = await ref.read(contactLauncherProvider).call(contact.phone);
    if (!opened && mounted) {
      showMessage(
        context,
        'Arama başlatılamadı. Numara: ${formatPhone(contact.phone)}',
      );
    }
  }

  Future<void> _whatsApp(Listing listing) async {
    final contact = await _reveal();
    if (contact == null) return;
    if (!contact.allowWhatsApp) {
      _consentWithdrawn(
        'İlan sahibi artık WhatsApp’tan yazılmasını onaylamıyor.',
      );
      return;
    }
    final opened = await ref
        .read(contactLauncherProvider)
        .whatsApp(
          contact.phone,
          'Merhaba, "${listing.title}" ilanınız için yazıyorum.',
        );
    if (!opened && mounted) {
      showMessage(
        context,
        // Arama onayı yoksa numara ekrana yazılmaz.
        contact.allowCall
            ? 'WhatsApp açılamadı. Numara: ${formatPhone(contact.phone)}'
            : 'WhatsApp açılamadı.',
      );
    }
  }

  Future<void> _toggleFavorite() async {
    if (!ref.read(sessionProvider).isSignedIn) {
      await showLoginSheet(context, 'Favorilere eklemek için giriş yapın.');
      return;
    }
    try {
      await ref.read(favoriteIdsProvider.notifier).toggle(widget.listingId);
    } catch (error) {
      if (mounted) showMessage(context, errorMessage(error));
    }
  }

  Future<void> _delete(Listing listing) async {
    final router = GoRouter.of(context);
    if (await deleteListing(context, ref, listing)) router.pop();
  }

  /// İsteği çalıştırır; sonucu ya da hatayı kısaca bildirir.
  Future<void> _run(Future<void> Function() action, String done) async {
    try {
      await action();
      if (mounted) showMessage(context, done);
    } catch (error) {
      if (mounted) showMessage(context, errorMessage(error));
    }
  }

  Future<void> _block(Listing listing) => _flight.run(() async {
    if (!ref.read(sessionProvider).isSignedIn) {
      await showLoginSheet(context, 'Engellemek için giriş yapın.');
      return;
    }
    final approved = await confirm(
      context,
      title: 'İlan sahibini engelle',
      message:
          '“${listing.ownerName}” ilanlarını listelerde, aramada ve '
          'favorilerinizde görmezsiniz. Hesabım > Engellediklerim bölümünden '
          'geri alabilirsiniz.',
      confirmLabel: 'Engelle',
      destructive: true,
    );
    if (!approved || !mounted) return;
    await _run(
      () => ref.read(blockActionsProvider).block(listing.ownerId),
      'Engellendi.',
    );
  }, key: 'owner');

  Future<void> _unblock(Listing listing) => _flight.run(
    () => _run(
      () => ref.read(blockActionsProvider).unblock(listing.ownerId),
      'Engel kaldırıldı.',
    ),
    key: 'owner',
  );

  Future<void> _remove(Listing listing) => _flight.run(() async {
    final result = await showRemoveSheet(context, listing);
    if (result == null || !mounted) return;
    if (result == true) {
      showMessage(context, 'İlan yayından kaldırıldı.');
      return;
    }
    // Başkası ilgilenmiş ya da ilan değişmiş: güncel hali getirilir.
    showMessage(context, errorMessage(result));
    ref.invalidate(listingProvider(widget.listingId));
  }, key: 'owner');

  /// Yönetici: ilan sahibinin hesabını engeller ya da engeli kaldırır.
  Future<void> _setAccountBlocked(Listing listing, bool blocked) =>
      _flight.run(() async {
        final approved = await confirm(
          context,
          title: blocked ? 'Hesabı engelle' : 'Hesap engelini kaldır',
          message: blocked
              ? '“${listing.ownerName}” hesabının oturumu kapanır, ilanları '
                    'görünmez olur ve varsa moderatör yetkisi alınır.'
              : '“${listing.ownerName}” yeniden giriş yapabilir ve ilanları '
                    'görünür olur.',
          confirmLabel: blocked ? 'Engelle' : 'Engeli kaldır',
          destructive: blocked,
        );
        if (!approved || !mounted) return;
        await _run(
          () => ref
              .read(moderationActionsProvider)
              .setBlocked(listing.ownerId, blocked: blocked),
          blocked ? 'Hesap engellendi.' : 'Hesap engeli kaldırıldı.',
        );
      }, key: 'owner');

  Widget _ownerCard(Listing listing) {
    final companyId = listing.companyId;
    return Card(
      child: ListTile(
        contentPadding: const EdgeInsets.symmetric(
          horizontal: AppSpacing.lg,
          vertical: AppSpacing.xs,
        ),
        leading: UserAvatar(
          name: listing.ownerName,
          imageUrl: listing.ownerImageUrl,
          isCompany: companyId != null,
        ),
        title: Text(listing.ownerName),
        subtitle: Text(
          companyId != null ? 'Firma profilini gör' : 'Bireysel ilan sahibi',
        ),
        trailing: companyId != null ? const Icon(Icons.chevron_right) : null,
        onTap: companyId != null
            ? () => context.push('/company/$companyId')
            : null,
      ),
    );
  }

  Widget _phoneCard(Listing listing, bool active) {
    final preference = listing.content.contact;
    final contact = _contact;
    // Numara yalnızca arama onayı varsa yazılır; WhatsApp onayı yetmez.
    final phone = preference.allowCall && contact != null && contact.allowCall
        ? contact.phone
        : null;
    final explanation = Text(
      preference.allowCall
          ? 'Numara, ilan sahibinin onayıyla gösterilir.'
          : preference.allowWhatsApp
          ? 'İlan sahibiyle yalnızca WhatsApp üzerinden iletişim kurulabilir.'
          : 'İlan sahibi telefon numarasını paylaşmıyor.',
    );
    final button = phone == null && preference.allowCall && active
        ? TextButton(
            onPressed: () => _contactAction(_revealForCall),
            child: const Text('Numarayı göster'),
          )
        : null;
    // Yandaki düğme açıklamaya yer bırakmaz (Nunito ile telefon genişliğinde
    // açıklama dört dar satıra bölünürdü): düğme her zaman açıklamanın altında.
    return Card(
      child: ListTile(
        leading: TonalIcon(Icons.shield_outlined, tone: context.tones.info),
        title: Text(phone == null ? 'Telefon gizli' : formatPhone(phone)),
        subtitle: button != null
            ? Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [explanation, button],
              )
            : explanation,
      ),
    );
  }

  Widget _contactBar(Listing listing, bool active) {
    final preference = listing.content.contact;
    final isFavorite =
        ref.watch(favoriteIdsProvider).value?.contains(listing.id) ?? false;
    // Favori: pastel hata zemini üstüne koyu kalp (renk + dolu/boş kalp).
    final heart = context.tones.error;
    return SoftBottomBar(
      child: Row(
        children: [
          Expanded(
            child: FilledButton.icon(
              onPressed: active && preference.allowCall
                  ? () => _contactAction(_call)
                  : null,
              icon: const Icon(Icons.call),
              label: const ButtonLabel('Ara'),
            ),
          ),
          const SizedBox(width: AppSpacing.sm),
          Expanded(
            child: FilledButton.icon(
              style: FilledButton.styleFrom(
                backgroundColor: AppColors.whatsApp,
                foregroundColor: AppColors.onWhatsApp,
              ),
              onPressed: active && preference.allowWhatsApp
                  ? () => _contactAction(() => _whatsApp(listing))
                  : null,
              icon: const Icon(Icons.chat_bubble_outline),
              label: const ButtonLabel('WhatsApp'),
            ),
          ),
          const SizedBox(width: AppSpacing.sm),
          IconButton.filledTonal(
            tooltip: isFavorite ? 'Favorilerden çıkar' : 'Favorilere ekle',
            iconSize: 28,
            // Düğme, yanındaki hap düğmelerle aynı asgari yüksekliktedir.
            style: IconButton.styleFrom(
              minimumSize: const Size.square(52),
              backgroundColor: isFavorite ? heart.container : null,
              foregroundColor: isFavorite ? heart.onContainer : null,
            ),
            onPressed: _toggleFavorite,
            // isSelected verilmez: seçili biçimi düğmeyi siyaha boyuyor.
            icon: Icon(isFavorite ? Icons.favorite : Icons.favorite_border),
          ),
        ],
      ),
    );
  }

  Widget? _ownerBar(Listing listing, ListingState state) {
    // Onaylanmayan ilanda "Düzenle ve yeniden gönder" durum bandındadır.
    if (state == ListingState.rejected) return null;
    final edit = Expanded(
      child: OutlinedButton(
        onPressed: () => context.push('/listing/${listing.id}/edit'),
        child: const ButtonLabel('Düzenle'),
      ),
    );
    // Süre uzatma ve yeniden yayınlama yalnızca onaylı ilanda anlamlıdır.
    if (!canRenew(listing)) return SoftBottomBar(child: Row(children: [edit]));
    return SoftBottomBar(
      child: Row(
        children: [
          edit,
          const SizedBox(width: AppSpacing.sm),
          Expanded(
            child: FilledButton(
              onPressed: () => renewListing(context, ref, listing),
              child: ButtonLabel(
                state == ListingState.active
                    ? 'Süreyi uzat'
                    : 'Yeniden yayınla',
              ),
            ),
          ),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final value = ref.watch(listingProvider(widget.listingId));
    final listing = value.value;
    final account = ref.watch(accountProvider);
    final now = ref.watch(clockProvider)();
    final isOwner = listing != null && listing.ownerId == account?.user.id;
    final state = listing?.stateAt(now);
    final active = state == ListingState.active;
    // Onay bekleyen ve onaylanmayan ilan herkese açık değildir: iletişim,
    // favori ve şikâyet eylemleri gösterilmez.
    final moderated =
        listing != null && listing.moderation != ModerationStatus.approved;
    final theme = Theme.of(context);
    final canRemove =
        listing != null &&
        !isOwner &&
        !moderated &&
        (account?.canModerate ?? false);
    final isAdmin = !isOwner && (account?.isAdmin ?? false);
    final accountBlocked =
        listing != null &&
        isAdmin &&
        (ref
                .watch(blockedAccountsProvider)
                .value
                ?.any((user) => user.id == listing.ownerId) ??
            false);
    // Kullanıcının kendi engeli: iletişim ve favori eylemleri gizlenir.
    final iBlocked =
        listing != null &&
        !isOwner &&
        (ref
                .watch(blockedUsersProvider)
                .value
                ?.any((user) => user.userId == listing.ownerId) ??
            false);

    return Scaffold(
      appBar: AppBar(
        title: const Text('İlan Detayı'),
        actions: [
          if (listing != null && isOwner)
            PopupMenuButton<VoidCallback>(
              tooltip: 'Diğer işlemler',
              onSelected: (action) => action(),
              itemBuilder: (_) => [
                if (active)
                  PopupMenuItem(
                    value: () => unpublishListing(context, ref, listing),
                    child: const Text('Yayından kaldır'),
                  ),
                PopupMenuItem(
                  value: () => _delete(listing),
                  child: const Text('İlanı sil'),
                ),
              ],
            ),
          if (listing != null && (canRemove || isAdmin))
            PopupMenuButton<VoidCallback>(
              tooltip: 'Yetkili işlemleri',
              icon: const Icon(Icons.admin_panel_settings_outlined),
              onSelected: (action) => action(),
              itemBuilder: (_) => [
                if (canRemove)
                  PopupMenuItem(
                    value: () => _remove(listing),
                    child: const Text('Yayından kaldır'),
                  ),
                if (isAdmin)
                  PopupMenuItem(
                    value: () => _setAccountBlocked(listing, !accountBlocked),
                    child: Text(
                      accountBlocked
                          ? 'Hesap engelini kaldır'
                          : 'Hesabı engelle',
                    ),
                  ),
              ],
            ),
        ],
      ),
      body: AsyncView(
        value: value,
        onRetry: () => ref.invalidate(listingProvider(widget.listingId)),
        builder: (item) {
          if (item == null) {
            return const EmptyState(
              icon: Icons.search_off,
              title: 'İlan bulunamadı',
              message: 'İlan silinmiş olabilir.',
            );
          }
          return SingleChildScrollView(
            padding: const EdgeInsets.fromLTRB(
              AppSpacing.page,
              AppSpacing.xs,
              AppSpacing.page,
              AppSpacing.xxl,
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (moderated) ...[
                  ModerationBand(
                    listing: item,
                    isOwner: isOwner,
                    onResubmit: () => context.push('/listing/${item.id}/edit'),
                  ),
                  const SizedBox(height: AppSpacing.lg),
                ] else if (!active) ...[
                  InfoBanner(
                    icon: Icons.warning_amber_rounded,
                    text: 'Bu ilan yayında değil: ${state!.label}.',
                  ),
                  const SizedBox(height: AppSpacing.lg),
                ],
                if (iBlocked) ...[
                  const InfoBanner(
                    icon: Icons.block,
                    text:
                        'Bu ilan sahibini engellediniz. İlanları listelerde, '
                        'aramada ve favorilerinizde görünmez.',
                  ),
                  const SizedBox(height: AppSpacing.lg),
                ],
                Align(
                  alignment: Alignment.centerLeft,
                  child: TypeBadge(item.type),
                ),
                const SizedBox(height: AppSpacing.md),
                Text(item.title, style: theme.textTheme.headlineSmall),
                // Onay beklerken yayın ve bitiş tarihi yoktur.
                if (!moderated) ...[
                  const SizedBox(height: AppSpacing.sm),
                  Text(
                    'Yayın tarihi: ${formatDate(item.publishedAt)}'
                    '${isOwner ? ' · Bitiş: ${formatDate(item.expiresAt)}' : ''}',
                    style: theme.textTheme.bodySmall?.copyWith(
                      color: theme.colorScheme.onSurfaceVariant,
                    ),
                  ),
                ],
                const SizedBox(height: AppSpacing.lg),
                _ownerCard(item),
                const SizedBox(height: AppSpacing.md),
                ListingInfo(item),
                if (!isOwner && !moderated) ...[
                  const SizedBox(height: AppSpacing.md),
                  if (!iBlocked) _phoneCard(item, active),
                  const SizedBox(height: AppSpacing.sm),
                  TextButton.icon(
                    onPressed: () => _flight.run(
                      () => account == null
                          ? showLoginSheet(
                              context,
                              'Şikâyet göndermek için giriş yapın.',
                            )
                          : showReportSheet(context, item.id),
                      key: 'report-sheet',
                    ),
                    icon: const Icon(Icons.flag_outlined),
                    label: const Text('Şikâyet Et'),
                  ),
                  TextButton.icon(
                    onPressed: () => iBlocked ? _unblock(item) : _block(item),
                    icon: const Icon(Icons.block),
                    label: Text(
                      iBlocked ? 'Engeli kaldır' : 'Bu ilan sahibini engelle',
                    ),
                  ),
                ],
              ],
            ),
          );
        },
      ),
      bottomNavigationBar: listing == null
          ? null
          : isOwner
          ? _ownerBar(listing, state!)
          : moderated || iBlocked
          ? null
          : _contactBar(listing, active),
    );
  }
}
