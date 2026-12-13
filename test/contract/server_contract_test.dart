/// Sunucu sözleşme testleri: uygulamanın gerçek istemci sınıflarını
/// (`ApiClient`, `Api*Repository`, modellerin `fromJson`/`toJson`) çalışan bir
/// ASP.NET Core sunucusuna karşı sınar. Dart modelleri bir yanıtı
/// ayrıştıramazsa test başarısız olur: sözleşme uyuşmazlığı budur.
///
/// `SERVER_URL` verilmezse tüm paket atlanır (çıkış kodu 0). Çalıştırma:
///
/// ```
/// flutter test --dart-define=SERVER_URL=http://localhost:5080 test/contract
/// ```
///
/// Sunucu şu ayarlarla çalışmalıdır: `Auth:FixedOtpCode=123456`,
/// `Admin:Phones=["5000000000"]`, `Seed:Demo=true` VE gevşetilmiş sınırlar
/// (testler tek adresten onlarca hesap açar; yoksa 429 `rate_limited` ile
/// kalır). Gerekli ortam değişkenlerinin tamamı: `server/README.md`,
/// "Sözleşme testi" bölümü.
///
/// Her test kendi (rastgele numaralı) kullanıcılarını açar ve bitince siler;
/// yönetici ve demo moderatör hesapları ise yalnızca karar vermek için
/// kullanılır, silinmez.
library;

import 'dart:convert';

import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/services/photo_picker.dart';

import 'support.dart';

const _skipReason =
    'SERVER_URL verilmedi: sözleşme testleri çalışan bir sunucu ister. '
    'Örnek: flutter test --dart-define=SERVER_URL=http://localhost:5080 '
    'test/contract';

const _tolerance = Duration(minutes: 5);

/// Biçimi geçerli ama var olmayan kimlik (metin ya da GUID kimlikle uyumlu).
const _unknownId = '00000000-0000-0000-0000-000000000000';

void main() {
  group('Sunucu sözleşmesi', () {
    group('(a) kayıt', registrationTests);
    group('(b) giriş', loginTests);
    group('(c) ilan oluşturma ve görünürlük', listingTests);
    group('(d) onay', approvalTests);
    group('(e) red ve yeniden gönderme', rejectionTests);
    group('(f) yetki', permissionTests);
    group('(g) favoriler', favoriteTests);
    group('(h) şikâyet', reportTests);
    group('(i) bildirimler', notificationTests);
    group('(j) yaşam döngüsü', lifecycleTests);
    group('(k) dosya yükleme', fileTests);
    group('(l) kaldırma ve engelleme', blockingTests);
    group('(m) arama alarmı', savedSearchTests);
  }, skip: serverUrl.isEmpty ? _skipReason : null);
}

// ---------------------------------------------------------------------------
// Ortak adımlar
// ---------------------------------------------------------------------------

/// İlanı açar ve yöneticiyle onaylar; onaylanmış ilanı döner.
Future<Listing> createAndApprove(Session owner, ListingInput input) async {
  final created = await owner.listings.create(input);
  expect(
    created.moderation,
    ModerationStatus.pending,
    reason: 'Yeni ilan onaya gitmeli (pending).',
  );
  final admin = await adminSession();
  final approved = await admin.moderation.approve(created.id);
  expect(approved.moderation, ModerationStatus.approved);
  return approved;
}

void expectEcho(Listing listing, ListingInput input) => expect(
  contentShape(listing.content),
  equals(contentShape(input)),
  reason: 'İlan içeriği gönderilenle aynı dönmeli.',
);

List<AppNotification> notificationsOf(
  List<AppNotification> all,
  NotificationType type, [
  String? listingId,
]) => [
  for (final n in all)
    if (n.type == type && (listingId == null || n.listingId == listingId)) n,
];

// ---------------------------------------------------------------------------
// (a) Kayıt
// ---------------------------------------------------------------------------

void registrationTests() {
  contractTest(
    'firma: token ve hesap ayrıştırılır, users/me aynı hesabı döner, '
    'PUT users/me güncel hesabı döner',
    () async {
      final tag = randomTag();
      final session = await registerAs(
        (phone) => firmaRequest(phone, tag: tag),
      );
      final account = session.account;

      expect(
        await session.tokens.read(),
        isNotEmpty,
        reason: 'register yanıtındaki token saklanmalı',
      );
      expect(await session.tokens.readAccount(), isNotNull);
      expect(account.user.id, isNotEmpty);
      expect(account.user.role, UserRole.company);
      expect(account.user.phone, session.phone);
      expect(account.user.fullName, 'Ahmet Yılmaz');
      expect(account.user.province, 'İstanbul');
      expect(account.user.district, 'Kadıköy');
      expect(account.user.staffRole, StaffRole.none);
      expect(account.company, isNotNull);
      expect(account.company!.id, isNotEmpty);
      expect(account.company!.name, 'Sözleşme Turizm $tag');
      // Yetkili adı firmanın kendi profilinde görünür (Company.contactName).
      expect(account.company!.contactName, 'Ahmet Yılmaz');
      expect(account.driver, isNull);
      expect(account.hostess, isNull);
      expectNear(
        account.user.createdAt,
        DateTime.now(),
        _tolerance,
        'createdAt',
      );

      final me = await session.auth.currentAccount();
      expect(me, isNotNull, reason: 'GET users/me hesabı döndürmeli');
      expect(
        me!.toJson(),
        equals(account.toJson()),
        reason: 'GET users/me kayıt yanıtındaki hesapla aynı olmalı',
      );

      final updated = await session.users.updateAccount(
        Account(
          user: editUser(
            account.user,
            fullName: 'Mehmet Demir',
            district: 'Üsküdar',
          ),
          company: Company(
            id: account.company!.id,
            name: 'Yenilenmiş Turizm $tag',
            contactName: 'Mehmet Demir',
            province: 'İstanbul',
            district: 'Üsküdar',
          ),
        ),
      );
      expect(updated.user.id, account.user.id);
      expect(updated.user.phone, account.user.phone);
      expect(updated.user.role, UserRole.company);
      expect(updated.user.fullName, 'Mehmet Demir');
      expect(updated.user.district, 'Üsküdar');
      expect(updated.company?.id, account.company!.id);
      expect(updated.company?.name, 'Yenilenmiş Turizm $tag');

      final again = await session.auth.currentAccount();
      expect(
        again!.toJson(),
        equals(updated.toJson()),
        reason: 'PUT users/me sonrası GET users/me güncel hesabı döndürmeli',
      );
    },
  );

  contractTest('şoför: sürücü profili (araç, ehliyet, deneyim) ayrıştırılır ve '
      'güncellenir', () async {
    final session = await newDriver();
    final account = session.account;

    expect(account.user.role, UserRole.driver);
    expect(account.user.phone, session.phone);
    expect(account.user.fullName, 'Mehmet Kaya');
    expect(account.user.staffRole, StaffRole.none);
    expect(account.company, isNull);
    expect(account.hostess, isNull);
    final driver = account.driver;
    expect(driver, isNotNull);
    expect(driver!.vehicle?.type, VehicleType.minibus);
    expect(driver.vehicle?.capacity, 16);
    expect(driver.vehicle?.modelYear, 2020);
    expect(
      driver.licenseClasses,
      unorderedEquals([LicenseClass.d, LicenseClass.e]),
    );
    expect(driver.hasSrc, isTrue);
    expect(driver.hasPsychotechnic, isFalse);
    expect(driver.experience, Experience.oneToThree);

    final me = await session.auth.currentAccount();
    expect(me!.toJson(), equals(account.toJson()));

    // Aracını satan şoför: araç bilgisi null olarak güncellenir.
    final updated = await session.users.updateAccount(
      Account(
        user: editUser(account.user, district: 'Avcılar'),
        driver: const DriverProfile(
          licenseClasses: [LicenseClass.d],
          hasPsychotechnic: true,
          experience: Experience.fivePlus,
        ),
      ),
    );
    expect(updated.user.district, 'Avcılar');
    expect(updated.driver, isNotNull);
    expect(updated.driver!.vehicle, isNull);
    expect(updated.driver!.licenseClasses, [LicenseClass.d]);
    expect(updated.driver!.hasSrc, isFalse);
    expect(updated.driver!.hasPsychotechnic, isTrue);
    expect(updated.driver!.experience, Experience.fivePlus);
    expect(updated.company, isNull);
  });

  contractTest(
    'hostes: çalışma bölgesi ve saatleri ayrıştırılır ve güncellenir',
    () async {
      final session = await newHostess();
      final account = session.account;

      expect(account.user.role, UserRole.hostess);
      expect(account.user.phone, session.phone);
      expect(account.user.staffRole, StaffRole.none);
      expect(account.company, isNull);
      expect(account.driver, isNull);
      final hostess = account.hostess;
      expect(hostess, isNotNull);
      expect(hostess!.preferredArea.province, 'İstanbul');
      expect(
        hostess.preferredArea.districts,
        unorderedEquals(['Üsküdar', 'Kadıköy']),
      );
      expect(hostess.experience, Experience.threeToFive);
      expect(hostess.startMinute, 6 * 60 + 30, reason: 'startTime HH:mm');
      expect(hostess.endMinute, 17 * 60, reason: 'endTime HH:mm');

      final me = await session.auth.currentAccount();
      expect(me!.toJson(), equals(account.toJson()));

      final updated = await session.users.updateAccount(
        Account(
          user: account.user,
          hostess: const HostessProfile(
            preferredArea: ServiceArea(province: 'Ankara'),
            experience: Experience.fivePlus,
            startMinute: 7 * 60,
            endMinute: 16 * 60 + 15,
          ),
        ),
      );
      expect(updated.hostess!.preferredArea.province, 'Ankara');
      expect(updated.hostess!.preferredArea.districts, isEmpty);
      expect(updated.hostess!.experience, Experience.fivePlus);
      expect(updated.hostess!.startMinute, 7 * 60);
      expect(updated.hostess!.endMinute, 16 * 60 + 15);
    },
  );

  contractTest(
    'aynı numarayla ikinci kayıt reddedilir (phone_taken)',
    () async {
      final first = await newDriver();
      final second = Session();
      await second.auth.requestOtp(first.phone);
      // AppException belgesi ve mock bu kodu kullanır; README listelemez.
      await expectCode(
        second.auth.register(driverRequest(first.phone), otpCode),
        'phone_taken',
      );
      expect(await second.tokens.read(), isNull);
    },
  );

  contractTest(
    'ad alanlarındaki telefon numarası kayıtta reddedilir',
    () async {
      final cases = {
        'firma adı': firmaRequest(
          freshPhone(),
          companyName: 'Hızlı Turizm 0532 123 45 67',
        ),
        'ad soyad': driverRequest(freshPhone(), fullName: 'Mehmet 05321234567'),
      };
      for (final MapEntry(key: what, value: request) in cases.entries) {
        final session = Session();
        await session.auth.requestOtp(request.phone);
        await expectRejected(
          session.auth.register(request, otpCode),
          'Telefon içeren $what',
        );
        expect(await session.tokens.read(), isNull);
        expect(
          await Session().signIn(request.phone),
          isNull,
          reason: 'reddedilen kayıt hesap oluşturmamalı',
        );
      }
    },
  );

  contractTest(
    'profil adı ya da firma adı değişince ilanlardaki ownerName güncellenir',
    () async {
      final tag = randomTag();
      final session = await newFirma(tag: tag);
      final listing = await session.listings.create(vehicleWantedInput(tag));
      expect(listing.ownerName, session.account.company!.name);

      final renamed = 'Yeni Ad Turizm $tag';
      await session.users.updateAccount(
        Account(
          user: session.account.user,
          company: Company(
            id: session.account.company!.id,
            name: renamed,
            contactName: session.account.user.fullName,
            province: 'İstanbul',
            district: 'Kadıköy',
          ),
        ),
      );
      final mine = await session.listings.mine();
      expect(mine.single.ownerName, renamed);
    },
  );

  contractTest(
    'hesap silme: anahtar silinir, numara yeniden giriş yapamaz, ilanlar '
    'kalkar',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final listing = await owner.listings.create(vehicleWantedInput(tag));
      final admin = await adminSession();
      expect(idsOf(await admin.moderation.pending()), contains(listing.id));

      await owner.users.deleteAccount();
      expect(await owner.tokens.read(), isNull);

      expect(
        await Session().signIn(owner.phone),
        isNull,
        reason: 'silinen hesapla giriş yapılamamalı (not_found)',
      );
      expect(
        idsOf(await admin.moderation.pending()),
        isNot(contains(listing.id)),
        reason: 'silinen hesabın bekleyen ilanı kuyrukta kalmamalı',
      );
      expect(await admin.listings.getById(listing.id), isNull);
    },
  );
}

