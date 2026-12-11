/// Firma profili. Herkese açık alanlardan oluşur (telefon içermez).
class Company {
  const Company({
    required this.id,
    required this.name,
    required this.province,
    required this.district,
    this.contactName = '',
    this.logoUrl,
  });

  factory Company.fromJson(Map<String, dynamic> json) => Company(
    id: json['id'] as String,
    name: json['name'] as String,
    contactName: json['contactName'] as String? ?? '',
    province: json['province'] as String,
    district: json['district'] as String,
    logoUrl: json['logoUrl'] as String?,
  );

  final String id;
  final String name;

  /// Yetkili adı soyadı. Yalnızca firma sahibinin kendi profilinde gösterilir.
  final String contactName;
  final String province;
  final String district;
  final String? logoUrl;

  Map<String, dynamic> toJson() => {
    'id': id,
    'name': name,
    'contactName': contactName,
    'province': province,
    'district': district,
    'logoUrl': logoUrl,
  };
}
