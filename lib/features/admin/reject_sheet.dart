import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../core/utils/validators.dart';
import '../../models/models.dart';
import '../../providers/moderation_providers.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/form_fields.dart';
import 'admin_format.dart';

/// Hazır red sebepleri. Seçilince metin alanına yazılır; "Diğer" alanı boşaltır.
const rejectionPresets = [
  'Telefon numarası içeriyor',
  'Eksik ya da yanıltıcı bilgi',
  'Uygunsuz içerik',
  'Tekrar eden ilan',
  'Diğer',
];

const _otherPreset = 'Diğer';

/// Sebebi alır ve ilanı reddeder. Sonuç:
/// - `true`: ilan reddedildi ve sahibine bildirildi,
/// - [AppException]: bu haliyle reddedilemez. Başkası karar vermiş, ilan
///   silinmiş ya da yetki kalkmışsa çağıran ekran listeye döner; ilan bu arada
///   değişmişse güncel halini getirir,
/// - `null`: vazgeçildi.
/// Ağ gibi geçici hatalar sheet içinde gösterilir; yazılan sebep kaybolmaz.
Future<Object?> showRejectSheet(BuildContext context, Listing listing) =>
    _showReasonSheet(context, _RejectSheet(listing: listing));

/// Yayındaki ilanı yayından kaldırmak için sebep alır. Sonuçlar
/// [showRejectSheet] ile aynıdır (`true`, [AppException] ya da `null`).
Future<Object?> showRemoveSheet(BuildContext context, Listing listing) =>
    _showReasonSheet(context, _RejectSheet(listing: listing, removing: true));

Future<Object?> _showReasonSheet(BuildContext context, Widget sheet) =>
    showModalBottomSheet<Object>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (_) => sheet,
    );

class _RejectSheet extends ConsumerStatefulWidget {
  const _RejectSheet({required this.listing, this.removing = false});

  final Listing listing;

  /// Onay bekleyen ilanı reddetmek yerine yayındaki ilanı kaldırır.
  final bool removing;

  @override
  ConsumerState<_RejectSheet> createState() => _RejectSheetState();
}

class _RejectSheetState extends ConsumerState<_RejectSheet> {
  final _form = GlobalKey<FormState>();
  final _reason = TextEditingController();
  final _focus = FocusNode();
  String? _preset;
  var _submitted = false;
  var _busy = false;
  String? _error;

  @override
  void dispose() {
    _reason.dispose();
    _focus.dispose();
    super.dispose();
  }

  void _choose(String? preset) {
    if (preset == null) return;
    setState(() {
      _preset = preset;
      _error = null;
    });
    if (preset == _otherPreset) {
      // Serbest sebep yazılacak: klavye açılır.
      _reason.clear();
      _focus.requestFocus();
    } else {
      // Klavye açılmaz; isteyen sebebe ayrıntı ekler.
      _reason.text = preset;
      _reason.selection = TextSelection.collapsed(offset: preset.length);
    }
  }

  /// Hazır sebep düzenlenip değiştirildiyse çip seçili kalmaz.
  void _edited(String text) {
    final preset = _preset;
    if (preset != null && preset != _otherPreset && !text.startsWith(preset)) {
      setState(() => _preset = null);
    }
  }

  Future<void> _submit() async {
    if (_busy) return;
    setState(() {
      _submitted = true;
      _error = null;
    });
    if (!_form.currentState!.validate()) {
      showFirstFormError(_form.currentContext);
      return;
    }
    setState(() => _busy = true);
    try {
      final actions = ref.read(moderationActionsProvider);
      final reason = _reason.text.trim();
      if (widget.removing) {
        await actions.remove(
          widget.listing.id,
          reason,
          submittedAt: widget.listing.submittedAt,
        );
      } else {
        await actions.reject(
          widget.listing.id,
          reason,
          submittedAt: widget.listing.submittedAt,
        );
      }
      if (mounted) Navigator.pop(context, true);
    } catch (error) {
      if (!mounted) return;
      if (isFinalReviewError(error) || isStaleReviewError(error)) {
        Navigator.pop(context, error);
        return;
      }
      setState(() {
        _busy = false;
        _error = errorMessage(error);
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;

    return Padding(
      // Klavye boşluğu kaydırma görünümünün dışında: görünüm klavyenin üstüne
      // sığar ve imleç alanı kaydırılarak görünür kalır. İçeride bırakılırsa
      // görünüm ekran boyunda kalır, kaydırma olmaz ve alan klavyenin altında
      // kalır.
      padding: EdgeInsets.only(bottom: MediaQuery.viewInsetsOf(context).bottom),
      child: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(
          AppSpacing.page,
          AppSpacing.xs,
          AppSpacing.page,
          AppSpacing.xl,
        ),
        child: SafeArea(
          top: false,
          child: Form(
            key: _form,
            autovalidateMode: _submitted
                ? AutovalidateMode.onUserInteraction
                : AutovalidateMode.disabled,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Semantics(
                  header: true,
                  child: Text(
                    widget.removing ? 'İlanı yayından kaldır' : 'İlanı reddet',
                    style: theme.textTheme.titleLarge,
                  ),
                ),
                const SizedBox(height: AppSpacing.sm),
                Text(
                  '“${widget.listing.title}”',
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                  style: theme.textTheme.bodyMedium?.copyWith(
                    color: scheme.onSurfaceVariant,
                  ),
                ),
                const SizedBox(height: AppSpacing.xs),
                Text(
                  'Sebep ilan sahibine bildirimle iletilir.',
                  style: theme.textTheme.bodyMedium?.copyWith(
                    color: scheme.onSurfaceVariant,
                  ),
                ),
                const SizedBox(height: AppSpacing.lg),
                SingleChips<String>(
                  values: rejectionPresets,
                  labelOf: (preset) => preset,
                  selected: _preset,
                  onChanged: _choose,
                ),
                const SizedBox(height: AppSpacing.lg),
                TextFormField(
                  controller: _reason,
                  focusNode: _focus,
                  minLines: 3,
                  maxLines: 6,
                  maxLength: rejectionReasonMaxLength,
                  textCapitalization: TextCapitalization.sentences,
                  keyboardType: TextInputType.multiline,
                  onChanged: _edited,
                  decoration: InputDecoration(
                    labelText: 'Sebep',
                    hintText: widget.removing
                        ? 'İlanın neden kaldırıldığını yazın'
                        : 'İlanın neden onaylanmadığını yazın',
                    alignLabelWithHint: true,
                  ),
                  validator: validateRejectionReason,
                ),
                if (_error != null) FormProblem(_error!),
                const SizedBox(height: AppSpacing.md),
                FilledButton(
                  style: FilledButton.styleFrom(
                    backgroundColor: scheme.error,
                    foregroundColor: scheme.onError,
                  ),
                  onPressed: _busy ? null : _submit,
                  child: ButtonLabel(
                    widget.removing ? 'Yayından kaldır' : 'Reddet',
                  ),
                ),
                const SizedBox(height: AppSpacing.xs),
                TextButton(
                  onPressed: _busy ? null : () => Navigator.pop(context),
                  child: const Text('Vazgeç'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
