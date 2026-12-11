import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/models.dart';
import 'core_providers.dart';
import 'repository_providers.dart';
import 'settings_provider.dart';

/// Açılışta saklı oturum (`main` içinde yüklenir).
final initialAccountProvider = Provider<Account?>((ref) => null);

class SessionState {
  const SessionState({this.account, this.isGuest = false});

  final Account? account;

  /// Üye olmadan ilanlara göz atma.
  final bool isGuest;

  bool get isSignedIn => account != null;
}

class SessionController extends Notifier<SessionState> {
  @override
  SessionState build() {
    ref.listen(sessionExpiryProvider, (_, _) => _expire());
    return SessionState(account: ref.read(initialAccountProvider));
  }

  void continueAsGuest() => state = const SessionState(isGuest: true);

  /// Numara kayıtlı değilse null döner.
  Future<Account?> login(String phone, String code) async {
    final account = await ref.read(authRepositoryProvider).login(phone, code);
    if (account != null) state = SessionState(account: account);
    return account;
  }

  Future<void> register(RegistrationRequest request, String code) async {
    final account = await ref
        .read(authRepositoryProvider)
        .register(request, code);
    // Oturum atamasından önce: yönlendirme ile doğrulama ekranından ayrılma
    // arasında bekleme olmasın.
    await _forgetCity();
    state = SessionState(account: account);
  }

  Future<void> updateAccount(Account account) async {
    final updated = await ref
        .read(userRepositoryProvider)
        .updateAccount(account);
    state = SessionState(account: updated);
  }

  Future<void> logout() async {
    await ref.read(authRepositoryProvider).logout();
    await _forgetCity();
    state = const SessionState();
  }

  Future<void> deleteAccount() async {
    await ref.read(userRepositoryProvider).deleteAccount();
    await _forgetCity();
    state = const SessionState();
  }

  /// Sunucu oturumu reddetti; anahtar zaten silindi.
  void _expire() {
    if (!state.isSignedIn) return;
    state = const SessionState();
    _forgetCity();
  }

  /// Ana sayfadaki şehir seçimi sonraki hesaba geçmesin.
  Future<void> _forgetCity() => ref.read(settingsProvider.notifier).clearCity();
}

final sessionProvider = NotifierProvider<SessionController, SessionState>(
  SessionController.new,
);

final accountProvider = Provider<Account?>(
  (ref) => ref.watch(sessionProvider).account,
);
