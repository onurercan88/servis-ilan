import '../models/models.dart';

/// Authentication servisi.
abstract class AuthRepository {
  /// SMS doğrulama kodu ister.
  Future<void> requestOtp(String phone);

  /// Kod doğruysa hesabı döner; numara kayıtlı değilse null.
  Future<Account?> login(String phone, String code);

  Future<Account> register(RegistrationRequest request, String code);

  /// Uygulama açılışında saklı oturum.
  Future<Account?> currentAccount();

  Future<void> logout();

  /// Hesabın tüm cihazlardaki oturumlarını kapatır. Sunucu iptal edemezse hata
  /// fırlatır ve yerel oturuma dokunmaz: kullanıcı iptalin yapılmadığını bilir.
  Future<void> logoutAll();
}
