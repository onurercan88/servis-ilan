import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/moderation_providers.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/blocked_list.dart';

/// Yöneticinin engellediği hesaplar. Engelleme ilan detayından yapılır.
class BlockedAccountsScreen extends ConsumerWidget {
  const BlockedAccountsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return Scaffold(
      appBar: AppBar(title: const Text('Engellenen hesaplar')),
      body: BlockedList<User>(
        value: ref.watch(blockedAccountsProvider),
        dataKey: ref.watch(accountProvider)?.user.id,
        onRefresh: () => ref.refresh(blockedAccountsProvider.future),
        emptyTitle: 'Engellenen hesap yok.',
        hint: 'Bir hesabı ilanının detay sayfasından engelleyebilirsiniz.',
        idOf: (user) => user.id,
        nameOf: (user) => user.fullName,
        detailOf: (user) => '${user.role.label} · ${formatPhone(user.phone)}',
        onUnblock: (user) => ref
            .read(moderationActionsProvider)
            .setBlocked(user.id, blocked: false),
      ),
    );
  }
}
