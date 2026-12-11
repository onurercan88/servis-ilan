import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/utils/validators.dart';
import '../../models/models.dart';
import '../../providers/repository_providers.dart';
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

  @override
  void dispose() {
    _draft.dispose();
    _phone.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    setState(() => _submitted = true);
    final fieldsValid = _form.currentState!.validate();
    if (!fieldsValid || !_draft.selectionsValid || !_accepted) {
      showMessage(
        context,
        _accepted
            ? 'Lütfen eksik alanları tamamlayın.'
            : 'Devam etmek için KVKK onayını işaretleyin.',
      );
      return;
    }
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
      await ref.read(authRepositoryProvider).requestOtp(phone);
      if (mounted) {
        context.push(
          '/otp',
          extra: OtpArgs(phone: phone, registration: request),
        );
      }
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
          padding: const EdgeInsets.fromLTRB(20, 0, 20, 24),
          child: Form(
            key: _form,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                ProfileFields(draft: _draft, showErrors: _submitted),
                const SizedBox(height: 16),
                PhoneField(controller: _phone),
                const SizedBox(height: 8),
                CheckboxListTile.adaptive(
                  contentPadding: EdgeInsets.zero,
                  controlAffinity: ListTileControlAffinity.leading,
                  isError: _submitted && !_accepted,
                  value: _accepted,
                  onChanged: (value) =>
                      setState(() => _accepted = value ?? false),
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
                const SizedBox(height: 8),
                FilledButton(
                  onPressed: _busy ? null : _submit,
                  child: const Text('SMS Kodu Gönder'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
