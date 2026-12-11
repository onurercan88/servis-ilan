import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../core/errors/app_exception.dart';
import '../../../core/theme/app_theme.dart';
import '../../../core/utils/formatters.dart';
import '../../../models/models.dart';
import '../../../providers/core_providers.dart';
import '../../../providers/favorites_provider.dart';
import '../../../providers/listing_providers.dart';
import '../../../providers/session_provider.dart';
import '../../../shared/widgets/common.dart';
import '../../../shared/widgets/listing_card.dart';
import '../listing_info.dart';
import '../owner_actions.dart';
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

  Widget _ownerCard(Listing listing) {
    final companyId = listing.companyId;
    return Card(
      child: ListTile(
        contentPadding: const EdgeInsets.symmetric(horizontal: 14, vertical: 6),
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
            onPressed: _revealForCall,
            child: const Text('Numarayı göster'),
          )
        : null;
    // Büyük yazıda yandaki düğme metne yer bırakmaz: açıklamanın altına alınır.
    final stacked = isLargeText(context);
    return Card(
      child: ListTile(
        leading: const Icon(Icons.shield_outlined),
        title: Text(phone == null ? 'Telefon gizli' : formatPhone(phone)),
        subtitle: stacked && button != null
            ? Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [explanation, button],
              )
            : explanation,
        trailing: stacked ? null : button,
      ),
    );
  }

  Widget _contactBar(Listing listing, bool active) {
    final preference = listing.content.contact;
    final isFavorite =
        ref.watch(favoriteIdsProvider).value?.contains(listing.id) ?? false;
    return _BottomBar(
      children: [
        Expanded(
          child: FilledButton.icon(
            onPressed: active && preference.allowCall ? _call : null,
            icon: const Icon(Icons.call),
            label: const ButtonLabel('Ara'),
          ),
        ),
        const SizedBox(width: 8),
        Expanded(
          child: FilledButton.icon(
            style: FilledButton.styleFrom(
              backgroundColor: AppColors.whatsApp,
              foregroundColor: Colors.white,
            ),
            onPressed: active && preference.allowWhatsApp
                ? () => _whatsApp(listing)
                : null,
            icon: const Icon(Icons.chat_bubble_outline),
            label: const ButtonLabel('WhatsApp'),
          ),
        ),
        const SizedBox(width: 8),
        IconButton.outlined(
          tooltip: isFavorite ? 'Favorilerden çıkar' : 'Favorilere ekle',
          iconSize: 28,
          onPressed: _toggleFavorite,
          // isSelected verilmez: seçili biçimi düğmeyi siyaha boyuyor.
          icon: Icon(
            isFavorite ? Icons.favorite : Icons.favorite_border,
            color: isFavorite ? Theme.of(context).colorScheme.error : null,
          ),
        ),
      ],
    );
  }

  Widget _ownerBar(Listing listing, ListingState state) {
    final active = state == ListingState.active;
    return _BottomBar(
      children: [
        Expanded(
          child: OutlinedButton(
            onPressed: () => context.push('/listing/${listing.id}/edit'),
            child: const ButtonLabel('Düzenle'),
          ),
        ),
        const SizedBox(width: 8),
        Expanded(
          child: FilledButton(
            onPressed: () => renewListing(context, ref, listing),
            child: ButtonLabel(active ? 'Süreyi uzat' : 'Yeniden yayınla'),
          ),
        ),
      ],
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
    final theme = Theme.of(context);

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
            padding: const EdgeInsets.fromLTRB(16, 4, 16, 24),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (!active) ...[
                  InfoBanner(
                    icon: Icons.warning_amber_rounded,
                    text: 'Bu ilan yayında değil: ${state!.label}.',
                  ),
                  const SizedBox(height: 12),
                ],
                Align(
                  alignment: Alignment.centerLeft,
                  child: TypeBadge(item.type),
                ),
                const SizedBox(height: 10),
                Text(
                  item.title,
                  style: theme.textTheme.titleLarge?.copyWith(
                    fontWeight: FontWeight.w800,
                  ),
                ),
                const SizedBox(height: 6),
                Text(
                  'Yayın tarihi: ${formatDate(item.publishedAt)}'
                  '${isOwner ? ' · Bitiş: ${formatDate(item.expiresAt)}' : ''}',
                  style: theme.textTheme.bodySmall,
                ),
                const SizedBox(height: 14),
                _ownerCard(item),
                const SizedBox(height: 12),
                ListingInfo(item),
                if (!isOwner) ...[
                  const SizedBox(height: 12),
                  _phoneCard(item, active),
                  const SizedBox(height: 8),
                  TextButton.icon(
                    onPressed: () => account == null
                        ? showLoginSheet(
                            context,
                            'Şikâyet göndermek için giriş yapın.',
                          )
                        : showReportSheet(context, item.id),
                    icon: const Icon(Icons.flag_outlined),
                    label: const Text('Şikâyet Et'),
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
          : _contactBar(listing, active),
    );
  }
}

class _BottomBar extends StatelessWidget {
  const _BottomBar({required this.children});

  final List<Widget> children;

  @override
  Widget build(BuildContext context) => Material(
    color: Theme.of(context).colorScheme.surface,
    elevation: 8,
    child: SafeArea(
      top: false,
      child: Padding(
        padding: const EdgeInsets.fromLTRB(16, 10, 16, 10),
        child: Row(children: children),
      ),
    ),
  );
}
