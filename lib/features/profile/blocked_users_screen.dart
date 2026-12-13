import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/block_providers.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/blocked_list.dart';

/// Kullanıcının engellediği kişiler. Engelleme ilan detayından yapılır.
class BlockedUsersScreen extends ConsumerWidget {
  const BlockedUsersScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return Scaffold(
      appBar: AppBar(title: const Text('Engellediklerim')),
      body: BlockedList<BlockedUser>(
        value: ref.watch(blockedUsersProvider),
        dataKey: ref.watch(accountProvider)?.user.id,
        onRefresh: () => ref.refresh(blockedUsersProvider.future),
        emptyTitle: 'Kimseyi engellemediniz.',
        hint: 'Engellediğiniz kişilerin ilanlarını görmezsiniz.',
        idOf: (user) => user.userId,
        nameOf: (user) => user.name,
        detailOf: (user) => 'Engellenme: ${formatDate(user.blockedAt)}',
        onUnblock: (user) =>
            ref.read(blockActionsProvider).unblock(user.userId),
      ),
    );
  }
}
