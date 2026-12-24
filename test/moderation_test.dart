import 'dart:convert';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/core/utils/validators.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/listing_providers.dart';
import 'package:servis_ilan/providers/moderation_providers.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/repositories/mock/mock_account_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/repositories/mock/mock_listing_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_moderation_repository.dart';
import 'package:servis_ilan/services/key_value_store.dart';

import 'helpers.dart';

// Demo hesaplar (OTP 123456).
const _admin = '5000000000';
const _company = '5000000001';
const _driver = '5000000002';
const _hostess = '5000000003';
const _moderator = '5000000004';
const _ayse = '5000000031'; // hostes; demo giriş düğmesi yok

const _wanted = ListingInput(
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

const _seeking = ListingInput(
  title: 'Moderatörün ilanı',
  area: ServiceArea(province: 'İstanbul', districts: ['Üsküdar']),
  workDays: WorkDay.weekdays,
  startMinute: 7 * 60,
  endMinute: 16 * 60,
  contact: ContactPreference(allowCall: true),
  details: HostessSeekingDetails(ownExperience: Experience.none),
);

Matcher _fails(String code) =>
    throwsA(isA<AppException>().having((e) => e.code, 'code', code));

void main() {
  late MockDatabase db;
  late MockAuthRepository auth;
  late MockListingRepository listings;
  late MockModerationRepository moderation;
  late MockSearchRepository search;
  late MockFavoritesRepository favorites;
  late MockNotificationRepository notifications;

  void wire(MockDatabase database) {
    db = database;
    auth = MockAuthRepository(db);
    listings = MockListingRepository(db);
    moderation = MockModerationRepository(db);
    search = MockSearchRepository(db);
    favorites = MockFavoritesRepository(db);
    notifications = MockNotificationRepository(db);
  }

  Future<void> login(String phone) => auth.login(phone, '123456');

  /// Yönetici olarak onaylar; sonra [asPhone] hesabına döner.
  Future<Listing> approveAsAdmin(String id, {String asPhone = _company}) async {
    await login(_admin);
    final approved = await moderation.approve(id);
    await login(asPhone);
    return approved;
  }

  setUp(() async => wire(await openDatabase()));

  group('model', () {
    test('yetki rolü', () {
      expect(StaffRole.none.canModerate, isFalse);
      expect(StaffRole.moderator.canModerate, isTrue);
      expect(StaffRole.moderator.isAdmin, isFalse);
      expect(StaffRole.admin.canModerate, isTrue);
      expect(StaffRole.admin.isAdmin, isTrue);
    });

    test('eski JSON (onay ve yetki alanı yok) onaylı ve yetkisiz okunur', () {
      final json = db.listings['l-1']!.toJson()
        ..remove('moderation')
        ..remove('rejectionReason')
        ..remove('submittedAt')
        ..remove('reviewedAt')
        ..remove('reviewedByName');
      final listing = Listing.fromJson(json);
      expect(listing.moderation, ModerationStatus.approved);
      expect(listing.submittedAt, listing.createdAt);
      expect(listing.rejectionReason, isNull);
      expect(listing.reviewedAt, isNull);
      expect(listing.stateAt(testNow), ListingState.active);

      final userJson = db.accounts['u-company']!.user.toJson()
        ..remove('staffRole');
      expect(User.fromJson(userJson).staffRole, StaffRole.none);
    });

    test('onay alanları JSON gidiş dönüşünde korunur', () {
      for (final id in ['l-17', 'l-20']) {
        final json = jsonEncode(db.listings[id]!.toJson());
        final restored = Listing.fromJson(
          jsonDecode(json) as Map<String, dynamic>,
        );
        expect(jsonEncode(restored.toJson()), json);
      }
      final rejected = db.listings['l-20']!;
      expect(rejected.moderation, ModerationStatus.rejected);
      expect(rejected.rejectionReason, isNotEmpty);
      expect(rejected.reviewedByName, 'Zeynep A.');
      expect(rejected.reviewedAt, isNotNull);

      final account = Account.fromJson(
        jsonDecode(jsonEncode(db.accounts['u-admin']!.toJson()))
            as Map<String, dynamic>,
      );
      expect(account.staffRole, StaffRole.admin);
      expect(account.isAdmin, isTrue);
      expect(account.canModerate, isTrue);
    });

    test('onay durumu yayın durumundan ve süreden önce gelir', () {
      final pending = db.listings['l-17']!;
      expect(pending.stateAt(testNow), ListingState.pending);
      // Süre geçse de onay beklerken "süresi doldu" olmaz.
      expect(
        pending.stateAt(testNow.add(const Duration(days: 100))),
        ListingState.pending,
      );
      expect(db.listings['l-20']!.stateAt(testNow), ListingState.rejected);
      expect(db.listings['l-1']!.stateAt(testNow), ListingState.active);
    });

    test('red sebebi doğrulaması', () {
      expect(validateRejectionReason(null), isNotNull);
      expect(validateRejectionReason('    '), isNotNull);
      expect(validateRejectionReason(' abcd  '), isNotNull);
      expect(validateRejectionReason(' abcde '), isNull);
      expect(validateRejectionReason('a' * 300), isNull);
      expect(validateRejectionReason('a' * 301), isNotNull);
    });
  });

  group('demo veri', () {
    test('yönetici, moderatör, 3 bekleyen ve 1 reddedilmiş ilan', () async {
      final admin = db.accounts['u-admin']!;
      expect(admin.user.phone, _admin);
      expect(admin.user.staffRole, StaffRole.admin);
      expect(admin.user.role, UserRole.company);
      expect(admin.company!.name, 'Servisciler Burada Yönetimi');
      expect(db.accounts['u-moderator']!.user.staffRole, StaffRole.moderator);
      expect(db.accountByPhone(_moderator)!.user.role, UserRole.hostess);

      // Mevcut demo hesaplar yetkisiz kalır.
      for (final id in ['u-company', 'u-driver', 'u-hostess']) {
        expect(db.accounts[id]!.staffRole, StaffRole.none);
      }

      await login(_admin);
      expect((await moderation.pending()).map((l) => l.id), [
        'l-17',
        'l-18',
        'l-19',
      ]);
      expect(await moderation.pendingCount(), 3);

      await login(_driver);
      final rejection = (await notifications.list()).firstWhere(
        (n) => n.type == NotificationType.listingRejected,
      );
      expect(rejection.listingId, 'l-20');
      expect(
        rejection.body,
        contains('Sebep: ${db.listings['l-20']!.rejectionReason}'),
      );
    });

    test('eski kayıtlı veriye demo yönetici hesapları eklenir', () async {
      final store = MemoryStore();
      final first = await openDatabase(store);
      // Onay özelliğinden önceki kayıt: yönetici verisi yok.
      for (final id in ['u-admin', 'u-moderator']) {
        first.accounts.remove(id);
      }
      first.notifications.remove('u-moderator');
      first.listings.removeWhere(
        (id, _) => const ['l-17', 'l-18', 'l-19', 'l-20'].contains(id),
      );
      await first.save();
      final base = first.listings.length;

      final reopened = await openDatabase(store);
      expect(reopened.accounts['u-admin']!.staffRole, StaffRole.admin);
      expect(reopened.accounts['u-moderator']!.staffRole, StaffRole.moderator);
      expect(reopened.listings['l-17']!.moderation, ModerationStatus.pending);
      // Mevcut ilanlara dokunulmaz.
      expect(reopened.listings.length, base + 4);
      expect(reopened.listings['l-1']!.moderation, ModerationStatus.approved);
    });
  });

  group('görünürlük', () {
    const demoPending = ['l-17', 'l-18', 'l-19', 'l-20'];

    Future<void> expectHidden(
      Iterable<String> ids, {
      bool signedIn = true,
    }) async {
      final everything = [
        ...await listings.latest(),
        ...await listings.byProvince('İstanbul'),
        ...await listings.featured(),
        ...await listings.byCompany('c-u-company'),
        ...await listings.byCompany('c-u-murat'),
        ...await search.search(const SearchFilter()),
        if (signedIn) ...await favorites.favorites(),
      ].map((l) => l.id);
      for (final id in ids) {
        expect(everything, isNot(contains(id)), reason: id);
      }
    }

    test(
      'bekleyen ve reddedilen ilan hiçbir herkese açık sorguda yok',
      () async {
        // Misafir
        await auth.logout();
        await expectHidden(demoPending, signedIn: false);
        expect(await listings.latest(), isNotEmpty);
        for (final id in demoPending) {
          expect(await listings.getById(id), isNull, reason: id);
        }

        // Favoriye eklenmiş olsa bile çözümlenmez.
        await login(_driver);
        db.favorites['u-driver']!.addAll(demoPending);
        await expectHidden(demoPending);
      },
    );

    test('yeni ilan onaylanana kadar kimseye görünmez, sahibine ve yetkiliye görünür', () async {
      await login(_company);
      final created = await listings.create(_wanted);
      expect(created.moderation, ModerationStatus.pending);
      expect(created.stateAt(testNow), ListingState.pending);

      await expectHidden([created.id]);
      expect(
        (await search.search(const SearchFilter(query: 'Deneme ilanı'))),
        isEmpty,
      );
      expect((await listings.mine()).map((l) => l.id), contains(created.id));
      expect((await listings.getById(created.id))!.id, created.id);

      await login(_hostess);
      expect(await listings.getById(created.id), isNull);
      await expectLater(
        listings.revealContact(created.id),
        _fails('not_found'),
      );

      await login(_moderator);
      expect((await listings.getById(created.id))!.id, created.id);

      await login(_admin);
      expect((await listings.getById(created.id))!.id, created.id);

      await auth.logout();
      expect(await listings.getById(created.id), isNull);
    });

    test('onaylanınca her yerde görünür', () async {
      await login(_company);
      final created = await listings.create(_wanted);
      await approveAsAdmin(created.id);

      expect((await listings.latest()).map((l) => l.id), contains(created.id));
      expect(
        (await listings.byCompany('c-u-company')).map((l) => l.id),
        contains(created.id),
      );
      expect(
        (await search.search(const SearchFilter(query: 'Deneme ilanı')))
            .map((l) => l.id),
        [created.id],
      );
      await login(_hostess);
      expect((await listings.getById(created.id))!.id, created.id);
    });
  });

  group('yetki kontrolü sunucu tarafında', () {
    test('giriş yapmamış kullanıcı', () async {
      await auth.logout();
      await expectLater(moderation.pending(), _fails('unauthorized'));
      await expectLater(moderation.approve('l-17'), _fails('unauthorized'));
    });

    test('yetkisiz hesap hiçbir uca erişemez', () async {
      await login(_company);
      await expectLater(moderation.pending(), _fails('forbidden'));
      await expectLater(moderation.pendingCount(), _fails('forbidden'));
      await expectLater(moderation.approve('l-17'), _fails('forbidden'));
      await expectLater(
        moderation.reject('l-17', 'Geçerli bir sebep'),
        _fails('forbidden'),
      );
      await expectLater(moderation.moderators(), _fails('forbidden'));
      await expectLater(moderation.searchUsers('ahmet'), _fails('forbidden'));
      await expectLater(
        moderation.setModerator('u-driver', true),
        _fails('forbidden'),
      );
      // Hiçbir şey değişmedi.
      expect(db.listings['l-17']!.moderation, ModerationStatus.pending);
      expect(db.accounts['u-driver']!.staffRole, StaffRole.none);
    });

    test(
      'moderatör ilanları değerlendirir, yönetici işlemlerini yapamaz',
      () async {
        await login(_moderator);
        expect(await moderation.pendingCount(), 3);
        expect(await moderation.pending(), hasLength(3));
        await expectLater(moderation.moderators(), _fails('forbidden'));
        await expectLater(moderation.searchUsers('ahmet'), _fails('forbidden'));
        await expectLater(
          moderation.setModerator('u-driver', true),
          _fails('forbidden'),
        );
      },
    );
  });

  group('onaylama', () {
    test('bekleyenler en eskiden yeniye sıralanır', () async {
      await login(_admin);
      final queue = await moderation.pending();
      for (var i = 1; i < queue.length; i++) {
        expect(
          queue[i].submittedAt.isBefore(queue[i - 1].submittedAt),
          isFalse,
        );
      }
      expect(queue.first.id, 'l-17');
    });

    test('onayda 14 günlük süre başlar ve sahibine bildirim gider', () async {
      var now = testNow;
      wire(await MockDatabase.open(store: MemoryStore(), clock: () => now));

      await login(_company);
      final created = await listings.create(_wanted);
      expect(created.moderation, ModerationStatus.pending);

      // Onay beklerken süre işlemez; onay üç gün sonra gelir.
      now = testNow.add(const Duration(days: 3));
      await login(_moderator);
      final approved = await moderation.approve(created.id);

      expect(approved.moderation, ModerationStatus.approved);
      expect(approved.stateAt(now), ListingState.active);
      expect(approved.publishedAt, now);
      expect(approved.expiresAt, now.add(const Duration(days: 14)));
      expect(approved.reviewedAt, now);
      expect(approved.reviewedByName, 'Zeynep A.');
      expect(approved.rejectionReason, isNull);

      await login(_company);
      final note = (await notifications.list()).firstWhere(
        (n) => n.type == NotificationType.listingApproved,
      );
      expect(note.title, 'İlanınız onaylandı');
      expect(
        note.body,
        '“Deneme ilanı” ilanınız yayına alındı. 14 gün görünecek.',
      );
      expect(note.listingId, created.id);
      expect(note.isRead, isFalse);
    });

    test('onaylanan ilan bekleyenlerden düşer', () async {
      await login(_admin);
      await moderation.approve('l-17');
      expect(await moderation.pendingCount(), 2);
      expect((await moderation.pending()).map((l) => l.id), ['l-18', 'l-19']);
      expect((await listings.latest()).map((l) => l.id), contains('l-17'));
    });

    test('değerlendirilmiş ya da olmayan ilan onaylanamaz', () async {
      await login(_admin);
      await expectLater(moderation.approve('yok'), _fails('not_found'));
      await expectLater(moderation.approve('l-1'), _fails('invalid_state'));
      await expectLater(moderation.approve('l-20'), _fails('invalid_state'));
      await moderation.approve('l-17');
      await expectLater(moderation.approve('l-17'), _fails('invalid_state'));
      await expectLater(
        moderation.reject('l-17', 'Geçerli bir sebep'),
        _fails('invalid_state'),
      );
    });

    test('moderatör kendi ilanını onaylayamaz ya da reddedemez', () async {
      await login(_moderator);
      final own = await listings.create(_seeking);
      expect(own.moderation, ModerationStatus.pending);

      await expectLater(moderation.approve(own.id), _fails('forbidden'));
      await expectLater(
        moderation.reject(own.id, 'Geçerli bir sebep'),
        _fails('forbidden'),
      );
      // Kendi kuyruğunda görünmez; sayılmaz.
      expect(
        (await moderation.pending()).map((l) => l.id),
        isNot(contains(own.id)),
      );
      expect(await moderation.pendingCount(), 3);

      // Başka bir yetkili onaylar.
      await login(_admin);
      expect(await moderation.pendingCount(), 4);
      final approved = await moderation.approve(own.id);
      expect(approved.moderation, ModerationStatus.approved);
      expect(approved.reviewedByName, 'Yönetici');
    });

    test('yöneticinin ilanı doğrudan onaylı yayınlanır', () async {
      await login(_admin);
      final created = await listings.create(_wanted);
      expect(created.moderation, ModerationStatus.approved);
      expect(created.stateAt(testNow), ListingState.active);
      expect(created.expiresAt, testNow.add(const Duration(days: 14)));
      expect(created.reviewedByName, isNull);
      expect(await moderation.pendingCount(), 3);

      await auth.logout();
      expect((await listings.latest()).map((l) => l.id), contains(created.id));
    });
  });

  group('reddetme', () {
    test('sebep zorunlu: kırpıldıktan sonra 5-300 karakter', () async {
      await login(_admin);
      for (final reason in ['', '     ', ' abcd ', 'a' * 301]) {
        await expectLater(
          moderation.reject('l-17', reason),
          _fails('invalid_reason'),
          reason: '"$reason"',
        );
      }
      expect(db.listings['l-17']!.moderation, ModerationStatus.pending);

      final rejected = await moderation.reject('l-17', 'a' * 300);
      expect(rejected.rejectionReason, hasLength(300));
    });

    test(
      'reddedilen ilan gizli kalır; sahibine sebep bildirimi gider',
      () async {
        await login(_moderator);
        final rejected = await moderation.reject(
          'l-18',
          '  Telefon numarası içeriyor  ',
        );
        expect(rejected.moderation, ModerationStatus.rejected);
        expect(rejected.stateAt(testNow), ListingState.rejected);
        expect(rejected.rejectionReason, 'Telefon numarası içeriyor');
        expect(rejected.reviewedAt, testNow);
        expect(rejected.reviewedByName, 'Zeynep A.');
        expect(
          (await listings.latest()).map((l) => l.id),
          isNot(contains('l-18')),
        );
        expect(await moderation.pendingCount(), 2);

        await login(_ayse);
        final note = (await notifications.list()).firstWhere(
          (n) =>
              n.type == NotificationType.listingRejected &&
              n.listingId == 'l-18',
        );
        expect(note.title, 'İlanınız onaylanmadı');
        expect(
          note.body,
          '“Çankaya bölgesinde okul servisi hostesliği yaparım” ilanınız '
          'onaylanmadı. Sebep: Telefon numarası içeriyor',
        );
        // Sahibi ilanı ve sebebini görür.
        final mine = (await listings.mine()).firstWhere((l) => l.id == 'l-18');
        expect(mine.rejectionReason, 'Telefon numarası içeriyor');
      },
    );
  });

  group('düzenleme, yenileme, kaldırma', () {
    test('içerik değişince onaylı ilan yeniden onaya gider', () async {
      await login(_company);
      final approved = await approveAsAdmin(
        (await listings.create(_wanted)).id,
      );
      expect(approved.stateAt(testNow), ListingState.active);

      // Aynı içerik: durum değişmez.
      expect(
        (await listings.update(approved.id, _wanted)).moderation,
        ModerationStatus.approved,
      );

      final edited = await listings.update(
        approved.id,
        ListingInput(
          title: 'Düzenlenmiş ilan',
          area: _wanted.area,
          workDays: _wanted.workDays,
          startMinute: _wanted.startMinute,
          endMinute: _wanted.endMinute,
          contact: _wanted.contact,
          details: _wanted.details,
        ),
      );
      expect(edited.moderation, ModerationStatus.pending);
      expect(edited.stateAt(testNow), ListingState.pending);
      expect(edited.submittedAt, testNow);
      expect(edited.reviewedAt, isNull);
      expect(edited.reviewedByName, isNull);
      expect(
        (await listings.latest()).map((l) => l.id),
        isNot(contains(approved.id)),
      );
      await auth.logout();
      expect(await listings.getById(approved.id), isNull);
    });

    test('iletişim iznini kapatmak onayı düşürmez, açmak düşürür', () async {
      await login(_company);
      const both = ContactPreference(allowCall: true, allowWhatsApp: true);
      const callOnly = ContactPreference(allowCall: true);
      final open = _wanted.copyWith(contact: both);
      final approved = await approveAsAdmin((await listings.create(open)).id);

      for (final contact in [callOnly, const ContactPreference()]) {
        final closed = await listings.update(
          approved.id,
          open.copyWith(contact: contact),
        );
        expect(closed.stateAt(testNow), ListingState.active);
        expect(closed.content.contact.toJson(), contact.toJson());
        expect(closed.submittedAt, approved.submittedAt);
      }

      final reopened = await listings.update(
        approved.id,
        open.copyWith(contact: callOnly),
      );
      expect(reopened.moderation, ModerationStatus.pending);
    });

    test('reddedilen ilan düzenlenip yeniden gönderilir', () async {
      await login(_driver);
      final rejected = db.listings['l-20']!;
      expect(rejected.moderation, ModerationStatus.rejected);

      final resent = await listings.update(
        'l-20',
        ListingInput(
          title: rejected.title,
          area: rejected.area,
          workDays: rejected.content.workDays,
          startMinute: rejected.content.startMinute,
          endMinute: rejected.content.endMinute,
          salary: const SalaryRange(min: 60000),
          contact: rejected.content.contact,
          details: rejected.details,
        ),
      );
      expect(resent.moderation, ModerationStatus.pending);
      expect(resent.rejectionReason, isNull);
      expect(resent.reviewedAt, isNull);
      expect(resent.submittedAt, testNow);

      await login(_admin);
      expect((await moderation.pending()).map((l) => l.id), contains('l-20'));
    });

    test('değişmeden de olsa reddedilen ilan yeniden gönderilebilir', () async {
      await login(_driver);
      final resent = await listings.update(
        'l-20',
        db.listings['l-20']!.content,
      );
      expect(resent.moderation, ModerationStatus.pending);
    });

    test('süre uzatma yalnızca onaylı ilanda çalışır', () async {
      await login(_driver);
      await expectLater(listings.renew('l-20'), _fails('invalid_state'));

      await login(_company);
      final created = await listings.create(_wanted);
      await expectLater(listings.renew(created.id), _fails('invalid_state'));
      expect(db.listings[created.id]!.moderation, ModerationStatus.pending);

      // Onaylı ve süresi dolmuş ilan yenilenir.
      final expired = (await listings.mine()).firstWhere(
        (l) => l.stateAt(testNow) == ListingState.expired,
      );
      final renewed = await listings.renew(expired.id);
      expect(renewed.stateAt(testNow), ListingState.active);
      expect(renewed.expiresAt, testNow.add(const Duration(days: 14)));
    });

    test('yayından kaldırma ve silme her durumda mümkün', () async {
      await login(_driver);
      await listings.delete('l-20');
      expect(db.listings.containsKey('l-20'), isFalse);

      await login(_company);
      final created = await listings.create(_wanted);
      final hidden = await listings.unpublish(created.id);
      expect(hidden.status, ListingStatus.unpublished);
      // Geri çekilen ilan yetkililerin kuyruğunda yer almaz.
      await login(_admin);
      expect(
        (await moderation.pending()).map((l) => l.id),
        isNot(contains(created.id)),
      );

      await login(_company);
      await listings.delete(created.id);
      expect(db.listings.containsKey(created.id), isFalse);
    });

    test('profil güncellemesi yetkiyi değiştirmez', () async {
      await login(_moderator);
      final account = db.accounts['u-moderator']!;
      final updated = await MockUserRepository(db).updateAccount(
        Account(
          user: User(
            id: account.user.id,
            role: account.user.role,
            fullName: 'Zeynep Yeni',
            phone: account.user.phone,
            province: account.user.province,
            district: account.user.district,
            createdAt: account.user.createdAt,
            staffRole: StaffRole.admin, // istemci yetki yükseltemez
          ),
          hostess: account.hostess,
        ),
      );
      expect(updated.user.fullName, 'Zeynep Yeni');
      expect(updated.staffRole, StaffRole.moderator);
      expect(db.accounts['u-moderator']!.staffRole, StaffRole.moderator);
    });
  });

  group('moderatör yönetimi', () {
    test('yetkililer listesi: yönetici önce, sonra moderatörler', () async {
      await login(_admin);
      final staff = await moderation.moderators();
      expect(staff.map((u) => u.id), ['u-admin', 'u-moderator']);
      expect(staff.first.staffRole, StaffRole.admin);
      expect(staff.last.phone, _moderator); // maskesiz
    });

    test('telefon ya da adla kullanıcı arama', () async {
      await login(_admin);
      Future<List<String>> find(String query) async => [
        for (final a in await moderation.searchUsers(query)) a.user.id,
      ];

      expect(await find('0500 000 00 02'), ['u-driver']);
      expect(await find('+90 500 000 00 02'), ['u-driver']);
      expect(await find('5000000021'), ['u-murat']);
      expect(await find('ahmet'), ['u-driver']);
      expect(await find('YILDIZ'), contains('u-company')); // firma adı
      expect(await find('sahin'), ['u-murat']); // Türkçe karaktersiz
      expect(await find('   '), isEmpty);
      expect(await find('zzz'), isEmpty);

      // Yönetici ve moderatör rolleriyle görünür.
      final results = await moderation.searchUsers('Yönetici');
      expect(results.single.user.id, 'u-admin');
      expect(results.single.staffRole, StaffRole.admin);
      expect(
        (await moderation.searchUsers('zeynep')).single.staffRole,
        StaffRole.moderator,
      );
    });

    test(
      'telefon yalnızca tam numara sorgusunda açık, aramada maskeli',
      () async {
        await login(_admin);
        Future<Set<String>> phones(String query) async => {
          for (final a in await moderation.searchUsers(query)) a.user.phone,
        };

        // Tam 10 haneli numara (0 ya da +90 ile de): telefon açık.
        expect(await phones('5000000002'), {'5000000002'});
        expect(await phones('0500 000 00 02'), {'5000000002'});
        expect(await phones('+90 500 000 00 02'), {'5000000002'});

        // Ad ya da numara parçası: ilk hane ve son iki hane görünür.
        expect(await phones('ahmet'), {'5** *** ** 02'});
        expect(await phones('500000000'), contains('5** *** ** 02'));
        for (final phone in await phones('500')) {
          expect(phone, matches(RegExp(r'^5\*\* \*\*\* \*\* \d\d$')));
        }

        // Maskeleme eşleşmeyi etkilemez; sonuçta kimlik ve rol aynı kalır.
        final byName = (await moderation.searchUsers('yönetici')).single;
        expect(byName.user.id, 'u-admin');
        expect(byName.staffRole, StaffRole.admin);
        expect(byName.user.phone, '5** *** ** 00');

        // Yetkili listesi eskisi gibi maskesizdir; veritabanındaki kayıt değişmez.
        expect(
          (await moderation.moderators()).map((u) => u.phone),
          contains(_admin),
        );
        expect(db.accounts['u-driver']!.user.phone, '5000000002');
      },
    );

    test('yetki verilir, bildirim gider, yetkiyle kuyruk açılır', () async {
      await login(_admin);
      final user = await moderation.setModerator('u-driver', true);
      expect(user.staffRole, StaffRole.moderator);
      expect(db.accounts['u-driver']!.staffRole, StaffRole.moderator);
      expect(
        (await moderation.moderators()).map((u) => u.id),
        contains('u-driver'),
      );

      await login(_driver);
      final note = (await notifications.list()).firstWhere(
        (n) => n.type == NotificationType.staffRoleChanged,
      );
      expect(note.title, 'Moderatör yetkisi verildi');
      expect(await moderation.pendingCount(), 3);

      // Yetkisi yönetici işlemlerine yetmez.
      await expectLater(moderation.moderators(), _fails('forbidden'));
    });

    test('yetki alınır; kullanıcı tekrar yetkisiz kalır', () async {
      await login(_admin);
      final user = await moderation.setModerator('u-moderator', false);
      expect(user.staffRole, StaffRole.none);
      expect((await moderation.moderators()).map((u) => u.id), ['u-admin']);

      await login(_moderator);
      final titles = [
        for (final n in await notifications.list())
          if (n.type == NotificationType.staffRoleChanged) n.title,
      ];
      expect(titles, contains('Moderatör yetkiniz kaldırıldı'));
      await expectLater(moderation.pending(), _fails('forbidden'));
    });

    test('aynı işlem tekrarlanınca bildirim çoğalmaz', () async {
      await login(_admin);
      await moderation.setModerator('u-driver', true);
      await moderation.setModerator('u-driver', true);
      await moderation.setModerator('u-hasan', false);
      expect(
        db.notifications['u-driver']!.where(
          (n) => n.type == NotificationType.staffRoleChanged,
        ),
        hasLength(1),
      );
      expect(db.notifications['u-hasan'], isNull);
    });

    test('yönetici hesabında ve olmayan kullanıcıda işlem yapılamaz', () async {
      await login(_admin);
      await expectLater(
        moderation.setModerator('u-admin', false),
        _fails('forbidden'),
      );
      await expectLater(
        moderation.setModerator('u-admin', true),
        _fails('forbidden'),
      );
      await expectLater(
        moderation.setModerator('yok', true),
        _fails('not_found'),
      );
      expect(db.accounts['u-admin']!.staffRole, StaffRole.admin);
    });
  });

  group('provider', () {
    Future<ProviderContainer> signedIn(String? phone) async {
      final account = phone == null ? null : await auth.login(phone, '123456');
      final container = ProviderContainer(
        overrides: [
          mockDatabaseProvider.overrideWithValue(db),
          initialAccountProvider.overrideWithValue(account),
        ],
      );
      addTearDown(container.dispose);
      return container;
    }

    test('yetkisiz hesapta sunucuya sorulmaz', () async {
      final container = await signedIn(_company);
      expect(container.read(canModerateProvider), isFalse);
      expect(container.read(isAdminProvider), isFalse);
      expect(await container.read(pendingCountProvider.future), 0);
      expect(await container.read(pendingListingsProvider.future), isEmpty);
      expect(await container.read(moderatorsProvider.future), isEmpty);
      expect(await container.read(userSearchProvider('ahmet').future), isEmpty);
    });

    test('moderatör kuyruğu görür, yönetici ekranlarını görmez', () async {
      final container = await signedIn(_moderator);
      expect(container.read(canModerateProvider), isTrue);
      expect(container.read(isStaffProvider), isTrue);
      expect(container.read(isAdminProvider), isFalse);
      expect(await container.read(pendingCountProvider.future), 3);
      expect(await container.read(moderatorsProvider.future), isEmpty);
    });

    test('onay ve red sonrası sayı ve liste yenilenir', () async {
      final container = await signedIn(_admin);
      final actions = container.read(moderationActionsProvider);
      expect(await container.read(pendingCountProvider.future), 3);

      await actions.approve('l-17');
      expect(await container.read(pendingCountProvider.future), 2);
      expect(
        (await container.read(pendingListingsProvider.future)).map((l) => l.id),
        ['l-18', 'l-19'],
      );

      await actions.reject('l-18', 'Eksik bilgi var');
      expect(await container.read(pendingCountProvider.future), 1);
      expect(
        (await container.read(latestListingsProvider.future)).map((l) => l.id),
        contains('l-17'),
      );
    });

    test('moderatör ekleme listeyi ve arama sonucunu yeniler', () async {
      final container = await signedIn(_admin);
      final actions = container.read(moderationActionsProvider);
      expect(
        (await container.read(moderatorsProvider.future)).map((u) => u.id),
        ['u-admin', 'u-moderator'],
      );
      var found = await container.read(userSearchProvider('ahmet').future);
      expect(found.single.staffRole, StaffRole.none);

      await actions.setModerator('u-driver', enabled: true);
      expect(
        (await container.read(moderatorsProvider.future)).map((u) => u.id),
        contains('u-driver'),
      );
      found = await container.read(userSearchProvider('ahmet').future);
      expect(found.single.staffRole, StaffRole.moderator);
    });
  });
}
