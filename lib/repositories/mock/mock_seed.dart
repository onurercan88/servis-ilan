import '../../core/config/app_config.dart';
import '../../models/models.dart';
import 'mock_database.dart';

/// Örnek veriler. Tüm kişi, firma ve telefonlar uydurmadır. Tarihler ilk
/// açılışa göre üretildiği için ilanlar eskimiş görünmez.
///
/// Demo hesaplar:
/// - Firma:  500 000 00 01
/// - Şoför:  500 000 00 02
/// - Hostes: 500 000 00 03
/// - Yönetici (admin): 500 000 00 00
/// - Moderatör (hostes): 500 000 00 04
///
/// Doğrulama kodu hepsinde 123456.
void seedDatabase(MockDatabase db) {
  final now = db.clock();
  DateTime ago(int days, [int hours = 2]) =>
      now.subtract(Duration(days: days, hours: hours));
  int at(int hour, [int minute = 0]) => hour * 60 + minute;

  void company(
    String id,
    String phone,
    String name,
    String contact,
    String province,
    String district,
  ) {
    db.accounts[id] = Account(
      user: User(
        id: id,
        role: UserRole.company,
        fullName: contact,
        phone: phone,
        province: province,
        district: district,
        createdAt: ago(90),
      ),
      company: Company(
        id: 'c-$id',
        name: name,
        contactName: contact,
        province: province,
        district: district,
      ),
    );
  }

  void driver(
    String id,
    String phone,
    String name,
    String province,
    String district, {
    Vehicle? vehicle,
    List<LicenseClass> licenses = const [LicenseClass.d1],
    Experience experience = Experience.threeToFive,
  }) {
    db.accounts[id] = Account(
      user: User(
        id: id,
        role: UserRole.driver,
        fullName: name,
        phone: phone,
        province: province,
        district: district,
        createdAt: ago(60),
      ),
      driver: DriverProfile(
        vehicle: vehicle,
        licenseClasses: licenses,
        experience: experience,
        hasSrc: true,
        hasPsychotechnic: true,
      ),
    );
  }

  void hostess(
    String id,
    String phone,
    String name,
    String province,
    String district,
    Experience experience,
  ) {
    db.accounts[id] = Account(
      user: User(
        id: id,
        role: UserRole.hostess,
        fullName: name,
        phone: phone,
        province: province,
        district: district,
        createdAt: ago(45),
      ),
      hostess: HostessProfile(
        preferredArea: ServiceArea(province: province, districts: [district]),
        experience: experience,
        startMinute: at(6, 30),
        endMinute: at(17, 30),
      ),
    );
  }

  company(
    'u-company',
    '5000000001',
    'Yıldız Turizm Taşımacılık',
    'Mehmet Yıldız',
    'İstanbul',
    'Ümraniye',
  );
  company(
    'u-bogaz',
    '5000000011',
    'Boğaz Servis',
    'Selin Acar',
    'İstanbul',
    'Şişli',
  );
  company(
    'u-ege',
    '5000000012',
    'Ege Personel Taşımacılığı',
    'Burak Öz',
    'İzmir',
    'Bornova',
  );
  company(
    'u-baskent',
    '5000000013',
    'Başkent Ulaşım',
    'Derya Kurt',
    'Ankara',
    'Yenimahalle',
  );

  const myVehicle = Vehicle(
    type: VehicleType.minibus,
    capacity: 16,
    modelYear: 2020,
  );
  driver(
    'u-driver',
    '5000000002',
    'Ahmet Kaya',
    'İstanbul',
    'Pendik',
    vehicle: myVehicle,
    experience: Experience.fivePlus,
  );
  driver(
    'u-murat',
    '5000000021',
    'Murat Şahin',
    'İstanbul',
    'Esenyurt',
    vehicle: const Vehicle(
      type: VehicleType.midibus,
      capacity: 27,
      modelYear: 2023,
    ),
    licenses: const [LicenseClass.d],
  );
  driver(
    'u-hasan',
    '5000000022',
    'Hasan Çelik',
    'İstanbul',
    'Bağcılar',
    experience: Experience.oneToThree,
  );
  driver(
    'u-ibrahim',
    '5000000023',
    'İbrahim Aydın',
    'Kocaeli',
    'Gebze',
    vehicle: const Vehicle(
      type: VehicleType.bus,
      capacity: 46,
      modelYear: 2018,
    ),
    licenses: const [LicenseClass.d],
    experience: Experience.fivePlus,
  );

  hostess(
    'u-hostess',
    '5000000003',
    'Elif Demir',
    'İstanbul',
    'Kadıköy',
    Experience.oneToThree,
  );
  hostess(
    'u-ayse',
    '5000000031',
    'Ayşe Arslan',
    'Ankara',
    'Çankaya',
    Experience.threeToFive,
  );

  var counter = 0;
  void listing(
    String ownerId, {
    required String title,
    required ServiceArea area,
    required ListingDetails details,
    required int start,
    required int end,
    required int daysAgo,
    ServiceArea? destination,
    String route = '',
    List<WorkDay> days = WorkDay.weekdays,
    SalaryRange? salary,
    String description = '',
    bool featured = false,
    bool allowWhatsApp = true,
    ListingStatus status = ListingStatus.published,
  }) {
    final owner = db.accounts[ownerId]!;
    final published = ago(daysAgo, 1 + counter % 5);
    final id = 'l-${++counter}';
    db.listings[id] = Listing(
      id: id,
      ownerId: ownerId,
      ownerName: owner.company?.name ?? owner.user.publicName,
      companyId: owner.company?.id,
      createdAt: published,
      publishedAt: published,
      expiresAt: published.add(AppConfig.listingLifetime),
      status: status,
      isFeatured: featured,
      content: ListingInput(
        title: title,
        area: area,
        destination: destination,
        routeNote: route,
        workDays: days,
        startMinute: start,
        endMinute: end,
        salary: salary,
        description: description,
        contact: ContactPreference(
          allowCall: true,
          allowWhatsApp: allowWhatsApp,
        ),
        details: details,
      ),
    );
  }

  ServiceArea istanbul(List<String> districts) =>
      ServiceArea(province: 'İstanbul', districts: districts);

  // Araç aranıyor
  listing(
    'u-company',
    title: 'Ataşehir – Maslak personel servisi için minibüs aranıyor',
    area: istanbul(['Ataşehir']),
    destination: istanbul(['Sarıyer']),
    start: at(6),
    end: at(19),
    daysAgo: 0,
    featured: true,
    salary: const SalaryRange(min: 55000, max: 65000),
    description:
        'Sabah toplama, akşam dağıtım. Aracın 2018 model ve üzeri olması '
        'gerekmektedir.',
    details: VehicleWantedDetails(
      requestedType: VehicleType.minibus,
      passengerCapacity: 16,
      startDate: now.add(const Duration(days: 10)),
    ),
  );
  listing(
    'u-bogaz',
    title: 'Beylikdüzü öğrenci servisi için midibüs aranıyor',
    area: istanbul(['Beylikdüzü', 'Avcılar']),
    destination: istanbul(['Bakırköy']),
    start: at(7),
    end: at(17, 30),
    daysAgo: 1,
    salary: const SalaryRange(min: 70000),
    details: const VehicleWantedDetails(
      requestedType: VehicleType.midibus,
      passengerCapacity: 27,
    ),
  );
  listing(
    'u-ege',
    title: 'Bornova – Kemalpaşa OSB vardiya servisi',
    area: const ServiceArea(province: 'İzmir', districts: ['Bornova']),
    destination: const ServiceArea(province: 'İzmir', districts: ['Kemalpaşa']),
    start: at(15),
    end: at(0, 30),
    daysAgo: 2,
    days: const [...WorkDay.weekdays, WorkDay.saturday],
    featured: true,
    details: const VehicleWantedDetails(
      requestedType: VehicleType.bus,
      passengerCapacity: 46,
    ),
  );
  listing(
    'u-baskent',
    title: 'Çankaya yönetici transferi için VIP araç',
    area: const ServiceArea(province: 'Ankara', districts: ['Çankaya']),
    destination: const ServiceArea(province: 'Ankara', districts: ['Akyurt']),
    start: at(8),
    end: at(18),
    daysAgo: 5,
    salary: const SalaryRange(min: 60000, max: 75000),
    details: const VehicleWantedDetails(
      requestedType: VehicleType.vip,
      passengerCapacity: 8,
    ),
  );

  // Şoför aranıyor
  listing(
    'u-company',
    title: 'D1 ehliyetli servis şoförü aranıyor',
    area: istanbul(['Ümraniye', 'Ataşehir']),
    route: 'Ümraniye – Ayazağa',
    start: at(6, 30),
    end: at(18),
    daysAgo: 12,
    salary: const SalaryRange(min: 38000, max: 42000),
    description: 'Sigortalı, yemek dahil. Hafta içi çalışma.',
    details: const DriverWantedDetails(
      licenseClass: LicenseClass.d1,
      srcRequired: true,
      psychotechnicRequired: true,
    ),
  );
  listing(
    'u-bogaz',
    title: 'Okul servisi için D sınıfı şoför',
    area: istanbul(['Şişli', 'Kağıthane']),
    route: 'Kağıthane – Mecidiyeköy',
    start: at(7),
    end: at(16),
    daysAgo: 3,
    salary: const SalaryRange(min: 40000),
    details: const DriverWantedDetails(
      licenseClass: LicenseClass.d,
      srcRequired: true,
      psychotechnicRequired: true,
    ),
  );
  listing(
    'u-baskent',
    title: 'Sincan vardiya servisine gece şoförü',
    area: const ServiceArea(province: 'Ankara', districts: ['Sincan']),
    route: 'Sincan – Ostim',
    start: at(22),
    end: at(7),
    daysAgo: 1,
    details: const DriverWantedDetails(
      licenseClass: LicenseClass.d1,
      srcRequired: true,
      psychotechnicRequired: false,
    ),
  );

  // Hostes aranıyor
  listing(
    'u-company',
    title: 'Anaokulu servisi için hostes aranıyor',
    area: istanbul(['Kadıköy']),
    route: 'Göztepe – Fenerbahçe',
    start: at(7),
    end: at(16, 30),
    daysAgo: 20,
    salary: const SalaryRange(max: 22000),
    details: const HostessWantedDetails(
      requiredExperience: Experience.underOneYear,
    ),
  );
  listing(
    'u-bogaz',
    title: 'Okul servisi rehber personeli (hostes)',
    area: istanbul(['Beşiktaş', 'Sarıyer']),
    route: 'Etiler – İstinye',
    start: at(7),
    end: at(17),
    daysAgo: 0,
    featured: true,
    salary: const SalaryRange(min: 23000, max: 26000),
    description: 'Çocuklarla iletişimi güçlü ekip arkadaşı arıyoruz.',
    details: const HostessWantedDetails(requiredExperience: Experience.none),
  );

  // Aracımla iş arıyorum
  listing(
    'u-driver',
    title: 'Pendik çıkışlı 16 kişilik aracımla iş arıyorum',
    area: istanbul(['Pendik', 'Kartal', 'Tuzla']),
    start: at(8, 30),
    end: at(18, 30),
    daysAgo: 1,
    description: 'Boş saatlerim 08:30 sonrası. Araç bakımlı ve klimalı.',
    details: const VehicleSeekingDetails(
      vehicle: myVehicle,
      ownExperience: Experience.fivePlus,
    ),
  );
  listing(
    'u-murat',
    title: '2023 model midibüs ile personel servisi yapılır',
    area: istanbul(['Esenyurt', 'Büyükçekmece']),
    start: at(6),
    end: at(23),
    daysAgo: 4,
    featured: true,
    salary: const SalaryRange(min: 75000),
    details: const VehicleSeekingDetails(
      vehicle: Vehicle(
        type: VehicleType.midibus,
        capacity: 27,
        modelYear: 2023,
      ),
      ownExperience: Experience.threeToFive,
    ),
  );
  listing(
    'u-ibrahim',
    title: '46 kişilik otobüsümle Gebze bölgesinde iş arıyorum',
    area: const ServiceArea(
      province: 'Kocaeli',
      districts: ['Gebze', 'Darıca', 'Çayırova'],
    ),
    start: at(9),
    end: at(16),
    daysAgo: 6,
    details: const VehicleSeekingDetails(
      vehicle: Vehicle(type: VehicleType.bus, capacity: 46, modelYear: 2018),
      ownExperience: Experience.fivePlus,
    ),
  );

  // Şoförüm, iş arıyorum
  listing(
    'u-hasan',
    title: 'D1 ehliyetli şoförüm, tam gün çalışabilirim',
    area: istanbul(['Bağcılar', 'Bahçelievler']),
    start: at(6),
    end: at(19),
    daysAgo: 2,
    salary: const SalaryRange(min: 40000),
    details: const DriverSeekingDetails(
      licenseClasses: [LicenseClass.b, LicenseClass.d1],
      hasSrc: true,
      hasPsychotechnic: true,
      ownExperience: Experience.oneToThree,
    ),
  );
  listing(
    'u-driver',
    title: 'Hafta sonu transfer işlerinde şoförlük',
    area: istanbul(['Pendik']),
    start: at(9),
    end: at(20),
    daysAgo: 18,
    days: const [WorkDay.saturday, WorkDay.sunday],
    details: const DriverSeekingDetails(
      licenseClasses: [LicenseClass.d1],
      hasSrc: true,
      hasPsychotechnic: true,
      ownExperience: Experience.fivePlus,
    ),
  );

  // Hostesim, iş arıyorum
  listing(
    'u-hostess',
    title: 'Anadolu yakasında okul servisi hostesliği',
    area: istanbul(['Kadıköy', 'Ataşehir', 'Üsküdar']),
    start: at(6, 30),
    end: at(17, 30),
    daysAgo: 3,
    salary: const SalaryRange(min: 22000),
    details: const HostessSeekingDetails(ownExperience: Experience.oneToThree),
  );
  listing(
    'u-ayse',
    title: 'Deneyimli servis hostesiyim',
    area: const ServiceArea(
      province: 'Ankara',
      districts: ['Çankaya', 'Yenimahalle'],
    ),
    start: at(7),
    end: at(16),
    daysAgo: 7,
    allowWhatsApp: false,
    details: const HostessSeekingDetails(ownExperience: Experience.threeToFive),
  );

  for (final userId in ['u-company', 'u-driver', 'u-hostess']) {
    seedNotifications(db, userId);
  }
  db.favorites['u-driver'] = {'l-1'};

  seedModerationDemo(db);
}

