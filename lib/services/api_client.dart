import 'package:dio/dio.dart';

import '../core/errors/app_exception.dart';
import 'token_storage.dart';

/// ASP.NET Core Web API istemcisi: yetki başlığı ve ortak hata dönüşümü.
class ApiClient {
  ApiClient({
    required String baseUrl,
    required this.tokens,
    this.onUnauthorized,
    Dio? dio,
  }) : dio = dio ?? Dio() {
    this.dio.options
      ..baseUrl = baseUrl
      ..connectTimeout = const Duration(seconds: 10)
      ..receiveTimeout = const Duration(seconds: 20)
      ..headers['Accept'] = 'application/json';
    this.dio.interceptors.add(
      InterceptorsWrapper(
        onRequest: (options, handler) async {
          try {
            final token = await tokens.read();
            if (token != null) {
              options.headers['Authorization'] = 'Bearer $token';
            }
          } catch (_) {
            // Anahtar okunamazsa istek askıda kalmasın, anahtarsız gitsin.
          }
          handler.next(options);
        },
        onError: (error, handler) async {
          await _dropRejectedToken(error);
          handler.next(error);
        },
      ),
    );
  }

  final Dio dio;
  final TokenStorage tokens;

  /// Sunucu oturumu reddettiğinde (anahtar silindikten sonra) çağrılır.
  final void Function()? onUnauthorized;

  /// [cancel] iptal edilirse istek yarıda kesilir ve `cancelled` hatası döner.
  Future<dynamic> get(
    String path, {
    Map<String, dynamic>? query,
    CancelToken? cancel,
  }) => _send(
    () => dio.get<dynamic>(path, queryParameters: query, cancelToken: cancel),
  );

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

  /// Anahtarlı bir istek 401 aldıysa anahtarı siler. Durum koduna bakılır;
  /// gövdedeki `code` sunucuya göre değişebilir.
  Future<void> _dropRejectedToken(DioException error) async {
    final request = error.requestOptions;
    final sent = request.headers['Authorization'];
    if (error.response?.statusCode != 401 ||
        sent == null ||
        request.path.startsWith('/api/auth/')) {
      return;
    }
    try {
      // Eski bir isteğin yanıtı sonradan açılan oturumu kapatmasın.
      if (sent != 'Bearer ${await tokens.read()}') return;
      await tokens.clear();
    } catch (_) {
      // Güvenli depo hata verse de oturum kapatılır.
    }
    onUnauthorized?.call();
  }

  /// Sunucunun `{ "code": "...", "message": "..." }` gövdesini kullanır; yoksa
  /// duruma göre mesaj verir. Bağlantı mesajı yalnızca yanıt gelmediğinde.
  /// 429 ve 503'te `Retry-After` süresi hataya eklenir.
  AppException _map(DioException error) {
    if (error.type == DioExceptionType.cancel) {
      return const AppException('İstek iptal edildi.', code: 'cancelled');
    }
    final response = error.response;
    if (response == null) {
      return const AppException(
        'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edin.',
        code: 'network',
      );
    }
    final status = response.statusCode ?? 0;
    final wait = status == 429 || status == 503 ? _retryAfter(response) : null;
    final data = response.data;
    if (data is Map && data['message'] is String) {
      return AppException(
        data['message'] as String,
        code: data['code'] as String?,
        retryAfter: wait,
      );
    }
    final path = error.requestOptions.path;
    return switch (status) {
      401 when path == '/api/auth/login' || path == '/api/auth/register' =>
        const AppException('Doğrulama kodu hatalı.', code: 'invalid_otp'),
      401 => const AppException(
        'Oturum süreniz doldu. Tekrar giriş yapın.',
        code: 'unauthorized',
      ),
      403 => const AppException(
        'Bu işlem için yetkiniz yok.',
        code: 'forbidden',
      ),
      404 => const AppException('Kayıt bulunamadı.', code: 'not_found'),
      // Ör. başka bir yetkili ilanı zaten değerlendirmiş.
      409 => const AppException(
        'İlan bu işlem için uygun durumda değil.',
        code: 'invalid_state',
      ),
      413 => const AppException('Dosya çok büyük.', code: 'too_large'),
      415 => const AppException(
        'Bu dosya türü desteklenmiyor.',
        code: 'unsupported_type',
      ),
      429 => AppException(
        'Çok fazla deneme yaptınız. Biraz sonra tekrar deneyin.',
        code: 'rate_limited',
        retryAfter: wait,
      ),
      >= 500 => AppException(
        'Sunucuda bir sorun oluştu. Biraz sonra tekrar deneyin.',
        code: 'server_error',
        retryAfter: wait,
      ),
      // 400 ve diğerleri: ProblemDetails metni İngilizce olduğu için
      // gösterilmez.
      _ => const AppException(
        'İstek kabul edilmedi. Bilgileri kontrol edip tekrar deneyin.',
        code: 'invalid_request',
      ),
    };
  }

  /// `Retry-After` saniye cinsinden gelir (sunucu tarih biçimi kullanmaz).
  /// Anlaşılmayan ya da sıfır değer yok sayılır; bir güne sınırlanır.
  static Duration? _retryAfter(Response<dynamic> response) {
    final seconds = int.tryParse(
      response.headers.value('retry-after')?.trim() ?? '',
    );
    if (seconds == null || seconds <= 0) return null;
    return Duration(seconds: seconds.clamp(1, 86400));
  }
}
