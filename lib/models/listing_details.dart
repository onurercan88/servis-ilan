import 'enums.dart';
import 'vehicle.dart';

/// İlan türüne özgü alanlar. `sealed` olduğu için yeni bir tür eklendiğinde
/// derleyici eksik kalan her `switch`'i gösterir.
sealed class ListingDetails {
  const ListingDetails();

  ListingType get type;

  Map<String, dynamic> toJson();

  /// İlanla ilişkili deneyim (istenen veya sahip olunan); yoksa null.
  Experience? get experience => null;

  VehicleType? get vehicleType => null;

  int? get capacity => null;

  static ListingDetails fromJson(Map<String, dynamic> json) {
    final type = enumByName(ListingType.values, json['type']);
    Experience experienceOf() =>
        enumByName(Experience.values, json['experience']);
    List<LicenseClass> licenses() => [
      for (final name in json['licenseClasses'] as List)
        enumByName(LicenseClass.values, name),
    ];
    DateTime? date(String key) => json[key] == null
        ? null
        : DateTime.parse(json[key] as String).toLocal();

    return switch (type) {
      ListingType.vehicleWanted => VehicleWantedDetails(
        requestedType: enumByName(VehicleType.values, json['vehicleType']),
        passengerCapacity: (json['passengerCapacity'] as num).toInt(),
        startDate: date('startDate'),
      ),
      ListingType.driverWanted => DriverWantedDetails(
        licenseClass: enumByName(LicenseClass.values, json['licenseClass']),
        srcRequired: json['srcRequired'] as bool,
        psychotechnicRequired: json['psychotechnicRequired'] as bool,
      ),
      ListingType.hostessWanted => HostessWantedDetails(
        requiredExperience: experienceOf(),
      ),
      ListingType.vehicleSeeking => VehicleSeekingDetails(
        vehicle: Vehicle.fromJson(json['vehicle'] as Map<String, dynamic>),
        ownExperience: experienceOf(),
      ),
      ListingType.driverSeeking => DriverSeekingDetails(
        licenseClasses: licenses(),
        hasSrc: json['hasSrc'] as bool,
        hasPsychotechnic: json['hasPsychotechnic'] as bool,
        ownExperience: experienceOf(),
      ),
      ListingType.hostessSeeking => HostessSeekingDetails(
        ownExperience: experienceOf(),
      ),
    };
  }
}

class VehicleWantedDetails extends ListingDetails {
  const VehicleWantedDetails({
    required this.requestedType,
    required this.passengerCapacity,
    this.startDate,
  });

  final VehicleType requestedType;
  final int passengerCapacity;
  final DateTime? startDate;

  @override
  ListingType get type => ListingType.vehicleWanted;
  @override
  VehicleType get vehicleType => requestedType;
  @override
  int get capacity => passengerCapacity;

  @override
  Map<String, dynamic> toJson() => {
    'type': type.name,
    'vehicleType': requestedType.name,
    'passengerCapacity': passengerCapacity,
    // Yalnızca tarih (yyyy-MM-dd): saat ve saat dilimi taşımaz.
    'startDate': startDate?.toIso8601String().substring(0, 10),
  };
}

class DriverWantedDetails extends ListingDetails {
  const DriverWantedDetails({
    required this.licenseClass,
    required this.srcRequired,
    required this.psychotechnicRequired,
  });

  final LicenseClass licenseClass;
  final bool srcRequired;
  final bool psychotechnicRequired;

  @override
  ListingType get type => ListingType.driverWanted;

  @override
  Map<String, dynamic> toJson() => {
    'type': type.name,
    'licenseClass': licenseClass.name,
    'srcRequired': srcRequired,
    'psychotechnicRequired': psychotechnicRequired,
  };
}

class HostessWantedDetails extends ListingDetails {
  const HostessWantedDetails({required this.requiredExperience});

  /// [Experience.none] "şart yok" anlamına gelir.
  final Experience requiredExperience;

  @override
  ListingType get type => ListingType.hostessWanted;
  @override
  Experience get experience => requiredExperience;

  @override
  Map<String, dynamic> toJson() => {
    'type': type.name,
    'experience': requiredExperience.name,
  };
}

class VehicleSeekingDetails extends ListingDetails {
  const VehicleSeekingDetails({
    required this.vehicle,
    required this.ownExperience,
  });

  final Vehicle vehicle;
  final Experience ownExperience;

  @override
  ListingType get type => ListingType.vehicleSeeking;
  @override
  Experience get experience => ownExperience;
  @override
  VehicleType get vehicleType => vehicle.type;
  @override
  int get capacity => vehicle.capacity;

  @override
  Map<String, dynamic> toJson() => {
    'type': type.name,
    'vehicle': vehicle.toJson(),
    'experience': ownExperience.name,
  };
}

class DriverSeekingDetails extends ListingDetails {
  const DriverSeekingDetails({
    required this.licenseClasses,
    required this.hasSrc,
    required this.hasPsychotechnic,
    required this.ownExperience,
  });

  final List<LicenseClass> licenseClasses;
  final bool hasSrc;
  final bool hasPsychotechnic;
  final Experience ownExperience;

  @override
  ListingType get type => ListingType.driverSeeking;
  @override
  Experience get experience => ownExperience;

  @override
  Map<String, dynamic> toJson() => {
    'type': type.name,
    'licenseClasses': [for (final c in licenseClasses) c.name],
    'hasSrc': hasSrc,
    'hasPsychotechnic': hasPsychotechnic,
    'experience': ownExperience.name,
  };
}

class HostessSeekingDetails extends ListingDetails {
  const HostessSeekingDetails({required this.ownExperience});

  final Experience ownExperience;

  @override
  ListingType get type => ListingType.hostessSeeking;
  @override
  Experience get experience => ownExperience;

  @override
  Map<String, dynamic> toJson() => {
    'type': type.name,
    'experience': ownExperience.name,
  };
}
