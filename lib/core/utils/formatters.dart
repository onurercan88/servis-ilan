const _months = [
  'Ocak',
  'Şubat',
  'Mart',
  'Nisan',
  'Mayıs',
  'Haziran',
  'Temmuz',
  'Ağustos',
  'Eylül',
  'Ekim',
  'Kasım',
  'Aralık',
];

/// 11 Aralık 2026 (sunucudan gelen UTC zaman cihazın saatine çevrilir)
String formatDate(DateTime date) {
  final local = date.toLocal();
  return '${local.day} ${_months[local.month - 1]} ${local.year}';
}

/// Bugün / Dün / 3 gün önce / 11 Aralık 2026
String formatRelativeDate(DateTime date, DateTime now) {
  final local = date.toLocal();
  final days = DateTime(
    now.year,
    now.month,
    now.day,
  ).difference(DateTime(local.year, local.month, local.day)).inDays;
  if (days <= 0) return 'Bugün';
  if (days == 1) return 'Dün';
  if (days < 7) return '$days gün önce';
  return formatDate(local);
}

/// Gece yarısından itibaren dakika → "06:30"
String formatMinutes(int minutes) =>
    '${(minutes ~/ 60).toString().padLeft(2, '0')}:'
    '${(minutes % 60).toString().padLeft(2, '0')}';

/// "06:30" veya "06:30:00" → dakika
int parseMinutes(String value) {
  final parts = value.split(':');
  return int.parse(parts[0]) * 60 + int.parse(parts[1]);
}

String formatTimeRange(int start, int end) =>
    '${formatMinutes(start)} – ${formatMinutes(end)}';

/// 45000 → "45.000"
String formatThousands(int value) {
  final digits = value.abs().toString();
  final buffer = StringBuffer(value < 0 ? '-' : '');
  for (var i = 0; i < digits.length; i++) {
    if (i > 0 && (digits.length - i) % 3 == 0) buffer.write('.');
    buffer.write(digits[i]);
  }
  return buffer.toString();
}

/// 10 haneli numarayı "0500 000 00 01" biçiminde gösterir.
String formatPhone(String phone) {
  if (phone.length != 10) return phone;
  return '0${phone.substring(0, 3)} ${phone.substring(3, 6)} '
      '${phone.substring(6, 8)} ${phone.substring(8)}';
}
