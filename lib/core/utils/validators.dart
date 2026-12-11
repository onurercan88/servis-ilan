/// Girilen telefonu 10 haneli (5XXXXXXXXX) biçime indirger; geçersizse null.
String? normalizePhone(String input) {
  var digits = input.replaceAll(RegExp(r'\D'), '');
  if (digits.startsWith('90') && digits.length == 12) {
    digits = digits.substring(2);
  }
  if (digits.startsWith('0') && digits.length == 11) {
    digits = digits.substring(1);
  }
  return digits.length == 10 && digits.startsWith('5') ? digits : null;
}

String? validatePhone(String? value) => normalizePhone(value ?? '') == null
    ? 'Geçerli bir cep telefonu girin (5XX XXX XX XX)'
    : null;

String? validateRequired(String? value) =>
    (value == null || value.trim().isEmpty) ? 'Bu alan zorunlu' : null;

String? validateFullName(String? value) {
  final parts = (value ?? '').trim().split(RegExp(r'\s+'));
  return parts.length < 2 ? 'Ad ve soyad girin' : null;
}

String? validateCapacity(String? value) {
  final number = int.tryParse(value ?? '');
  return number == null || number < 1 || number > 100
      ? '1 ile 100 arasında bir sayı girin'
      : null;
}

String? validateModelYear(String? value, DateTime now) {
  final year = int.tryParse(value ?? '');
  return year == null || year < 1980 || year > now.year + 1
      ? '1980 ile ${now.year + 1} arasında bir yıl girin'
      : null;
}
