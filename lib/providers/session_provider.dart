import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/models.dart';
import 'core_providers.dart';
import 'otp_provider.dart';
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

  /// Yönetim yetkisi (moderatör ya da yönetici). Arayüzü göstermek içindir;
  /// asıl yetki kontrolü sunucudadır.
  bool get isStaff => account?.isStaff ?? false;
  bool get canModerate => account?.canModerate ?? false;
  bool get isAdmin => account?.isAdmin ?? false;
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
    if (account != null) {
      ref.read(otpRequestsProvider).consumed(phone);
      state = SessionState(account: account);
    }
    return account;
  }

  Future<void> register(RegistrationRequest request, String code) async {
    final account = await ref
        .read(authRepositoryProvider)
        .register(request, code);
    ref.read(otpRequestsProvider).consumed(request.phone);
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

  Future<void>? _refreshing;

  /// Sunucuda değişen yetkiyi alır: moderatör yetkisi başka cihazdan verilmiş
  /// ya da alınmış olabilir. Aynı anda gelen istekler tek isteğe indirilir.
  /// Hata, boş yanıt ya da başka hesabın yanıtı oturuma dokunmaz (reddedilen
  /// anahtarı zaten istemci kapatır).
  Future<void> refreshAccount() =>
      _refreshing ??= _refreshAccount().whenComplete(() => _refreshing = null);

  Future<void> _refreshAccount() async {
    final id = state.account?.user.id;
    if (id == null) return;
    final Account? fresh;
    try {
      fresh = await ref.read(authRepositoryProvider).currentAccount();
    } catch (_) {
      return;
    }
    if (!ref.mounted || fresh == null || fresh.user.id != id) return;
    final current = state.account;
    // Bu arada çıkış yapıldıysa ya da hesap değiştiyse yanıt atılır. Yalnızca
    // yetki alınır: bu arada kaydedilen profilin üstüne eski yanıt yazılmasın.
    if (current?.user.id != id || fresh.staffRole == current!.staffRole) return;
    state = SessionState(account: current.withStaffRole(fresh.staffRole));
  }

  Future<void> logout() async {
    await ref.read(authRepositoryProvider).logout();
    await _forgetCity();
    state = const SessionState();
  }

  /// Tüm cihazlardaki oturumları kapatır. Sunucu iptal edemezse hata fırlar ve
  /// oturum olduğu gibi kalır.
  Future<void> logoutAll() async {
    await ref.read(authRepositoryProvider).logoutAll();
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

final isStaffProvider = Provider<bool>(
  (ref) => ref.watch(sessionProvider.select((s) => s.isStaff)),
);

final canModerateProvider = Provider<bool>(
  (ref) => ref.watch(sessionProvider.select((s) => s.canModerate)),
);

final isAdminProvider = Provider<bool>(
  (ref) => ref.watch(sessionProvider.select((s) => s.isAdmin)),
);
