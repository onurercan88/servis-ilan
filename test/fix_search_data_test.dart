import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/repositories/api/api_listing_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_account_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/repositories/mock/mock_listing_repositories.dart';
import 'package:servis_ilan/services/api_client.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/services/photo_picker.dart';
import 'package:servis_ilan/services/token_storage.dart';
import 'package:servis_ilan/shared/widgets/form_fields.dart';

import 'helpers.dart';

/// Profil görseli (firmada logo) [image] olan hesap kopyası.
Account _withImage(Account account, String? image) {
  final user = account.user;
  final company = account.company;
  return Account(
    user: User(
      id: user.id,
      role: user.role,
      fullName: user.fullName,
      phone: user.phone,
      province: user.province,
      district: user.district,
      createdAt: user.createdAt,
      photoUrl: company == null ? image : null,
    ),
    company: company == null
        ? null
        : Company(
            id: company.id,
            name: company.name,
            contactName: company.contactName,
            province: company.province,
            district: company.district,
            logoUrl: image,
          ),
    driver: account.driver,
    hostess: account.hostess,
  );
}

/// Sorguyu kaydedip boş liste dönen sunucu.
class _RecordingServer implements HttpClientAdapter {
  RequestOptions? request;

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    request = options;
    return ResponseBody.fromString(
      '[]',
      200,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

// Elle kurulmuş görsel parçaları. "KONUM" yazan her şey silinmeli.

const _soi = [0xFF, 0xD8];
const _eoi = [0xFF, 0xD9];
const _exif = [0x45, 0x78, 0x69, 0x66, 0x00, 0x00];
const _pngStart = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

List<int> _segment(int marker, List<int> payload) => [
  0xFF,
  marker,
  (payload.length + 2) >> 8,
  (payload.length + 2) & 0xFF,
  ...payload,
];

/// Telefonun yazdığı gibi küçük uçlu TIFF: GPS dizini ve yön etiketi.
List<int> _cameraTiff(int orientation) => [
  0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, // başlık
  0x02, 0x00, // iki etiket
  0x25, 0x88, 0x04, 0x00, 0x01, 0x00, 0x00, 0x00, 0x26, 0x00, 0x00, 0x00, // GPS
  0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, orientation, 0x00, 0x00, 0x00,
  0x00, 0x00, 0x00, 0x00,
  ...'KONUM'.codeUnits,
];

/// Temizlikten sonra beklenen, yalnızca yön taşıyan TIFF.
List<int> _cleanTiff(int orientation) => [
  0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08, //
  0x00, 0x01, //
  0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, orientation, 0x00, 0x00,
  0x00, 0x00, 0x00, 0x00,
];

/// CRC temizlik sırasında denetlenmez; korunan parçalarda aynen kalır.
List<int> _chunk(String type, List<int> data, [List<int> crc = const []]) => [
  0,
  0,
  data.length >> 8,
  data.length & 0xFF,
  ...type.codeUnits,
  ...data,
  ...(crc.isEmpty ? const [1, 2, 3, 4] : crc),
];

Uint8List _strip(List<int> bytes) =>
    stripImageMetadata(Uint8List.fromList(bytes));

void main() {
  setUpAll(() => EditableText.debugDeterministicCursor = true);

  group('kaldırılan görsel ilanlardan da silinir', () {
    for (final (phone, userId) in [
      ('5000000003', 'u-hostess'),
      ('5000000001', 'u-company'),
    ]) {
      test(userId, () async {
        final store = MemoryStore();
        final database = await openDatabase(store);
        final account = (await MockAuthRepository(database)
            .login(phone, '123456'))!;
        final users = MockUserRepository(database);

        Iterable<String?> images(MockDatabase db) => db.listings.values
            .where((l) => l.ownerId == userId)
            .map((l) => l.ownerImageUrl);

        const url = 'https://ornek.test/a.jpg';
        await users.updateAccount(_withImage(account, url));
        expect(images(database), isNotEmpty);
        expect(images(database), everyElement(url));

        // Görsel verilmeyen güncellemeler görseli korur.
        final listing = database.listings.values.firstWhere(
          (l) => l.ownerId == userId,
        );
        expect(
          listing.copyWith(status: ListingStatus.unpublished).ownerImageUrl,
          url,
        );

        await users.updateAccount(_withImage(account, null));
        expect(images(database), everyElement(isNull));
        expect(images(await openDatabase(store)), everyElement(isNull));
      });
    }
  });

  group('fotoğraf üst verileri', () {
    final jfif = _segment(0xE0, [
      ...'JFIF\x00'.codeUnits,
      1, 1, 0, 0, 1, 0, 1, 0, 0, //
    ]);
    final icc = _segment(0xE2, 'ICC_PROFILE\x00\x01\x01renk'.codeUnits);
    final tables = [
      ..._segment(0xDB, [0, 1, 2]),
      ..._segment(0xC0, [8, 0, 1, 0, 1, 1, 1, 0x11, 0]),
      ..._segment(0xC4, [0, 3]),
    ];
    final scanHeader = _segment(0xDA, [1, 1, 0, 0, 0x3F, 0]);
    final scans = [
      ...scanHeader,
      // Veri içindeki FF 00 ve yeniden başlatma işareti bölüm sonu değildir.
      0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56,
      ...scanHeader,
      0x78,
    ];

    test('JPEG: GPS, XMP, yorum ve sona eklenenler silinir; yön kalır', () {
      final exif = _segment(0xE1, [..._exif, ..._cameraTiff(6)]);
      final clean = _strip([
        ..._soi,
        ...jfif,
        ...exif,
        ..._segment(0xE1, 'http://ns.adobe.com/xap/1.0/\x00KONUM'.codeUnits),
        ...icc,
        ..._segment(0xE2, 'MPF\x00KONUM'.codeUnits),
        ..._segment(0xED, 'Photoshop 3.0\x00KONUM'.codeUnits),
        ..._segment(0xFE, 'KONUM'.codeUnits),
        ...tables,
        ...scans,
        ..._eoi,
        ..._soi, ...exif, ..._eoi, // ek görsel
      ]);

      expect(clean, [
        ..._soi,
        ...jfif,
        ..._segment(0xE1, [..._exif, ..._cleanTiff(6)]),
        ...icc,
        ...tables,
        ...scans,
        ..._eoi,
      ]);
      expect(String.fromCharCodes(clean), isNot(contains('KONUM')));
      expect(_strip(clean), clean);
    });

    test('JPEG: düz fotoğrafta EXIF hiç kalmaz', () {
      final clean = _strip([
        ..._soi,
        ..._segment(0xE1, [..._exif, ..._cameraTiff(1)]),
        ...scans,
        ..._eoi,
      ]);
      expect(clean, [..._soi, ...scans, ..._eoi]);
    });

    test('PNG: EXIF, metin ve tarih silinir; yön kalır', () {
      final header = _chunk('IHDR', [0, 0, 0, 1, 0, 0, 0, 1, 8, 0, 0, 0, 0]);
      final pixels = _chunk('IDAT', [0x78, 0x9C, 0x63, 0x00]);
      final end = _chunk('IEND', []);

      final clean = _strip([
        ..._pngStart,
        ...header,
        ..._chunk('eXIf', _cameraTiff(6)),
        ..._chunk('tEXt', 'Comment\x00KONUM'.codeUnits),
        ..._chunk('iTXt', 'XML:com.adobe.xmp\x00KONUM'.codeUnits),
        ..._chunk('tIME', [7, 234, 12, 11, 12, 0, 0]),
        ...pixels,
        ...end,
        ...'KONUM'.codeUnits,
      ]);

      expect(clean, [
        ..._pngStart,
        ...header,
        ..._chunk('eXIf', _cleanTiff(6), [0xD6, 0x67, 0x4B, 0x69]),
        ...pixels,
        ...end,
      ]);
      expect(String.fromCharCodes(clean), isNot(contains('KONUM')));
    });

    test('tanınmayan ya da yarım dosya yüklenmez', () {
      for (final bytes in <List<int>>[
        [],
        'GIF89a'.codeUnits,
        [..._soi, 0xFF, 0xE1, 0x00, 0x20, 0x00],
        [
          ..._pngStart,
          ..._chunk('IHDR', [0]),
        ],
      ]) {
        expect(
          () => _strip(bytes),
          throwsA(isA<AppException>()),
          reason: '$bytes',
        );
      }
    });
  });

  group('birden fazla ilçe', () {
    const filter = SearchFilter(
      province: 'İstanbul',
      districts: ['Kadıköy', 'Maltepe'],
    );

    test('seçilen ilçelerden herhangi biri eşleşir', () async {
      final search = MockSearchRepository(await openDatabase());
      Future<Set<String>> ids(List<String> districts) async {
        final results = await search.search(
          SearchFilter(province: 'İstanbul', districts: districts),
        );
        return {for (final listing in results) listing.id};
      }

      final pendik = await ids(['Pendik']);
      final sisli = await ids(['Şişli']);
      expect(pendik.difference(sisli), isNotEmpty);
      expect(sisli.difference(pendik), isNotEmpty);
      expect(await ids(['Pendik', 'Şişli']), {...pendik, ...sisli});
    });

    test('tek filtre sayılır; il değişince sıfırlanır', () {
      expect(filter.activeCount, 2);
      expect(
        filter.copyWith(province: () => 'İstanbul').districts,
        filter.districts,
      );
      expect(filter.copyWith(province: () => null).districts, isEmpty);
      expect(filter.copyWith(districts: []).districts, isEmpty);
      expect(const SearchFilter().toQuery(), isNot(contains('district')));
    });

    test('API sorgusunda her ilçe ayrı parametredir', () async {
      final server = _RecordingServer();
      final api = ApiClient(
        baseUrl: 'https://api.test',
        tokens: MemoryTokenStorage(),
        dio: Dio()..httpClientAdapter = server,
      );

      await ApiSearchRepository(api).search(filter);

      expect(server.request!.uri.queryParametersAll, {
        'province': ['İstanbul'],
        'district': ['Kadıköy', 'Maltepe'],
      });
    });

    testWidgets(
      'filtrede birlikte seçilir, tek tek kaldırılır',
      variant: const TargetPlatformVariant(<TargetPlatform>{
        TargetPlatform.iOS,
      }),
      (tester) async {
        await pumpApp(tester);
        await login(tester, 'Şoför');
        await tapOn(tester, navigationItem('İlan Ara'));
        await tapOn(tester, find.byTooltip('Filtrele'));

        // Açılan seçim sayfasının arama alanı ağaçtaki son metin alanıdır.
        Future<void> type(String text) async {
          await tester.enterText(find.byType(TextField).last, text);
          await tester.pumpAndSettle();
        }

        await tapOn(tester, find.widgetWithText(PickerField, 'İl'));
        await type('İstanbul');
        await tapOn(tester, find.widgetWithText(ListTile, 'İstanbul'));

        await tapOn(tester, find.widgetWithText(PickerField, 'İlçeler'));
        for (final district in filter.districts) {
          await type(district);
          await tapOn(tester, find.widgetWithText(CheckboxListTile, district));
        }
        await tapOn(tester, find.text('Tamam (2)'));
        await tapOn(tester, find.textContaining('ilanı göster'));

        await tapOn(tester, find.byTooltip('Kadıköy filtresini kaldır'));
        expect(find.widgetWithText(InputChip, 'Kadıköy'), findsNothing);
        expect(find.widgetWithText(InputChip, 'Maltepe'), findsOneWidget);
      },
    );
  });
}
