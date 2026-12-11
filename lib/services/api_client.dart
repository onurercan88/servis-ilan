import 'package:dio/dio.dart';

import '../core/errors/app_exception.dart';
import 'token_storage.dart';

/// ASP.NET Core Web API istemcisi: yetki başlığı ve ortak hata dönüşümü.
class ApiClient {
  ApiClient({required String baseUrl, required this.tokens, Dio? dio})
    : dio = dio ?? Dio() {
    this.dio.options
      ..baseUrl = baseUrl
      ..connectTimeout = const Duration(seconds: 10)
      ..receiveTimeout = const Duration(seconds: 20)
      ..headers['Accept'] = 'application/json';
    this.dio.interceptors.add(
      InterceptorsWrapper(
        onRequest: (options, handler) async {
          final token = await tokens.read();
          if (token != null) {
            options.headers['Authorization'] = 'Bearer $token';
          }
          handler.next(options);
        },
      ),
    );
  }

  final Dio dio;
  final TokenStorage tokens;

  Future<dynamic> get(String path, {Map<String, dynamic>? query}) =>
      _send(() => dio.get<dynamic>(path, queryParameters: query));

  Future<dynamic> post(String path, {Object? data}) =>
      _send(() => dio.post<dynamic>(path, data: data));

  Future<dynamic> put(String path, {Object? data}) =>
      _send(() => dio.put<dynamic>(path, data: data));

  Future<dynamic> delete(String path) => _send(() => dio.delete<dynamic>(path));

  Future<dynamic> _send(Future<Response<dynamic>> Function() request) async {
    try {
      return (await request()).data;
    } on DioException catch (error) {
      throw _map(error);
    }
  }

  /// Sunucunun `{ "code": "...", "message": "..." }` gövdesini kullanır.
  AppException _map(DioException error) {
    final data = error.response?.data;
    if (data is Map && data['message'] is String) {
      return AppException(
        data['message'] as String,
        code: data['code'] as String?,
      );
    }
    return switch (error.response?.statusCode) {
      401 => const AppException(
        'Oturum süreniz doldu. Tekrar giriş yapın.',
        code: 'unauthorized',
      ),
      403 => const AppException(
        'Bu işlem için yetkiniz yok.',
        code: 'forbidden',
      ),
      404 => const AppException('Kayıt bulunamadı.', code: 'not_found'),
      429 => const AppException(
        'Çok fazla deneme yaptınız. Biraz sonra tekrar deneyin.',
        code: 'rate_limited',
      ),
      _ => const AppException(
        'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edin.',
        code: 'network',
      ),
    };
  }
}
