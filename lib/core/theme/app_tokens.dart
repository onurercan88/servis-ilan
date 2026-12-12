import 'package:material_ui/material_ui.dart';

import 'app_colors.dart';

/// Köşe yarıçapları. Büyük yarıçap = daha yumuşak görünüm.
abstract final class AppRadius {
  /// Küçük öğeler: tooltip, küçük rozet köşesi, görsel küçük resmi.
  static const double small = 12;

  /// Metin girişleri, açılır menüler, kartın içindeki iç kutular.
  static const double input = 16;

  /// Kartlar.
  static const double card = 22;

  /// Diyaloglar.
  static const double dialog = 24;

  /// Alt sayfaların üst köşeleri.
  static const double sheet = 28;

  /// Hap (stadium) biçimi: düğme, çip, etiket. Yüksekliğin yarısından büyük
  /// herhangi bir değer tam yuvarlak verir.
  static const double pill = 999;

  static const smallBorder = BorderRadius.all(Radius.circular(small));
  static const inputBorder = BorderRadius.all(Radius.circular(input));
  static const cardBorder = BorderRadius.all(Radius.circular(card));
  static const dialogBorder = BorderRadius.all(Radius.circular(dialog));
  static const pillBorder = BorderRadius.all(Radius.circular(pill));

  /// Yalnızca üst köşeler yuvarlak (alt sayfa).
  static const sheetBorder = BorderRadius.vertical(top: Radius.circular(sheet));
}

/// Boşluk ölçeği (4'ün katları; ekran kenarı için [page]).
abstract final class AppSpacing {
  static const double xs = 4;
  static const double sm = 8;
  static const double md = 12;
  static const double lg = 16;
  static const double xl = 20;
  static const double xxl = 24;
  static const double xxxl = 32;

  /// Ekranın yatay kenar boşluğu.
  static const double page = 20;
}

/// Yumuşak, dağınık gölgeler. Koyu temada gölge yok; yüzey bir ton açık
/// olduğundan katmanlar renkle ayrışır.
///
/// Kullanım:
/// ```dart
/// DecoratedBox(decoration: BoxDecoration(
///   color: scheme.surface,
///   borderRadius: AppRadius.cardBorder,
///   boxShadow: context.cardShadow,
/// ))
/// ```
abstract final class AppShadows {
  static const none = <BoxShadow>[];

  static const _cardLight = <BoxShadow>[
    // Geniş, çok hafif ana gölge (blur 20, y 6, alfa 0,07).
    BoxShadow(color: Color(0x121E2A44), blurRadius: 20, offset: Offset(0, 6)),
    // Kenarı ayıran çok ince temas gölgesi.
    BoxShadow(color: Color(0x081E2A44), blurRadius: 3, offset: Offset(0, 1)),
  ];

  static const _floatingLight = <BoxShadow>[
    // Daha yüksek yüzeyler: alt çubuk, açılır panel (blur 28, y 10, alfa 0,10).
    BoxShadow(color: Color(0x1A1E2A44), blurRadius: 28, offset: Offset(0, 10)),
    BoxShadow(color: Color(0x0A1E2A44), blurRadius: 4, offset: Offset(0, 1)),
  ];

  /// Kart gölgesi.
  static List<BoxShadow> card(Brightness brightness) =>
      brightness == Brightness.dark ? none : _cardLight;

  /// Yüzen öğe (alt çubuk, yüzen düğme, açılır menü) gölgesi.
  static List<BoxShadow> floating(Brightness brightness) =>
      brightness == Brightness.dark ? none : _floatingLight;
}

/// Tema değerlerine tek satırda erişim.
extension AppThemeContext on BuildContext {
  /// Durum etiketleri için tonal renk çiftleri.
  AppTones get tones => AppTones.of(this);

  /// Temaya uygun kart gölgesi (koyu temada boş).
  List<BoxShadow> get cardShadow => AppShadows.card(Theme.of(this).brightness);

  /// Temaya uygun yüzen öğe gölgesi (koyu temada boş).
  List<BoxShadow> get floatingShadow =>
      AppShadows.floating(Theme.of(this).brightness);
}
