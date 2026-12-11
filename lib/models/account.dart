import 'company.dart';
import 'driver_profile.dart';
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

  Map<String, dynamic> toJson() => {
    'user': user.toJson(),
    'company': company?.toJson(),
    'driver': driver?.toJson(),
    'hostess': hostess?.toJson(),
  };
}