// ---------------------------------------------------------------------------
// (b) Giriş
// ---------------------------------------------------------------------------

void loginTests() {
  contractTest('doğru kodla giriş: token ve hesap döner, oturum geri yüklenir, '
      'çıkış anahtarı siler', () async {
    final owner = await newDriver();
    final session = Session();
    addTearDown(session.cleanup);

    final account = await session.signIn(owner.phone);
    expect(account, isNotNull, reason: 'kayıtlı numara giriş yapabilmeli');
    expect(account!.user.id, owner.account.user.id);
    expect(account.toJson(), equals(owner.account.toJson()));
    expect(await session.tokens.read(), isNotEmpty);
    expect(await session.tokens.readAccount(), isNotNull);

    final restored = await session.auth.currentAccount();
    expect(restored?.user.id, owner.account.user.id);

    final token = (await session.tokens.read())!;
    await session.auth.logout();
    expect(await session.tokens.read(), isNull);
    expect(await session.auth.currentAccount(), isNull);

    // Anahtar sunucuda da iptal edilmiştir.
    await session.tokens.write(token);
    await expectCode(session.api.get('/api/users/me'), 'unauthorized');
  });

  contractTest(
    'yanlış kod invalid_otp verir; kayıtta da hesap açılmaz',
    () async {
      final owner = await newFirma();
      final attacker = Session();
      await attacker.auth.requestOtp(owner.phone);
      // Doğrulama deneme sınırı vardır: aynı numarada en çok 2 yanlış deneme.
      for (final wrong in ['000000', '654321']) {
        final error = await expectCode(
          attacker.auth.login(owner.phone, wrong),
          'invalid_otp',
        );
        expect(error.message, isNotEmpty);
      }
      expect(await attacker.tokens.read(), isNull);

      // Kayıt akışında yanlış kod (bu numara yalnızca burada kullanılır).
      final phone = freshPhone();
      final newcomer = Session();
      await newcomer.auth.requestOtp(phone);
      await expectCode(
        newcomer.auth.register(driverRequest(phone), '000000'),
        'invalid_otp',
      );
      expect(await newcomer.tokens.read(), isNull);
    },
  );

  contractTest(
    'kayıtsız numara giriş yapamaz (not_found) ve null döner',
    () async {
      final session = Session();
      final account = await session.signIn(freshPhone());
      expect(account, isNull);
      expect(await session.tokens.read(), isNull);
    },
  );

  contractTest(
    'demo hesaplar giriş yapar; hesap, ilan ve bildirimleri ayrıştırılır',
    () async {
      final expectations = <String, (UserRole?, StaffRole)>{
        demoCompanyPhone: (UserRole.company, StaffRole.none),
        demoDriverPhone: (UserRole.driver, StaffRole.none),
        demoHostessPhone: (UserRole.hostess, StaffRole.none),
        demoModeratorPhone: (null, StaffRole.moderator),
      };
      for (final MapEntry(key: phone, value: (role, staff))
          in expectations.entries) {
        final session = Session();
        final account = await session.signIn(phone);
        expect(account, isNotNull, reason: '$phone demo hesabı giriş yapmalı');
        if (role != null) expect(account!.user.role, role, reason: phone);
        expect(account!.user.staffRole, staff, reason: phone);
        expect(account.user.phone, phone);
        if (account.user.role == UserRole.company) {
          expect(account.company, isNotNull, reason: phone);
        }
        // Seed verisi modellerce ayrıştırılabilmeli.
        await session.listings.mine();
        await session.notifications.list();
        await session.favorites.favorites();
        await session.favorites.favoriteIds();
      }
    },
  );

  contractTest('yönetici (Admin:Phones) yönetici yetkisiyle girer', () async {
    final admin = await adminSession();
    expect(admin.account.user.staffRole, StaffRole.admin);
    expect(admin.account.isAdmin, isTrue);
    final me = await admin.auth.currentAccount();
    expect(me!.user.staffRole, StaffRole.admin);
  });

  contractTest(
    'sunucunun reddettiği anahtar silinir (401) ve oturum kapatılır',
    () async {
      final session = Session();
      await session.tokens.write('gecersiz.anahtar.degeri');
      await expectCode(session.api.get('/api/users/me'), 'unauthorized');
      expect(await session.tokens.read(), isNull);
      expect(session.unauthorizedCalls, 1);
    },
  );

  contractTest(
    'anahtarsız istekler korumalı uçlarda unauthorized verir',
    () async {
      final anonymous = Session();
      final calls = <String, Future<Object?> Function()>{
        'GET users/me': () => anonymous.api.get('/api/users/me'),
        'POST listings': () =>
            anonymous.listings.create(vehicleWantedInput(randomTag())),
        'GET listings/mine': () => anonymous.listings.mine(),
        'GET favorites/ids': () => anonymous.favorites.favoriteIds(),
        'GET notifications': () => anonymous.notifications.list(),
        'GET moderation/count': () => anonymous.moderation.pendingCount(),
        'GET admin/moderators': () => anonymous.moderation.moderators(),
      };
      for (final MapEntry(key: name, value: call) in calls.entries) {
        await expectCode(call(), 'unauthorized', name);
      }
      expect(
        anonymous.unauthorizedCalls,
        0,
        reason: 'anahtar gönderilmeyen isteğin 401 yanıtı oturum kapatmamalı',
      );
    },
  );
}

// ---------------------------------------------------------------------------
// (c) İlan oluşturma ve görünürlük
// ---------------------------------------------------------------------------

