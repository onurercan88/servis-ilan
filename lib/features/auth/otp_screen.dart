import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/config/app_config.dart';
import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/otp_provider.dart';
import '../../providers/return_location_provider.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';

class OtpArgs {
  const OtpArgs({
    required this.phone,
    this.registration,
    this.resendIn = OtpRequests.resendAfter,
  });

  final String phone;

  /// "Tekrar gönder" düğmesinin açılmasına kalan süre. Daha önce gönderilen kod
  /// kullanılıyorsa 60 saniyeden azdır.
  final Duration resendIn;

  /// Doluysa doğrulama sonrası üyelik tamamlanır, boşsa giriş yapılır.
  final RegistrationRequest? registration;
}

class OtpScreen extends ConsumerStatefulWidget {
  const OtpScreen({super.key, required this.args});

  final OtpArgs args;

  @override
  ConsumerState<OtpScreen> createState() => _OtpScreenState();
}

class _OtpScreenState extends ConsumerState<OtpScreen> {
  static const _tabs = ['/home', '/search', '/create', '/account'];

  /// "Tekrar gönder" başarısız olunca sunucu süre bildirmediyse bekleme:
  /// hata alan kullanıcı düğmeye art arda basıp istek yağdırmasın.
  static const _failedResendWait = Duration(seconds: 5);

  final _code = TextEditingController();
  Timer? _timer;
  var _remaining = 0;

  /// Sunucu doğrulamayı süreli reddettiyse (429, kilit) sayım bitene kadar
  /// "Doğrula" da kapalıdır; yeniden denemek yalnızca bekleme süresini uzatır.
  var _locked = false;
  var _busy = false;
  var _resending = false;
  var _notRegistered = false;

  /// Sunucunun reddettiği son kod: aynı kodla 6. haneden otomatik doğrulama
  /// döngüye girmesin.
  String? _rejectedCode;
  String? _error;

  @override
  void initState() {
    super.initState();
    _startCountdown(widget.args.resendIn);
  }

  void _startCountdown(Duration wait, {bool lock = false}) {
    _timer?.cancel();
    _remaining = (wait.inMilliseconds / 1000).ceil();
    _locked = lock && _remaining > 0;
    if (_remaining <= 0) return;
    _timer = Timer.periodic(const Duration(seconds: 1), (timer) {
      if (!mounted) return;
      setState(() {
        _remaining--;
        if (_remaining <= 0) _locked = false;
      });
      if (_remaining <= 0) timer.cancel();
    });
  }

  /// Uzun beklemeler (ör. 60 dakikalık kilit) dakikayla gösterilir.
  String _waitLabel() =>
      _remaining > 90 ? '${(_remaining / 60).ceil()} dk' : '$_remaining sn';

  @override
  void dispose() {
    _timer?.cancel();
    _code.dispose();
    super.dispose();
  }

  Future<void> _resend() async {
    // Yanıt beklenirken ikinci dokunuş ikinci SMS istemesin.
    if (_resending) return;
    _resending = true;
    try {
      final ticket = await ref
          .read(otpRequestsProvider)
          .send(widget.args.phone);
      if (!mounted) return;
      setState(() {
        _rejectedCode = null;
        _startCountdown(ticket.resendIn);
      });
      showMessage(context, 'Kod tekrar gönderildi.');
    } catch (error) {
      if (!mounted) return;
      // Sunucu bekleme süresi bildirdiyse (429, kilit) düğme o süre kapalı
      // kalır; bildirmediyse kısa bir bekleme konur.
      final wait = error is AppException ? error.retryAfter : null;
      setState(() => _startCountdown(wait ?? _failedResendWait));
      showMessage(context, errorMessage(error));
    } finally {
      _resending = false;
    }
  }

  /// Giriş bir sayfadan istendiyse oraya döner, yoksa ana sayfaya gider.
  /// Sekme dışındaki sayfa, geri dönülebilsin diye ana sayfanın üstüne açılır.
  void _finish(GoRouter router, String? returnTo) {
    final target = returnTo ?? '/home';
    if (_tabs.contains(target)) {
      router.go(target);
    } else {
      router.go('/home');
      router.push(target);
    }
  }

