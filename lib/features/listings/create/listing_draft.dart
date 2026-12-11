import 'package:material_ui/material_ui.dart';

import '../../../models/models.dart';

/// İlan sihirbazının düzenlenebilir durumu.
class ListingDraft {
  ListingDraft();

  factory ListingDraft.fromListing(Listing listing) {
    final draft = ListingDraft()..type = listing.type;
    final content = listing.content;
    draft.title.text = content.title;
    draft.description.text = content.description;
    draft.route.text = content.routeNote;
    draft.province = content.area.province;
    draft.districts = content.area.districts;
    draft.toProvince = content.destination?.province;
    draft.toDistricts = content.destination?.districts ?? [];
    draft.days = content.workDays.toSet();
    draft.startMinute = content.startMinute;
    draft.endMinute = content.endMinute;
    draft.salaryMin.text = content.salary?.min?.toString() ?? '';
    draft.salaryMax.text = content.salary?.max?.toString() ?? '';
    draft.allowCall = content.contact.allowCall;
    draft.allowWhatsApp = content.contact.allowWhatsApp;
    switch (content.details) {
      case VehicleWantedDetails d:
        draft.vehicleType = d.requestedType;
        draft.capacity.text = '${d.passengerCapacity}';
        draft.startDate = d.startDate;
      case DriverWantedDetails d:
        draft.licenses = {d.licenseClass};
        draft.src = d.srcRequired;
        draft.psychotechnic = d.psychotechnicRequired;
      case HostessWantedDetails d:
        draft.experience = d.requiredExperience;
      case VehicleSeekingDetails d:
        draft.vehicleType = d.vehicle.type;
        draft.capacity.text = '${d.vehicle.capacity}';
        draft.modelYear.text = '${d.vehicle.modelYear}';
        draft.experience = d.ownExperience;
      case DriverSeekingDetails d:
        draft.licenses = d.licenseClasses.toSet();
        draft.src = d.hasSrc;
        draft.psychotechnic = d.hasPsychotechnic;
        draft.experience = d.ownExperience;
      case HostessSeekingDetails d:
        draft.experience = d.ownExperience;
    }
    // Otomatik üretilmiş başlık boş bırakılır: bilgiler değişirse yenilensin.
    if ((content.destination != null ||
            listing.type != ListingType.vehicleWanted) &&
        content.title ==
            draft._defaultTitle(content.area, content.destination)) {
      draft.title.clear();
    }
    return draft;
  }

  ListingType? type;
  final title = TextEditingController();
  final description = TextEditingController();
  final route = TextEditingController();
  final capacity = TextEditingController();
  final modelYear = TextEditingController();
  final salaryMin = TextEditingController();
  final salaryMax = TextEditingController();

  String? province;
  List<String> districts = [];
  String? toProvince;
  List<String> toDistricts = [];
  Set<WorkDay> days = WorkDay.weekdays.toSet();
  int startMinute = 7 * 60;
  int endMinute = 18 * 60;
  DateTime? startDate;
  VehicleType vehicleType = VehicleType.minibus;
  Set<LicenseClass> licenses = {};
  bool src = false;
  bool psychotechnic = false;
  Experience experience = Experience.none;

  /// Açık rıza gerektirdiği için varsayılan kapalıdır.
  bool allowCall = false;
  bool allowWhatsApp = false;

  /// Yeni ilanda profil bilgilerini hazır getirir.
  void prefill(Account account) {
    province = account.user.province;
    final driver = account.driver;
    if (driver != null) {
      licenses = driver.licenseClasses.toSet();
      src = driver.hasSrc;
      psychotechnic = driver.hasPsychotechnic;
      experience = driver.experience;
      final vehicle = driver.vehicle;
      if (vehicle != null) {
        vehicleType = vehicle.type;
        capacity.text = '${vehicle.capacity}';
        modelYear.text = '${vehicle.modelYear}';
      }
    }
    final hostess = account.hostess;
    if (hostess != null) {
      province = hostess.preferredArea.province;
      districts = hostess.preferredArea.districts;
      experience = hostess.experience;
      startMinute = hostess.startMinute;
      endMinute = hostess.endMinute;
    }
  }

  /// Alanların o anki değeri; forma dokunulup dokunulmadığını anlamak için.
  String get snapshot => [
    title.text,
    description.text,
    route.text,
    capacity.text,
    modelYear.text,
    salaryMin.text,
    salaryMax.text,
    province,
    districts,
    toProvince,
    toDistricts,
    days,
    startMinute,
    endMinute,
    startDate,
    vehicleType,
    licenses,
    src,
    psychotechnic,
    experience,
    allowCall,
    allowWhatsApp,
  ].join('|');

