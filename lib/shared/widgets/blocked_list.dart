import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import 'common.dart';

/// Engellenenler listesi: her satırda ad, kısa bilgi ve "Engeli kaldır".
class BlockedList<T> extends StatefulWidget {
  const BlockedList({
    super.key,
    required this.value,
    required this.dataKey,
    required this.onRefresh,
    required this.emptyTitle,
    required this.hint,
    required this.idOf,
    required this.nameOf,
    required this.detailOf,
    required this.onUnblock,
  });

  final AsyncValue<List<T>> value;
  final Object? dataKey;
  final Future<List<T>> Function() onRefresh;
  final String emptyTitle;
  final String hint;
  final String Function(T item) idOf;
  final String Function(T item) nameOf;
  final String Function(T item) detailOf;
  final Future<void> Function(T item) onUnblock;

  @override
  State<BlockedList<T>> createState() => _BlockedListState<T>();
}

class _BlockedListState<T> extends State<BlockedList<T>> {
  /// İşlemi süren satırlar (çift dokunuşa karşı).
  final _busy = <String>{};

  Future<void> _unblock(T item) async {
    final id = widget.idOf(item);
    // Düğmenin kapanması bir sonraki karede görünür: ikinci dokunuş yok sayılır.
    if (_busy.contains(id)) return;
    setState(() => _busy.add(id));
    try {
      await widget.onUnblock(item);
      if (mounted) showMessage(context, 'Engel kaldırıldı.');
    } catch (error) {
      if (mounted) showMessage(context, errorMessage(error));
    } finally {
      if (mounted) setState(() => _busy.remove(id));
    }
  }

  @override
  Widget build(BuildContext context) => PullToRefresh(
    onRefresh: widget.onRefresh,
    child: AsyncView(
      value: widget.value,
      dataKey: widget.dataKey,
      onRetry: widget.onRefresh,
      builder: (items) {
        if (items.isEmpty) {
          return SingleChildScrollView(
            physics: const AlwaysScrollableScrollPhysics(),
            child: EmptyState(
              icon: Icons.block,
              title: widget.emptyTitle,
              message: widget.hint,
            ),
          );
        }
        return ListView.separated(
          physics: const AlwaysScrollableScrollPhysics(),
          padding: const EdgeInsets.all(AppSpacing.page),
          itemCount: items.length,
          separatorBuilder: (_, _) => const SizedBox(height: AppSpacing.md),
          itemBuilder: (context, index) => _row(context, items[index]),
        );
      },
    ),
  );

  Widget _row(BuildContext context, T item) {
    final theme = Theme.of(context);
    final name = widget.nameOf(item);
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppSpacing.xl),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(name, style: theme.textTheme.titleMedium),
            Text(
              widget.detailOf(item),
              style: theme.textTheme.bodyMedium?.copyWith(
                color: theme.colorScheme.onSurfaceVariant,
              ),
            ),
            const SizedBox(height: AppSpacing.sm),
            Align(
              alignment: Alignment.centerRight,
              child: TextButton(
                onPressed: _busy.contains(widget.idOf(item))
                    ? null
                    : () => _unblock(item),
                child: Semantics(
                  label: '$name için Engeli kaldır',
                  excludeSemantics: true,
                  child: const ButtonLabel('Engeli kaldır'),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
