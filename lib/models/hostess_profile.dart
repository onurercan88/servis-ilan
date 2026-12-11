import '../core/utils/formatters.dart';
import 'enums.dart';
import 'service_area.dart';

class HostessProfile {
  const HostessProfile({
    required this.preferredArea,
    required this.experience,
    required this.startMinute,
    required this.endMinute,
  });

  factory HostessProfile.fromJson(Map<String, dynamic> json) => HostessProfile(
    preferredArea: ServiceArea.fromJson(
      json['preferredArea'] as Map<String, dynamic>,
    ),
    experience: enumByName(Experience.values, json['experience']),
    startMinute: parseMinutes(json['startTime'] as String),
    endMinute: parseMinutes(json['endTime'] as String),
  );

  /// Çalışmak istediği bölgeler.
  final ServiceArea preferredArea;
  final Experience experience;
  final int startMinute;
  final int endMinute;

  Map<String, dynamic> toJson() => {
    'preferredArea': preferredArea.toJson(),
    'experience': experience.name,
    'startTime': formatMinutes(startMinute),
    'endTime': formatMinutes(endMinute),
  };
}
