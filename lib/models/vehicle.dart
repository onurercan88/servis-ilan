import 'enums.dart';

class Vehicle {
  const Vehicle({
    required this.type,
    required this.capacity,
    required this.modelYear,
  });

  factory Vehicle.fromJson(Map<String, dynamic> json) => Vehicle(
    type: enumByName(VehicleType.values, json['type']),
    capacity: json['capacity'] as int,
    modelYear: json['modelYear'] as int,
  );

  final VehicleType type;
  final int capacity;
  final int modelYear;

  Map<String, dynamic> toJson() => {
    'type': type.name,
    'capacity': capacity,
    'modelYear': modelYear,
  };

  String get label => '${type.label} · $capacity kişilik · $modelYear model';
}
