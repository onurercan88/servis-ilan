import 'package:dio/dio.dart';

import '../../core/errors/app_exception.dart';
import '../../models/models.dart';
import '../../services/api_client.dart';
import '../auth_repository.dart';
import '../company_repository.dart';
import '../file_upload_repository.dart';
import '../user_repository.dart';

typedef _Json = Map<String, dynamic>;

class ApiAuthRepository implements AuthRepository {
  ApiAuthRepository(this.api);

  final ApiClient api;

  @override
  Future<void> requestOtp(String phone) =>
      api.post('/api/auth/otp', data: {'phone': phone});

  /// Yanıt: `{ "token": "...", "account": {...} }`
  Future<Account> _signIn(dynamic data) async {
    final json = data as _Json;
    await api.tokens.write(json['token'] as String);
    return Account.fromJson(json['account'] as _Json);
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

  @override
  Future<Account?> currentAccount() async {
    if (await api.tokens.read() == null) return null;
    try {
      return Account.fromJson(await api.get('/api/users/me') as _Json);
    } on AppException {
      return null;
    }
  }

  @override
  Future<void> logout() => api.tokens.clear();
}

class ApiUserRepository implements UserRepository {
  ApiUserRepository(this.api);

  final ApiClient api;

  @override
  Future<Account> updateAccount(Account account) async => Account.fromJson(
    await api.put('/api/users/me', data: account.toJson()) as _Json,
  );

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