/// Yönetici demo hesabının kimliği; yoksa eski kayıtlara demo veri eklenir.
const demoAdminId = 'u-admin';

/// İlan onayı demosu: yönetici ve moderatör hesapları, onay bekleyen üç ilan ve
/// sahibine red sebebiyle bildirilmiş bir ilan. Eksik olanı ekler; olanı
/// değiştirmez, bu yüzden onay özelliğinden önce kaydedilmiş veriye de
/// uygulanabilir.
///
/// Bekleyen ilanlar Firma demo (…01), Murat Şahin ve Ayşe Arslan hesaplarındadır;
/// reddedilen ilan ve bildirimi Şoför demo (…02) hesabındadır. Hostes demo
/// (…03) ilanları değişmez.
void seedModerationDemo(MockDatabase db) {
  final now = db.clock();
  Duration ago({int days = 0, int hours = 0}) =>
      Duration(days: days, hours: hours);
  int at(int hour, [int minute = 0]) => hour * 60 + minute;

  // Yönetici: firma türünde, kendi profiliyle.
  if (db.accountByPhone('5000000000') == null) {
    db.accounts[demoAdminId] = Account(
      user: User(
        id: demoAdminId,
        role: UserRole.company,
        fullName: 'Yönetici',
        phone: '5000000000',
        province: 'İstanbul',
        district: 'Şişli',
        createdAt: now.subtract(ago(days: 120)),
        staffRole: StaffRole.admin,
      ),
      company: const Company(
        id: 'c-$demoAdminId',
        name: 'Servisciler Burada Yönetimi',
        contactName: 'Yönetici',
        province: 'İstanbul',
        district: 'Şişli',
      ),
    );
  }

  // Moderatör: hostes hesabı.
  const moderatorId = 'u-moderator';
  if (db.accountByPhone('5000000004') == null) {
    db.accounts[moderatorId] = Account(
      user: User(
        id: moderatorId,
        role: UserRole.hostess,
        fullName: 'Zeynep Aksoy',
        phone: '5000000004',
        province: 'İstanbul',
        district: 'Üsküdar',
        createdAt: now.subtract(ago(days: 75)),
        staffRole: StaffRole.moderator,
      ),
      hostess: HostessProfile(
        preferredArea: const ServiceArea(
          province: 'İstanbul',
          districts: ['Üsküdar'],
        ),
        experience: Experience.threeToFive,
        startMinute: at(6, 30),
        endMinute: at(17, 30),
      ),
    );
    (db.notifications[moderatorId] ??= []).add(
      AppNotification(
        id: 'n-$moderatorId-role',
        type: NotificationType.staffRoleChanged,
        title: 'Moderatör yetkisi verildi',
        body:
            'Artık bekleyen ilanları onaylayabilir ya da reddedebilirsiniz. '
            'Hesabım ekranında Yönetim bölümü açıldı.',
        createdAt: now.subtract(ago(days: 10)),
      ),
    );
  }

  void listing(
    String id,
    String ownerId, {
    required String title,
    required ServiceArea area,
    required ListingDetails details,
    required int start,
    required int end,
    required Duration submittedAgo,
    ServiceArea? destination,
    SalaryRange? salary,
    String description = '',
    String? rejectionReason,
  }) {
    final owner = db.accounts[ownerId];
    if (owner == null || db.listings.containsKey(id)) return;
    final submitted = now.subtract(submittedAgo);
    final rejected = rejectionReason != null;
    db.listings[id] = Listing(
      id: id,
      ownerId: ownerId,
      ownerName: owner.company?.name ?? owner.user.publicName,
      companyId: owner.company?.id,
      createdAt: submitted,
      // Onay beklerken süre işlemez; tarihler onayda yeniden yazılır.
      publishedAt: submitted,
      expiresAt: submitted.add(AppConfig.listingLifetime),
      moderation: rejected
          ? ModerationStatus.rejected
          : ModerationStatus.pending,
      rejectionReason: rejectionReason,
      submittedAt: submitted,
      reviewedAt: rejected ? now.subtract(ago(days: 1)) : null,
      reviewedByName: rejected ? 'Zeynep A.' : null,
      content: ListingInput(
        title: title,
        area: area,
        destination: destination,
        workDays: WorkDay.weekdays,
        startMinute: start,
        endMinute: end,
        salary: salary,
        description: description,
        contact: const ContactPreference(allowCall: true, allowWhatsApp: true),
        details: details,
      ),
    );
  }

  // Onay bekleyenler (en eskisi ilk sırada).
  listing(
    'l-17',
    'u-company',
    title: 'Kadıköy – Kozyatağı personel servisi için minibüs aranıyor',
    area: const ServiceArea(province: 'İstanbul', districts: ['Kadıköy']),
    destination: const ServiceArea(
      province: 'İstanbul',
      districts: ['Ataşehir'],
    ),
    start: at(7),
    end: at(18),
    submittedAgo: ago(days: 1, hours: 3),
    salary: const SalaryRange(min: 50000, max: 60000),
    description: 'Sabah toplama, akşam dağıtım. Klimalı araç tercih edilir.',
    details: const VehicleWantedDetails(
      requestedType: VehicleType.minibus,
      passengerCapacity: 16,
    ),
  );
  listing(
    'l-18',
    'u-ayse',
    title: 'Çankaya bölgesinde okul servisi hostesliği yaparım',
    area: const ServiceArea(province: 'Ankara', districts: ['Çankaya']),
    start: at(6, 30),
    end: at(16, 30),
    submittedAgo: ago(hours: 5),
    details: const HostessSeekingDetails(ownExperience: Experience.threeToFive),
  );
  listing(
    'l-19',
    'u-murat',
    title: '27 kişilik midibüsle öğrenci servisi yapılır',
    area: const ServiceArea(
      province: 'İstanbul',
      districts: ['Esenyurt', 'Avcılar'],
    ),
    start: at(6, 30),
    end: at(17),
    submittedAgo: ago(hours: 1),
    details: const VehicleSeekingDetails(
      vehicle: Vehicle(
        type: VehicleType.midibus,
        capacity: 27,
        modelYear: 2023,
      ),
      ownExperience: Experience.threeToFive,
    ),
  );

  // Reddedilmiş: sahibine sebebiyle bildirilmiş.
  const rejectedId = 'l-20';
  const reason =
      'İlandaki ücret beklentisi gerçekçi görünmüyor. Lütfen ücreti '
      'düzeltip ilanı yeniden gönderin.';
  listing(
    rejectedId,
    'u-driver',
    title: '16 kişilik aracımla fabrika servisi yapılır',
    area: const ServiceArea(province: 'İstanbul', districts: ['Tuzla']),
    start: at(7),
    end: at(19),
    submittedAgo: ago(days: 2),
    salary: const SalaryRange(min: 250000),
    rejectionReason: reason,
    details: const VehicleSeekingDetails(
      vehicle: Vehicle(
        type: VehicleType.minibus,
        capacity: 16,
        modelYear: 2020,
      ),
      ownExperience: Experience.fivePlus,
    ),
  );
  final rejected = db.listings[rejectedId];
  const notificationId = 'n-$rejectedId-rejected';
  final alreadyNotified =
      db.notifications['u-driver']?.any((n) => n.id == notificationId) ?? false;
  if (rejected != null && !alreadyNotified) {
    (db.notifications['u-driver'] ??= []).insert(
      0,
      AppNotification(
        id: notificationId,
        type: NotificationType.listingRejected,
        title: 'İlanınız onaylanmadı',
        body: '“${rejected.title}” ilanınız onaylanmadı. Sebep: $reason',
        listingId: rejectedId,
        createdAt: now.subtract(ago(days: 1)),
      ),
    );
  }
}

/// Prototipteki örnek bildirimler.
void seedNotifications(MockDatabase db, String userId) {
  final account = db.accounts[userId]!;
  final now = db.clock();
  final sample = db.listings.values
      .where(
        (l) =>
            l.ownerId != userId &&
            l.stateAt(now) == ListingState.active &&
            l.type.isWanted == (account.user.role != UserRole.company),
      )
      .toList();
  if (sample.isEmpty) return;

  db.notifications[userId] = [
    AppNotification(
      id: 'n-$userId-new',
      type: NotificationType.newListing,
      title: 'Yeni ilan yayınlandı',
      body: sample.first.title,
      listingId: sample.first.id,
      createdAt: now.subtract(const Duration(hours: 3)),
    ),
    AppNotification(
      id: 'n-$userId-match',
      type: NotificationType.savedSearchMatch,
      title: 'Aramanıza uygun ilan',
      body: sample.last.title,
      listingId: sample.last.id,
      createdAt: now.subtract(const Duration(days: 1)),
    ),
  ];
}
