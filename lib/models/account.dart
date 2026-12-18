import 'company.dart';
import 'driver_profile.dart';
import 'enums.dart';
import 'hostess_profile.dart';
import 'user.dart';

/// Oturum açmış hesabın tamamı: kullanıcı + türüne ait profil.
class Account {
  const Account({required this.user, this.company, this.driver, this.hostess});

  factory Account.fromJson(Map<String, dynamic> json) => Account(
    user: User.fromJson(json['user'] as Map<String, dynamic>),
    company: json['company'] == null
        ? null
        : Company.fromJson(json['company'] as Map<String, dynamic>),
    driver: json['driver'] == null
        ? null
        : DriverProfile.fromJson(json['driver'] as Map<String, dynamic>),
    hostess: json['hostess'] == null
        ? null
        : HostessProfile.fromJson(json['hostess'] as Map<String, dynamic>),
  );

  final User user;
  final Company? company;
  final DriverProfile? driver;
  final HostessProfile? hostess;

  /// Üstte gösterilen ad: firmalarda firma adı.
  String get displayName => company?.name ?? user.fullName;

  String? get imageUrl => company?.logoUrl ?? user.photoUrl;

  StaffRole get staffRole => user.staffRole;

  /// Moderatör ya da yönetici.
  bool get isStaff => staffRole.canModerate;

  /// Bekleyen ilanları onaylayıp reddedebilir.
  bool get canModerate => staffRole.canModerate;

  /// Moderatör atayabilir.
  bool get isAdmin => staffRole.isAdmin;

  Account withStaffRole(StaffRole role) => Account(
    user: user.withStaffRole(role),
    company: company,
    driver: driver,
    hostess: hostess,
  );

  Account withPhone(String phone) => Account(
    user: user.withPhone(phone),
    company: company,
    driver: driver,
    hostess: hostess,
  );

  Map<String, dynamic> toJson() => {
    'user': user.toJson(),
    'company': company?.toJson(),
    'driver': driver?.toJson(),
    'hostess': hostess?.toJson(),
  };
}
