/// Uygulamadaki tip güvenli sabit listeler. API'ye `name` değeriyle gider.
library;

enum UserRole {
  company('Firma'),
  driver('Araç sahibi / Şoför'),
  hostess('Hostes');

  const UserRole(this.label);
  final String label;
}

enum ListingType {
  vehicleWanted('Araç aranıyor'),
  driverWanted('Şoför aranıyor'),
  hostessWanted('Hostes aranıyor'),
  vehicleSeeking('Aracımla iş arıyorum'),
  driverSeeking('Şoförüm, iş arıyorum'),
  hostessSeeking('Hostesim, iş arıyorum');

  const ListingType(this.label);
  final String label;

  /// Eleman/araç arayan ilan mı (firma ilanı)?
  bool get isWanted =>
      this == vehicleWanted || this == driverWanted || this == hostessWanted;

  /// Araç bilgisi içeren ilan mı?
  bool get hasVehicle => this == vehicleWanted || this == vehicleSeeking;

  /// Hesap türüne göre açılabilecek ilanlar.
  static List<ListingType> allowedFor(UserRole role) => switch (role) {
    UserRole.company => [vehicleWanted, driverWanted, hostessWanted],
    UserRole.driver => [vehicleSeeking, driverSeeking],
    UserRole.hostess => [hostessSeeking],
  };
}

enum VehicleType {
  minibus('Minibüs'),
  midibus('Midibüs'),
  bus('Otobüs'),
  vip('VIP'),
  car('Otomobil'),
  other('Diğer');

  const VehicleType(this.label);
  final String label;
}

enum LicenseClass {
  b('B'),
  d1('D1'),
  d('D'),
  e('E');

  const LicenseClass(this.label);
  final String label;
}

enum Experience {
  none('Deneyimsiz'),
  underOneYear('1 yıldan az'),
  oneToThree('1-3 yıl'),
  threeToFive('3-5 yıl'),
  fivePlus('5 yıl ve üzeri');

  const Experience(this.label);
  final String label;
}

enum WorkDay {
  monday('Pzt'),
  tuesday('Sal'),
  wednesday('Çar'),
  thursday('Per'),
  friday('Cum'),
  saturday('Cmt'),
  sunday('Paz');

  const WorkDay(this.label);
  final String label;

  static const weekdays = [monday, tuesday, wednesday, thursday, friday];
}

/// "Çalışma günleri" için okunur özet.
String workDaysLabel(Iterable<WorkDay> days) {
  final sorted = days.toList()..sort((a, b) => a.index.compareTo(b.index));
  if (sorted.length == 7) return 'Her gün';
  if (sorted.length == 5 && sorted.last == WorkDay.friday) {
    return 'Hafta içi';
  }
  return sorted.map((d) => d.label).join(', ');
}

enum ListingStatus { published, unpublished }

/// Yetkililerin ilan üzerindeki kararı. Yeni ilan `pending` başlar; yalnızca
/// `approved` ilan herkese açık listelerde görünür.
enum ModerationStatus {
  pending('Onay bekliyor'),
  approved('Onaylandı'),
  rejected('Onaylanmadı');

  const ModerationStatus(this.label);
  final String label;
}

/// Hesabın yönetim yetkisi. Ayrı bir hesap türü değildir: firma, şoför ya da
/// hostes hesabına bağlı ek yetkidir. `admin` yalnızca sunucuda atanır;
/// arayüzden yalnızca `moderator` verilip alınır.
enum StaffRole {
  none,
  moderator,
  admin;

  /// İlan onaylayıp reddedebilir.
  bool get canModerate => this == moderator || this == admin;

  /// Moderatör yetkisi verip alabilir.
  bool get isAdmin => this == admin;
}

/// Onay durumu, yayın durumu ve süreye göre hesaplanan durum. Onay durumu
/// önceliklidir: onaylanmamış ilan için yayın durumu ve süre hesaba katılmaz.
enum ListingState {
  active('Yayında'),
  pending('Onay bekliyor'),
  rejected('Onaylanmadı'),
  expired('Süresi doldu'),
  unpublished('Yayından kaldırıldı');

  const ListingState(this.label);
  final String label;
}

enum NotificationType {
  newListing,
  savedSearchMatch,
  expiringSoon,
  contactReceived,
  listingApproved,
  listingRejected,
  staffRoleChanged,
}

enum ReportReason {
  misleading('Yanıltıcı veya gerçek dışı ilan'),
  inappropriate('Uygunsuz içerik'),
  spam('Spam veya tekrar eden ilan'),
  fraud('Dolandırıcılık şüphesi'),
  other('Diğer');

  const ReportReason(this.label);
  final String label;
}

/// Beklenmeyen değerde (sayı, PascalCase) sessizce ilk değere düşmek yerine
/// hata verir.
T enumByName<T extends Enum>(List<T> values, Object? name) => values.firstWhere(
  (v) => v.name == name,
  orElse: () => throw FormatException('Bilinmeyen $T değeri: $name'),
);
