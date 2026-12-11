import 'dart:convert';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/repositories/api/api_account_repositories.dart';
import 'package:servis_ilan/repositories/api/api_listing_repositories.dart';
import 'package:servis_ilan/services/api_client.dart';
import 'package:servis_ilan/services/token_storage.dart';

import 'helpers.dart';

/// Sunucu yerine geçen Dio adaptörü.
class _FakeServer implements HttpClientAdapter {
  final requests = <RequestOptions>[];
  int status = 200;
  Object? body;

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    requests.add(options);
    return ResponseBody.fromString(
      jsonEncode(body),
      status,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

void main() {
  late _FakeServer server;
  late ApiClient api;

  setUp(() {
    server = _FakeServer();
    api = ApiClient(
      baseUrl: 'https://api.test',
      tokens: MemoryTokenStorage(),
      dio: Dio()..httpClientAdapter = server,
    );
  });

  test('giriş anahtarı saklar ve sonraki istekte gönderir', () async {
    final database = await openDatabase();
    server.body = {
      'token': 'test-token',
      'account': database.accounts['u-company']!.toJson(),
    };
    final account = await ApiAuthRepository(api).login('5000000001', '123456');
    expect(account!.company!.name, 'Yıldız Turizm Taşımacılık');

    server.body = [database.listings['l-1']!.toJson()];
    final listings = await ApiSearchRepository(api).search(
      const SearchFilter(type: ListingType.vehicleWanted, province: 'İstanbul'),
    );
    expect(listings.single.id, 'l-1');
    final request = server.requests.last;
    expect(request.uri.path, '/api/search/listings');
    expect(request.uri.queryParameters, {
      'type': 'vehicleWanted',
      'province': 'İstanbul',
    });
    expect(request.headers['Authorization'], 'Bearer test-token');
  });

  test('sunucu hatası AppException olur; 404 boş sonuç', () async {
    server
      ..status = 403
      ..body = {'code': 'forbidden', 'message': 'Yetkiniz yok.'};
    await expectLater(
      ApiListingRepository(api).delete('l-1'),
      throwsA(
        isA<AppException>().having((e) => e.message, 'm', 'Yetkiniz yok.'),
      ),
    );

    server
      ..status = 404
      ..body = null;
    expect(await ApiListingRepository(api).getById('yok'), isNull);
  });
}
