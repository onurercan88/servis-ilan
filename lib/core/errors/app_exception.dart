/// Kullanıcıya gösterilebilir mesaj taşıyan uygulama hatası.
/// Mock ve API repository'leri aynı tipi fırlatır.
class AppException implements Exception {
  const AppException(this.message, {this.code});

  final String message;

  /// Örn. `invalid_otp`, `phone_taken`, `unauthorized`, `not_found`.
  final String? code;

  @override
  String toString() => message;
}

String errorMessage(Object error) => error is AppException
    ? error.message
    : 'Bir sorun oluştu. Lütfen tekrar deneyin.';
