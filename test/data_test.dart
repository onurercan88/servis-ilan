import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:servis_ilan/core/data/turkey_locations.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/core/utils/formatters.dart';
import 'package:servis_ilan/core/utils/turkish.dart';
import 'package:servis_ilan/core/utils/validators.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/repositories/mock/mock_account_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_listing_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_moderation_repository.dart';
import 'package:servis_ilan/services/key_value_store.dart';

import 'helpers.dart';

const _input = ListingInput(
  title: 'Deneme ilanı',
  area: ServiceArea(province: 'İstanbul', districts: ['Kartal']),
  workDays: WorkDay.weekdays,
  startMinute: 7 * 60,
  endMinute: 18 * 60,
  contact: ContactPreference(allowCall: true),
  details: DriverWantedDetails(
    licenseClass: LicenseClass.d1,
    srcRequired: true,
    psychotechnicRequired: false,
  ),
);

Matcher _fails(String code) =>
    throwsA(isA<AppException>().having((e) => e.code, 'code', code));

void main() {
  group('yardımcılar', () {
    test('81 il ve 973 ilçe, tekrarsız', () {
      expect(provincesByPlate, hasLength(81));
      var total = 0;
      for (final province in provincesByPlate) {
        final districts = districtsOf(province);
        expect(districts, isNotEmpty, reason: province);
        expect(districts.toSet().length, districts.length, reason: province);
        total += districts.length;
      }
      expect(total, 973);
    });

    test('Türkçe arama ve sıralama', () {
      expect(searchKey('Şişli İSTANBUL'), 'sisli istanbul');
      expect(compareTurkish('Çankırı', 'Denizli'), isNegative);
      expect(compareTurkish('Isparta', 'İstanbul'), isNegative);
    });

    test('telefon doğrulama', () {
      expect(normalizePhone('0500 000 00 01'), '5000000001');
      expect(normalizePhone('+90 500 000 00 01'), '5000000001');
      expect(normalizePhone('0212 000 00 00'), isNull);
      expect(normalizePhone('500'), isNull);
    });

    test('biçimlendirme', () {
      expect(formatThousands(1250000), '1.250.000');
      expect(parseMinutes('06:30:00'), 390);
      expect(formatPhone('5000000001'), '0500 000 00 01');
    });
  });

  group('arama filtreleri', () {
    Future<List<Listing>> search(SearchFilter filter) async =>
        MockSearchRepository(await openDatabase()).search(filter);

    test('yalnızca yayındaki ilanlar, en yeni önce', () async {
      final all = await search(const SearchFilter());
      expect(all, isNotEmpty);
      for (final listing in all) {
        expect(listing.stateAt(testNow), ListingState.active);
      }
      for (var i = 1; i < all.length; i++) {
        expect(all[i].publishedAt.isAfter(all[i - 1].publishedAt), isFalse);
      }
    });

    test('filtreler birlikte uygulanır', () async {
      final results = await search(
        const SearchFilter(
          type: ListingType.vehicleWanted,
          province: 'İstanbul',
          districts: ['Ataşehir'],
          vehicleType: VehicleType.minibus,
          capacity: CapacityRange.upTo16,
          timeBand: TimeBand.morning,
          salaryMin: 60000,
        ),
      );
      expect(results.map((l) => l.id), ['l-1']);
    });

    test('deneyim: iş arayanda en az, ilanda istenen en fazla', () async {
      final results = await search(
        const SearchFilter(experience: Experience.threeToFive),
      );
      for (final listing in results) {
        final level = listing.details.experience;
        if (listing.type.isWanted) {
          expect(
            level == null || level.index <= Experience.threeToFive.index,
            isTrue,
          );
        } else {
          expect(level!.index >= Experience.threeToFive.index, isTrue);
        }
      }
    });

    test('Türkçe karaktersiz metin araması', () async {
      final results = await search(const SearchFilter(query: 'atasehir'));
      expect(results, isNotEmpty);
    });

    test('il değişince yalnızca ilçeler sıfırlanır', () {
      const filter = SearchFilter(
        province: 'İstanbul',
        districts: ['Kartal'],
        vehicleType: VehicleType.bus,
        onlyNew: true,
      );
      final changed = filter.copyWith(province: () => 'Ankara');
      expect(changed.districts, isEmpty);
      expect(changed.vehicleType, VehicleType.bus);
      expect(changed.onlyNew, isTrue);
      expect(filter.copyWith(query: 'x').districts, ['Kartal']);
    });
  });

  group('mock repository', () {
    test('ilan JSON dönüşümü kayıpsız ve telefon içermiyor', () async {
      final database = await openDatabase();
      for (final listing in database.listings.values) {
        final json = jsonEncode(listing.toJson());
        final restored = Listing.fromJson(
          jsonDecode(json) as Map<String, dynamic>,
        );
        expect(jsonEncode(restored.toJson()), json);
        expect(json, isNot(contains('500000')));
      }
    });

    test('veriler yeniden açılışta korunur', () async {
      final store = MemoryStore();
      final database = await openDatabase(store);
      await MockAuthRepository(database).login('5000000001', '123456');
      final created = await MockListingRepository(database).create(_input);

      final reopened = await openDatabase(store);
      expect(reopened.sessionUserId, 'u-company');
      expect(reopened.listings[created.id]?.title, 'Deneme ilanı');
    });

    test(
      'onaylanınca 14 gün yayında kalır, yenilenir, yayından kalkar',
      () async {
        final database = await openDatabase();
        final auth = MockAuthRepository(database);
        await auth.login('5000000001', '123456');
        final repository = MockListingRepository(database);

        final created = await repository.create(_input);
        expect(created.stateAt(testNow), ListingState.pending);
        expect(
          (await repository.latest()).map((l) => l.id),
          isNot(contains(created.id)),
        );
        // Yönetici onaylayınca yayına girer.
        await auth.login('5000000000', '123456');
        final approved = await MockModerationRepository(database)
            .approve(created.id);
        expect(approved.stateAt(testNow), ListingState.active);
        expect(approved.expiresAt, testNow.add(const Duration(days: 14)));
        await auth.login('5000000001', '123456');

        final hidden = await repository.unpublish(created.id);
        expect(hidden.stateAt(testNow), ListingState.unpublished);
        expect(
          (await repository.latest()).map((l) => l.id),
          isNot(contains(created.id)),
        );

        final expired = (await repository.mine()).firstWhere(
          (l) => l.stateAt(testNow) == ListingState.expired,
        );
        final renewed = await repository.renew(expired.id);
        expect(renewed.stateAt(testNow), ListingState.active);
        expect(renewed.publishedAt, testNow);
      },
    );

    test('yetki ve kişisel veri kuralları', () async {
      final database = await openDatabase();
      final auth = MockAuthRepository(database);
      final repository = MockListingRepository(database);

      await expectLater(
        repository.revealContact('l-1'),
        _fails('unauthorized'),
      );
      await expectLater(
        auth.login('5000000001', '000000'),
        _fails('invalid_otp'),
      );
      expect(await auth.login('5555555555', '123456'), isNull);

      await auth.login('5000000003', '123456'); // hostes
      await expectLater(repository.create(_input), _fails('forbidden'));
      await expectLater(repository.delete('l-1'), _fails('forbidden'));

      final contact = await repository.revealContact('l-1');
      expect(contact.phone, '5000000001');
      // İlan sahibine bildirim düşer.
      expect(
        database.notifications['u-company']!.first.type,
        NotificationType.contactReceived,
      );

      // Onay vermeyen ilanın numarası alınamaz.
      await auth.login('5000000001', '123456');
      final private = await repository.create(
        _input.copyWith(contact: const ContactPreference()),
      );
      // Onaylanmamış ilanın numarası hiç alınamaz.
      await auth.login('5000000003', '123456');
      await expectLater(
        repository.revealContact(private.id),
        _fails('not_found'),
      );
      await auth.login('5000000000', '123456');
      await MockModerationRepository(database).approve(private.id);
      await auth.login('5000000003', '123456');
      await expectLater(
        repository.revealContact(private.id),
        _fails('phone_hidden'),
      );
    });

    test('hesap silinince ilanları da silinir', () async {
      final database = await openDatabase();
      await MockAuthRepository(database).login('5000000001', '123456');
      await MockUserRepository(database).deleteAccount();
      expect(database.accounts.containsKey('u-company'), isFalse);
      expect(
        database.listings.values.where((l) => l.ownerId == 'u-company'),
        isEmpty,
      );
      expect(database.favorites['u-driver'], isNot(contains('l-1')));
    });

    test('bireysel ilan sahibinin adı kısaltılır', () async {
      final database = await openDatabase();
      final names = database.listings.values
          .where((l) => l.ownerId == 'u-driver')
          .map((l) => l.ownerName)
          .toSet();
      expect(names, {'Ahmet K.'});
    });
  });
}
