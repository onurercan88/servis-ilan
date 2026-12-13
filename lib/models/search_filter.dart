import 'dart:convert';

import '../core/utils/turkish.dart';
import 'enums.dart';
import 'listing.dart';
import 'salary_range.dart';

enum CapacityRange {
  upTo16('1-16 kişi', 1, 16),
  from17To29('17-29 kişi', 17, 29),
  from30To45('30-45 kişi', 30, 45),
  over45('46+ kişi', 46, 1000);

  const CapacityRange(this.label, this.min, this.max);
  final String label;
  final int min;
  final int max;
}

/// Başlangıç saatine göre zaman dilimi.
enum TimeBand {
  morning('Sabah (05-09)', 5 * 60, 9 * 60),
  day('Gündüz (09-16)', 9 * 60, 16 * 60),
  evening('Akşam (16-22)', 16 * 60, 22 * 60),
  night('Gece (22-05)', 22 * 60, 5 * 60);

  const TimeBand(this.label, this.from, this.to);
  final String label;
  final int from;
  final int to;

  bool contains(int minute) =>
      from < to ? minute >= from && minute < to : minute >= from || minute < to;
}

const newListingWindow = Duration(days: 3);

class SearchFilter {
  const SearchFilter({
    this.query = '',
    this.type,
    this.province,
    this.districts = const [],
    this.vehicleType,
    this.capacity,
    this.timeBand,
    this.experience,
    this.onlyNew = false,
    this.salaryMin,
    this.salaryMax,
  });

  /// [toQuery] biçiminden (kayıtlı arama) süzgeç.
  factory SearchFilter.fromQuery(Map<String, dynamic> json) {
    T? named<T extends Enum>(List<T> values, String key) =>
        values.asNameMap()[json[key]];
    return SearchFilter(
      query: json['q'] as String? ?? '',
      type: named(ListingType.values, 'type'),
      province: json['province'] as String?,
      districts: [...?(json['district'] as List?)?.cast<String>()],
      vehicleType: named(VehicleType.values, 'vehicleType'),
      capacity: CapacityRange.values
          .where(
            (c) => c.min == json['capacityMin'] && c.max == json['capacityMax'],
          )
          .firstOrNull,
      timeBand: named(TimeBand.values, 'timeBand'),
      experience: named(Experience.values, 'experience'),
      salaryMin: (json['salaryMin'] as num?)?.toInt(),
      salaryMax: (json['salaryMax'] as num?)?.toInt(),
    );
  }

  final String query;
  final ListingType? type;
  final String? province;

  /// Boşsa ilin tamamı aranır; birden fazlaysa herhangi biri yeterlidir.
  final List<String> districts;
  final VehicleType? vehicleType;
  final CapacityRange? capacity;
  final TimeBand? timeBand;
  final Experience? experience;
  final bool onlyNew;
  final int? salaryMin;
  final int? salaryMax;

  /// Arama metni hariç etkin filtre sayısı.
  int get activeCount => [
    type != null,
    province != null,
    districts.isNotEmpty,
    vehicleType != null,
    capacity != null,
    timeBand != null,
    experience != null,
    onlyNew,
    salaryMin != null || salaryMax != null,
  ].where((active) => active).length;

  /// Verilmeyen alanlar korunur; bir alanı temizlemek için `() => null`,
  /// ilçeleri temizlemek için boş liste.
  /// İl değişince, ayrıca ilçe verilmediyse ilçeler sıfırlanır.
  SearchFilter copyWith({
    String? query,
    ListingType? Function()? type,
    String? Function()? province,
    List<String>? districts,
    VehicleType? Function()? vehicleType,
    CapacityRange? Function()? capacity,
    TimeBand? Function()? timeBand,
    Experience? Function()? experience,
    bool? onlyNew,
    int? Function()? salaryMin,
    int? Function()? salaryMax,
  }) {
    final nextProvince = province != null ? province() : this.province;
    return SearchFilter(
      query: query ?? this.query,
      type: type != null ? type() : this.type,
      province: nextProvince,
      districts:
          districts ??
          (nextProvince == this.province ? this.districts : const []),
      vehicleType: vehicleType != null ? vehicleType() : this.vehicleType,
      capacity: capacity != null ? capacity() : this.capacity,
      timeBand: timeBand != null ? timeBand() : this.timeBand,
      experience: experience != null ? experience() : this.experience,
      onlyNew: onlyNew ?? this.onlyNew,
      salaryMin: salaryMin != null ? salaryMin() : this.salaryMin,
      salaryMax: salaryMax != null ? salaryMax() : this.salaryMax,
    );
  }

