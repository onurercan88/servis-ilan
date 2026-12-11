import '../models/models.dart';

/// Users servisi.
abstract class UserRepository {
  /// Telefon ve hesap türü değiştirilemez.
  Future<Account> updateAccount(Account account);

  /// Hesabı ve ilanlarını kalıcı olarak siler (KVKK + App Store şartı).
  Future<void> deleteAccount();
}