void listingTests() {
  contractTest(
    'her rol kendi ilan türlerini açar: yanıt gönderileni yansıtır, ilan '
    'onaya düşer',
    () async {
      final tag = randomTag();
      final firma = await newFirma(tag: tag);
      final driver = await newDriver();
      final hostess = await newHostess();
      final cases = <(Session, ListingInput)>[
        (firma, vehicleWantedInput(tag)),
        (firma, driverWantedInput(tag)),
        (firma, hostessWantedInput(tag)),
        (driver, vehicleSeekingInput(tag)),
        (driver, driverSeekingInput(tag)),
        (hostess, hostessSeekingInput(tag)),
      ];
      final createdIds = <Session, List<String>>{};

      for (final (session, input) in cases) {
        final listing = await session.listings.create(input);
        final account = session.account;
        final what = input.type.name;

        expect(listing.id, isNotEmpty, reason: what);
        expect(listing.type, input.type, reason: what);
        expectEcho(listing, input);
        expect(listing.moderation, ModerationStatus.pending, reason: what);
        expect(listing.status, ListingStatus.published, reason: what);
        expect(listing.ownerId, account.user.id, reason: what);
        expect(
          listing.ownerName,
          account.company?.name ?? account.user.publicName,
          reason: '$what: firmada firma adı, bireyde "Ad S."',
        );
        expect(listing.companyId, account.company?.id, reason: what);
        expect(listing.isFeatured, isFalse, reason: what);
        expect(listing.rejectionReason, isNull, reason: what);
        expect(listing.reviewedAt, isNull, reason: what);
        expect(listing.reviewedByName, isNull, reason: what);
        expectNear(
          listing.createdAt,
          DateTime.now(),
          _tolerance,
          '$what createdAt',
        );
        expectNear(
          listing.submittedAt,
          DateTime.now(),
          _tolerance,
          '$what submittedAt',
        );

        final fetched = await session.listings.getById(listing.id);
        expect(
          fetched?.toJson(),
          equals(listing.toJson()),
          reason: '$what: GET listings/{id} oluşturma yanıtıyla aynı olmalı',
        );
        (createdIds[session] ??= []).add(listing.id);
      }

      for (final MapEntry(key: session, value: ids) in createdIds.entries) {
        expect(
          idsOf(await session.listings.mine()),
          unorderedEquals(ids),
          reason: 'mine yalnızca kendi ilanlarını (her durumda) döndürmeli',
        );
      }
    },
  );

  contractTest(
    'rol ve ilan türü uyuşmazsa forbidden döner, ilan kaydedilmez',
    () async {
      final tag = randomTag();
      final firma = await newFirma(tag: tag);
      final driver = await newDriver();
      final hostess = await newHostess();
      final cases = <(String, Session, ListingInput)>[
        ('firma → hostes arıyor', firma, hostessSeekingInput(tag)),
        ('firma → araçla iş arıyor', firma, vehicleSeekingInput(tag)),
        ('şoför → araç aranıyor', driver, vehicleWantedInput(tag)),
        ('şoför → hostes iş arıyor', driver, hostessSeekingInput(tag)),
        ('hostes → araç aranıyor', hostess, vehicleWantedInput(tag)),
        ('hostes → şoför iş arıyor', hostess, driverSeekingInput(tag)),
      ];
      for (final (what, session, input) in cases) {
        await expectCode(session.listings.create(input), 'forbidden', what);
      }
      for (final session in [firma, driver, hostess]) {
        expect(await session.listings.mine(), isEmpty);
      }
    },
  );

  contractTest(
    'onay bekleyen ilan gizlidir: yalnızca sahibi ve yetkililer görür',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final stranger = await newDriver();
      final anonymous = Session();
      final admin = await adminSession();
      final companyId = owner.account.company!.id;

      final pending = await owner.listings.create(vehicleWantedInput(tag));
      expect(pending.moderation, ModerationStatus.pending);

      expect(idsOf(await owner.listings.mine()), contains(pending.id));
      expect(
        (await owner.listings.getById(pending.id))?.moderation,
        ModerationStatus.pending,
        reason: 'sahibi bekleyen ilanı görmeli',
      );
      expect(
        (await admin.listings.getById(pending.id))?.id,
        pending.id,
        reason: 'yetkili bekleyen ilanı görmeli',
      );

      for (final viewer in [anonymous, stranger]) {
        final who = viewer == anonymous ? 'anonim' : 'başka kullanıcı';
        expect(
          await viewer.listings.getById(pending.id),
          isNull,
          reason: '$who: bekleyen ilan detayı 404 olmalı',
        );
        expect(
          idsOf(await viewer.listings.latest()),
          isNot(contains(pending.id)),
          reason: '$who: GET /api/listings',
        );
        expect(
          idsOf(await viewer.search.search(SearchFilter(query: tag))),
          isEmpty,
          reason: '$who: arama',
        );
        expect(
          idsOf(await viewer.listings.byCompany(companyId)),
          isNot(contains(pending.id)),
          reason: '$who: firma ilanları',
        );
        expect(
          idsOf(await viewer.listings.byProvince('İstanbul')),
          isNot(contains(pending.id)),
          reason: '$who: il ilanları',
        );
      }
      await expectCode(
        stranger.listings.revealContact(pending.id),
        'not_found',
      );
    },
  );

  contractTest(
    'istemcinin gönderdiği moderation, publishedAt, expiresAt, ownerId '
    'yok sayılır',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final input = vehicleWantedInput(tag);
      final forged = {
        'moderation': 'approved',
        'publishedAt': '2030-01-01T00:00:00Z',
        'expiresAt': '2030-01-15T00:00:00Z',
        'isFeatured': true,
        'ownerId': 'baska-kullanici',
      };

      final created = await owner.api.dio.post<Map<String, dynamic>>(
        '/api/listings',
        data: {...input.toJson(), ...forged},
      );
      final listing = Listing.fromJson(created.data!);
      expect(listing.moderation, ModerationStatus.pending);
      expect(listing.publishedAt.year, isNot(2030));
      expect(listing.expiresAt.year, isNot(2030));
      expect(listing.isFeatured, isFalse);
      expect(listing.ownerId, owner.account.user.id);
      expect(
        idsOf(await Session().search.search(SearchFilter(query: tag))),
        isEmpty,
        reason: 'kendini onaylı gösteren ilan yayında görünmemeli',
      );

      // Düzenlemede de aynı alanlar yok sayılır.
      final edited = await owner.api.dio.put<Map<String, dynamic>>(
        '/api/listings/${listing.id}',
        data: {
          ...vehicleWantedInput(tag, description: 'Düzenlendi').toJson(),
          ...forged,
        },
      );
      final updated = Listing.fromJson(edited.data!);
      expect(updated.moderation, ModerationStatus.pending);
      expect(updated.ownerId, owner.account.user.id);
      expect(updated.isFeatured, isFalse);
      expect(updated.expiresAt.year, isNot(2030));
    },
  );

  contractTest('ilan metinlerindeki telefon numarası reddedilir; ücret ve saat '
      'aralığı numara sayılmaz', () async {
    final tag = randomTag();
    final owner = await newFirma(tag: tag);
    final cases = {
      'başlık': vehicleWantedInput(
        tag,
        title: 'Servis aracı aranıyor 0532 123 45 67 $tag',
      ),
      'açıklama': vehicleWantedInput(
        tag,
        description: 'Bana 05321234567 numarasından ulaşın',
      ),
      'güzergâh notu': vehicleWantedInput(
        tag,
        routeNote: 'Arayın: +90 532 123 45 67',
      ),
    };
    for (final MapEntry(key: what, value: input) in cases.entries) {
      await expectRejected(
        owner.listings.create(input),
        'Telefon içeren ilan $what',
      );
    }
    expect(await owner.listings.mine(), isEmpty);

    final clean = await owner.listings.create(
      vehicleWantedInput(
        tag,
        description: 'Maaş 45.000-55.000 TL, mesai 07:00-09:00 arası.',
        routeNote: 'Ataşehir - Sarıyer hattı',
      ),
    );

    // Düzenleme yolu da aynı denetimi uygular ve ilanı değiştirmez.
    await expectRejected(
      owner.listings.update(
        clean.id,
        vehicleWantedInput(tag, description: 'Numaram 0532 123 45 67'),
      ),
      'Telefon içeren düzenleme',
    );
    final stored = await owner.listings.getById(clean.id);
    expect(stored?.content.description, clean.content.description);
  });

  contractTest(
    'doğrulama (400) hatası {code, message} gövdesi taşır',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final response = await owner.api.dio.post<dynamic>(
        '/api/listings',
        data: vehicleWantedInput(tag, description: '05321234567').toJson(),
        options: Options(validateStatus: (_) => true),
      );
      expect(response.statusCode, 400);
      final body = response.data;
      expect(
        body,
        isA<Map<dynamic, dynamic>>(),
        reason: 'JSON nesnesi beklenir',
      );
      expect((body as Map)['code'], isA<String>());
      expect(body['message'], isA<String>());
      expect(body['message'], isNotEmpty);
    },
  );

  contractTest(
    'genel listeler yalnızca yayındaki onaylı ilanları verir; limit ve '
    'sıralama çalışır',
    () async {
      final anonymous = Session();
      final latest = await anonymous.listings.latest();
      final now = DateTime.now();
      for (final listing in latest) {
        expect(
          listing.stateAt(now),
          ListingState.active,
          reason: '${listing.id} genel listede ama etkin değil',
        );
      }
      for (var i = 1; i < latest.length; i++) {
        expect(
          latest[i].publishedAt.isAfter(latest[i - 1].publishedAt),
          isFalse,
          reason: 'en yeni önce sıralanmalı',
        );
      }
      final limited = await anonymous.listings.latest(limit: 2);
      expect(limited.length, lessThanOrEqualTo(2));
      for (final listing in await anonymous.listings.featured()) {
        expect(listing.isFeatured, isTrue);
        expect(listing.stateAt(now), ListingState.active);
      }
      for (final listing in await anonymous.listings.byProvince('İstanbul')) {
        expect([
          listing.area.province,
          ?listing.destination?.province,
        ], contains('İstanbul'));
      }
    },
  );

  contractTest(
    'firma profili herkese açıktır ama yetkili adını yalnızca sahibine verir',
    () async {
      final owner = await newFirma();
      final companyId = owner.account.company!.id;
      final viewer = await newDriver();

      final seenByOthers = await viewer.companies.getCompany(companyId);
      expect(seenByOthers, isNotNull);
      expect(seenByOthers!.id, companyId);
      expect(seenByOthers.name, owner.account.company!.name);
      expect(
        seenByOthers.contactName,
        isEmpty,
        reason: 'Company.contactName yalnızca firma sahibinin profilinde',
      );
      expect(
        (await Session().companies.getCompany(companyId))?.id,
        companyId,
        reason: 'firma profili anahtarsız da okunur',
      );
      expect(await viewer.companies.getCompany(_unknownId), isNull);
      expect(await viewer.listings.getById(_unknownId), isNull);
    },
  );
}

// ---------------------------------------------------------------------------
// (d) Onay
// ---------------------------------------------------------------------------

