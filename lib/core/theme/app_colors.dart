import 'package:material_ui/material_ui.dart';

/// Uygulamanın yumuşak paleti.
///
/// Kural: pastel zeminin üstünde her zaman bu dosyadaki eşleşen koyu metin
/// rengi kullanılır (kontrast `test/theme_test.dart` içinde sınanır). Durum
/// yalnızca renkle anlatılmaz; metin ya da simge de yanında bulunur.
abstract final class AppColors {
  // --- Marka / düz renkler (eski adlar korunur) ----------------------------

  /// Marka mavisi (ColorScheme.primary açık tema değeriyle aynı). Beyaz yazı
  /// üstünde 5,8:1.
  static const blue = Color(0xFF3262BA);

  /// Marka lacivertinin yumuşatılmış hali; logo geçişinin koyu ucu.
  static const navy = Color(0xFF223F7E);

  /// Düz WhatsApp yeşili; üstüne beyaz yazı gelir ([onWhatsApp]), 5,0:1.
  static const whatsApp = Color(0xFF1A7F46);
  static const onWhatsApp = Color(0xFFFFFFFF);

  /// "Öne çıkan" için düz kehribar; açık yüzeyde yazı/simge rengi ya da beyaz
  /// yazının zemini olarak kullanılır, 5,0:1. Koyu temada tonal çifti
  /// ([AppTones.featured]) tercih edilmelidir.
  static const featured = Color(0xFFA35F00);
  static const onFeatured = Color(0xFFFFFFFF);

  // --- Zeminler (eski adlar korunur, değerleri yumuşatıldı) ---------------

  /// Açık tema sayfa zemini: hafif soğuk gri-mavi.
  static const lightBackground = Color(0xFFF4F7FC);

  /// Koyu tema sayfa zemini: saf siyah değil, yumuşak lacivert-gri.
  static const darkBackground = Color(0xFF111826);

  /// Koyu tema kart/yüzey rengi: sayfa zemininden bir ton açık.
  static const darkSurface = Color(0xFF1A2232);

  // --- Gölge rengi ----------------------------------------------------------

  /// Gölgelerde siyah yerine kullanılan koyu lacivert (daha sıcak, daha yumuşak).
  static const shadowTint = Color(0xFF1E2A44);

  // --- ColorScheme'ler -------------------------------------------------------

  static const ColorScheme light = ColorScheme(
    brightness: Brightness.light,
    primary: blue,
    onPrimary: Color(0xFFFFFFFF),
    primaryContainer: Color(0xFFD9E5FB),
    onPrimaryContainer: Color(0xFF172F6B),
    secondary: Color(0xFF4C5F8A),
    onSecondary: Color(0xFFFFFFFF),
    secondaryContainer: Color(0xFFD9E5FB),
    onSecondaryContainer: Color(0xFF172F6B),
    tertiary: Color(0xFF1E7F74),
    onTertiary: Color(0xFFFFFFFF),
    tertiaryContainer: Color(0xFFD3F0EB),
    onTertiaryContainer: Color(0xFF0B4A43),
    error: Color(0xFFBA3226),
    onError: Color(0xFFFFFFFF),
    errorContainer: Color(0xFFFDE3E3),
    onErrorContainer: Color(0xFF8A1C1C),
    surface: Color(0xFFFFFFFF),
    onSurface: Color(0xFF1B2433),
    onSurfaceVariant: Color(0xFF566277),
    surfaceDim: Color(0xFFDDE3EE),
    surfaceBright: Color(0xFFFFFFFF),
    surfaceContainerLowest: Color(0xFFFFFFFF),
    surfaceContainerLow: Color(0xFFF8FAFD),
    surfaceContainer: Color(0xFFF1F5FA),
    surfaceContainerHigh: Color(0xFFEDF1F8),
    surfaceContainerHighest: Color(0xFFE6ECF5),
    outline: Color(0xFF7A8599),
    outlineVariant: Color(0xFFDCE3EE),
    shadow: shadowTint,
    scrim: Color(0xFF000000),
    // Yüzeye renk bindirme (M3 tint) kapalı: kartlar düz beyaz kalır.
    surfaceTint: Color(0x00000000),
    inverseSurface: Color(0xFF2A3447),
    onInverseSurface: Color(0xFFF1F4FA),
    inversePrimary: Color(0xFFA9C3F7),
  );

