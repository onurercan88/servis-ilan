import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../core/utils/validators.dart';
import '../../providers/core_providers.dart';
import '../../providers/otp_provider.dart';
import '../../shared/info_page.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/form_fields.dart';
import 'otp_screen.dart';
import 'phone_field.dart';

class PhoneLoginScreen extends ConsumerStatefulWidget {
  const PhoneLoginScreen({super.key});

  @override
  ConsumerState<PhoneLoginScreen> createState() => _PhoneLoginScreenState();
}

class _PhoneLoginScreenState extends ConsumerState<PhoneLoginScreen> {
  final _form = GlobalKey<FormState>();
  final _phone = TextEditingController();
  var _busy = false;
  var _submitted = false;

  static const _demoAccounts = [
    ('Firma', '500 000 00 01'),
    ('Şoför', '500 000 00 02'),
    ('Hostes', '500 000 00 03'),
    ('Yönetici', '500 000 00 00'),
    ('Moderatör', '500 000 00 04'),
  ];

  @override
  void dispose() {
    _phone.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (_busy) return;
    setState(() => _submitted = true);
    if (!_form.currentState!.validate()) return;
    final phone = normalizePhone(_phone.text)!;
    setState(() => _busy = true);
    try {
      final ticket = await ref.read(otpRequestsProvider).ensureSent(phone);
      if (!mounted) return;
      if (!ticket.sent) showMessage(context, otpStillValidMessage);
      context.push(
        '/otp',
        extra: OtpArgs(phone: phone, resendIn: ticket.resendIn),
      );
    } catch (error) {
      if (mounted) showMessage(context, errorMessage(error));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final isMock = !ref.watch(appConfigProvider).useApi;
    return Scaffold(
      appBar: AppBar(title: const Text('Giriş Yap')),
      body: SafeArea(
        child: Form(
          key: _form,
          autovalidateMode: _submitted
              ? AutovalidateMode.onUserInteraction
              : AutovalidateMode.disabled,
          child: SingleChildScrollView(
            padding: const EdgeInsets.fromLTRB(
              AppSpacing.page,
              AppSpacing.lg,
              AppSpacing.page,
              AppSpacing.xxl,
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(
                  'Telefon numaranızı girin, size SMS ile doğrulama kodu '
                  'gönderelim.',
                  style: Theme.of(context).textTheme.bodyLarge,
                ),
                const SizedBox(height: AppSpacing.xxl),
                PhoneField(controller: _phone, onSubmitted: _submit),
                const SizedBox(height: AppSpacing.lg),
                const PrivacyNotice(),
                const SizedBox(height: AppSpacing.md),
                FilledButton(
                  onPressed: _busy ? null : _submit,
                  child: const Text('Kod Gönder'),
                ),
                const SizedBox(height: AppSpacing.sm),
                TextButton(
                  onPressed: () => context.pushReplacement('/register'),
                  child: const Text('Hesabınız yok mu? Üye olun'),
                ),
                if (isMock) ...[
                  const SizedBox(height: AppSpacing.xxl),
                  const InfoBanner(
                    text:
                        'Deneme modu: hazır hesaplardan birini seçebilirsiniz.',
                  ),
                  const SizedBox(height: AppSpacing.md),
                  Wrap(
                    spacing: AppSpacing.sm,
                    // Çipin 48 px dokunma alanı satırlar arasına zaten pay verir.
                    runSpacing: chipRunSpacing(context),
                    children: [
                      for (final (label, phone) in _demoAccounts)
                        ActionChip(
                          label: Text('$label demo'),
                          onPressed: () => _phone.text = phone,
                        ),
                    ],
                  ),
                ],
              ],
            ),
          ),
        ),
      ),
    );
  }
}