void approvalTests() {
  contractTest(
    'yönetici bekleyenleri listeler ve sayar; onay ilanı yayınlar, 14 gün '
    'süre başlatır, sahibine bildirir',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final admin = await adminSession();
      final anonymous = Session();
      final stranger = await newDriver();
      final created = await owner.listings.create(vehicleWantedInput(tag));

      final queue = await admin.moderation.pending();
      expect(
        idsOf(queue),
        contains(created.id),
        reason: 'bekleyen ilan yönetici listesinde olmalı',
      );
      expect(
        queue.every((l) => l.moderation == ModerationStatus.pending),
        isTrue,
      );
      for (var i = 1; i < queue.length; i++) {
        expect(
          queue[i].submittedAt.isBefore(queue[i - 1].submittedAt),
          isFalse,
          reason: 'bekleyenler en eskiden yeniye (submittedAt) sıralı olmalı',
        );
      }
      expect(
        await admin.moderation.pendingCount(),
        queue.length,
        reason: 'count, pending listesiyle aynı kapsamda olmalı',
      );

      final before = DateTime.now();
      final approved = await admin.moderation.approve(created.id);
      expect(approved.id, created.id);
      expect(approved.moderation, ModerationStatus.approved);
      expect(approved.status, ListingStatus.published);
      expect(approved.rejectionReason, isNull);
      expectNear(approved.publishedAt, before, _tolerance, 'publishedAt');
      final lifetime = approved.expiresAt.difference(approved.publishedAt);
      expect(
        (lifetime - listingLifetime).abs() <= const Duration(minutes: 1),
        isTrue,
        reason: 'expiresAt = publishedAt + 14 gün olmalı; fark $lifetime',
      );
      expect(approved.reviewedAt, isNotNull);
      expect(approved.reviewedByName, admin.account.user.publicName);

      expect(
        idsOf(await admin.moderation.pending()),
        isNot(contains(created.id)),
        reason: 'onaylanan ilan bekleyenlerden çıkmalı',
      );
      final mine = (await owner.listings.mine()).singleWhere(
        (l) => l.id == created.id,
      );
      expect(mine.moderation, ModerationStatus.approved);

      final approvals = notificationsOf(
        await owner.notifications.list(),
        NotificationType.listingApproved,
        created.id,
      );
      expect(approvals, hasLength(1), reason: 'sahibine tek bildirim gitmeli');
      expect(approvals.single.title, 'İlanınız onaylandı');
      expect(approvals.single.body, contains(created.title));
      expect(approvals.single.isRead, isFalse);

      final companyId = owner.account.company!.id;
      for (final viewer in [anonymous, stranger]) {
        final seen = await viewer.listings.getById(created.id);
        expect(seen?.moderation, ModerationStatus.approved);
        expect(idsOf(await viewer.listings.latest()), contains(created.id));
        expect(idsOf(await viewer.search.search(SearchFilter(query: tag))), [
          created.id,
        ], reason: 'onaylanan ilan aramada görünmeli');
        expect(
          idsOf(await viewer.listings.byCompany(companyId)),
          contains(created.id),
        );
        expect(
          idsOf(await viewer.listings.byProvince('İstanbul')),
          contains(created.id),
        );
      }

      // Telefon yalnızca /contact ucundan verilir; herkese açık yanıtlarda yok.
      for (final path in [
        '/api/listings',
        '/api/listings/${created.id}',
        '/api/search/listings?q=$tag',
        '/api/companies/$companyId/listings',
        '/api/companies/$companyId',
      ]) {
        final body = await anonymous.rawText(path);
        expect(
          body,
          isNot(contains(owner.phone)),
          reason: '$path telefon sızdırıyor',
        );
        expect(
          body,
          isNot(contains('"phone"')),
          reason: '$path phone alanı döndürüyor',
        );
      }

      // Aynı ilana ikinci karar verilemez; bildirim de çoğalmaz.
      await expectCode(admin.moderation.approve(created.id), 'invalid_state');
      await expectCode(
        admin.moderation.reject(created.id, 'Geçerli uzunlukta bir sebep.'),
        'invalid_state',
      );
      expect(
        notificationsOf(
          await owner.notifications.list(),
          NotificationType.listingApproved,
          created.id,
        ),
        hasLength(1),
      );
    },
  );

  contractTest(
    'contact ucu izne göre { phone, allowCall, allowWhatsApp } döner',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final viewer = await newDriver();

      Future<Listing> approvedWith(String label, ContactPreference contact) =>
          createAndApprove(
            owner,
            vehicleWantedInput(
              tag,
              title: 'Minibüs aranıyor $label $tag',
              contact: contact,
            ),
          );

      final both = await approvedWith(
        'ikisi',
        const ContactPreference(allowCall: true, allowWhatsApp: true),
      );
      final callOnly = await approvedWith(
        'arama',
        const ContactPreference(allowCall: true),
      );
      final whatsAppOnly = await approvedWith(
        'whatsapp',
        const ContactPreference(allowWhatsApp: true),
      );
      final hidden = await approvedWith('gizli', const ContactPreference());

      expect(both.content.contact.allowCall, isTrue);
      expect(both.content.contact.allowWhatsApp, isTrue);

      final expected = {
        both.id: (true, true),
        callOnly.id: (true, false),
        whatsAppOnly.id: (false, true),
      };
      for (final MapEntry(key: id, value: (call, whatsApp))
          in expected.entries) {
        final info = await viewer.listings.revealContact(id);
        expect(info.phone, owner.phone, reason: id);
        expect(info.allowCall, call, reason: '$id allowCall');
        expect(info.allowWhatsApp, whatsApp, reason: '$id allowWhatsApp');
      }

      await expectRejected(
        viewer.listings.revealContact(hidden.id),
        'Numara paylaşmayan ilanın iletişim bilgisi',
      );
    },
  );

  contractTest('yönetici ilanı onaysız yayınlanır', () async {
    final tag = randomTag();
    final admin = await adminSession();
    final listing = await admin.listings.create(vehicleWantedInput(tag));
    addTearDown(() async {
      try {
        await admin.listings.delete(listing.id);
      } catch (_) {
        // Zaten silinmiş olabilir.
      }
    });

    expect(listing.moderation, ModerationStatus.approved);
    expectNear(listing.publishedAt, DateTime.now(), _tolerance, 'publishedAt');
    final lifetime = listing.expiresAt.difference(listing.publishedAt);
    expect(
      (lifetime - listingLifetime).abs() <= const Duration(minutes: 1),
      isTrue,
      reason: 'fark $lifetime',
    );
    expect(
      idsOf(await admin.moderation.pending()),
      isNot(contains(listing.id)),
    );
    expect(idsOf(await Session().search.search(SearchFilter(query: tag))), [
      listing.id,
    ]);
  });

  contractTest(
    'arama süzgeçleri: metin, tür, il, ilçe (yinelenen parametre), araç, '
    'kapasite, saat dilimi, deneyim, ücret, yeni',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final viewer = await newDriver();
      // A: Kadıköy → Ataşehir, minibüs, 16 kişi, 07:00, 45-55 bin TL.
      final a = await createAndApprove(owner, vehicleWantedInput(tag));
      // B: tüm İstanbul, akşam 20:00, ücret yok.
      final b = await createAndApprove(owner, driverWantedInput(tag));
      // C: Üsküdar, hostes aranıyor, 1-3 yıl deneyim istiyor.
      final c = await createAndApprove(owner, hostessWantedInput(tag));

      Future<List<String>> found(SearchFilter filter) async =>
          idsOf(await viewer.search.search(filter));
      SearchFilter filter({
        ListingType? type,
        String? province,
        List<String> districts = const [],
        VehicleType? vehicleType,
        CapacityRange? capacity,
        TimeBand? timeBand,
        Experience? experience,
        bool onlyNew = false,
        int? salaryMin,
        int? salaryMax,
      }) => SearchFilter(
        query: tag,
        type: type,
        province: province,
        districts: districts,
        vehicleType: vehicleType,
        capacity: capacity,
        timeBand: timeBand,
        experience: experience,
        onlyNew: onlyNew,
        salaryMin: salaryMin,
        salaryMax: salaryMax,
      );

      expect(await found(filter()), unorderedEquals([a.id, b.id, c.id]));
      expect(await found(SearchFilter(query: '${tag}yok')), isEmpty);

      // Tür
      expect(await found(filter(type: ListingType.vehicleWanted)), [a.id]);
      expect(await found(filter(type: ListingType.driverWanted)), [b.id]);
      expect(await found(filter(type: ListingType.driverSeeking)), isEmpty);

      // İl ve ilçe: ilçe listesi boş olan ilan ilin tamamıdır, her ilçede eşleşir.
      expect(
        await found(filter(province: 'İstanbul')),
        unorderedEquals([a.id, b.id, c.id]),
      );
      expect(await found(filter(province: 'Ankara')), isEmpty);
      expect(
        await found(filter(province: 'İstanbul', districts: ['Kadıköy'])),
        unorderedEquals([a.id, b.id]),
      );
      expect(
        await found(filter(province: 'İstanbul', districts: ['Beşiktaş'])),
        [b.id],
      );
      expect(
        await found(
          filter(province: 'İstanbul', districts: ['Beşiktaş', 'Kadıköy']),
        ),
        unorderedEquals([a.id, b.id]),
        reason: 'district=a&district=b: birini kapsayan ilan eşleşir',
      );
      expect(
        await found(
          filter(province: 'İstanbul', districts: ['Beşiktaş', 'Şişli']),
        ),
        [b.id],
      );
      expect(
        await found(filter(province: 'İstanbul', districts: ['Ataşehir'])),
        contains(a.id),
        reason: 'güzergâhın varış ilçesi de eşleşir (SearchFilter.matches)',
      );

      // Araç, kapasite, saat dilimi
      expect(await found(filter(vehicleType: VehicleType.minibus)), [a.id]);
      expect(await found(filter(vehicleType: VehicleType.bus)), isEmpty);
      expect(await found(filter(capacity: CapacityRange.upTo16)), [a.id]);
      expect(await found(filter(capacity: CapacityRange.from30To45)), isEmpty);
      expect(await found(filter(timeBand: TimeBand.morning)), contains(a.id));
      expect(
        await found(filter(timeBand: TimeBand.morning)),
        isNot(contains(b.id)),
      );
      expect(await found(filter(timeBand: TimeBand.evening)), contains(b.id));
      expect(
        await found(filter(timeBand: TimeBand.evening)),
        isNot(contains(a.id)),
      );

      // Deneyim: hostes arayan ilan, istenen deneyim bu seviyeyi aşmamalı.
      expect(
        await found(filter(experience: Experience.threeToFive)),
        contains(c.id),
      );
      expect(
        await found(filter(experience: Experience.none)),
        isNot(contains(c.id)),
      );

      // Ücret: 45-55 bin ile kesişen aralık eşleşir; ücreti olmayan ilan eşleşmez.
      expect(await found(filter(salaryMin: 40000, salaryMax: 50000)), [a.id]);
      expect(await found(filter(salaryMin: 60000)), isEmpty);
      expect(await found(filter(salaryMax: 30000)), isEmpty);

      // Yeni: az önce yayınlandı.
      expect(
        await found(filter(onlyNew: true)),
        unorderedEquals([a.id, b.id, c.id]),
      );
    },
  );
}