  Future<void> _verify() async {
    if (_busy || _locked) return;
    if (_code.text.length != 6) {
      setState(() => _error = '6 haneli kodu girin');
      return;
    }
    final code = _code.text;
    final router = GoRouter.of(context);
    final session = ref.read(sessionProvider.notifier);
    final returnLocation = ref.read(returnLocationProvider.notifier);
    final registration = widget.args.registration;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      if (registration != null) {
        await session.register(registration, code);
        _finish(router, returnLocation.take());
      } else {
        final account = await session.login(widget.args.phone, code);
        if (account != null) {
          _finish(router, returnLocation.take());
        } else if (mounted) {
          setState(() => _notRegistered = true);
        }
      }
    } catch (error) {
      if (mounted) {
        setState(() {
          _error = errorMessage(error);
          _rejectedCode = code;
          final wait = error is AppException ? error.retryAfter : null;
          if (wait != null) _startCountdown(wait, lock: true);
        });
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final isMock = !ref.watch(appConfigProvider).useApi;

    return Scaffold(
      appBar: AppBar(title: const Text('Doğrulama')),
      body: SafeArea(
        child: ListView(
          padding: const EdgeInsets.fromLTRB(
            AppSpacing.page,
            AppSpacing.lg,
            AppSpacing.page,
            AppSpacing.xxl,
          ),
          children: [
            Text(
              '${formatPhone(widget.args.phone)} numarasına gönderilen '
              '6 haneli kodu girin.',
              style: theme.textTheme.bodyLarge,
            ),
            const SizedBox(height: AppSpacing.xxl),
            TextField(
              controller: _code,
              autofocus: true,
              keyboardType: TextInputType.number,
              autofillHints: const [AutofillHints.oneTimeCode],
              inputFormatters: [
                FilteringTextInputFormatter.digitsOnly,
                LengthLimitingTextInputFormatter(6),
              ],
              textAlign: TextAlign.center,
              // Kod hanelerinin aralığı okunurluk içindir; tema harf aralığı
              // yalnızca bu alanda açılır.
              style: theme.textTheme.headlineMedium?.copyWith(letterSpacing: 8),
              decoration: InputDecoration(
                labelText: 'Doğrulama kodu',
                errorText: _error,
              ),
              onChanged: (value) {
                // Reddedilen kod, değiştirilmeden yeniden denenmez.
                if (value.length == 6 && value != _rejectedCode) _verify();
              },
            ),
            const SizedBox(height: AppSpacing.xl),
            FilledButton(
              onPressed: _busy || _locked ? null : _verify,
              child: _busy
                  ? const SizedBox.square(
                      dimension: 22,
                      child: CircularProgressIndicator(strokeWidth: 2.5),
                    )
                  : const Text('Doğrula'),
            ),
            const SizedBox(height: AppSpacing.sm),
            TextButton(
              onPressed: _remaining > 0 ? null : _resend,
              child: Text(
                _remaining > 0
                    ? 'Tekrar gönder (${_waitLabel()})'
                    : 'Kodu tekrar gönder',
              ),
            ),
            if (_notRegistered) ...[
              const SizedBox(height: AppSpacing.lg),
              const InfoBanner(
                text: 'Bu numarayla kayıtlı bir hesap yok. Üye olabilirsiniz.',
              ),
              const SizedBox(height: AppSpacing.md),
              OutlinedButton(
                onPressed: () => context.pushReplacement('/register'),
                child: const Text('Üye Ol'),
              ),
            ],
            if (isMock) ...[
              const SizedBox(height: AppSpacing.xxl),
              const InfoBanner(
                text: 'Deneme modu: SMS gönderilmez, kod ${AppConfig.mockOtp}.',
              ),
            ],
          ],
        ),
      ),
    );
  }
}
