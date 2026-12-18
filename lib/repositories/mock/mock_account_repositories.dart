import 'dart:convert';

import '../../core/config/app_config.dart';
import '../../core/errors/app_exception.dart';
import '../../models/models.dart';
import '../auth_repository.dart';
import '../block_repository.dart';
import '../saved_search_repository.dart';
import '../company_repository.dart';
import '../file_upload_repository.dart';
import '../user_repository.dart';
import 'mock_database.dart';
import 'mock_seed.dart';

class MockAuthRepository implements AuthRepository {
  MockAuthRepository(this.db);

  final MockDatabase db;

  @override
  Future<void> requestOtp(String phone) => db.run(() {});

  void _checkCode(String code) {
    if (code != AppConfig.mockOtp) {
      throw const AppException('Doğrulama kodu hatalı.', code: 'invalid_otp');
    }
  }

  @override
  Future<Account?> login(String phone, String code) => db.write(() {
    _checkCode(code);
    final account = db.accountByPhone(phone);
    if (account != null && db.blockedAccounts.contains(account.user.id)) {
      throw const AppException(
        'Hesabınız engellenmiş. Destek için bizimle iletişime geçin.',
        code: 'forbidden',
      );
    }
    if (account != null) db.sessionUserId = account.user.id;
    return account;
  });

  @override
  Future<Account> register(RegistrationRequest request, String code) =>
      db.write(() {
        _checkCode(code);
        if (db.accountByPhone(request.phone) != null) {
          throw const AppException(
            'Bu telefon numarası zaten kayıtlı. Giriş yapın.',
            code: 'phone_taken',
          );
        }
        final userId = db.nextId('u');
        final isCompany = request.role == UserRole.company;
        final account = Account(
          user: User(
            id: userId,
            role: request.role,
            fullName: request.fullName,
            phone: request.phone,
            province: request.province,
            district: request.district,
            photoUrl: isCompany ? null : request.imageUrl,
            createdAt: db.clock(),
          ),
          company: isCompany
              ? Company(
                  id: db.nextId('c'),
                  name: request.companyName!,
                  contactName: request.fullName,
                  province: request.province,
                  district: request.district,
                  logoUrl: request.imageUrl,
                )
              : null,
          driver: request.driver,
          hostess: request.hostess,
        );
        db.accounts[userId] = account;
        db.sessionUserId = userId;
        seedNotifications(db, userId);
        return account;
      });

  @override
  Future<Account?> currentAccount() => db.run(
    () => db.blockedAccounts.contains(db.sessionUserId)
        ? null
        : db.accounts[db.sessionUserId],
  );

  @override
  Future<void> logout() => db.write(() => db.sessionUserId = null);

  /// Mock tek cihazlıdır: yalnızca yerel çıkış yapılır.
  @override
  Future<void> logoutAll() => logout();
}

class MockUserRepository implements UserRepository {
  MockUserRepository(this.db);

  final MockDatabase db;

  @override
  Future<Account> updateAccount(Account account) => db.write(() {
    final current = db.currentAccount;
    final updated = Account(
      user: User(
        id: current.user.id,
        role: current.user.role,
        phone: current.user.phone,
        createdAt: current.user.createdAt,
        fullName: account.user.fullName,
        province: account.user.province,
        district: account.user.district,
        photoUrl: account.user.photoUrl,
        // Yetki profilden değiştirilemez.
        staffRole: current.user.staffRole,
      ),
      company: account.company,
      driver: account.driver,
      hostess: account.hostess,
    );
    db.accounts[updated.user.id] = updated;

    // İlanlardaki herkese açık ad ve görseli güncel tut.
    for (final listing in db.listings.values.toList()) {
      if (listing.ownerId != updated.user.id) continue;
      db.listings[listing.id] = listing.copyWith(
        ownerName: updated.company?.name ?? updated.user.publicName,
        ownerImageUrl: () => updated.imageUrl,
      );
    }
    return updated;
  });