// ---------------------------------------------------------------------------
// (e) Red ve yeniden gönderme
// ---------------------------------------------------------------------------

void rejectionTests() {
  contractTest(
    'geçersiz red sebebi invalid_reason verir ve ilan beklemeye devam eder',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final admin = await adminSession();
      final listing = await owner.listings.create(vehicleWantedInput(tag));

      final invalid = {
        'boş': '',
        '4 karakter': 'abcd',
        '301 karakter': 'a' * 301,
      };
      for (final MapEntry(key: what, value: reason) in invalid.entries) {
        await expectCode(
          admin.moderation.reject(listing.id, reason),
          'invalid_reason',
          'Sebep: $what',
        );
      }

      // Sunucu da kırpar: boşluklarla 10 karakter görünen 4 karakterlik sebep.
      final raw = await admin.api.dio.post<dynamic>(
        '/api/moderation/listings/${listing.id}/reject',
        data: {'reason': '   abcd   '},
        options: Options(validateStatus: (_) => true),
      );
      expect(raw.statusCode, 400);
      expect((raw.data as Map)['code'], 'invalid_reason');

      final stored = (await owner.listings.mine()).single;
      expect(stored.moderation, ModerationStatus.pending);
      expect(stored.rejectionReason, isNull);
      expect(
        notificationsOf(
          await owner.notifications.list(),
          NotificationType.listingRejected,
        ),
        isEmpty,
      );
    },
  );

  contractTest(
    'geçerli sebep: ilan rejected olur, sahibine sebebiyle bildirilir, '
    'başkası göremez',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final stranger = await newDriver();
      final anonymous = Session();
      final admin = await adminSession();
      final listing = await owner.listings.create(vehicleWantedInput(tag));
      const reason = 'Telefon numarası içeriyor, lütfen düzeltin.';

      final rejected = await admin.moderation.reject(listing.id, '  $reason  ');
      expect(rejected.id, listing.id);
      expect(rejected.moderation, ModerationStatus.rejected);
      expect(rejected.rejectionReason, reason);
      expect(rejected.reviewedAt, isNotNull);
      expect(rejected.reviewedByName, admin.account.user.publicName);

      final notes = notificationsOf(
        await owner.notifications.list(),
        NotificationType.listingRejected,
        listing.id,
      );
      expect(notes, hasLength(1));
      expect(notes.single.title, 'İlanınız onaylanmadı');
      expect(notes.single.body, contains(reason));
      expect(notes.single.body, contains(listing.title));

      final mine = (await owner.listings.mine()).singleWhere(
        (l) => l.id == listing.id,
      );
      expect(mine.moderation, ModerationStatus.rejected);
      expect(mine.rejectionReason, reason);
      expect(
        (await owner.listings.getById(listing.id))?.rejectionReason,
        reason,
      );

      for (final viewer in [anonymous, stranger]) {
        expect(await viewer.listings.getById(listing.id), isNull);
        expect(
          idsOf(await viewer.listings.latest()),
          isNot(contains(listing.id)),
        );
        expect(
          idsOf(await viewer.search.search(SearchFilter(query: tag))),
          isEmpty,
        );
      }
      expect(
        idsOf(await admin.moderation.pending()),
        isNot(contains(listing.id)),
      );

      await expectCode(admin.moderation.approve(listing.id), 'invalid_state');
      await expectCode(
        admin.moderation.reject(listing.id, 'Başka bir geçerli sebep.'),
        'invalid_state',
      );
      expect(
        (await owner.listings.mine()).single.rejectionReason,
        reason,
        reason: 'ikinci (başarısız) karar sebebi değiştirmemeli',
      );
    },
  );

  contractTest(
    'sebep uzunluğu sınırları: 5 ve 300 karakter kabul edilir',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final admin = await adminSession();
      final shortOne = await owner.listings.create(vehicleWantedInput(tag));
      final longOne = await owner.listings.create(driverWantedInput(tag));

      final short = await admin.moderation.reject(shortOne.id, 'abcde');
      expect(short.rejectionReason, 'abcde');
      final long = await admin.moderation.reject(longOne.id, 'x' * 300);
      expect(long.rejectionReason, 'x' * 300);
      expect(long.moderation, ModerationStatus.rejected);
    },
  );

  contractTest(
    'reddedilen ilan düzenlenince yeniden beklemeye düşer ve red alanları '
    'temizlenir',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final admin = await adminSession();
      final listing = await owner.listings.create(vehicleWantedInput(tag));
      final rejected = await admin.moderation.reject(
        listing.id,
        'Açıklama eksik, lütfen tamamlayın.',
      );

      final edited = vehicleWantedInput(tag, description: 'Açıklama eklendi.');
      final resubmitted = await owner.listings.update(listing.id, edited);
      expect(resubmitted.id, listing.id);
      expect(resubmitted.moderation, ModerationStatus.pending);
      expect(resubmitted.rejectionReason, isNull);
      expect(resubmitted.reviewedAt, isNull);
      expect(resubmitted.reviewedByName, isNull);
      expect(resubmitted.status, ListingStatus.published);
      expect(
        resubmitted.submittedAt.isAfter(rejected.submittedAt),
        isTrue,
        reason: 'submittedAt yeniden gönderme anına güncellenmeli',
      );
      expectEcho(resubmitted, edited);

      expect(
        idsOf(await admin.moderation.pending()),
        contains(listing.id),
        reason: 'yeniden gönderilen ilan kuyruğa dönmeli',
      );
      expect(
        (await owner.listings.getById(listing.id))?.rejectionReason,
        isNull,
      );

      // Yeniden onaylanabilir.
      final approved = await admin.moderation.approve(listing.id);
      expect(approved.moderation, ModerationStatus.approved);
      expect(approved.rejectionReason, isNull);
    },
  );

  contractTest(
    'onaylı ilan düzenlenince yeniden onaya gider ve yayından düşer',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final anonymous = Session();
      final admin = await adminSession();
      final approved = await createAndApprove(owner, vehicleWantedInput(tag));
      expect(idsOf(await anonymous.search.search(SearchFilter(query: tag))), [
        approved.id,
      ]);

      final edited = vehicleWantedInput(
        tag,
        title: 'Minibüs aranıyor (güncel) $tag',
      );
      final updated = await owner.listings.update(approved.id, edited);
      expect(updated.moderation, ModerationStatus.pending);
      expectEcho(updated, edited);
      expect(
        idsOf(await anonymous.search.search(SearchFilter(query: tag))),
        isEmpty,
        reason: 'içeriği değişen ilan onaylanana kadar görünmemeli',
      );
      expect(await anonymous.listings.getById(approved.id), isNull);
      expect(idsOf(await admin.moderation.pending()), contains(approved.id));

      await admin.moderation.approve(approved.id);
      expect(idsOf(await anonymous.search.search(SearchFilter(query: tag))), [
        approved.id,
      ]);
    },
  );
}

// ---------------------------------------------------------------------------
// (f) Yetki
// ---------------------------------------------------------------------------

