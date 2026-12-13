/// Sözleşme testlerinin ortak araçları: gerçek istemci sınıflarından oluşan
/// oturum, benzersiz test verisi üreticileri ve doğrulama yardımcıları.
///
/// Sunucu sözleşmesinin kaynağı README ("Gerçek API'ye geçiş", "Veri biçimi",
/// "Sunucuda zorunlu kurallar") ve Dart modelleridir; testler bu dosyadaki
/// sınıflar aracılığıyla yalnızca uygulamanın kendi istemcisini kullanır.
library;

import 'dart:convert';
import 'dart:io';
import 'dart:math';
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

/// Derleme sabiti: `--dart-define=SERVER_URL=http://localhost:5080`. Boşsa
/// bütün sözleşme testleri atlanır.
const serverUrl = String.fromEnvironment('SERVER_URL');

/// Sunucu `Auth:FixedOtpCode=123456` ile çalışır.
const otpCode = '123456';

/// Sunucu `Admin:Phones=["5000000000"]` ile çalışır.
const adminPhone = '5000000000';

/// Demo veri (`Seed:Demo=true`).
const demoCompanyPhone = '5000000001';
const demoDriverPhone = '5000000002';
const demoHostessPhone = '5000000003';
const demoModeratorPhone = '5000000004';

/// Sondaki eğik çizgiler atılır: `ApiClient` yolları `/api/...` ile başlar.
final baseUrl = serverUrl.replaceAll(RegExp(r'/+$'), '');

final _random = Random.secure();

/// Sözleşme testi: bir testte onlarca sunucu isteği olabilir, bu yüzden
/// varsayılan 30 saniye yerine 2 dakika süre tanınır.
void contractTest(String description, Future<void> Function() body) =>
    test(description, body, timeout: const Timeout(Duration(minutes: 2)));

/// Her testin kendi numarası olur; testlerin sırası ve tekrarı sonucu
/// etkilemez. Demo numaralarla (`500000xxxx`) çakışmaz.
String freshPhone() {
  while (true) {
    final digits = [for (var i = 0; i < 9; i++) _random.nextInt(10)].join();
    final phone = '5$digits';
    if (!phone.startsWith('500000')) return phone;
  }
}

/// Başlık ve firma adlarında benzersiz, rakamsız bir ek: arama ile bulmaya
/// yarar ve telefon numarası denetimine takılmaz.
String randomTag() => String.fromCharCodes([
  for (var i = 0; i < 8; i++) 0x61 + _random.nextInt(26),
]);

/// Gerçek istemci sınıflarıyla kurulu, belleğe anahtar yazan bir oturum.
class Session {
  Session() : tokens = MemoryTokenStorage() {
    api = ApiClient(
      baseUrl: baseUrl,
      tokens: tokens,
      onUnauthorized: () => unauthorizedCalls++,
    );
    auth = ApiAuthRepository(api);
    users = ApiUserRepository(api);
    companies = ApiCompanyRepository(api);
    files = ApiFileUploadRepository(api);
    listings = ApiListingRepository(api);
    search = ApiSearchRepository(api);
    favorites = ApiFavoritesRepository(api);
    notifications = ApiNotificationRepository(api);
    moderation = ApiModerationRepository(api);
    blocks = ApiBlockRepository(api);
    searches = ApiSavedSearchRepository(api);
  }

  final MemoryTokenStorage tokens;
  late final ApiClient api;
  late final ApiAuthRepository auth;
  late final ApiUserRepository users;
  late final ApiCompanyRepository companies;
  late final ApiFileUploadRepository files;
  late final ApiListingRepository listings;
  late final ApiSearchRepository search;
  late final ApiFavoritesRepository favorites;
  late final ApiNotificationRepository notifications;
  late final ApiModerationRepository moderation;
  late final ApiBlockRepository blocks;
  late final ApiSavedSearchRepository searches;

  /// Sunucu oturumu reddedip anahtar silindiğinde artan sayaç.
  int unauthorizedCalls = 0;

  /// Bu oturumun telefonu (giriş ya da kayıttan sonra dolu).
  String phone = '';

  Account? _account;