  /// Aranan ehliyet tek seçimdir.
  LicenseClass get requiredLicense =>
      licenses.isEmpty ? LicenseClass.d1 : licenses.first;

  bool get usesWorkDays => type != ListingType.driverWanted;

  /// Form doğrulayıcılarının kapsamadığı eksik seçimin mesajı.
  String? get missingSelection {
    if (province == null) return 'İl seçin.';
    if (type == ListingType.vehicleWanted) {
      if (districts.isEmpty) return '“Nereden” için en az bir ilçe seçin.';
      if (toProvince == null || toDistricts.isEmpty) {
        return '“Nereye” için il ve ilçe seçin.';
      }
    }
    if (usesWorkDays && days.isEmpty) return 'Çalışma günlerini seçin.';
    if (type == ListingType.driverSeeking && licenses.isEmpty) {
      return 'Ehliyet sınıfınızı seçin.';
    }
    return null;
  }

  SalaryRange? get _salary {
    final range = SalaryRange(
      min: int.tryParse(salaryMin.text),
      max: int.tryParse(salaryMax.text),
    );
    return range.isEmpty ? null : range;
  }

  ListingDetails _details() => switch (type!) {
    ListingType.vehicleWanted => VehicleWantedDetails(
      requestedType: vehicleType,
      passengerCapacity: int.parse(capacity.text),
      startDate: startDate,
    ),
    ListingType.driverWanted => DriverWantedDetails(
      licenseClass: requiredLicense,
      srcRequired: src,
      psychotechnicRequired: psychotechnic,
    ),
    ListingType.hostessWanted => HostessWantedDetails(
      requiredExperience: experience,
    ),
    ListingType.vehicleSeeking => VehicleSeekingDetails(
      vehicle: Vehicle(
        type: vehicleType,
        capacity: int.parse(capacity.text),
        modelYear: int.parse(modelYear.text),
      ),
      ownExperience: experience,
    ),
    ListingType.driverSeeking => DriverSeekingDetails(
      licenseClasses: LicenseClass.values.where(licenses.contains).toList(),
      hasSrc: src,
      hasPsychotechnic: psychotechnic,
      ownExperience: experience,
    ),
    ListingType.hostessSeeking => HostessSeekingDetails(
      ownExperience: experience,
    ),
  };

  String _defaultTitle(
    ServiceArea area,
    ServiceArea? destination,
  ) => switch (type!) {
    ListingType.vehicleWanted =>
      '${vehicleType.label} aranıyor: '
          '${area.shortName} – ${destination!.shortName}',
    ListingType.driverWanted =>
      '${requiredLicense.label} ehliyetli şoför aranıyor: '
          '${area.shortName}',
    ListingType.hostessWanted => 'Servis hostesi aranıyor: ${area.shortName}',
    ListingType.vehicleSeeking =>
      'Aracımla iş arıyorum: ${capacity.text} kişilik '
          '${vehicleType.label}, ${area.shortName}',
    ListingType.driverSeeking => 'Şoförüm, iş arıyorum: ${area.shortName}',
    ListingType.hostessSeeking => 'Hostesim, iş arıyorum: ${area.shortName}',
  };

  /// Yalnızca form ve seçimler doğrulandıktan sonra çağrılır.
  ListingInput build() {
    final area = ServiceArea(province: province!, districts: districts);
    final destination = type == ListingType.vehicleWanted
        ? ServiceArea(province: toProvince!, districts: toDistricts)
        : null;
    final usesRoute =
        type == ListingType.driverWanted || type == ListingType.hostessWanted;
    return ListingInput(
      title: title.text.trim().isEmpty
          ? _defaultTitle(area, destination)
          : title.text.trim(),
      area: area,
      destination: destination,
      routeNote: usesRoute ? route.text.trim() : '',
      workDays: usesWorkDays
          ? WorkDay.values.where(days.contains).toList()
          : const [],
      startMinute: startMinute,
      endMinute: endMinute,
      salary: _salary,
      description: description.text.trim(),
      contact: ContactPreference(
        allowCall: allowCall,
        allowWhatsApp: allowWhatsApp,
      ),
      details: _details(),
    );
  }

  void dispose() {
    for (final controller in [
      title,
      description,
      route,
      capacity,
      modelYear,
      salaryMin,
      salaryMax,
    ]) {
      controller.dispose();
    }
  }
}
