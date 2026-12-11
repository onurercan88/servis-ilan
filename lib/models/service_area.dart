/// Bir il ve içindeki seçili ilçeler. Boş ilçe listesi "tüm il" demektir.
class ServiceArea {
  const ServiceArea({required this.province, this.districts = const []});

  factory ServiceArea.fromJson(Map<String, dynamic> json) => ServiceArea(
    province: json['province'] as String,
    districts: [...(json['districts'] as List? ?? []).cast<String>()],
  );

  final String province;
  final List<String> districts;

  Map<String, dynamic> toJson() => {
    'province': province,
    'districts': districts,
  };

  /// "İstanbul / Kadıköy +2"
  String get summary {
    if (districts.isEmpty) return '$province (tüm ilçeler)';
    final more = districts.length > 1 ? ' +${districts.length - 1}' : '';
    return '$province / ${districts.first}$more';
  }

  /// Detay ekranı için tüm ilçeler.
  String get full => districts.isEmpty
      ? '$province (tüm ilçeler)'
      : '$province / ${districts.join(', ')}';

  /// Güzergâh gösterimi için kısa ad.
  String get shortName => districts.isEmpty
      ? province
      : districts.length > 1
      ? '${districts.first} +${districts.length - 1}'
      : districts.first;
}
