import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/utils/validators.dart';
import '../../providers/core_providers.dart';
import '../../providers/repository_providers.dart';
import '../../shared/widgets/common.dart';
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
      await ref.read(authRepositoryProvider).requestOtp(phone);
      if (mounted) context.push('/otp', extra: OtpArgs(phone: phone));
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
            padding: const EdgeInsets.all(24),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(
                  'Telefon numaranızı girin, size SMS ile doğrulama kodu '
                  'gönderelim.',
                  style: Theme.of(context).textTheme.bodyLarge,
                ),
                const SizedBox(height: 20),
                PhoneField(controller: _phone, onSubmitted: _submit),
                const SizedBox(height: 16),
                FilledButton(
                  onPressed: _busy ? null : _submit,
                  child: const Text('Kod Gönder'),
                ),
                const SizedBox(height: 8),
                TextButton(
                  onPressed: () => context.pushReplacement('/register'),
                  child: const Text('Hesabınız yok mu? Üye olun'),
                ),
                if (isMock) ...[
                  const SizedBox(height: 24),
                  const InfoBanner(
                    text:
                        'Deneme modu: hazır hesaplardan birini seçebilirsiniz.',
                  ),
                  const SizedBox(height: 8),
                  Wrap(
                    spacing: 8,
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
