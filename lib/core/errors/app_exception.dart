/// Kullanıcıya gösterilebilir mesaj taşıyan uygulama hatası.
/// Mock ve API repository'leri aynı tipi fırlatır.
class AppException implements Exception {
  const AppException(this.message, {this.code, this.retryAfter});

  final String message;

  /// Örn. `invalid_otp`, `phone_taken`, `unauthorized`, `not_found`.
  final String? code;

  /// Sunucu (429 ve 503'te `Retry-After`) bu süre dolmadan yeniden denemenin
  /// boşuna olduğunu bildirdiyse süre.
  final Duration? retryAfter;

  @override
  String toString() => message;
}

String errorMessage(Object error) => error is AppException
    ? error.message
    : 'Bir sorun oluştu. Lütfen tekrar deneyin.';