  static const ColorScheme dark = ColorScheme(
    brightness: Brightness.dark,
    primary: Color(0xFF8FB1F3),
    onPrimary: Color(0xFF0C2150),
    primaryContainer: Color(0xFF2B3F73),
    onPrimaryContainer: Color(0xFFDCE6FA),
    secondary: Color(0xFFAEBBDB),
    onSecondary: Color(0xFF1B2744),
    secondaryContainer: Color(0xFF2B3F73),
    onSecondaryContainer: Color(0xFFDCE6FA),
    tertiary: Color(0xFF7FD6C8),
    onTertiary: Color(0xFF05332D),
    tertiaryContainer: Color(0xFF1A4A44),
    onTertiaryContainer: Color(0xFFBFEFE7),
    error: Color(0xFFFF9C94),
    onError: Color(0xFF4A0A0A),
    errorContainer: Color(0xFF4C2023),
    onErrorContainer: Color(0xFFFFC9C4),
    surface: darkSurface,
    onSurface: Color(0xFFE7ECF6),
    onSurfaceVariant: Color(0xFFA9B4C9),
    surfaceDim: Color(0xFF0E141F),
    surfaceBright: Color(0xFF2C3750),
    surfaceContainerLowest: Color(0xFF0E141F),
    surfaceContainerLow: Color(0xFF151C2A),
    surfaceContainer: darkSurface,
    surfaceContainerHigh: Color(0xFF232C3F),
    surfaceContainerHighest: Color(0xFF2C3750),
    outline: Color(0xFF7F8BA3),
    outlineVariant: Color(0xFF2F3A52),
    shadow: Color(0xFF000000),
    scrim: Color(0xFF000000),
    surfaceTint: Color(0x00000000),
    inverseSurface: Color(0xFFE7ECF6),
    onInverseSurface: Color(0xFF1A2232),
    inversePrimary: Color(0xFF3262BA),
  );
}

/// Pastel zemin + üstündeki koyu yazı/simge rengi çifti ("tonal etiket").
@immutable
class AppTone {
  const AppTone({required this.container, required this.onContainer});

  /// Pastel zemin.
  final Color container;

  /// Zeminin üstündeki metin ve simge rengi (en az 4,5:1).
  final Color onContainer;

  static AppTone lerp(AppTone a, AppTone b, double t) => AppTone(
    container: Color.lerp(a.container, b.container, t)!,
    onContainer: Color.lerp(a.onContainer, b.onContainer, t)!,
  );

  @override
  bool operator ==(Object other) =>
      other is AppTone &&
      other.container == container &&
      other.onContainer == onContainer;

  @override
  int get hashCode => Object.hash(container, onContainer);
}

/// Durum etiketleri için tonal çiftler. `Theme.of(context).extension` ya da
/// kısayol olarak `context.tones` ile okunur.
@immutable
class AppTones extends ThemeExtension<AppTones> {
  const AppTones({
    required this.pending,
    required this.approved,
    required this.rejected,
    required this.featured,
    required this.whatsApp,
    required this.error,
    required this.info,
    required this.neutral,
  });

  /// Onay bekliyor (kehribar).
  final AppTone pending;

  /// Onaylandı (yeşil).
  final AppTone approved;

  /// Onaylanmadı / reddedildi (kırmızı).
  final AppTone rejected;

  /// Öne çıkan (şeftali-turuncu).
  final AppTone featured;

  /// WhatsApp (yeşil).
  final AppTone whatsApp;

  /// Hata iletisi (kırmızı).
  final AppTone error;

