/// Türkçe'ye duyarlı küçük harfe çevirme ve aksan duyarsız arama yardımcıları.
/// (Dart'ın `toLowerCase` metodu `İ` ve `I` harflerini Türkçe kurallarına göre
/// çevirmez.)
String turkishLower(String value) =>
    value.replaceAll('İ', 'i').replaceAll('I', 'ı').toLowerCase();

const _folding = {
  'ç': 'c',
  'ğ': 'g',
  'ı': 'i',
  'ö': 'o',
  'ş': 's',
  'ü': 'u',
  'â': 'a',
  'î': 'i',
  'û': 'u',
};

/// "Şişli" ve "sisli" aynı sonucu verir.
String searchKey(String value) {
  final lower = turkishLower(value);
  final buffer = StringBuffer();
  for (final rune in lower.runes) {
    final char = String.fromCharCode(rune);
    buffer.write(_folding[char] ?? char);
  }
  return buffer.toString();
}

const _alphabet = 'abcçdefgğhıijklmnoöpqrsştuüvwxyz';

/// Türk alfabesine göre sıralama karşılaştırması.
int compareTurkish(String a, String b) {
  final x = turkishLower(a);
  final y = turkishLower(b);
  for (var i = 0; i < x.length && i < y.length; i++) {
    final left = _alphabet.indexOf(x[i]);
    final right = _alphabet.indexOf(y[i]);
    final result = left >= 0 && right >= 0
        ? left.compareTo(right)
        : x[i].compareTo(y[i]);
    if (result != 0) return result;
  }
  return x.length.compareTo(y.length);
}
