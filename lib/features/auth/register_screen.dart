import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../core/utils/validators.dart';
import '../../models/models.dart';
import '../../providers/otp_provider.dart';
import '../../shared/widgets/common.dart';
import 'otp_screen.dart';
import 'phone_field.dart';
import 'profile_form.dart';

class RegisterScreen extends ConsumerStatefulWidget {
  const RegisterScreen({super.key, required this.role});

  final UserRole role;

  @override
  ConsumerState<RegisterScreen> createState() => _RegisterScreenState();
}

class _RegisterScreenState extends ConsumerState<RegisterScreen> {
  final _form = GlobalKey<FormState>();
  late final ProfileDraft _draft = ProfileDraft(widget.role);
  final _phone = TextEditingController();
  var _accepted = false;
  var _submitted = false;
  var _busy = false;
  String? _problem;

  @override
  void dispose() {
    _draft.dispose();
    _phone.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    // Düğmenin kapanması bir sonraki karede görünür: aynı karedeki ikinci
    // dokunuş ikinci SMS istemesin.
    if (_busy || _draft.uploading.value) return;
    final fieldsValid = _form.currentState!.validate();
    final complete = fieldsValid && _draft.selectionsValid;
    setState(() {
      _submitted = true;
      _problem = !complete
          ? 'Lütfen eksik alanları tamamlayın.'
          : !_accepted
          ? 'Devam etmek için KVKK onayını işaretleyin.'
          : null;
    });
    if (!complete) showFirstFormError(_form.currentContext);
    if (_problem != null) return;
    final phone = normalizePhone(_phone.text)!;
    final request = RegistrationRequest(
      role: widget.role,
      fullName: _draft.fullName.text.trim(),
      phone: phone,
      province: _draft.province!,
      district: _draft.district!,
      companyName: widget.role == UserRole.company
          ? _draft.companyName.text.trim()
          : null,
      imageUrl: _draft.imageUrl,
      driver: _draft.driverProfile,
      hostess: _draft.hostessProfile,
    );
    setState(() => _busy = true);
    try {
      final ticket = await ref.read(otpRequestsProvider).ensureSent(phone);
      if (!mounted) return;
      if (!ticket.sent) showMessage(context, otpStillValidMessage);
      context.push(
        '/otp',
        extra: OtpArgs(
          phone: phone,
          registration: request,
          resendIn: ticket.resendIn,
        ),
      );
    } catch (error) {
      if (mounted) showMessage(context, errorMessage(error));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final title = switch (widget.role) {
      UserRole.company => 'Firma Üyeliği',
      UserRole.driver => 'Araç Sahibi / Şoför Üyeliği',
      UserRole.hostess => 'Hostes Üyeliği',
    };
    return Scaffold(
      appBar: AppBar(title: Text(title)),
      body: SafeArea(
        // SingleChildScrollView: ekran dışındaki alanlar da doğrulansın.
        child: SingleChildScrollView(
          keyboardDismissBehavior: ScrollViewKeyboardDismissBehavior.onDrag,
          padding: const EdgeInsets.fromLTRB(
            AppSpacing.page,
            0,
            AppSpacing.page,
            AppSpacing.xxl,
          ),
          child: Form(
            key: _form,
            // İlk gönderimden sonra hata yazıları yazdıkça güncellenir.
            autovalidateMode: _submitted
                ? AutovalidateMode.onUserInteraction
                : AutovalidateMode.disabled,
            onChanged: () {
              if (_problem != null) setState(() => _problem = null);
            },
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                ProfileFields(draft: _draft, showErrors: _submitted),
                const SizedBox(height: AppSpacing.lg),
                PhoneField(controller: _phone),
                const SizedBox(height: AppSpacing.sm),
                CheckboxListTile.adaptive(
                  contentPadding: EdgeInsets.zero,
                  controlAffinity: ListTileControlAffinity.leading,
                  isError: _submitted && !_accepted,
                  value: _accepted,
                  side: checkboxSide(
                    context,
                    isError: _submitted && !_accepted,
                  ),
                  onChanged: (value) => setState(() {
                    _accepted = value ?? false;
                    _problem = null;
                  }),
                  title: const Text(
                    'KVKK Aydınlatma Metni’ni ve Kullanım Koşulları’nı '
                    'okudum, kabul ediyorum.',
                  ),
                ),
                Wrap(
                  children: [
                    TextButton(
                      onPressed: () => context.push('/legal/privacy'),
                      child: const Text('Aydınlatma Metni'),
                    ),
                    TextButton(
                      onPressed: () => context.push('/legal/terms'),
                      child: const Text('Kullanım Koşulları'),
                    ),
                  ],
                ),
                const SizedBox(height: AppSpacing.md),
                if (_problem != null) FormProblem(_problem!),
                ValueListenableBuilder(
                  valueListenable: _draft.uploading,
                  builder: (context, uploading, _) => FilledButton(
                    onPressed: _busy || uploading ? null : _submit,
                    child: const Text('SMS Kodu Gönder'),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