void permissionTests() {
  contractTest(
    'normal kullanıcı moderation ve admin uçlarına giremez (forbidden)',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final user = await newDriver();
      final pending = await owner.listings.create(vehicleWantedInput(tag));

      final calls = <String, Future<Object?> Function()>{
        'pending': () => user.moderation.pending(),
        'count': () => user.moderation.pendingCount(),
        'approve': () => user.moderation.approve(pending.id),
        'reject': () =>
            user.moderation.reject(pending.id, 'Geçerli uzunlukta sebep.'),
        'moderators': () => user.moderation.moderators(),
        'searchUsers': () => user.moderation.searchUsers('500'),
        'setModerator (kendine)': () =>
            user.moderation.setModerator(user.account.user.id, true),
      };
      for (final MapEntry(key: name, value: call) in calls.entries) {
        await expectCode(call(), 'forbidden', name);
      }
      expect(
        (await owner.listings.mine()).single.moderation,
        ModerationStatus.pending,
        reason: 'yetkisiz onay denemesi ilanı değiştirmemeli',
      );
      expect(
        (await user.auth.currentAccount())!.user.staffRole,
        StaffRole.none,
        reason: 'kendini moderatör yapma denemesi işlememeli',
      );
      expect(user.unauthorizedCalls, 0);
    },
  );

  contractTest(
    'yetkilinin gördüğü sürüm eskidiyse karar verilmez (conflict)',
    () async {
      final tag = randomTag();
      final moderator = await moderatorSession();
      final owner = await newFirma(tag: tag);
      final created = await owner.listings.create(vehicleWantedInput(tag));
      Future<Listing> seenNow() async => (await moderator.moderation.pending())
          .firstWhere((listing) => listing.id == created.id);

      final seen = await seenNow();
      await owner.listings.update(
        created.id,
        vehicleWantedInput(tag, description: 'İnceleme sürerken eklendi.'),
      );
      await expectCode(
        moderator.moderation.approve(created.id, submittedAt: seen.submittedAt),
        'conflict',
      );
      await expectCode(
        moderator.moderation.reject(
          created.id,
          'Geçerli uzunlukta bir sebep.',
          submittedAt: seen.submittedAt,
        ),
        'conflict',
      );

      // Güncel sürümün zamanı, istemcinin yazdığı biçimde kabul edilir.
      final current = await seenNow();
      final approved = await moderator.moderation.approve(
        created.id,
        submittedAt: current.submittedAt,
      );
      expect(approved.moderation, ModerationStatus.approved);
    },
  );

  contractTest(
    'moderatör moderation uçlarına girer, admin uçlarına giremez; kendi '
    'ilanına karar veremez',
    () async {
      final tag = randomTag();
      final moderator = await moderatorSession();
      final owner = await newFirma(tag: tag);
      final other = await newDriver();

      final pending = await owner.listings.create(vehicleWantedInput(tag));
      final queue = await moderator.moderation.pending();
      expect(idsOf(queue), contains(pending.id));
      expect(await moderator.moderation.pendingCount(), queue.length);

      final approved = await moderator.moderation.approve(pending.id);
      expect(approved.moderation, ModerationStatus.approved);
      expect(approved.reviewedByName, moderator.account.user.publicName);

      final second = await owner.listings.create(driverWantedInput(tag));
      final rejected = await moderator.moderation.reject(
        second.id,
        'Eksik bilgi var, lütfen tamamlayın.',
      );
      expect(rejected.moderation, ModerationStatus.rejected);

      // Admin uçları yalnızca yöneticiye açıktır.
      final adminCalls = <String, Future<Object?> Function()>{
        'moderators': () => moderator.moderation.moderators(),
        'searchUsers': () => moderator.moderation.searchUsers('500'),
        'setModerator': () =>
            moderator.moderation.setModerator(other.account.user.id, true),
      };
      for (final MapEntry(key: name, value: call) in adminCalls.entries) {
        await expectCode(call(), 'forbidden', name);
      }
      expect(
        (await other.auth.currentAccount())!.user.staffRole,
        StaffRole.none,
      );

      // Kendi ilanı: kuyrukta görünmez, onaylayamaz ya da reddedemez.
      final own = await moderator.listings.create(hostessSeekingInput(tag));
      addTearDown(() async {
        try {
          await moderator.listings.delete(own.id);
        } catch (_) {
          // Zaten silinmiş olabilir.
        }
      });
      expect(
        own.moderation,
        ModerationStatus.pending,
        reason: 'moderatörün ilanı onaya düşer (yönetici ilanı hariç)',
      );
      expect(
        idsOf(await moderator.moderation.pending()),
        isNot(contains(own.id)),
        reason: 'yetkili kendi ilanını kuyrukta görmez',
      );
      await expectCode(moderator.moderation.approve(own.id), 'forbidden');
      await expectCode(
        moderator.moderation.reject(own.id, 'Kendi ilanımı reddediyorum.'),
        'forbidden',
      );
      final admin = await adminSession();
      expect(
        idsOf(await admin.moderation.pending()),
        contains(own.id),
        reason: 'yönetici moderatörün ilanını görür',
      );
    },
  );

  contractTest(
    'yönetici kullanıcı arar, moderatör yapar ve geri alır; bildirim ve '
    'yetki anında işler',
    () async {
      final tag = randomTag();
      final admin = await adminSession();
      final target = await newFirma(tag: tag);
      final targetId = target.account.user.id;
      final phone = target.phone;

      // Telefon (başında 0 ya da +90 olabilir) ve firma adı parçasıyla arama.
      for (final query in [phone, '0$phone', '+90$phone', 'Turizm $tag']) {
        final found = await admin.moderation.searchUsers(query);
        expect(
          found.map((a) => a.user.id),
          contains(targetId),
          reason: '"$query" sorgusu hedefi bulmalı',
        );
      }
      expect(await admin.moderation.searchUsers('   '), isEmpty);
      expect(
        (await admin.moderation.searchUsers('500')).length,
        lessThanOrEqualTo(20),
      );
      final adminHit = (await admin.moderation.searchUsers(adminPhone))
          .singleWhere((a) => a.user.phone == adminPhone);
      expect(
        adminHit.staffRole,
        StaffRole.admin,
        reason: 'yöneticiler arama sonucunda staffRole ile görünür',
      );

      // Moderatör yap.
      final promoted = await admin.moderation.setModerator(targetId, true);
      expect(promoted.id, targetId);
      expect(promoted.staffRole, StaffRole.moderator);
      expect(promoted.phone, phone, reason: 'yönetici telefonu maskesiz görür');

      final me = await target.auth.currentAccount();
      expect(me!.user.staffRole, StaffRole.moderator);
      expect(me.canModerate, isTrue);
      expect(await target.moderation.pending(), isA<List<Listing>>());
      await expectCode(target.moderation.moderators(), 'forbidden');

      var notes = notificationsOf(
        await target.notifications.list(),
        NotificationType.staffRoleChanged,
      );
      expect(notes, hasLength(1));
      expect(notes.single.title, 'Moderatör yetkisi verildi');

      // Zaten moderatör: işlem bir şey yapmaz ve bildirim göndermez.
      final again = await admin.moderation.setModerator(targetId, true);
      expect(again.staffRole, StaffRole.moderator);
      expect(
        notificationsOf(
          await target.notifications.list(),
          NotificationType.staffRoleChanged,
        ),
        hasLength(1),
        reason: 'aynı yetkiyi yeniden vermek bildirim üretmemeli',
      );

      // Moderatör listesi: yöneticiler önce, telefonlar maskesiz.
      final moderators = await admin.moderation.moderators();
      expect(moderators.every((u) => u.staffRole.canModerate), isTrue);
      expect(moderators.map((u) => u.id), contains(targetId));
      expect(moderators.map((u) => u.phone), contains(adminPhone));
      expect(moderators.map((u) => u.phone), contains(demoModeratorPhone));
      for (final user in moderators) {
        expect(
          user.phone,
          matches(RegExp(r'^5\d{9}$')),
          reason: 'maskesiz telefon',
        );
      }
      final firstNonAdmin = moderators.indexWhere((u) => !u.staffRole.isAdmin);
      if (firstNonAdmin >= 0) {
        expect(
          moderators.skip(firstNonAdmin).any((u) => u.staffRole.isAdmin),
          isFalse,
          reason: 'yöneticiler moderatörlerden önce gelmeli',
        );
      }
      final searched = (await admin.moderation.searchUsers(phone)).single;
      expect(searched.staffRole, StaffRole.moderator);

      // Geri al.
      final demoted = await admin.moderation.setModerator(targetId, false);
      expect(demoted.staffRole, StaffRole.none);
      expect(
        (await target.auth.currentAccount())!.user.staffRole,
        StaffRole.none,
      );
      await expectCode(target.moderation.pending(), 'forbidden');
      notes = notificationsOf(
        await target.notifications.list(),
        NotificationType.staffRoleChanged,
      );
      expect(notes, hasLength(2));
      expect(
        notes.map((n) => n.title),
        containsAll([
          'Moderatör yetkisi verildi',
          'Moderatör yetkiniz kaldırıldı',
        ]),
      );
      await admin.moderation.setModerator(targetId, false);
      expect(
        notificationsOf(
          await target.notifications.list(),
          NotificationType.staffRoleChanged,
        ),
        hasLength(2),
        reason: 'yetkisi olmayana yetki almak bildirim üretmemeli',
      );
      expect(target.unauthorizedCalls, 0);
    },
  );

  contractTest(
    'yönetici hesabında yetki değişikliği forbidden verir',
    () async {
      final admin = await adminSession();
      final adminId = admin.account.user.id;
      await expectCode(
        admin.moderation.setModerator(adminId, false),
        'forbidden',
      );
      await expectCode(
        admin.moderation.setModerator(adminId, true),
        'forbidden',
      );
      expect(
        (await admin.auth.currentAccount())!.user.staffRole,
        StaffRole.admin,
      );
    },
  );

  contractTest('istemcinin gönderdiği staffRole yok sayılır: kayıtta ve PUT '
      'users/me ile', () async {
    // Kayıt: model staffRole göndermez, bu yüzden ham istek.
    final phone = freshPhone();
    final raw = Session();
    await raw.auth.requestOtp(phone);
    final response = await raw.api.dio.post<Map<String, dynamic>>(
      '/api/auth/register',
      data: {
        ...driverRequest(phone).toJson(),
        'code': otpCode,
        'staffRole': 'admin',
      },
    );
    final body = response.data!;
    final registered = Account.fromJson(
      body['account'] as Map<String, dynamic>,
    );
    await raw.adopt(body['token'] as String, registered);
    addTearDown(raw.cleanup);
    expect(registered.user.staffRole, StaffRole.none);
    await expectCode(raw.moderation.pending(), 'forbidden');

    // Profil güncelleme.
    final session = await newFirma();
    final promoted = await session.users.updateAccount(
      session.account.withStaffRole(StaffRole.admin),
    );
    expect(promoted.user.staffRole, StaffRole.none);
    expect(
      (await session.auth.currentAccount())!.user.staffRole,
      StaffRole.none,
    );
    await expectCode(session.moderation.pending(), 'forbidden');
    await expectCode(session.moderation.moderators(), 'forbidden');

    // Telefon doğrulama olmadan değiştirilemez; profil alanları değişir.
    final otherPhone = freshPhone();
    final edited = await session.users.updateAccount(
      Account(
        user: editUser(
          session.account.user,
          phone: otherPhone,
          fullName: 'Veli Yılmaz',
        ),
        company: session.account.company,
      ),
    );
    expect(edited.user.fullName, 'Veli Yılmaz');
    expect(edited.user.phone, session.phone, reason: 'telefon değişmemeli');
    expect(await Session().signIn(otherPhone), isNull);
  });
}

// ---------------------------------------------------------------------------
// (g) Favoriler
// ---------------------------------------------------------------------------