  /// Giriş ya da kayıtta dönen hesap.
  Account get account => _account ?? (throw StateError('Oturum açılmadı.'));

  /// Uygulamanın üyelik akışı: kod iste, sonra kayıt ol.
  Future<Account> signUp(RegistrationRequest request) async {
    await auth.requestOtp(request.phone);
    final account = await auth.register(request, otpCode);
    phone = request.phone;
    return _account = account;
  }

  /// Uygulamanın giriş akışı: kod iste, sonra giriş yap. Numara kayıtlı
  /// değilse null döner.
  Future<Account?> signIn(String phone, [String code = otpCode]) async {
    await auth.requestOtp(phone);
    final account = await auth.login(phone, code);
    if (account != null) {
      this.phone = phone;
      _account = account;
    }
    return account;
  }

  /// Ham istekle alınan oturumu (ör. fazladan alan gönderen kayıt) bu
  /// oturuma bağlar.
  Future<void> adopt(String token, Account account) async {
    await tokens.write(token);
    phone = account.user.phone;
    _account = account;
  }

  /// Test bitince hesabı ve ilanlarını silmeyi dener; hata testi bozmaz.
  Future<void> cleanup() async {
    if (await tokens.read() == null) return;
    try {
      await users.deleteAccount();
    } catch (_) {
      // Hesap zaten silinmiş ya da anahtar geçersiz olabilir.
    }
  }

  /// Anahtarsız ham GET; gövdeyi metin olarak döner (gizlilik denetimleri için).
  Future<String> rawText(String path) async {
    final response = await api.dio.get<String>(
      path,
      options: Options(responseType: ResponseType.plain),
    );
    return response.data ?? '';
  }
}

/// Yeni, benzersiz numaralı hesap açar; test sonunda hesap silinir. Numara
/// çakışırsa (çok düşük ihtimal) başka numara dener.
Future<Session> registerAs(
  RegistrationRequest Function(String phone) build,
) async {
  for (var attempt = 1; ; attempt++) {
    final session = Session();
    try {
      await session.signUp(build(freshPhone()));
    } on AppException catch (error) {
      if (error.code == 'phone_taken' && attempt < 3) continue;
      rethrow;
    }
    addTearDown(session.cleanup);
    return session;
  }
}

Future<Session> newFirma({String? tag}) =>
    registerAs((phone) => firmaRequest(phone, tag: tag));

Future<Session> newDriver() => registerAs(driverRequest);

Future<Session> newHostess() => registerAs(hostessRequest);

Future<Session>? _admin;
Future<Session>? _moderator;

/// Yönetici oturumu (`5000000000`); testler arasında paylaşılır ve yalnızca
/// okuma/karar için kullanılır. Hesap hiçbir zaman silinmez.
Future<Session> adminSession() =>
    _admin ??= _staff(adminPhone, StaffRole.admin);

/// Demo moderatör (`5000000004`); paylaşılır, silinmez.
Future<Session> moderatorSession() =>
    _moderator ??= _staff(demoModeratorPhone, StaffRole.moderator);

Future<Session> _staff(String phone, StaffRole role) async {
  final session = Session();
  var account = await session.signIn(phone);
  if (account == null && role == StaffRole.admin) {
    // Yönetici demo veriyle gelmeyebilir: numara yönetici listesindeyse
    // (Admin:Phones) üyelikle yönetici olur.
    account = await session.signUp(
      firmaRequest(
        phone,
        fullName: 'Yönetici',
        companyName: 'Servisçiler Burada Yönetimi',
      ),
    );
  }
  if (account == null) {
    fail(
      '$phone numaralı demo $role hesabı yok. Sunucu Seed:Demo=true ile mi?',
    );
  }
  expect(
    account.user.staffRole,
    role,
    reason: '$phone numarası $role yetkisiyle giriş yapmalı.',
  );
  return session;
}

// -- Kayıt istekleri ---------------------------------------------------------