  /// Bilgi / seçili / ilan türü (mavi).
  final AppTone info;

  /// Nötr (gri-mavi): etiketler, geçmiş, pasif durum.
  final AppTone neutral;

  static const light = AppTones(
    pending: AppTone(
      container: Color(0xFFFFF1D0),
      onContainer: Color(0xFF7A4A00),
    ),
    approved: AppTone(
      container: Color(0xFFDDF3E6),
      onContainer: Color(0xFF0F5E36),
    ),
    rejected: AppTone(
      container: Color(0xFFFDE3E3),
      onContainer: Color(0xFF9B1C1C),
    ),
    featured: AppTone(
      container: Color(0xFFFFE7D1),
      onContainer: Color(0xFF8A3B00),
    ),
    whatsApp: AppTone(
      container: Color(0xFFDCF5E7),
      onContainer: Color(0xFF0C5A33),
    ),
    error: AppTone(
      container: Color(0xFFFDE3E3),
      onContainer: Color(0xFF8A1C1C),
    ),
    info: AppTone(container: Color(0xFFD9E5FB), onContainer: Color(0xFF172F6B)),
    neutral: AppTone(
      container: Color(0xFFE8EDF5),
      onContainer: Color(0xFF3F4A5F),
    ),
  );

  static const dark = AppTones(
    pending: AppTone(
      container: Color(0xFF4A3912),
      onContainer: Color(0xFFFFD98A),
    ),
    approved: AppTone(
      container: Color(0xFF16402B),
      onContainer: Color(0xFF9FE0BC),
    ),
    rejected: AppTone(
      container: Color(0xFF4C2023),
      onContainer: Color(0xFFFFB4B4),
    ),
    featured: AppTone(
      container: Color(0xFF4D2D14),
      onContainer: Color(0xFFFFC9A0),
    ),
    whatsApp: AppTone(
      container: Color(0xFF15402C),
      onContainer: Color(0xFFA6E8C3),
    ),
    error: AppTone(
      container: Color(0xFF4C2023),
      onContainer: Color(0xFFFFC9C4),
    ),
    info: AppTone(container: Color(0xFF2B3F73), onContainer: Color(0xFFDCE6FA)),
    neutral: AppTone(
      container: Color(0xFF2B3548),
      onContainer: Color(0xFFC4CCDB),
    ),
  );

  /// Tema yüklenmediyse (ör. çıplak bir test widget'ı) parlaklığa göre varsayılan.
  static AppTones of(BuildContext context) {
    final theme = Theme.of(context);
    return theme.extension<AppTones>() ??
        (theme.brightness == Brightness.dark ? dark : light);
  }

  @override
  AppTones copyWith({
    AppTone? pending,
    AppTone? approved,
    AppTone? rejected,
    AppTone? featured,
    AppTone? whatsApp,
    AppTone? error,
    AppTone? info,
    AppTone? neutral,
  }) => AppTones(
    pending: pending ?? this.pending,
    approved: approved ?? this.approved,
    rejected: rejected ?? this.rejected,
    featured: featured ?? this.featured,
    whatsApp: whatsApp ?? this.whatsApp,
    error: error ?? this.error,
    info: info ?? this.info,
    neutral: neutral ?? this.neutral,
  );

  @override
  AppTones lerp(ThemeExtension<AppTones>? other, double t) {
    if (other is! AppTones) return this;
    return AppTones(
      pending: AppTone.lerp(pending, other.pending, t),
      approved: AppTone.lerp(approved, other.approved, t),
      rejected: AppTone.lerp(rejected, other.rejected, t),
      featured: AppTone.lerp(featured, other.featured, t),
      whatsApp: AppTone.lerp(whatsApp, other.whatsApp, t),
      error: AppTone.lerp(error, other.error, t),
      info: AppTone.lerp(info, other.info, t),
      neutral: AppTone.lerp(neutral, other.neutral, t),
    );
  }
}
