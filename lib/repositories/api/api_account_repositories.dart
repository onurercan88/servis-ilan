import 'dart:convert';

import 'package:dio/dio.dart';

import '../../core/errors/app_exception.dart';
import '../../models/models.dart';
import '../../services/api_client.dart';
import '../auth_repository.dart';
import '../block_repository.dart';
import '../saved_search_repository.dart';
import '../company_repository.dart';
import '../file_upload_repository.dart';
import '../user_repository.dart';

typedef _Json = Map<String, dynamic>;

/// Sunucuya ulaşılamadığında açılışta kullanılacak kopyayı saklar.
Future<void> _remember(ApiClient api, Account account) async {
  try {
    await api.tokens.writeAccount(jsonEncode(account.toJson()));
  } catch (_) {
    // Kopya yazılamasa da oturum açılır.
  }
}

class ApiAuthRepository implements AuthRepository {
  ApiAuthRepository(this.api);

  final ApiClient api;

  @override
  Future<void> requestOtp(String phone) =>
      api.post('/api/auth/otp', data: {'phone': phone});

  /// Yanıt: `{ "token": "...", "account": {...} }`
  Future<Account> _signIn(dynamic data) async {
    final json = data as _Json;
    final token = json['token'] as String;
    // Anahtar, hesap okunabildikten sonra saklanır.
    final account = Account.fromJson(json['account'] as _Json);
    await api.tokens.write(token);
    await _remember(api, account);
    return account;
  }

  @override
  Future<Account?> login(String phone, String code) async {
    try {
      return await _signIn(
        await api.post('/api/auth/login', data: {'phone': phone, 'code': code}),
      );
    } on AppException catch (error) {
      if (error.code == 'not_found') return null;
      rethrow;
    }
  }

  @override
  Future<Account> register(RegistrationRequest request, String code) async =>
      _signIn(
        await api.post(
          '/api/auth/register',
          data: {...request.toJson(), 'code': code},
        ),
      );

  /// Hiçbir hata açılışı engellemez. Anahtar yalnızca sunucu reddederse (401,
  /// 403, 404) ya da hesap okunamazsa silinir; sunucuya ulaşılamazsa oturum son
  /// bilinen hesapla sürer.
  @override
  Future<Account?> currentAccount() async {
    try {
      if (await api.tokens.read() == null) return null;
      final Object? data;
      try {
        data = await api.get('/api/users/me');
      } on AppException catch (error) {
        // Hesap silinmiş ya da engellenmiş (401'i istemci zaten siler).
        if (error.code == 'forbidden' || error.code == 'not_found') {
          await api.tokens.clear();
          return null;
        }
        return await _savedAccount();
      }
      // Gövde nesne değilse (ör. kablosuz ağın giriş sayfası) yanıt sunucudan
      // gelmemiştir.
      if (data is! _Json) return await _savedAccount();
      final Account account;
      try {
        account = Account.fromJson(data);
      } catch (_) {
        await api.tokens.clear();
        return null;
      }
      await _remember(api, account);
      return account;
    } catch (_) {
      return null;
    }
  }

  /// 401'de anahtarla birlikte bu kopya da silinmiş olur.
  Future<Account?> _savedAccount() async {
    final saved = await api.tokens.readAccount();
    return saved == null ? null : Account.fromJson(jsonDecode(saved) as _Json);
  }

  /// Oturum sunucuda da iptal edilir. Sunucuya ulaşılamasa ya da anahtar zaten
  /// geçersiz olsa da çıkış tamamlanır; kullanıcı ağ yüzünden beklemez.
  ///
  /// Sunucu iptali başarısız olursa kullanıcıya bildirilmez (bilinçli): çıkış
  /// yapan kişi beklemeden çıkmak ister ve yerel anahtar silindiği için bu
  /// cihaz artık oturum açamaz. Anahtardan emin olmak isteyen "Tüm cihazlardan
  /// çık"ı kullanır; o eylem iptal edilemezse hata gösterir ([logoutAll]).
  @override
  Future<void> logout() async {
    try {
      if (await api.tokens.read() != null) {
        await api.post('/api/auth/logout').timeout(_logoutWait);
      }
    } catch (_) {
      // Yerel anahtar her durumda silinir.
    }
    await api.tokens.clear();
  }

  /// Önce sunucu iptal eder; hata varsa (ağ, 429, 5xx...) yerel anahtar
  /// silinmez ve hata iletilir.
  ///
  /// İstisna 401: anahtar zaten geçersizdir (sunucu iptal etti ama yanıt
  /// kayboldu, ya da oturum süresi doldu). Anahtar `/api/auth/` yolunda
  /// [ApiClient] tarafından silinmez; hata verilseydi kullanıcı her denemede
  /// aynı hatayı görür, ölü oturum açık kalırdı. İstenen sonuç (bu anahtar
  /// artık kullanılamaz) gerçekleşmiş olduğundan başarı sayılır.
  @override
  Future<void> logoutAll() async {
    try {
      await api.post('/api/auth/logout-all');
    } on AppException catch (error) {
      if (error.code != 'unauthorized') rethrow;
    }
    await api.tokens.clear();
  }

  static const _logoutWait = Duration(seconds: 3);
}

class ApiBlockRepository implements BlockRepository {
  ApiBlockRepository(this.api);

  final ApiClient api;

  @override
  Future<List<BlockedUser>> blocked() async => [
    for (final item in await api.get('/api/blocks') as List)
      BlockedUser.fromJson(item as _Json),
  ];

  @override
  Future<void> block(String userId) => api.put('/api/blocks/$userId');

  @override
  Future<void> unblock(String userId) => api.delete('/api/blocks/$userId');
}

class ApiSavedSearchRepository implements SavedSearchRepository {
  ApiSavedSearchRepository(this.api);

  final ApiClient api;

  @override
  Future<List<SavedSearch>> list() async => [
    for (final item in await api.get('/api/saved-searches') as List)
      SavedSearch.fromJson(item as _Json),
  ];

  @override
  Future<SavedSearch> create(SearchFilter filter) async => SavedSearch.fromJson(
    await api.post('/api/saved-searches', data: filter.forAlert.toQuery())
        as _Json,
  );

  @override
  Future<void> delete(String id) => api.delete('/api/saved-searches/$id');
}

class ApiUserRepository implements UserRepository {
  ApiUserRepository(this.api);

  final ApiClient api;

  @override
  Future<Account> updateAccount(Account account) async {
    final updated = Account.fromJson(
      await api.put('/api/users/me', data: account.toJson()) as _Json,
    );
    await _remember(api, updated);
    return updated;
  }

  @override
  Future<void> deleteAccount() async {
    await api.delete('/api/users/me');
    await api.tokens.clear();
  }
}

class ApiCompanyRepository implements CompanyRepository {
  ApiCompanyRepository(this.api);

  final ApiClient api;

  @override
  Future<Company?> getCompany(String id) async {
    try {
      return Company.fromJson(await api.get('/api/companies/$id') as _Json);
    } on AppException catch (error) {
      if (error.code == 'not_found') return null;
      rethrow;
    }
  }
}

class ApiFileUploadRepository implements FileUploadRepository {
  ApiFileUploadRepository(this.api);

  final ApiClient api;

  /// Yanıt: `{ "url": "..." }`
  @override
  Future<String> uploadImage(List<int> bytes, String fileName) async {
    final data = await api.post(
      '/api/files',
      data: FormData.fromMap({
        'file': MultipartFile.fromBytes(bytes, filename: fileName),
      }),
    );
    return (data as _Json)['url'] as String;
  }
}