RegistrationRequest firmaRequest(
  String phone, {
  String? tag,
  String fullName = 'Ahmet Yılmaz',
  String? companyName,
}) => RegistrationRequest(
  role: UserRole.company,
  fullName: fullName,
  phone: phone,
  province: 'İstanbul',
  district: 'Kadıköy',
  companyName: companyName ?? 'Sözleşme Turizm ${tag ?? randomTag()}',
);

RegistrationRequest driverRequest(
  String phone, {
  String fullName = 'Mehmet Kaya',
}) => RegistrationRequest(
  role: UserRole.driver,
  fullName: fullName,
  phone: phone,
  province: 'İstanbul',
  district: 'Esenyurt',
  driver: const DriverProfile(
    vehicle: Vehicle(type: VehicleType.minibus, capacity: 16, modelYear: 2020),
    licenseClasses: [LicenseClass.d, LicenseClass.e],
    hasSrc: true,
    experience: Experience.oneToThree,
  ),
);

RegistrationRequest hostessRequest(
  String phone, {
  String fullName = 'Ayşe Demir',
}) => RegistrationRequest(
  role: UserRole.hostess,
  fullName: fullName,
  phone: phone,
  province: 'İstanbul',
  district: 'Üsküdar',
  hostess: const HostessProfile(
    preferredArea: ServiceArea(
      province: 'İstanbul',
      districts: ['Üsküdar', 'Kadıköy'],
    ),
    experience: Experience.threeToFive,
    startMinute: 6 * 60 + 30,
    endMinute: 17 * 60,
  ),
);

/// Profildeki kullanıcı bilgisini değiştirilmiş bir kopya olarak verir.
User editUser(
  User user, {
  String? fullName,
  String? province,
  String? district,
  String? phone,
  String? Function()? photoUrl,
  StaffRole? staffRole,
}) => User(
  id: user.id,
  role: user.role,
  fullName: fullName ?? user.fullName,
  phone: phone ?? user.phone,
  province: province ?? user.province,
  district: district ?? user.district,
  photoUrl: photoUrl != null ? photoUrl() : user.photoUrl,
  createdAt: user.createdAt,
  staffRole: staffRole ?? user.staffRole,
);

// -- İlan içerikleri ---------------------------------------------------------

const _kadikoy = ServiceArea(province: 'İstanbul', districts: ['Kadıköy']);
const _atasehir = ServiceArea(province: 'İstanbul', districts: ['Ataşehir']);

/// Firma: araç aranıyor (Kadıköy → Ataşehir, sabah, 45-55 bin TL).
ListingInput vehicleWantedInput(
  String tag, {
  String? title,
  String description = '',
  String routeNote = '',
  ContactPreference contact = const ContactPreference(allowCall: true),
}) => ListingInput(
  title: title ?? 'Minibüs aranıyor $tag',
  area: _kadikoy,
  destination: _atasehir,
  routeNote: routeNote,
  workDays: WorkDay.weekdays,
  startMinute: 7 * 60,
  endMinute: 18 * 60,
  salary: const SalaryRange(min: 45000, max: 55000),
  description: description,
  contact: contact,
  details: VehicleWantedDetails(
    requestedType: VehicleType.minibus,
    passengerCapacity: 16,
    startDate: _daysFromToday(30),
  ),
);

/// Firma: şoför aranıyor (varsayılan: tüm İstanbul, akşam, ücret yok).
ListingInput driverWantedInput(
  String tag, {
  ServiceArea area = const ServiceArea(province: 'İstanbul'),
  int startMinute = 20 * 60,
  ContactPreference contact = const ContactPreference(allowCall: true),
}) => ListingInput(
  title: 'Şoför aranıyor $tag',
  area: area,
  workDays: const [WorkDay.monday, WorkDay.wednesday, WorkDay.friday],
  startMinute: startMinute,
  endMinute: startMinute + 2 * 60,
  contact: contact,
  details: const DriverWantedDetails(
    licenseClass: LicenseClass.d,
    srcRequired: true,
    psychotechnicRequired: false,
  ),
);

/// Firma: hostes aranıyor.
ListingInput hostessWantedInput(
  String tag, {
  Experience experience = Experience.oneToThree,
}) => ListingInput(
  title: 'Hostes aranıyor $tag',
  area: const ServiceArea(province: 'İstanbul', districts: ['Üsküdar']),
  workDays: WorkDay.weekdays,
  startMinute: 6 * 60 + 30,
  endMinute: 16 * 60 + 30,
  details: HostessWantedDetails(requiredExperience: experience),
);

