import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// API erişim anahtarı ve hesabın son kopyası. iOS'ta Keychain, Android'de
/// şifreli depoda tutulur.
abstract class TokenStorage {
  Future<String?> read();
  Future<void> write(String token);

  /// Sunucuya ulaşılamadığında açılışta kullanılan hesap (JSON).
  Future<String?> readAccount();
  Future<void> writeAccount(String json);

  /// Anahtarı ve hesap kopyasını siler.
  Future<void> clear();
}

class SecureTokenStorage implements TokenStorage {
  static const _key = 'auth_token';
  static const _accountKey = 'auth_account';
  // iOS: anahtar cihaza bağlıdır; şifreli yedekle başka cihaza taşınmaz.
  // İlk kilit açılışından sonra arka planda da okunabilir. Android yedeği
  // zaten kapalıdır.
  final _storage = const FlutterSecureStorage(
    iOptions: IOSOptions(
      accessibility: KeychainAccessibility.first_unlock_this_device,
    ),
  );

  @override
  Future<String?> read() => _storage.read(key: _key);

  @override
  Future<void> write(String token) => _storage.write(key: _key, value: token);

  @override
  Future<String?> readAccount() => _storage.read(key: _accountKey);

  @override
  Future<void> writeAccount(String json) =>
      _storage.write(key: _accountKey, value: json);

  @override
  Future<void> clear() async {
    await _storage.delete(key: _key);
    await _storage.delete(key: _accountKey);
  }
}

class MemoryTokenStorage implements TokenStorage {
  String? _token;
  String? _account;

  @override
  Future<String?> read() async => _token;

  @override
  Future<void> write(String token) async => _token = token;

  @override
  Future<String?> readAccount() async => _account;

  @override
  Future<void> writeAccount(String json) async => _account = json;

  @override
  Future<void> clear() async {
    _token = null;
    _account = null;
  }
}
