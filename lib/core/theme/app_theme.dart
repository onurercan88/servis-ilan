import 'package:material_ui/material_ui.dart';

import 'app_colors.dart';
import 'app_tokens.dart';
import 'app_typography.dart';
import 'soft_input_border.dart';

// Diğer dosyalar yalnızca bu dosyayı içe aktarır.
export 'app_colors.dart';
export 'app_tokens.dart';
export 'app_typography.dart';
export 'soft_input_border.dart';

/// Yumuşak (soft) tema: Nunito, sakin mavi, pastel tonal yüzeyler, büyük
/// yarıçaplar, dağınık gölgeler (koyu temada gölge yerine bir ton açık yüzey).
///
/// Bileşenler hiçbir sabit yükseklik kullanmaz; yalnızca asgari dokunma boyutu
/// (>= 48) verilir, böylece Dynamic Type büyütüldüğünde taşma olmaz.
ThemeData buildTheme(Brightness brightness) {
  final isDark = brightness == Brightness.dark;
  final scheme = isDark ? AppColors.dark : AppColors.light;
  final tones = isDark ? AppTones.dark : AppTones.light;
  final background = isDark
      ? AppColors.darkBackground
      : AppColors.lightBackground;
  final text = AppTypography.textTheme(color: scheme.onSurface);

  // Koyu temada gölge yok: kart, bir ton açık yüzeydir. Açık temada Material
  // yükselti gölgesi çok hafif ve lacivert tonludur.
  final shadow = scheme.shadow;
  final cardElevation = isDark ? 0.0 : 2.0;

  // Diyalog, açılır menü, alt sayfa: koyu temada kartın bir ton üstü.
  final overlaySurface = isDark ? scheme.surfaceContainerHigh : scheme.surface;

  // Düğme dolgusu BİLEREK verilmez: M3 varsayılanı yatay dolguyu büyük yazıda
  // (Dynamic Type) daraltır; sabit dolgu dar ekranda etiketi sıkıştırıp taşırır.
  // Cömert görünümü asgari boyut (52 / 48) sağlar.
  const pill = StadiumBorder();
  const buttonMinimum = Size(64, 52);
  final buttonText = text.labelLarge!.copyWith(fontSize: 16);

  // Etiket dolgunun İÇİNDE yüzer (bkz. SoftInputBorder); OutlineInputBorder'daki
  // gibi çerçeve çizgisine oturup başlığa sokulmaz.
  SoftInputBorder inputBorder(Color color, [double width = 1]) =>
      SoftInputBorder(
        borderRadius: AppRadius.inputBorder,
        borderSide: BorderSide(color: color, width: width),
      );

  // Giriş dolgusu ve seçilmemiş çip: açıkta bir ton koyu, koyuda bir ton açık.
  // Koyu temada alt sayfa ve diyalog zaten surfaceContainerHigh'dır; çip ve giriş
  // aynı tonda olsaydı sayfanın içinde kaybolurdu. Bu yüzden koyuda bir basamak
  // yukarıdaki surfaceContainerHighest kullanılır.
  final controlFill = isDark
      ? scheme.surfaceContainerHighest
      : scheme.surfaceContainerHigh;
  final inputFill = controlFill;

  // Bileşen sınırı: dolgu yüzeyden yalnızca ~1,1:1 ayrıştığından alan ve çip
  // çerçevesi `outline` ile çizilir (sayfa, kart, diyalog ve dolguya karşı en
  // az 3:1; test/theme_test.dart'ta sınanır). outlineVariant bölücü içindir.
  final controlEdge = scheme.outline;

  return ThemeData(
    useMaterial3: true,
    brightness: brightness,
    colorScheme: scheme,
    fontFamily: AppTypography.fontFamily,
    fontFamilyFallback: AppTypography.fontFamilyFallback,
    textTheme: text,
    scaffoldBackgroundColor: background,
    shadowColor: shadow,
    extensions: <ThemeExtension<dynamic>>[tones],
    textSelectionTheme: TextSelectionThemeData(
      cursorColor: scheme.primary,
      selectionColor: scheme.primary.withValues(alpha: 0.28),
      selectionHandleColor: scheme.primary,
    ),

    // --- Uygulama çubuğu: düz, sayfa zemininde -----------------------------
    appBarTheme: AppBarThemeData(
      backgroundColor: background,
      surfaceTintColor: Colors.transparent,
      foregroundColor: scheme.onSurface,
      elevation: 0,
      scrolledUnderElevation: 0,
      centerTitle: true,
      titleTextStyle: text.titleLarge,
    ),

    // --- Kart ----------------------------------------------------------------
    cardTheme: CardThemeData(
      color: isDark ? scheme.surfaceContainer : scheme.surface,
      surfaceTintColor: Colors.transparent,
      shadowColor: shadow.withValues(alpha: 0.4),
      elevation: cardElevation,
      margin: EdgeInsets.zero,
      clipBehavior: Clip.antiAlias,
      shape: const RoundedRectangleBorder(borderRadius: AppRadius.cardBorder),
    ),

    // --- Düğmeler: hap biçimi ------------------------------------------------
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: buttonMinimum,
        shape: pill,
        elevation: 0,
        textStyle: buttonText,
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        minimumSize: buttonMinimum,
        shape: pill,
        textStyle: buttonText,
        // Etiket 4,5:1 olduğundan düğme yalnızca metniyle de tanınır; çerçeve
        // bilinçli olarak yumuşak tutulur.
        side: BorderSide(
          color: scheme.primary.withValues(alpha: 0.45),
          width: 1.5,
        ),
      ),
    ),
    textButtonTheme: TextButtonThemeData(
      style: TextButton.styleFrom(
        minimumSize: const Size(64, 48),
        shape: pill,
        textStyle: buttonText.copyWith(fontSize: 15),
      ),
    ),
    floatingActionButtonTheme: FloatingActionButtonThemeData(
      backgroundColor: scheme.primaryContainer,
      foregroundColor: scheme.onPrimaryContainer,
      elevation: 0,
      focusElevation: 0,
      hoverElevation: 0,
      highlightElevation: 0,
      shape: const RoundedRectangleBorder(borderRadius: AppRadius.cardBorder),
    ),
    segmentedButtonTheme: SegmentedButtonThemeData(
      style: ButtonStyle(
        shape: const WidgetStatePropertyAll<OutlinedBorder>(pill),
        minimumSize: const WidgetStatePropertyAll<Size>(Size(48, 48)),
        side: WidgetStatePropertyAll<BorderSide>(
          BorderSide(color: controlEdge),
        ),
        textStyle: WidgetStatePropertyAll<TextStyle?>(text.labelLarge),
        backgroundColor: WidgetStateProperty.resolveWith<Color?>(
          (states) => states.contains(WidgetState.selected)
              ? scheme.secondaryContainer
              : null,
        ),
        foregroundColor: WidgetStateProperty.resolveWith<Color?>(
          (states) => states.contains(WidgetState.disabled)
              ? null
              : states.contains(WidgetState.selected)
              ? scheme.onSecondaryContainer
              : scheme.onSurfaceVariant,
        ),
      ),
    ),

    // --- Giriş alanları: yumuşak dolgulu, görünür ince çerçeve -----------------
    inputDecorationTheme: InputDecorationThemeData(
      filled: true,
      fillColor: inputFill,
      // Yüzen etiket dolgunun içinde, değerin üstünde durur; üstten ve alttan
      // pay, dolgulu alanın etiketle birlikte yeterince cömert görünmesini
      // sağlar (asgari yükseklik 48'i InputDecorator verir).
      contentPadding: const EdgeInsets.fromLTRB(18, 12, 18, 12),
      // Hata iletisi tek satırda kesilmesin.
      errorMaxLines: 3,
      labelStyle: text.bodyLarge!.copyWith(color: scheme.onSurfaceVariant),
      floatingLabelStyle: text.bodyLarge!.copyWith(
        color: scheme.onSurfaceVariant,
        fontWeight: FontWeight.w700,
      ),
      hintStyle: text.bodyLarge!.copyWith(color: scheme.onSurfaceVariant),
      helperStyle: text.bodySmall!.copyWith(color: scheme.onSurfaceVariant),
      errorStyle: text.bodySmall!.copyWith(
        color: scheme.error,
        fontWeight: FontWeight.w600,
      ),
      prefixIconColor: scheme.onSurfaceVariant,
      suffixIconColor: scheme.onSurfaceVariant,
      border: inputBorder(controlEdge),
      enabledBorder: inputBorder(controlEdge),
      disabledBorder: inputBorder(scheme.outlineVariant),
      // Odak halkası 2 px ve birincil renk: yüzeye karşı >= 3:1.
      focusedBorder: inputBorder(scheme.primary, 2),
      errorBorder: inputBorder(scheme.error, 1.5),
      focusedErrorBorder: inputBorder(scheme.error, 2),
    ),

    // --- Çip: hap, ince çerçeveli; seçiliyken tonal dolgu + birincil çerçeve ----
    chipTheme: ChipThemeData(
      shape: const StadiumBorder(),
      // Seçilmemiş çipin dolgusu sayfa/karttan yalnızca ~1,1:1 ayrışır; sınırı
      // `outline` çerçevesi (>= 3:1) verir. Seçili çipte tonal dolgu, birincil
      // renkli çerçeve ve onay simgesi bir arada olur (yalnızca renge dayanmaz).
      // Çizgi kutunun içinde çizilir; çipin yüksekliğini değiştirmez.
      side: WidgetStateBorderSide.resolveWith((states) {
        if (states.contains(WidgetState.disabled)) {
          return BorderSide(color: scheme.outlineVariant);
        }
        if (states.contains(WidgetState.selected)) {
          return BorderSide(color: scheme.primary);
        }
        return BorderSide(color: controlEdge);
      }),
      elevation: 0,
      pressElevation: 0,
      shadowColor: Colors.transparent,
      surfaceTintColor: Colors.transparent,
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 9),
      color: WidgetStateProperty.resolveWith<Color?>((states) {
        if (states.contains(WidgetState.disabled)) return null;
        if (states.contains(WidgetState.selected)) {
          return scheme.secondaryContainer;
        }
        return controlFill;
      }),
    ),

    // --- Alt gezinme: hap göstergeli ------------------------------------------
    navigationBarTheme: NavigationBarThemeData(
      backgroundColor: isDark ? scheme.surfaceContainer : scheme.surface,
      surfaceTintColor: Colors.transparent,
      shadowColor: shadow.withValues(alpha: 0.5),
      elevation: isDark ? 0 : 3,
      indicatorColor: scheme.secondaryContainer,
      indicatorShape: const StadiumBorder(),
      labelBehavior: NavigationDestinationLabelBehavior.alwaysShow,
      labelTextStyle: WidgetStateProperty.resolveWith<TextStyle?>((states) {
        final selected = states.contains(WidgetState.selected);
        return text.labelMedium!.copyWith(
          fontWeight: selected ? FontWeight.w800 : FontWeight.w600,
          color: selected ? scheme.onSurface : scheme.onSurfaceVariant,
        );
      }),
      iconTheme: WidgetStateProperty.resolveWith<IconThemeData?>((states) {
        final selected = states.contains(WidgetState.selected);
        return IconThemeData(
          size: 24,
          color: selected
              ? scheme.onSecondaryContainer
              : scheme.onSurfaceVariant,
        );
      }),
    ),
    tabBarTheme: TabBarThemeData(
      indicatorSize: TabBarIndicatorSize.tab,
      dividerColor: Colors.transparent,
      indicator: BoxDecoration(
        color: scheme.secondaryContainer,
        borderRadius: AppRadius.pillBorder,
      ),
      labelColor: scheme.onSecondaryContainer,
      unselectedLabelColor: scheme.onSurfaceVariant,
      labelStyle: text.labelLarge,
      unselectedLabelStyle: text.labelLarge!.copyWith(
        fontWeight: FontWeight.w600,
      ),
    ),

    // --- Alt sayfa, diyalog, bildirim, menü ------------------------------------
    bottomSheetTheme: BottomSheetThemeData(
      backgroundColor: overlaySurface,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      modalElevation: 0,
      showDragHandle: true,
      dragHandleColor: scheme.outline,
      dragHandleSize: const Size(40, 4),
      clipBehavior: Clip.antiAlias,
      shape: const RoundedRectangleBorder(borderRadius: AppRadius.sheetBorder),
    ),
    dialogTheme: DialogThemeData(
      backgroundColor: overlaySurface,
      surfaceTintColor: Colors.transparent,
      elevation: isDark ? 0 : 6,
      shadowColor: shadow.withValues(alpha: 0.4),
      shape: const RoundedRectangleBorder(borderRadius: AppRadius.dialogBorder),
      titleTextStyle: text.titleLarge,
      contentTextStyle: text.bodyMedium!.copyWith(
        color: scheme.onSurfaceVariant,
      ),
      actionsPadding: const EdgeInsets.fromLTRB(20, 4, 20, 16),
    ),
    snackBarTheme: SnackBarThemeData(
      behavior: SnackBarBehavior.floating,
      // Açıkta koyu arduvaz, koyuda bir ton açık yüzey (yapışkan beyaz çubuk yok).
      backgroundColor: isDark
          ? scheme.surfaceContainerHighest
          : scheme.inverseSurface,
      contentTextStyle: text.bodyMedium!.copyWith(
        color: isDark ? scheme.onSurface : scheme.onInverseSurface,
      ),
      actionTextColor: isDark ? scheme.primary : scheme.inversePrimary,
      closeIconColor: isDark ? scheme.onSurface : scheme.onInverseSurface,
      elevation: 0,
      shape: const RoundedRectangleBorder(borderRadius: AppRadius.inputBorder),
    ),
    popupMenuTheme: PopupMenuThemeData(
      color: overlaySurface,
      surfaceTintColor: Colors.transparent,
      elevation: isDark ? 0 : 6,
      shadowColor: shadow.withValues(alpha: 0.4),
      shape: const RoundedRectangleBorder(borderRadius: AppRadius.inputBorder),
      textStyle: text.bodyMedium!.copyWith(fontWeight: FontWeight.w600),
    ),
    tooltipTheme: TooltipThemeData(
      decoration: BoxDecoration(
        color: scheme.inverseSurface,
        borderRadius: AppRadius.smallBorder,
      ),
      textStyle: text.bodySmall!.copyWith(color: scheme.onInverseSurface),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
    ),
    datePickerTheme: DatePickerThemeData(
      backgroundColor: overlaySurface,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      shape: const RoundedRectangleBorder(borderRadius: AppRadius.dialogBorder),
    ),

    // --- Liste, bölücü, genişleyen satır, rozet ---------------------------------
    listTileTheme: ListTileThemeData(
      contentPadding: const EdgeInsets.symmetric(horizontal: 18),
      minVerticalPadding: 10,
      shape: const RoundedRectangleBorder(borderRadius: AppRadius.inputBorder),
      iconColor: scheme.onSurfaceVariant,
      // textColor verilmez: verilirse alt yazının rengini de ezer.
      selectedColor: scheme.onSecondaryContainer,
      selectedTileColor: scheme.secondaryContainer,
      titleTextStyle: text.bodyLarge!.copyWith(fontWeight: FontWeight.w600),
      subtitleTextStyle: text.bodyMedium!.copyWith(
        color: scheme.onSurfaceVariant,
      ),
    ),
    expansionTileTheme: ExpansionTileThemeData(
      // Açılınca üst/alt çizgi çıkmasın.
      shape: const RoundedRectangleBorder(borderRadius: AppRadius.inputBorder),
      collapsedShape: const RoundedRectangleBorder(
        borderRadius: AppRadius.inputBorder,
      ),
      iconColor: scheme.onSurfaceVariant,
      collapsedIconColor: scheme.onSurfaceVariant,
      textColor: scheme.onSurface,
      collapsedTextColor: scheme.onSurface,
      tilePadding: const EdgeInsets.symmetric(horizontal: 18),
    ),
    dividerTheme: DividerThemeData(
      color: scheme.outlineVariant,
      thickness: 1,
      space: 1,
    ),
    badgeTheme: BadgeThemeData(
      backgroundColor: scheme.error,
      textColor: scheme.onError,
      textStyle: text.labelSmall,
    ),

    // --- Seçim denetimleri --------------------------------------------------------
    // Anahtar (Switch) için tema verilmez: M3 varsayılanı zaten ColorScheme'den
    // türer (açık: primary iz + onPrimary başparmak; kapalı: outline başparmak,
    // surfaceContainerHighest iz) ve iOS'ta `.adaptive` anahtarın yerel görünümü
    // korunur. Çiftlerin kontrastı test/theme_test.dart içinde sınanır.
    checkboxTheme: CheckboxThemeData(
      shape: const RoundedRectangleBorder(
        borderRadius: BorderRadius.all(Radius.circular(7)),
      ),
      side: WidgetStateBorderSide.resolveWith((states) {
        if (states.contains(WidgetState.disabled)) {
          return BorderSide(
            color: scheme.onSurface.withValues(alpha: 0.38),
            width: 2,
          );
        }
        if (states.contains(WidgetState.selected)) {
          return const BorderSide(color: Colors.transparent, width: 2);
        }
        return BorderSide(color: scheme.outline, width: 2);
      }),
    ),
    radioTheme: RadioThemeData(
      fillColor: WidgetStateProperty.resolveWith<Color?>((states) {
        if (states.contains(WidgetState.disabled)) {
          return scheme.onSurface.withValues(alpha: 0.38);
        }
        return states.contains(WidgetState.selected)
            ? scheme.primary
            : scheme.onSurfaceVariant;
      }),
    ),

    // --- İlerleme göstergeleri -----------------------------------------------------
    progressIndicatorTheme: ProgressIndicatorThemeData(
      color: scheme.primary,
      linearTrackColor: scheme.surfaceContainerHighest,
      circularTrackColor: Colors.transparent,
      refreshBackgroundColor: overlaySurface,
      linearMinHeight: 6,
      borderRadius: AppRadius.pillBorder,
    ),
  );
}
