import 'enums.dart';
import 'vehicle.dart';

/// Araç sahibi ve/veya şoför bilgileri. Aynı hesapta ikisi birlikte olabilir.
class DriverProfile {
  const DriverProfile({
    required this.licenseClasses,
    required this.experience,
    this.vehicle,
    this.hasSrc = false,
    this.hasPsychotechnic = false,
  });

  factory DriverProfile.fromJson(Map<String, dynamic> json) => DriverProfile(
    vehicle: json['vehicle'] == null
        ? null
        : Vehicle.fromJson(json['vehicle'] as Map<String, dynamic>),
    licenseClasses: [
      for (final name in json['licenseClasses'] as List)
        enumByName(LicenseClass.values, name),
    ],
    hasSrc: json['hasSrc'] as bool? ?? false,
    hasPsychotechnic: json['hasPsychotechnic'] as bool? ?? false,
    experience: enumByName(Experience.values, json['experience']),
  );

  /// Kendi aracı yoksa null.
  final Vehicle? vehicle;
  final List<LicenseClass> licenseClasses;
  final bool hasSrc;
  final bool hasPsychotechnic;
  final Experience experience;

  bool get hasVehicle => vehicle != null;

  Map<String, dynamic> toJson() => {
    'vehicle': vehicle?.toJson(),
    'licenseClasses': [for (final c in licenseClasses) c.name],
    'hasSrc': hasSrc,
    'hasPsychotechnic': hasPsychotechnic,
    'experience': experience.name,
  };
}