  /// API sorgu parametreleri.
  Map<String, dynamic> toQuery() => {
    if (query.trim().isNotEmpty) 'q': query.trim(),
    if (type != null) 'type': type!.name,
    'province': ?province,
    // Her ilçe ayrı parametre olarak gider: district=a&district=b
    if (districts.isNotEmpty) 'district': districts,
    if (vehicleType != null) 'vehicleType': vehicleType!.name,
    if (capacity != null) ...{
      'capacityMin': capacity!.min,
      'capacityMax': capacity!.max,
    },
    if (timeBand != null) 'timeBand': timeBand!.name,
    if (experience != null) 'experience': experience!.name,
    if (onlyNew) 'onlyNew': true,
    'salaryMin': ?salaryMin,
    'salaryMax': ?salaryMax,
  };

  /// Alarm olarak saklanan hali (sunucuyla aynı kurallar): "yalnızca yeni"
  /// anlamsızdır, ilçe ilsiz süzmez, sözcük içermeyen metin süzmez; ilçeler
  /// sıralıdır.
  SearchFilter get forAlert => SearchFilter(
    query: query.trim(),
    type: type,
    province: province,
    districts: province == null ? const [] : ([...districts]..sort()),
    vehicleType: vehicleType,
    capacity: capacity,
    timeBand: timeBand,
    experience: experience,
    salaryMin: salaryMin,
    salaryMax: salaryMax,
  );

  /// Boş süzgeç her ilanda bildirim üretirdi: en az bir koşul gerekir.
  bool get canAlert => forAlert.toQuery().isNotEmpty;

  bool sameAlert(SearchFilter other) =>
      jsonEncode(forAlert.toQuery()) == jsonEncode(other.forAlert.toQuery());

  /// Kayıtlı arama listesindeki tek satırlık özet.
  String get summary => [
    if (query.trim().isNotEmpty) '“${query.trim()}”',
    ?type?.label,
    if (province != null)
      districts.isEmpty ? province! : '$province (${districts.join(', ')})',
    ?vehicleType?.label,
    ?capacity?.label,
    ?timeBand?.label,
    if (experience != null) 'Deneyim: ${experience!.label}',
    if (salaryMin != null || salaryMax != null)
      SalaryRange(min: salaryMin, max: salaryMax).label,
  ].join(' · ');

  /// Mock arama mantığı. Sunucu tarafı aynı kuralları uygulamalıdır.
  bool matches(Listing listing, DateTime now) {
    if (type != null && listing.type != type) return false;

    final areas = [listing.area, ?listing.destination];
    if (province != null) {
      final inArea = areas.any(
        (a) =>
            a.province == province &&
            (districts.isEmpty ||
                a.districts.isEmpty ||
                a.districts.any(districts.contains)),
      );
      if (!inArea) return false;
    }

    final details = listing.details;
    if (vehicleType != null && details.vehicleType != vehicleType) {
      return false;
    }
    if (capacity != null) {
      final seats = details.capacity;
      if (seats == null || seats < capacity!.min || seats > capacity!.max) {
        return false;
      }
    }
    if (timeBand != null && !timeBand!.contains(listing.content.startMinute)) {
      return false;
    }
    if (experience != null) {
      // Arayan ilanlarda: istenen deneyim bu seviyeyi aşmamalı.
      // İş arayan ilanlarda: adayın deneyimi en az bu seviye olmalı.
      final level = details.experience;
      if (listing.type.isWanted) {
        if (level != null && level.index > experience!.index) return false;
      } else {
        if (level == null || level.index < experience!.index) return false;
      }
    }
    if (onlyNew && now.difference(listing.publishedAt) > newListingWindow) {
      return false;
    }
    if (salaryMin != null || salaryMax != null) {
      final salary = listing.content.salary;
      if (salary == null || !salary.overlaps(salaryMin, salaryMax)) {
        return false;
      }
    }

    final words = searchKey(query).split(' ').where((w) => w.isNotEmpty);
    if (words.isNotEmpty) {
      final haystack = searchKey(
        [
          listing.title,
          listing.ownerName,
          listing.type.label,
          for (final a in areas) a.full,
          listing.content.routeNote,
          listing.content.description,
          details.vehicleType?.label ?? '',
        ].join(' '),
      );
      if (!words.every(haystack.contains)) return false;
    }
    return true;
  }
}
