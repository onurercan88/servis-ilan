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

/// Numara içinde ayraç sayılanlar: harf ve rakam dışındaki her karakter.
const _gap = r'[^\p{L}\p{N}]';

/// Metin içindeki telefon numarası. Her kalıpta ilk üç hane ya bitişiktir ya da
/// tüm haneler tek tek ayrılmıştır; "45.000-55.000" gibi ücret aralıkları ve
/// saatler bu yüzden eşleşmez.
final _phoneInText = RegExp(
  [
    // +90 ya da 0 ile başlayan cep numarası, nasıl gruplanırsa gruplansın.
    '(?:\\+?90|0090|0)$_gap*5\\d{2}(?:$_gap*\\d){7}',
    // Alışılmış 3-3-2-2 yazımı, sabit hatlar dahil.
    '(?:(?:\\+?90|0090|0)$_gap*)?'
        '[2-58]\\d{2}$_gap*\\d{3}$_gap*\\d{2}$_gap*\\d{2}',
    // Haneleri tek tek ayrılmış cep numarası.
    '(?:0$_gap+)?5(?:$_gap+\\d){9}',
  ].map((pattern) => '(?<!\\d)$pattern(?!\\d)').join('|'),
  unicode: true,
);

/// Herkese açık metinler numara içeremez: telefon yalnızca sahibinin izniyle
/// gösterilir.
///
/// Bu yalnızca hızlı bir ön denetimdir ve bilerek sunucudan dardır: sunucu
/// ayrıca alanlara bölünmüş numaraları ve iletişim kanallarını (e-posta,
/// @kullanıcı adı, bağlantı) reddeder. İstemci bu kuralları aynalamaz (iki
/// kopya ayrışır; istemci sunucudan sıkı olursa geçerli metni reddederdi);
/// sunucunun 400 iletisi ilan, profil ve şikâyet ekranlarında olduğu gibi
/// gösterilir (bkz. `fix_server_message_shown_test.dart`).
String? validateNoPhone(String? value) =>
    _phoneInText.hasMatch(value ?? '') ? 'Telefon numarası yazmayın.' : null;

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

/// Aylık ücret üst sınırı (TL); sunucu da aynı sınırı uygular.
const maxSalary = 1000000;

/// Boş alan geçerlidir: ücret yazmak zorunlu değildir.
String? validateSalaryAmount(String? value) {
  final amount = int.tryParse(value ?? '');
  if (amount == null) return null;
  return amount < 1 || amount > maxSalary
      ? '1 ile 1.000.000 TL arasında olmalı'
      : null;
}

/// Red sebebinin (boşluklar kırpıldıktan sonra) uzunluk sınırları.
const rejectionReasonMinLength = 5;
const rejectionReasonMaxLength = 300;

/// Hem arayüz hem mock sunucu aynı kuralı kullanır; sunucu da uygulamalıdır.
String? validateRejectionReason(String? value) {
  final length = (value ?? '').trim().length;
  if (length < rejectionReasonMinLength) {
    return 'Sebep en az $rejectionReasonMinLength karakter olmalı';
  }
  if (length > rejectionReasonMaxLength) {
    return 'Sebep en fazla $rejectionReasonMaxLength karakter olabilir';
  }
  return null;
}