/// Şoför: kendi aracıyla iş arıyor.
ListingInput vehicleSeekingInput(String tag) => ListingInput(
  title: 'Aracımla servis yaparım $tag',
  area: const ServiceArea(
    province: 'İstanbul',
    districts: ['Esenyurt', 'Avcılar'],
  ),
  workDays: WorkDay.weekdays,
  startMinute: 6 * 60 + 30,
  endMinute: 17 * 60,
  salary: const SalaryRange(min: 60000),
  contact: const ContactPreference(allowCall: true, allowWhatsApp: true),
  details: const VehicleSeekingDetails(
    vehicle: Vehicle(type: VehicleType.midibus, capacity: 27, modelYear: 2022),
    ownExperience: Experience.threeToFive,
  ),
);

/// Şoför: şoför olarak iş arıyor.
ListingInput driverSeekingInput(String tag) => ListingInput(
  title: 'Şoförüm iş arıyorum $tag',
  area: const ServiceArea(province: 'Ankara', districts: ['Çankaya']),
  workDays: WorkDay.values,
  startMinute: 7 * 60,
  endMinute: 19 * 60,
  details: const DriverSeekingDetails(
    licenseClasses: [LicenseClass.d, LicenseClass.e],
    hasSrc: true,
    hasPsychotechnic: true,
    ownExperience: Experience.fivePlus,
  ),
);

/// Hostes: iş arıyor.
ListingInput hostessSeekingInput(String tag) => ListingInput(
  title: 'Hostesim iş arıyorum $tag',
  area: const ServiceArea(province: 'İzmir', districts: ['Karşıyaka']),
  workDays: WorkDay.weekdays,
  startMinute: 6 * 60 + 30,
  endMinute: 16 * 60,
  contact: const ContactPreference(allowWhatsApp: true),
  details: const HostessSeekingDetails(ownExperience: Experience.oneToThree),
);

/// İlan içeriğini sıra farkından etkilenmeden karşılaştırmak için: metin
/// listeleri (günler, ilçeler, ehliyet sınıfları) sıralanır.
Map<String, dynamic> contentShape(ListingInput input) =>
    _canonical(input.toJson()) as Map<String, dynamic>;

Object? _canonical(Object? node) => switch (node) {
  Map() => {for (final e in node.entries) e.key as String: _canonical(e.value)},
  List() when node.every((e) => e is String) => [
    ...node.cast<String>(),
  ]..sort(),
  List() => [for (final e in node) _canonical(e)],
  _ => node,
};

// -- Doğrulama yardımcıları ---------------------------------------------------

List<String> idsOf(Iterable<Listing> listings) => [
  for (final listing in listings) listing.id,
];

/// İstek, [code] kodlu bir [AppException] ile başarısız olmalıdır. [what]
/// başarısızlık iletisinde hangi çağrının olduğunu gösterir.
Future<AppException> expectCode(
  Future<Object?> action,
  String code, [
  String what = 'İstek',
]) async {
  try {
    await action;
  } on AppException catch (error) {
    expect(
      error.code,
      code,
      reason:
          '$what: "$code" hatası bekleniyordu; sunucudan "${error.code}" '
          '(${error.message}) geldi.',
    );
    return error;
  }
  fail('$what: "$code" hatası bekleniyordu ama istek başarılı oldu.');
}

const _notRejections = {'network', 'server_error', 'unauthorized'};

/// İstek sunucu tarafından reddedilmeli (4xx); bağlantı, oturum ya da
/// sunucu hatası olmamalıdır. Kodu README'de tanımlı olmayan ret durumları
/// için.
Future<AppException> expectRejected(
  Future<Object?> action, [
  String what = 'İstek',
]) async {
  try {
    await action;
  } on AppException catch (error) {
    expect(
      _notRejections,
      isNot(contains(error.code)),
      reason:
          '$what reddedilmeli (4xx) ama "${error.code}" '
          '(${error.message}) hatası geldi.',
    );
    expect(error.message, isNotEmpty);
    return error;
  }
  fail('$what reddedilmeliydi ama başarılı oldu.');
}