void favoriteTests() {
  contractTest('favori ekle, listele, kimlikleri al, kaldır', () async {
    final tag = randomTag();
    final owner = await newFirma(tag: tag);
    final fan = await newDriver();
    final listing = await createAndApprove(owner, vehicleWantedInput(tag));

    expect(await fan.favorites.favoriteIds(), isEmpty);
    expect(await fan.favorites.favorites(), isEmpty);

    await fan.favorites.setFavorite(listing.id, isFavorite: true);
    expect(await fan.favorites.favoriteIds(), {listing.id});
    final favorites = await fan.favorites.favorites();
    expect(idsOf(favorites), [listing.id]);
    expect(favorites.single.title, listing.title);

    await fan.favorites.setFavorite(listing.id, isFavorite: true);
    expect(await fan.favorites.favoriteIds(), {
      listing.id,
    }, reason: 'PUT idempotent olmalı');
    expect(
      await owner.favorites.favoriteIds(),
      isEmpty,
      reason: 'favoriler kullanıcıya özeldir',
    );

    await fan.favorites.setFavorite(listing.id, isFavorite: false);
    expect(await fan.favorites.favoriteIds(), isEmpty);
    expect(await fan.favorites.favorites(), isEmpty);
  });

  contractTest(
    'favorideki ilan: yayından kaldırılınca durumuyla kalır, onaya düşünce '
    'gizlenir, silinince kalkar',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final fan = await newDriver();
      final admin = await adminSession();
      final listing = await createAndApprove(owner, vehicleWantedInput(tag));
      await fan.favorites.setFavorite(listing.id, isFavorite: true);

      await owner.listings.unpublish(listing.id);
      final unpublished = (await fan.favorites.favorites()).singleWhere(
        (l) => l.id == listing.id,
      );
      expect(
        unpublished.status,
        ListingStatus.unpublished,
        reason: 'yayından kaldırılan ilan doğru status ile dönmeli',
      );

      await owner.listings.renew(listing.id);
      expect(idsOf(await fan.favorites.favorites()), [listing.id]);

      // İçerik değişince ilan yeniden onaya gider: favorilerde görünmez.
      await owner.listings.update(
        listing.id,
        vehicleWantedInput(tag, description: 'Güncellendi.'),
      );
      expect(
        idsOf(await fan.favorites.favorites()),
        isEmpty,
        reason: 'onaylanmamış ilan favorilerde dönmemeli',
      );
      await admin.moderation.approve(listing.id);
      expect(idsOf(await fan.favorites.favorites()), [listing.id]);

      await owner.listings.delete(listing.id);
      expect(await fan.favorites.favorites(), isEmpty);
      expect(
        await fan.favorites.favoriteIds(),
        isNot(contains(listing.id)),
        reason: 'silinen ilan favori kimliklerinden de kalkmalı',
      );
    },
  );
}

// ---------------------------------------------------------------------------
// (h) Şikâyet
// ---------------------------------------------------------------------------

void reportTests() {
  contractTest(
    'şikâyet kabul edilir ve ilanı kendiliğinden kaldırmaz',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final reporter = await newDriver();
      final second = await newHostess();
      final listing = await createAndApprove(owner, vehicleWantedInput(tag));

      await reporter.listings.report(
        listing.id,
        ReportReason.fraud,
        'Numara farklı bir kişiye çıktı.',
      );
      await second.listings.report(listing.id, ReportReason.other, '');

      final seen = await Session().listings.getById(listing.id);
      expect(seen?.moderation, ModerationStatus.approved);
      expect(seen?.status, ListingStatus.published);
      expect(idsOf(await Session().listings.latest()), contains(listing.id));
    },
  );

  contractTest('anahtarsız şikâyet unauthorized verir', () async {
    final tag = randomTag();
    final owner = await newFirma(tag: tag);
    final listing = await createAndApprove(owner, vehicleWantedInput(tag));
    await expectCode(
      Session().listings.report(listing.id, ReportReason.spam, ''),
      'unauthorized',
    );
  });
}

// ---------------------------------------------------------------------------
// (i) Bildirimler
// ---------------------------------------------------------------------------

void notificationTests() {
  contractTest(
    'bildirimleri listeler, tekini ve hepsini okundu yapar',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final other = await newDriver();
      final admin = await adminSession();
      final first = await owner.listings.create(vehicleWantedInput(tag));
      final second = await owner.listings.create(driverWantedInput(tag));
      await admin.moderation.approve(first.id);
      await admin.moderation.reject(
        second.id,
        'Eksik bilgi var, lütfen tamamlayın.',
      );

      final all = await owner.notifications.list();
      final approved = notificationsOf(
        all,
        NotificationType.listingApproved,
        first.id,
      ).single;
      final rejected = notificationsOf(
        all,
        NotificationType.listingRejected,
        second.id,
      ).single;
      expect(approved.isRead, isFalse);
      expect(rejected.isRead, isFalse);
      expect(rejected.body, contains('Eksik bilgi var, lütfen tamamlayın.'));
      for (var i = 1; i < all.length; i++) {
        expect(
          all[i].createdAt.isAfter(all[i - 1].createdAt),
          isFalse,
          reason: 'bildirimler en yeni önce sıralanmalı',
        );
      }

      await owner.notifications.markRead(approved.id);
      var after = await owner.notifications.list();
      expect(after.singleWhere((n) => n.id == approved.id).isRead, isTrue);
      expect(after.singleWhere((n) => n.id == rejected.id).isRead, isFalse);

      await owner.notifications.markAllRead();
      after = await owner.notifications.list();
      expect(after.every((n) => n.isRead), isTrue);
      expect(after.map((n) => n.id), containsAll([approved.id, rejected.id]));

      expect(
        (await other.notifications.list()).map((n) => n.id),
        isNot(containsAll([approved.id, rejected.id])),
        reason: 'bildirimler kullanıcıya özeldir',
      );
    },
  );
}

// ---------------------------------------------------------------------------
// (j) Yaşam döngüsü
// ---------------------------------------------------------------------------

void lifecycleTests() {
  contractTest('yayından kaldır, yeniden yayınla (renew), sil', () async {
    final tag = randomTag();
    final owner = await newFirma(tag: tag);
    final anonymous = Session();
    final listing = await createAndApprove(owner, vehicleWantedInput(tag));
    expect(idsOf(await anonymous.search.search(SearchFilter(query: tag))), [
      listing.id,
    ]);

    final off = await owner.listings.unpublish(listing.id);
    expect(off.id, listing.id);
    expect(off.status, ListingStatus.unpublished);
    expect(off.moderation, ModerationStatus.approved);
    expect(off.stateAt(DateTime.now()), ListingState.unpublished);
    expect(
      idsOf(await anonymous.search.search(SearchFilter(query: tag))),
      isEmpty,
    );
    expect(
      idsOf(await anonymous.listings.latest()),
      isNot(contains(listing.id)),
    );
    expect(
      (await owner.listings.mine()).single.status,
      ListingStatus.unpublished,
    );

    final on = await owner.listings.renew(listing.id);
    expect(on.status, ListingStatus.published);
    expect(on.moderation, ModerationStatus.approved);
    expect(on.stateAt(DateTime.now()), ListingState.active);
    expectNear(
      on.expiresAt,
      DateTime.now().add(listingLifetime),
      _tolerance,
      'renew sonrası expiresAt (bugün + 14 gün)',
    );
    expect(idsOf(await anonymous.search.search(SearchFilter(query: tag))), [
      listing.id,
    ]);

    // Süresi dolmamış ilanda renew süreyi bugünden yeniden başlatır.
    final again = await owner.listings.renew(listing.id);
    expect(again.expiresAt.isBefore(on.expiresAt), isFalse);

    await owner.listings.delete(listing.id);
    expect(await owner.listings.getById(listing.id), isNull);
    expect(await anonymous.listings.getById(listing.id), isNull);
    expect(await owner.listings.mine(), isEmpty);
    expect(
      idsOf(await anonymous.search.search(SearchFilter(query: tag))),
      isEmpty,
    );
  });

  contractTest(
    'onay beklerken ya da reddedilmişken renew 409 invalid_state verir; '
    'yayından kaldırma ve silme her durumda çalışır',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final admin = await adminSession();
      final pending = await owner.listings.create(vehicleWantedInput(tag));
      final toReject = await owner.listings.create(driverWantedInput(tag));
      await admin.moderation.reject(
        toReject.id,
        'Eksik bilgi, lütfen tamamlayın.',
      );

      await expectCode(owner.listings.renew(pending.id), 'invalid_state');
      await expectCode(owner.listings.renew(toReject.id), 'invalid_state');

      final off = await owner.listings.unpublish(pending.id);
      expect(off.status, ListingStatus.unpublished);
      expect(off.moderation, ModerationStatus.pending);
      final offRejected = await owner.listings.unpublish(toReject.id);
      expect(offRejected.moderation, ModerationStatus.rejected);

      await owner.listings.delete(pending.id);
      await owner.listings.delete(toReject.id);
      expect(await owner.listings.mine(), isEmpty);
    },
  );

  contractTest(
    'başkasının ilanında düzenleme, silme, kaldırma ve renew forbidden verir',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final intruder = await newDriver();
      final listing = await createAndApprove(owner, vehicleWantedInput(tag));

      final calls = <String, Future<Object?> Function()>{
        'update': () =>
            intruder.listings.update(listing.id, vehicleWantedInput(tag)),
        'delete': () => intruder.listings.delete(listing.id),
        'unpublish': () => intruder.listings.unpublish(listing.id),
        'renew': () => intruder.listings.renew(listing.id),
      };
      for (final MapEntry(key: name, value: call) in calls.entries) {
        await expectCode(call(), 'forbidden', name);
      }
      final stored = await owner.listings.getById(listing.id);
      expect(stored?.moderation, ModerationStatus.approved);
      expect(stored?.status, ListingStatus.published);
      expect(intruder.unauthorizedCalls, 0);
    },
  );

  contractTest('bireysel ilan sahibinin soyadı kısaltılır ve ayrıntıda tam ad/telefon yoktur', () async {
    final tag = randomTag();
    final driver = await newDriver();
    final listing = await createAndApprove(driver, vehicleSeekingInput(tag));

    expect(driver.account.user.publicName, 'Mehmet K.');
    expect(listing.ownerName, 'Mehmet K.');
    expect(listing.companyId, isNull);
    final body = await Session().rawText('/api/listings/${listing.id}');
    expect(body, isNot(contains('Kaya')), reason: 'soyad tam yazılmamalı');
    expect(body, isNot(contains(driver.phone)));
  });
}

// ---------------------------------------------------------------------------
// (k) Dosya yükleme
// ---------------------------------------------------------------------------

