import 'enums.dart';

/// Temel kullanıcı bilgisi. [phone] özel veridir; ilanlarda yer almaz.
class User {
  const User({
    required this.id,
    required this.role,
    required this.fullName,
    required this.phone,
    required this.province,
    required this.district,
    required this.createdAt,
    this.photoUrl,
    this.staffRole = StaffRole.none,
  });

  factory User.fromJson(Map<String, dynamic> json) => User(
    id: json['id'] as String,
    role: enumByName(UserRole.values, json['role']),
    fullName: json['fullName'] as String,
    phone: json['phone'] as String,
    province: json['province'] as String,
    district: json['district'] as String,
    photoUrl: json['photoUrl'] as String?,
    createdAt: DateTime.parse(json['createdAt'] as String),
    // Eski kayıtlarda alan yoktur: yetkisiz hesap.
    staffRole: json['staffRole'] == null
        ? StaffRole.none
        : enumByName(StaffRole.values, json['staffRole']),
  );

  final String id;
  final UserRole role;
  final String fullName;
  final String phone;
  final String province;
  final String district;
  final String? photoUrl;
  final DateTime createdAt;

  /// Yönetim yetkisi. Sunucuda atanır; istemciden gelen değer dikkate alınmaz.
  final StaffRole staffRole;

  User withStaffRole(StaffRole value) => User(
    id: id,
    role: role,
    fullName: fullName,
    phone: phone,
    province: province,
    district: district,
    createdAt: createdAt,
    photoUrl: photoUrl,
    staffRole: value,
  );

  /// Aynı kullanıcı, başka bir telefon gösterimiyle (ör. maskeli).
  User withPhone(String value) => User(
    id: id,
    role: role,
    fullName: fullName,
    phone: value,
    province: province,
    district: district,
    createdAt: createdAt,
    photoUrl: photoUrl,
    staffRole: staffRole,
  );

  Map<String, dynamic> toJson() => {
    'id': id,
    'role': role.name,
    'fullName': fullName,
    'phone': phone,
    'province': province,
    'district': district,
    'photoUrl': photoUrl,
    'createdAt': createdAt.toIso8601String(),
    'staffRole': staffRole.name,
  };

  /// Herkese açık gösterim: "Ahmet K."
  String get publicName {
    final parts = fullName.trim().split(RegExp(r'\s+'));
    if (parts.length < 2) return parts.first;
    return '${parts.sublist(0, parts.length - 1).join(' ')} '
        '${parts.last.substring(0, 1)}.';
  }
}
