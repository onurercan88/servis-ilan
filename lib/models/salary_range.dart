import '../core/utils/formatters.dart';

/// Aylık ücret veya ücret aralığı (TL).
class SalaryRange {
  const SalaryRange({this.min, this.max});

  /// Sunucu `decimal` tutarı `45000.00` olarak yazabilir.
  factory SalaryRange.fromJson(Map<String, dynamic> json) => SalaryRange(
    min: (json['min'] as num?)?.toInt(),
    max: (json['max'] as num?)?.toInt(),
  );

  final int? min;
  final int? max;

  bool get isEmpty => min == null && max == null;

  Map<String, dynamic> toJson() => {'min': min, 'max': max};

  String get label {
    final low = min;
    final high = max;
    if (low != null && high != null && low != high) {
      return '${formatThousands(low)} – ${formatThousands(high)} TL / ay';
    }
    if (low != null && high == null) {
      return '${formatThousands(low)} TL ve üzeri / ay';
    }
    if (high != null) return '${formatThousands(high)} TL / ay';
    return 'Belirtilmedi';
  }

  /// İstenen aralıkla kesişiyor mu?
  bool overlaps(int? wantedMin, int? wantedMax) {
    if (isEmpty) return false;
    final low = min ?? max!;
    // Üst sınır yoksa sınırsız. (Web'de `1 << 40` sıfır eder.)
    final high = max;
    if (wantedMin != null && high != null && high < wantedMin) return false;
    if (wantedMax != null && low > wantedMax) return false;
    return true;
  }
}
