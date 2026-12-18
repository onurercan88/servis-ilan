import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../core/errors/app_exception.dart';
import '../../../core/theme/app_theme.dart';
import '../../../models/models.dart';
import '../../../providers/listing_providers.dart';

Future<void> showReportSheet(BuildContext context, String listingId) async {
  final messenger = ScaffoldMessenger.of(context);
  final sent = await showModalBottomSheet<bool>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (_) => _ReportSheet(listingId: listingId),
  );
  if (sent == true) {
    messenger.showSnackBar(
      const SnackBar(content: Text('Şikâyetiniz alındı, incelenecek.')),
    );
  }
}

class _ReportSheet extends ConsumerStatefulWidget {
  const _ReportSheet({required this.listingId});

  final String listingId;

  @override
  ConsumerState<_ReportSheet> createState() => _ReportSheetState();
}

class _ReportSheetState extends ConsumerState<_ReportSheet> {
  final _note = TextEditingController();
  ReportReason? _reason;
  var _busy = false;
  String? _error;

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  Future<void> _send() async {
    // Düğmenin kapanması bir sonraki karede görünür: ikinci dokunuş ikinci
    // şikâyet göndermesin.
    if (_busy || _reason == null) return;
    setState(() => _busy = true);
    try {
      await ref
          .read(listingActionsProvider)
          .report(widget.listingId, _reason!, _note.text.trim());
      if (mounted) Navigator.pop(context, true);
    } catch (error) {
      if (mounted) {
        setState(() {
          _busy = false;
          _error = errorMessage(error);
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) => SingleChildScrollView(
    padding: EdgeInsets.fromLTRB(
      AppSpacing.page,
      0,
      AppSpacing.page,
      AppSpacing.lg + MediaQuery.viewInsetsOf(context).bottom,
    ),
    child: SafeArea(
      top: false,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text('Şikâyet Et', style: Theme.of(context).textTheme.titleLarge),
          const SizedBox(height: AppSpacing.sm),
          RadioGroup<ReportReason>(
            groupValue: _reason,
            onChanged: (value) => setState(() => _reason = value),
            child: Column(
              children: [
                for (final reason in ReportReason.values)
                  RadioListTile<ReportReason>.adaptive(
                    contentPadding: EdgeInsets.zero,
                    value: reason,
                    title: Text(reason.label),
                  ),
              ],
            ),
          ),
          const SizedBox(height: AppSpacing.md),
          TextField(
            controller: _note,
            maxLength: 300,
            maxLines: 2,
            decoration: const InputDecoration(labelText: 'Not (opsiyonel)'),
          ),
          if (_error != null) ...[
            const SizedBox(height: AppSpacing.sm),
            _ErrorBox(_error!),
          ],
          const SizedBox(height: AppSpacing.md),
          FilledButton(
            onPressed: _reason == null || _busy ? null : _send,
            child: const Text('Gönder'),
          ),
        ],
      ),
    ),
  );
}

/// Gönderim hatası: pastel hata zemini üstünde koyu yazı.
class _ErrorBox extends StatelessWidget {
  const _ErrorBox(this.message);

  final String message;

  @override
  Widget build(BuildContext context) {
    final tone = context.tones.error;
    return DecoratedBox(
      decoration: BoxDecoration(
        color: tone.container,
        borderRadius: AppRadius.inputBorder,
      ),
      child: Padding(
        padding: const EdgeInsets.all(AppSpacing.md),
        child: Text(
          message,
          style: Theme.of(context).textTheme.bodyMedium
              ?.copyWith(color: tone.onContainer),
        ),
      ),
    );
  }
}