/// [actual], [expected] zamanına [tolerance] kadar yakın olmalı (sunucu ve
/// test aynı makinede çalışsa bile saat farkına pay bırakılır).
void expectNear(
  DateTime actual,
  DateTime expected,
  Duration tolerance,
  String what,
) {
  final difference = actual.difference(expected).abs();
  expect(
    difference <= tolerance,
    isTrue,
    reason:
        '$what ${expected.toUtc().toIso8601String()} civarında olmalıydı; '
        '${actual.toUtc().toIso8601String()} geldi (fark $difference).',
  );
}

/// Onaylanan ilanın yayın süresi.
const listingLifetime = Duration(days: 14);

// -- Sahte görsel -------------------------------------------------------------

const _pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

/// Metin üst verisi için işaretçi: yüklenen dosyada bulunmamalıdır.
const metadataMarker = 'gizli-konum-41.0082-28.9784';

int _crc32(List<int> bytes) {
  var crc = 0xFFFFFFFF;
  for (final byte in bytes) {
    crc ^= byte;
    for (var bit = 0; bit < 8; bit++) {
      crc = crc.isOdd ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
    }
  }
  return crc ^ 0xFFFFFFFF;
}

void _writeChunk(BytesBuilder out, String type, List<int> data) {
  final body = [...type.codeUnits, ...data];
  out
    ..add((ByteData(4)..setUint32(0, data.length)).buffer.asUint8List())
    ..add(body)
    ..add((ByteData(4)..setUint32(0, _crc32(body))).buffer.asUint8List());
}

/// 1x1 pikselli, geçerli (CRC ve zlib doğru) bir PNG. [withMetadata] doluysa
/// IDAT'tan önce metin ve XMP parçaları eklenir; sunucu bunları silmelidir.
Uint8List tinyPng({bool withMetadata = false}) {
  final out = BytesBuilder()..add(_pngSignature);
  final header = ByteData(13)
    ..setUint32(0, 1)
    ..setUint32(4, 1)
    ..setUint8(8, 8) // bit derinliği
    ..setUint8(9, 6); // RGBA
  _writeChunk(out, 'IHDR', header.buffer.asUint8List());
  if (withMetadata) {
    _writeChunk(out, 'tEXt', [
      ...latin1.encode('Comment'),
      0,
      ...latin1.encode(metadataMarker),
    ]);
    _writeChunk(out, 'iTXt', [
      ...latin1.encode('XML:com.adobe.xmp'),
      0, // anahtar sonu
      0, // sıkıştırma yok
      0, // yöntem
      0, // dil boş
      0, // çevrilmiş anahtar boş
      ...latin1.encode(metadataMarker),
    ]);
  }
  // Tek satır: süzgeç 0 + bir RGBA piksel.
  _writeChunk(out, 'IDAT', zlib.encode([0, 0xE0, 0x40, 0x20, 0xFF]));
  _writeChunk(out, 'IEND', const []);
  return out.takeBytes();
}

/// Sunucunun döndürdüğü görsel adresi mutlak ya da sunucuya göre göreli olabilir.
Uri resolveUrl(String url) => Uri.parse(baseUrl).resolve(url);

/// Görsel adresini anahtarsız (herkesin tarayıcısı gibi) indirir.
Future<Response<List<int>>> download(String url) =>
    Dio(
      BaseOptions(
        connectTimeout: const Duration(seconds: 10),
        receiveTimeout: const Duration(seconds: 20),
      ),
    ).get<List<int>>(
      resolveUrl(url).toString(),
      options: Options(
        responseType: ResponseType.bytes,
        validateStatus: (_) => true,
      ),
    );

/// Sunucu geçmişte kalan ya da 365 günden uzak tarihi reddeder: sabit tarih zamanla testleri bozardı.
DateTime _daysFromToday(int days) {
  final now = DateTime.now();
  return DateTime(now.year, now.month, now.day + days);
}
