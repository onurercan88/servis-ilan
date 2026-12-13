import 'dart:convert';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/repositories/api/api_account_repositories.dart';
import 'package:servis_ilan/repositories/api/api_listing_repositories.dart';
import 'package:servis_ilan/repositories/api/api_moderation_repository.dart';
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

  group('ilan onayı', () {
    test(
      'ilan JSON\'u onay alanlarını okur; eski kayıt onaylı sayılır',
      () async {
        final database = await openDatabase();
        server.body = [
          database.listings['l-17']!.toJson(),
          database.listings['l-20']!.toJson(),
          // Onay alanı olmayan eski yanıt.
          database.listings['l-1']!.toJson()
            ..remove('moderation')
            ..remove('submittedAt'),
        ];
        final mine = await ApiListingRepository(api).mine();
        expect(mine[0].moderation, ModerationStatus.pending);
        expect(mine[0].stateAt(testNow), ListingState.pending);
        expect(mine[1].stateAt(testNow), ListingState.rejected);
        expect(mine[1].rejectionReason, contains('ücret'));
        expect(mine[1].reviewedByName, 'Zeynep A.');
        expect(mine[2].moderation, ModerationStatus.approved);
        expect(mine[2].stateAt(testNow), ListingState.active);
      },
    );

    test('bekleyenler ve sayı', () async {
      final database = await openDatabase();
      final repository = ApiModerationRepository(api);

      server.body = [
        database.listings['l-17']!.toJson(),
        database.listings['l-18']!.toJson(),
      ];
      final pending = await repository.pending();
      expect(pending.map((l) => l.id), ['l-17', 'l-18']);
      var request = server.requests.last;
      expect(request.method, 'GET');
      expect(request.uri.path, '/api/moderation/listings');
      expect(request.uri.queryParameters, {'status': 'pending'});

      server.body = {'count': 3};
      expect(await repository.pendingCount(), 3);
      expect(server.requests.last.uri.path, '/api/moderation/count');

      server.body = [];
      expect(await repository.pending(), isEmpty);
      request = server.requests.last;
      expect(request.uri.path, '/api/moderation/listings');
    });

    test('onayla ve reddet', () async {
      final database = await openDatabase();
      final repository = ApiModerationRepository(api);

      server.body = database.listings['l-1']!.toJson();
      final approved = await repository.approve('l-17');
      expect(approved.moderation, ModerationStatus.approved);
      var request = server.requests.last;
      expect(request.method, 'POST');
      expect(request.uri.path, '/api/moderation/listings/l-17/approve');

      server.body = database.listings['l-20']!.toJson();
      final rejected = await repository.reject('l-18', '  Eksik bilgi  ');
      expect(rejected.moderation, ModerationStatus.rejected);
      request = server.requests.last;
      expect(request.method, 'POST');
      expect(request.uri.path, '/api/moderation/listings/l-18/reject');
      expect(request.data, {'reason': 'Eksik bilgi'});
    });

    test('moderatörler, kullanıcı arama ve yetki verme', () async {
      final database = await openDatabase();
      final repository = ApiModerationRepository(api);

      server.body = [
        database.accounts['u-admin']!.user.toJson(),
        database.accounts['u-moderator']!.user.toJson(),
      ];
      final staff = await repository.moderators();
      expect(staff.map((u) => u.staffRole), [
        StaffRole.admin,
        StaffRole.moderator,
      ]);
      expect(server.requests.last.uri.path, '/api/admin/moderators');

      server.body = [
        database.accounts['u-driver']!.toJson(),
        database.accounts['u-admin']!.toJson(),
      ];
      final found = await repository.searchUsers(' ahmet ');
      expect(found.map((a) => a.user.id), ['u-driver', 'u-admin']);
      expect(found.last.isAdmin, isTrue);
      var request = server.requests.last;
      expect(request.uri.path, '/api/admin/users');
      expect(request.uri.queryParameters, {'query': 'ahmet'});

      // Boş sorguda sunucuya gidilmez.
      final sent = server.requests.length;
      expect(await repository.searchUsers('  '), isEmpty);
      expect(server.requests, hasLength(sent));

      server.body = database.accounts['u-moderator']!.user.toJson();
      final user = await repository.setModerator('u-driver', true);
      expect(user.staffRole, StaffRole.moderator);
      request = server.requests.last;
      expect(request.method, 'PUT');
      expect(request.uri.path, '/api/admin/users/u-driver/moderator');
      expect(request.data, {'enabled': true});
    });

    test('yetkisiz istek 403; başka yetkili karar verdiyse 409', () async {
      final repository = ApiModerationRepository(api);
      server
        ..status = 403
        ..body = null;
      for (final call in [
        repository.pending,
        repository.pendingCount,
        repository.moderators,
        () => repository.approve('l-17'),
        () => repository.reject('l-17', 'Geçerli sebep'),
        () => repository.searchUsers('ahmet'),
        () => repository.setModerator('u-driver', true),
      ]) {
        await expectLater(
          call(),
          throwsA(
            isA<AppException>()
                .having((e) => e.code, 'code', 'forbidden')
                .having(
                  (e) => e.message,
                  'message',
                  'Bu işlem için yetkiniz yok.',
                ),
          ),
        );
      }

      server.status = 409;
      await expectLater(
        repository.approve('l-17'),
        throwsA(
          isA<AppException>().having((e) => e.code, 'code', 'invalid_state'),
        ),
      );

      // Sunucunun kendi mesajı (ör. red sebebi geçersiz) olduğu gibi gelir.
      server
        ..status = 400
        ..body = {'code': 'invalid_reason', 'message': 'Sebep çok kısa.'};
      await expectLater(
        repository.reject('l-17', 'abc'),
        throwsA(
          isA<AppException>()
              .having((e) => e.code, 'code', 'invalid_reason')
              .having((e) => e.message, 'message', 'Sebep çok kısa.'),
        ),
      );
    });
  });

  test('yayından kaldırma, şikâyetler ve hesap engeli uçları', () async {
    final database = await openDatabase();
    final repository = ApiModerationRepository(api);
    RequestOptions request() => server.requests.last;

    server.body = database.listings['l-20']!.toJson();
    await repository.remove(
      'l-1',
      '  Yanıltıcı ilan ',
      submittedAt: DateTime.utc(2026, 12, 11, 9),
    );
    expect(request().method, 'POST');
    expect(request().uri.path, '/api/moderation/listings/l-1/remove');
    expect(request().data, {
      'reason': 'Yanıltıcı ilan',
      'submittedAt': '2026-12-11T09:00:00.000Z',
    });

    server.body = [
      {
        'listing': database.listings['l-1']!.toJson(),
        'reportCount': 3,
        'reports': [
          {
            'reason': 'fraud',
            'note': 'Numara yanlış',
            'createdAt': '2026-12-11T09:00:00Z',
          },
        ],
      },
    ];
    final row = (await repository.reports()).single;
    expect(row.listing.id, 'l-1');
    expect(row.reportCount, 3);
    expect(row.reports.single.reason, ReportReason.fraud);
    expect(request().uri.path, '/api/moderation/reports');

    server.body = {'count': 4};
    expect(await repository.reportedCount(), 4);
    expect(request().uri.path, '/api/moderation/reports/count');

    server.body = null;
    await repository.dismissReports('l-1', until: row.reports.first.createdAt);
    expect(request().method, 'POST');
    expect(request().uri.path, '/api/moderation/listings/l-1/reports/dismiss');
    expect(request().data, {'until': '2026-12-11T09:00:00.000Z'});

    server.body = [database.accounts['u-driver']!.user.toJson()];
    expect((await repository.blockedAccounts()).single.id, 'u-driver');
    expect(request().uri.path, '/api/admin/users/blocked');

    server.body = database.accounts['u-driver']!.user.toJson();
    await repository.setBlocked('u-driver', true);
    expect(request().method, 'PUT');
    expect(request().uri.path, '/api/admin/users/u-driver/blocked');
    expect(request().data, {'enabled': true});
  });

  test('kullanıcı engeli uçları', () async {
    final repository = ApiBlockRepository(api);

    server.body = [
      {
        'userId': 'u-company',
        'name': 'Yıldız Turizm',
        'blockedAt': '2026-12-11T09:00:00Z',
      },
    ];
    final blocked = (await repository.blocked()).single;
    expect(blocked.userId, 'u-company');
    expect(blocked.name, 'Yıldız Turizm');
    expect(server.requests.last.uri.path, '/api/blocks');

    server.body = null;
    await repository.block('u-company');
    expect(server.requests.last.method, 'PUT');
    expect(server.requests.last.uri.path, '/api/blocks/u-company');

    await repository.unblock('u-company');
    expect(server.requests.last.method, 'DELETE');
    expect(server.requests.last.uri.path, '/api/blocks/u-company');
  });

  test('arama alarmı uçları', () async {
    final repository = ApiSavedSearchRepository(api);
    final row = {
      'id': 's-1',
      'criteria': {
        'q': null,
        'type': 'driverWanted',
        'province': 'İstanbul',
        'district': ['Kadıköy'],
        'salaryMin': 45000,
      },
      'createdAt': '2026-12-11T09:00:00Z',
    };

    server.body = [row];
    final listed = (await repository.list()).single;
    expect(listed.filter.type, ListingType.driverWanted);
    expect(listed.filter.districts, ['Kadıköy']);
    expect(server.requests.last.uri.path, '/api/saved-searches');

    server.body = row;
    await repository.create(
      const SearchFilter(province: 'İstanbul', onlyNew: true),
    );
    expect(server.requests.last.method, 'POST');
    expect(server.requests.last.data, {'province': 'İstanbul'});

    server.body = null;
    await repository.delete('s-1');
    expect(server.requests.last.method, 'DELETE');
    expect(server.requests.last.uri.path, '/api/saved-searches/s-1');
  });
}