void fileTests() {
  contractTest(
    'görsel yüklenir: url döner, adres GET ile erişilir, profil ve ilan '
    'görseline bağlanır',
    () async {
      final tag = randomTag();
      final driver = await newDriver();

      // Uygulamadaki adım: seçilen görselin üst verisi temizlenir, sonra yüklenir.
      final bytes = stripImageMetadata(tinyPng());
      final url = await driver.files.uploadImage(bytes, 'profil.png');
      expect(url, isNotEmpty);

      final response = await download(url);
      expect(
        response.statusCode,
        200,
        reason: 'yüklenen görselin adresi (${resolveUrl(url)}) açılmalı',
      );
      final downloaded = response.data!;
      expect(downloaded.take(8).toList(), [
        0x89,
        0x50,
        0x4E,
        0x47,
        0x0D,
        0x0A,
        0x1A,
        0x0A,
      ], reason: 'indirilen dosya PNG olmalı');

      // Profil fotoğrafı olarak ayarla; ilanlarda ownerImageUrl olarak görünür.
      final updated = await driver.users.updateAccount(
        Account(
          user: editUser(driver.account.user, photoUrl: () => url),
          driver: driver.account.driver,
        ),
      );
      expect(updated.user.photoUrl, url);
      final listing = await driver.listings.create(vehicleSeekingInput(tag));
      expect(listing.ownerImageUrl, url);

      // Görsel kaldırılınca ilanlardaki görsel de kalkar.
      final removed = await driver.users.updateAccount(
        Account(
          user: editUser(updated.user, photoUrl: () => null),
          driver: updated.driver,
        ),
      );
      expect(removed.user.photoUrl, isNull);
      expect((await driver.listings.mine()).single.ownerImageUrl, isNull);
    },
  );

  contractTest('sunucu da üst verileri (metin, XMP) siler', () async {
    final driver = await newDriver();
    // İstemci temizliğini atlayıp ham dosyayı yükle.
    final url = await driver.files.uploadImage(
      tinyPng(withMetadata: true),
      'ust-veri.png',
    );
    final response = await download(url);
    expect(response.statusCode, 200);
    final text = latin1.decode(response.data!, allowInvalid: true);
    expect(text, isNot(contains(metadataMarker)), reason: 'üst veri silinmeli');
    expect(text, isNot(contains('tEXt')));
    expect(text, isNot(contains('iTXt')));
    expect(response.data!.take(4).toList(), [0x89, 0x50, 0x4E, 0x47]);
  });

  contractTest('görsel olmayan dosya reddedilir', () async {
    final driver = await newDriver();
    await expectRejected(
      driver.files.uploadImage(utf8.encode('bu bir görsel değil'), 'sahte.png'),
      'Görsel olmayan dosya',
    );
    expect(
      (await expectRejected(
        driver.files.uploadImage(const [
          0x47,
          0x49,
          0x46,
          0x38,
          0x39,
          0x61,
        ], 'a.gif'),
        'GIF dosyası (yalnızca JPEG ve PNG kabul edilir)',
      )).code,
      isNot('network'),
    );
  });
}

// ---------------------------------------------------------------------------
// (l) Yayından kaldırma, şikâyet inceleme ve engelleme
// ---------------------------------------------------------------------------

void blockingTests() {
  contractTest(
    'moderatör yayındaki ilanı kaldırır; sahibine sebep bildirilir',
    () async {
      final tag = randomTag();
      final owner = await newFirma(tag: tag);
      final listing = await createAndApprove(owner, vehicleWantedInput(tag));
      final moderator = await moderatorSession();
      await expectCode(
        owner.moderation.remove(listing.id, 'Geçerli bir sebep'),
        'forbidden',
      );

      await expectCode(
        moderator.moderation.remove(
          listing.id,
          'Geçerli bir sebep',
          submittedAt: listing.submittedAt.subtract(const Duration(minutes: 5)),
        ),
        'conflict',
      );
      final removed = await moderator.moderation.remove(
        listing.id,
        'Yanıltıcı bilgi içeriyor',
        submittedAt: listing.submittedAt,
      );
      expect(removed.moderation, ModerationStatus.rejected);
      expect(removed.rejectionReason, 'Yanıltıcı bilgi içeriyor');
      expect(await Session().listings.getById(listing.id), isNull);
      expect(
        idsOf(await Session().listings.latest()),
        isNot(contains(listing.id)),
      );

      final notice = notificationsOf(
        await owner.notifications.list(),
        NotificationType.listingRejected,
        listing.id,
      ).single;
      expect(notice.title, 'İlanınız yayından kaldırıldı');
      expect(notice.body, contains('Yanıltıcı bilgi içeriyor'));

      await expectCode(
        moderator.moderation.remove(listing.id, 'Geçerli bir sebep'),
        'invalid_state',
      );
    },
  );

  contractTest('yetkili şikâyeti görür ve kapatır', () async {
    final tag = randomTag();
    final owner = await newFirma(tag: tag);
    final reporter = await newDriver();
    final second = await newHostess();
    final listing = await createAndApprove(owner, vehicleWantedInput(tag));
    await reporter.listings.report(
      listing.id,
      ReportReason.fraud,
      'Numara başka birine çıktı.',
    );
    await second.listings.report(listing.id, ReportReason.other, '');
    await expectCode(owner.moderation.reports(), 'forbidden');

    final moderator = await moderatorSession();
    Future<ReportedListing?> row() async =>
        (await moderator.moderation.reports())
            .where((r) => r.listing.id == listing.id)
            .firstOrNull;
    final reported = (await row())!;
    expect(reported.reportCount, 2);
    expect(
      reported.reports.map((r) => r.reason),
      containsAll([ReportReason.fraud, ReportReason.other]),
    );
    expect(await moderator.moderation.reportedCount(), greaterThan(0));

    await moderator.moderation.dismissReports(
      listing.id,
      until: reported.reports.first.createdAt,
    );
    expect(await row(), isNull);
    expect(await Session().listings.getById(listing.id), isNotNull);
  });

  contractTest('yönetici hesabı engeller ve engeli kaldırır', () async {
    final tag = randomTag();
    final owner = await newFirma(tag: tag);
    final listing = await createAndApprove(owner, vehicleWantedInput(tag));
    final admin = await adminSession();
    final moderator = await moderatorSession();
    await expectCode(
      moderator.moderation.setBlocked(owner.account.user.id, true),
      'forbidden',
    );

    await admin.moderation.setBlocked(owner.account.user.id, true);
    expect(
      (await admin.moderation.blockedAccounts()).map((u) => u.id),
      contains(owner.account.user.id),
    );
    expect(await Session().listings.getById(listing.id), isNull);
    await expectCode(owner.listings.mine(), 'unauthorized');
    await expectCode(Session().signIn(owner.phone), 'forbidden');

    await admin.moderation.setBlocked(owner.account.user.id, false);
    expect(await Session().listings.getById(listing.id), isNotNull);
    expect(await Session().signIn(owner.phone), isNotNull);
  });

  contractTest('kullanıcı engeli yalnızca engelleyeni etkiler', () async {
    final tag = randomTag();
    final owner = await newFirma(tag: tag);
    final viewer = await newDriver();
    final listing = await createAndApprove(owner, vehicleWantedInput(tag));
    await viewer.favorites.setFavorite(listing.id, isFavorite: true);

    await viewer.blocks.block(listing.ownerId);
    final blocked = (await viewer.blocks.blocked()).single;
    expect(blocked.userId, listing.ownerId);
    expect(blocked.name, listing.ownerName);
    expect(idsOf(await viewer.listings.latest()), isNot(contains(listing.id)));
    expect(
      idsOf(await viewer.search.search(SearchFilter(query: tag))),
      isNot(contains(listing.id)),
    );
    expect(await viewer.favorites.favorites(), isEmpty);
    expect(await viewer.favorites.favoriteIds(), isEmpty);
    expect(await viewer.listings.getById(listing.id), isNotNull);
    expect(idsOf(await Session().listings.latest()), contains(listing.id));

    await viewer.blocks.unblock(listing.ownerId);
    expect(await viewer.blocks.blocked(), isEmpty);
    expect(idsOf(await viewer.listings.latest()), contains(listing.id));
    expect(idsOf(await viewer.favorites.favorites()), [listing.id]);

    await expectCode(
      viewer.blocks.block(viewer.account.user.id),
      'validation_error',
    );
  });
}

void savedSearchTests() {
  contractTest('alarm kaydedilir, listelenir, sınırlanır ve silinir', () async {
    final driver = await newDriver();
    const filter = SearchFilter(
      query: 'Kadıköy',
      type: ListingType.vehicleWanted,
      province: 'İstanbul',
      districts: ['Üsküdar', 'Kadıköy'],
      vehicleType: VehicleType.minibus,
      capacity: CapacityRange.from17To29,
      timeBand: TimeBand.morning,
      experience: Experience.oneToThree,
      onlyNew: true,
      salaryMin: 45000,
      salaryMax: 90000,
    );

    final saved = await driver.searches.create(filter);
    expect(saved.filter.sameAlert(filter), isTrue);
    expect((await driver.searches.create(filter)).id, saved.id);

    await driver.searches.create(const SearchFilter(province: 'Ankara'));
    await driver.searches.create(const SearchFilter(province: 'İzmir'));
    await expectCode(
      driver.searches.create(const SearchFilter(province: 'Bursa')),
      'limit_reached',
    );
    await expectCode(
      driver.searches.create(const SearchFilter(onlyNew: true)),
      'validation_error',
    );

    final stored = await driver.searches.list();
    expect(stored, hasLength(3));
    expect(stored.last.filter.summary, saved.filter.summary);
    await driver.searches.delete(saved.id);
    expect(await driver.searches.list(), hasLength(2));
  });

  contractTest('uyan ilan onaylanınca bildirim gelir', () async {
    final tag = randomTag();
    final owner = await newFirma(tag: tag);
    final watcher = await newDriver();
    await watcher.searches.create(SearchFilter(query: tag));

    final listing = await createAndApprove(owner, vehicleWantedInput(tag));

    final matches = [
      for (final n in await watcher.notifications.list())
        if (n.type == NotificationType.savedSearchMatch) n,
    ];
    expect(matches.single.listingId, listing.id);
  });
}
