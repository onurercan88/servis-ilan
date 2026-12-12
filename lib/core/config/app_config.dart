/// Derleme zamanı ayarları.
///
/// Gerçek API'ye geçiş:
/// `flutter run --dart-define=USE_API=true --dart-define=API_BASE_URL=https://api.ornek.com`
class AppConfig {
  const AppConfig({
    this.useApi = const bool.fromEnvironment('USE_API'),
    this.apiBaseUrl = const String.fromEnvironment(
      'API_BASE_URL',
      defaultValue: 'https://api.example.com',
    ),
    this.mockLatency = const Duration(milliseconds: 250),
  });

  final bool useApi;
  final String apiBaseUrl;

  /// Yükleniyor durumlarının görülebilmesi için sahte ağ gecikmesi.
  final Duration mockLatency;

  static const appName = 'Servisçiler Burada';

  /// Yalnızca mock modda geçerli doğrulama kodu.
  static const mockOtp = '123456';

  /// İlanların varsayılan yayın süresi.
  static const listingLifetime = Duration(days: 14);
}
