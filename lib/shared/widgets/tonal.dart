import 'dart:math' as math;

import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../models/models.dart';

/// İlan türünün tonal çifti: arayan ilanlar mavi (bilgi), iş arayan ilanlar
/// yeşilimsi (üçüncül) tonda. Renk tek başına anlam taşımaz; yanında tür adı
/// ve simgesi bulunur.
AppTone listingTypeTone(BuildContext context, ListingType type) {
  if (type.isWanted) return context.tones.info;
  final scheme = Theme.of(context).colorScheme;
  return AppTone(
    container: scheme.tertiaryContainer,
    onContainer: scheme.onTertiaryContainer,
  );
}

/// İlanın yayın durumunun tonal çifti. Süresi dolan ve kaldırılan ilan hata
/// değil, yalnızca pasif durumdur: nötr tonda gösterilir.
AppTone listingStateTone(BuildContext context, ListingState state) {
  final tones = context.tones;
  return switch (state) {
    ListingState.active => tones.approved,
    ListingState.pending => tones.pending,
    ListingState.rejected => tones.rejected,
    ListingState.expired || ListingState.unpublished => tones.neutral,
  };
}

/// Onay durumunun tonal çifti.
AppTone moderationTone(BuildContext context, ModerationStatus status) {
  final tones = context.tones;
  return switch (status) {
    ModerationStatus.pending => tones.pending,
    ModerationStatus.approved => tones.approved,
    ModerationStatus.rejected => tones.rejected,
  };
}

/// Pastel zeminli simge kutusu (ikon zemini).
///
/// Boyutu dolgudan gelir; sabit yükseklik yoktur. Simge yazı ölçeğiyle
/// büyümediği için büyük yazıda da kırpılmaz. Simge dekoratiftir: anlamı yanında
/// duran metin taşır, yalnızca renge dayanmaz.
class TonalIcon extends StatelessWidget {
  const TonalIcon(
    this.icon, {
    super.key,
    this.tone,
    this.iconSize = 24,
    this.padding = AppSpacing.md,
    this.circle = false,
  });

  final IconData icon;

  /// Verilmezse bilgi (mavi) tonu.
  final AppTone? tone;
  final double iconSize;

  /// Simgenin her yanındaki boşluk; kutunun boyutunu belirler.
  final double padding;

  /// Doğruysa daire, değilse yumuşak köşeli kare.
  final bool circle;

  @override
  Widget build(BuildContext context) {
    final tone = this.tone ?? context.tones.info;
    return DecoratedBox(
      decoration: BoxDecoration(
        color: tone.container,
        borderRadius: circle ? AppRadius.pillBorder : AppRadius.smallBorder,
      ),
      child: Padding(
        padding: EdgeInsets.all(padding),
        child: Icon(icon, size: iconSize, color: tone.onContainer),
      ),
    );
  }
}

/// Hap rozetin (`TypeBadge`, `ModerationBadge`) ölçüleri. Rozet ve onun yanında
/// duran öğeler (tarih, öne çıkan yıldızı) aynı ölçülerden hizalanır; sabit
/// yükseklik yoktur, yükseklik yazı ölçeğiyle büyür.
abstract final class BadgeMetrics {
  static const horizontalPadding = 10.0;
  static const verticalPadding = 5.0;
  static const iconSize = 16.0;
  static const padding = EdgeInsets.symmetric(
    horizontal: horizontalPadding,
    vertical: verticalPadding,
  );

  /// Rozetin tek satırdaki yüksekliği: simge ya da yazı satırından büyük olanı
  /// artı dikey dolgu (Dynamic Type ile birlikte büyür).
  static double height(BuildContext context) {
    final style = Theme.of(context).textTheme.labelMedium!;
    final line =
        MediaQuery.textScalerOf(context).scale(style.fontSize!) *
        (style.height ?? 1);
    return 2 * verticalPadding + math.max(iconSize, line);
  }
}

/// Rozet satırının ilk satırıyla dikey ortalanan öğe (tarih, yıldız). Rozetler
/// çok satıra sarılsa bile öğe ilk satırda kalır; ortalama bütün bloğa göre
/// yapılsaydı iki satırlı rozette ortada asılı kalırdı.
class BadgeRowSlot extends StatelessWidget {
  const BadgeRowSlot({super.key, required this.child});

  final Widget child;

  @override
  Widget build(BuildContext context) => Container(
    constraints: BoxConstraints(minHeight: BadgeMetrics.height(context)),
    alignment: Alignment.center,
    child: child,
  );
}

/// Durum etiketi: pastel zemin + koyu yazı (+ isteğe bağlı simge). Durum
/// yalnızca renkle değil, yazıyla (ve varsa simgeyle) anlatılır. Tek satırda
/// tam hap, büyük yazıda birkaç satıra yayılınca yumuşak köşeli kutu olur
/// (999 yarıçaplı çok satırlı hap yazıya yapışırdı). Yükseklik sabit değildir.
class TonalLabel extends StatelessWidget {
  const TonalLabel(
    this.text, {
    super.key,
    required this.tone,
    this.icon,
    this.style,
  });

  final String text;
  final AppTone tone;
  final IconData? icon;

  /// Verilmezse `labelLarge`.
  final TextStyle? style;

  @override
  Widget build(BuildContext context) {
    final base = style ?? Theme.of(context).textTheme.labelLarge;
    return DecoratedBox(
      decoration: BoxDecoration(
        color: tone.container,
        borderRadius: AppRadius.inputBorder,
      ),
      child: Padding(
        padding: const EdgeInsets.symmetric(
          horizontal: AppSpacing.md,
          vertical: 6,
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (icon != null) ...[
              Icon(icon, size: 16, color: tone.onContainer),
              const SizedBox(width: 6),
            ],
            Flexible(
              child: Text(text, style: base?.copyWith(color: tone.onContainer)),
            ),
          ],
        ),
      ),
    );
  }
}

/// Ekranın altına yapışan eylem çubuğu: üstü yuvarlak, yukarı doğru yumuşak
/// gölgeli (koyu temada gölge yok, yüzey bir ton açık). Düğmelerin
/// sıçrama efekti görünsün diye zemin bir [Material]'dır.
class SoftBottomBar extends StatelessWidget {
  const SoftBottomBar({super.key, required this.child, this.padding});

  final Widget child;

  /// Verilmezse sayfa kenar boşluğu ve 12 dikey boşluk.
  final EdgeInsetsGeometry? padding;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;
    final isDark = theme.brightness == Brightness.dark;
    // Tema gölgesi aşağı düşer; çubuk altta olduğundan yukarı çevrilir.
    final shadow = [
      for (final s in context.floatingShadow)
        BoxShadow(
          color: s.color,
          blurRadius: s.blurRadius,
          offset: Offset(s.offset.dx, -s.offset.dy),
        ),
    ];
    return DecoratedBox(
      decoration: BoxDecoration(
        borderRadius: AppRadius.sheetBorder,
        boxShadow: shadow,
      ),
      child: Material(
        color: isDark ? scheme.surfaceContainer : scheme.surface,
        shape: const RoundedRectangleBorder(
          borderRadius: AppRadius.sheetBorder,
        ),
        clipBehavior: Clip.antiAlias,
        child: SafeArea(
          top: false,
          child: Padding(
            padding:
                padding ??
                const EdgeInsets.fromLTRB(
                  AppSpacing.page,
                  AppSpacing.md,
                  AppSpacing.page,
                  AppSpacing.md,
                ),
            child: child,
          ),
        ),
      ),
    );
  }
}
