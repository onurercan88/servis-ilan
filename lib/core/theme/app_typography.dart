import 'package:material_ui/material_ui.dart';

/// Yazı tipi: Nunito (yuvarlak uçlu; Türkçe karakterlerin tamamı vardır).
///
/// `assets/fonts/Nunito-wght.ttf` tek dosyalık DEĞİŞKEN fonttur (wght ekseni
/// 200-1000, varsayılan örnek 200). Flutter motoru `FontWeight` değerini
/// doğrudan wght eksenine eşler (w300..w900 -> 300..900, w100/w200 -> 200);
/// `test/theme_test.dart` bunu çizimle kanıtlar.
///
/// ÖNEMLİ: Tema stillerinde `fontVariations` KULLANILMAZ. Aksi halde bir
/// widget `fontWeight` ile kalınlaştırmak istediğinde eksen değeri temadakinde
/// kalır ve motor üstüne sahte kalın (faux bold) çizer. Kalınlık yalnızca
/// `FontWeight` ile verilir.
///
/// Türkçe büyük/küçük harf: Tema metni dönüştürmez (Material'da textCase
/// yoktur; düğme ve çip etiketleri yazıldığı gibi çizilir). `İ`, `ı`, `ç ğ ö ş
/// ü` ve `₺` fontta vardır. Dart'ın `toUpperCase()`/`toLowerCase()` işlevleri
/// yerel ayarı bilmez (`'i'.toUpperCase()` -> `I`, `'I'.toLowerCase()` -> `i`);
/// büyük harfe çevirme gereken yerde Türkçe kuralı elle uygulanmalıdır. Tema bu
/// davranışı değiştirmez.
abstract final class AppTypography {
  static const fontFamily = 'Nunito';

  /// Nunito'da bulunmayan karakterler için (emoji, nadir simgeler) sistem
  /// fontlarına düşülür. iOS'ta SF, Android'de Roboto/Noto devreye girer.
  static const fontFamilyFallback = <String>[
    '.SF Pro Text',
    'Roboto',
    'Noto Sans',
    'Arial',
  ];

  static TextStyle _s(
    double size,
    FontWeight weight,
    double height, {
    double letterSpacing = 0,
  }) => TextStyle(
    fontFamily: fontFamily,
    fontFamilyFallback: fontFamilyFallback,
    fontSize: size,
    fontWeight: weight,
    height: height,
    letterSpacing: letterSpacing,
  );

  /// Tüm Material metin rolleri. Başlıklar w700/w800, gövde w500, harf aralığı
  /// normal, satır yüksekliği 1,3-1,45.
  ///
  /// Gövde ve etiket boyutları (14/12/11) M3 varsayılanlarıyla AYNIDIR; bilinçli:
  /// `test/widget_test.dart` ve `test/admin_ui_test.dart` içindeki "yazı x2.0"
  /// taşma testleri bu boyutlara sıkı ayarlıdır (bodyMedium 14,5 olduğunda
  /// Moderatörler ekranındaki arama alanı ListView önbelleğinin dışına düşer).
  /// Nunito'nun küçük görünen x-yüksekliğini boyut yerine w500 ağırlık telafi eder.
  static TextTheme textTheme({required Color color}) => TextTheme(
    displayLarge: _s(48, FontWeight.w800, 1.15),
    displayMedium: _s(40, FontWeight.w800, 1.15),
    displaySmall: _s(34, FontWeight.w800, 1.2),
    headlineLarge: _s(32, FontWeight.w800, 1.2),
    headlineMedium: _s(28, FontWeight.w800, 1.25),
    headlineSmall: _s(24, FontWeight.w700, 1.3),
    titleLarge: _s(22, FontWeight.w700, 1.3),
    titleMedium: _s(16, FontWeight.w700, 1.4),
    titleSmall: _s(14, FontWeight.w700, 1.4),
    bodyLarge: _s(16, FontWeight.w500, 1.45),
    bodyMedium: _s(14, FontWeight.w500, 1.43),
    bodySmall: _s(12, FontWeight.w500, 1.4),
    labelLarge: _s(14, FontWeight.w700, 1.3),
    labelMedium: _s(12, FontWeight.w700, 1.3),
    labelSmall: _s(11, FontWeight.w700, 1.3),
  ).apply(displayColor: color, bodyColor: color);
}