  @override
  Future<void> deleteAccount() => db.write(() {
    final userId = db.currentAccount.user.id;
    final removed = {
      for (final listing in db.listings.values)
        if (listing.ownerId == userId) listing.id,
    };
    db.listings.removeWhere((id, _) => removed.contains(id));
    for (final ids in db.favorites.values) {
      ids.removeAll(removed);
    }
    db.favorites.remove(userId);
    db.notifications.remove(userId);
    db.userBlocks.remove(userId);
    db.savedSearches.remove(userId);
    for (final blocks in db.userBlocks.values) {
      blocks.remove(userId);
    }
    db.accounts.remove(userId);
    db.sessionUserId = null;
  });
}

class MockCompanyRepository implements CompanyRepository {
  MockCompanyRepository(this.db);

  final MockDatabase db;

  @override
  Future<Company?> getCompany(String id) => db.run(() {
    for (final account in db.accounts.values) {
      if (account.company?.id == id &&
          !db.blockedAccounts.contains(account.user.id)) {
        return account.company;
      }
    }
    return null;
  });
}

class MockBlockRepository implements BlockRepository {
  MockBlockRepository(this.db);

  final MockDatabase db;

  @override
  Future<List<BlockedUser>> blocked() => db.run(() {
    final blocks = db.userBlocks[db.currentAccount.user.id] ?? const {};
    return [
      for (final entry in blocks.entries)
        if (db.accounts[entry.key] case final account?)
          BlockedUser(
            userId: entry.key,
            name: account.company?.name ?? account.user.publicName,
            blockedAt: entry.value,
          ),
    ]..sort((a, b) => b.blockedAt.compareTo(a.blockedAt));
  });

  @override
  Future<void> block(String userId) => db.write(() {
    final viewerId = db.currentAccount.user.id;
    if (userId == viewerId) {
      throw const AppException(
        'Kendinizi engelleyemezsiniz.',
        code: 'validation_error',
      );
    }
    if (!db.accounts.containsKey(userId)) {
      throw const AppException('Kullanıcı bulunamadı.', code: 'not_found');
    }
    (db.userBlocks[viewerId] ??= {}).putIfAbsent(userId, db.clock);
  });

  @override
  Future<void> unblock(String userId) =>
      db.write(() => db.userBlocks[db.currentAccount.user.id]?.remove(userId));
}

class MockSavedSearchRepository implements SavedSearchRepository {
  MockSavedSearchRepository(this.db);

  final MockDatabase db;

  @override
  Future<List<SavedSearch>> list() =>
      db.run(() => [...?db.savedSearches[db.currentAccount.user.id]]);

  @override
  Future<SavedSearch> create(SearchFilter filter) => db.write(() {
    final userId = db.currentAccount.user.id;
    if (!filter.canAlert) {
      throw const AppException(
        'Haber verilebilmesi için en az bir süzgeç seçin.',
        code: 'validation_error',
      );
    }
    final searches = db.savedSearches[userId] ??= [];
    for (final existing in searches) {
      if (existing.filter.sameAlert(filter)) return existing;
    }
    if (searches.length >= maxSavedSearches) {
      throw const AppException(
        'En fazla $maxSavedSearches arama için haber alabilirsiniz. '
        'Önce birini silin.',
        code: 'limit_reached',
      );
    }
    final saved = SavedSearch(
      id: db.nextId('s'),
      filter: filter.forAlert,
      createdAt: db.clock(),
    );
    searches.insert(0, saved);
    return saved;
  });

  @override
  Future<void> delete(String id) => db.write(
    () => db.savedSearches[db.currentAccount.user.id]?.removeWhere(
      (s) => s.id == id,
    ),
  );
}

class MockFileUploadRepository implements FileUploadRepository {
  MockFileUploadRepository(this.db);

  final MockDatabase db;

  @override
  Future<String> uploadImage(List<int> bytes, String fileName) => db.run(() {
    if (bytes.length > 2 * 1024 * 1024) {
      throw const AppException('Görsel 2 MB’tan küçük olmalı.');
    }
    final type = fileName.toLowerCase().endsWith('.png') ? 'png' : 'jpeg';
    return 'data:image/$type;base64,${base64Encode(bytes)}';
  });
}
