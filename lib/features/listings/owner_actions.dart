import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/config/app_config.dart';
import '../../core/errors/app_exception.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/listing_providers.dart';
import '../../shared/widgets/common.dart';

/// İlan sahibinin işlemleri (detay ve İlanlarım ortak). Başarılıysa true.
///
/// Her işlem, aynı ilan için sürerken yeniden başlatılmaz (çift dokunuş):
/// ikinci istek ne sunucuya gider ne de ikinci bir onay penceresi açar.
Future<bool> _run(
  BuildContext context,
  Future<Object?> Function() action,
  String success,
) async {
  final messenger = ScaffoldMessenger.of(context);
  try {
    await action();
    messenger
      ..hideCurrentSnackBar()
      ..showSnackBar(SnackBar(content: Text(success)));
    return true;
  } catch (error) {
    messenger
      ..hideCurrentSnackBar()
      ..showSnackBar(SnackBar(content: Text(errorMessage(error))));
    return false;
  }
}

/// Süreyi uzatma ve yeniden yayınlama yalnızca onaylı ilanda anlamlıdır:
/// onay bekleyen ya da onaylanmayan ilan henüz yayınlanmamıştır. Düzenleme ve
/// silme her durumda mümkündür.
bool canRenew(Listing item) => item.moderation == ModerationStatus.approved;

Future<void> renewListing(
  BuildContext context,
  WidgetRef ref,
  Listing item,
) async {
  final actions = ref.read(listingActionsProvider);
  await ref
      .read(inFlightProvider)
      .run(
        () => _run(
          context,
          () => actions.renew(item.id),
          'İlan ${AppConfig.listingLifetime.inDays} gün daha yayında.',
        ),
        key: 'renew:${item.id}',
      );
}

Future<void> unpublishListing(
  BuildContext context,
  WidgetRef ref,
  Listing item,
) async {
  final actions = ref.read(listingActionsProvider);
  await ref.read(inFlightProvider).run(() async {
    final approved = await confirm(
      context,
      title: 'Yayından kaldır',
      message:
          'İlan aramalarda görünmeyecek. İstediğinizde tekrar '
          'yayınlayabilirsiniz.',
      confirmLabel: 'Kaldır',
    );
    if (!approved || !context.mounted) return;
    await _run(
      context,
      () => actions.unpublish(item.id),
      'İlan yayından kaldırıldı.',
    );
  }, key: 'unpublish:${item.id}');
}

/// Silindiyse true.
Future<bool> deleteListing(
  BuildContext context,
  WidgetRef ref,
  Listing item,
) async {
  final actions = ref.read(listingActionsProvider);
  final deleted = await ref.read(inFlightProvider).run(() async {
    final approved = await confirm(
      context,
      title: 'İlanı sil',
      message: '"${item.title}" kalıcı olarak silinecek.',
      confirmLabel: 'Sil',
      destructive: true,
    );
    if (!approved || !context.mounted) return false;
    return _run(context, () => actions.delete(item.id), 'İlan silindi.');
  }, key: 'delete:${item.id}');
  return deleted ?? false;
}
