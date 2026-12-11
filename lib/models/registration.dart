import 'driver_profile.dart';
import 'enums.dart';
import 'hostess_profile.dart';

/// Üyelik formundan gelen veri. Hesap türüne göre ilgili profil dolu olur.
class RegistrationRequest {
  const RegistrationRequest({
    required this.role,
    required this.fullName,
    required this.phone,
    required this.province,
    required this.district,
    this.companyName,
    this.imageUrl,
    this.driver,
    this.hostess,
  });

  final UserRole role;

  /// Firmalarda yetkili adı soyadı.
  final String fullName;
  final String phone;
  final String province;
  final String district;
  final String? companyName;

  /// Firma logosu veya profil fotoğrafı (opsiyonel).
  final String? imageUrl;
  final DriverProfile? driver;
  final HostessProfile? hostess;

  Map<String, dynamic> toJson() => {
    'role': role.name,
    'fullName': fullName,
    'phone': phone,
    'province': province,
    'district': district,
    'companyName': companyName,
    'imageUrl': imageUrl,
    'driver': driver?.toJson(),
    'hostess': hostess?.toJson(),
  };
}
