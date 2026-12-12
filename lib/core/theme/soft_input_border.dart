import 'package:material_ui/material_ui.dart';

import 'app_tokens.dart';

/// Yumuşak giriş çerçevesi: köşeleri yuvarlak, tam çevre çizgili ama
/// "outline" düzeninde DEĞİL.
///
/// [OutlineInputBorder] ile dolgulu bir alanda yüzen etiket çerçevenin üst
/// çizgisine oturur (yarısı dolgunun dışında, sayfa zemininde kalır) ve üstteki
/// başlığa sokulur; boş alanda etiket içeride, dolu alanda kenarda olur. Bu sınıf
/// `isOutline == false` olduğundan etiket HER ZAMAN dolgunun içinde, değerin
/// üstünde yüzer; yine de çizgi tam çerçeve olarak çizilir (alt çizgi değil).
/// Çizgi rengi çağıran tarafından verilir: bileşen sınırı olarak yüzeye karşı en
/// az 3:1 olmalıdır (bkz. `test/theme_test.dart`).
class SoftInputBorder extends InputBorder {
  const SoftInputBorder({
    super.borderSide = const BorderSide(),
    this.borderRadius = AppRadius.inputBorder,
  });

  /// Köşe yarıçapları (hem dolgunun hem çizginin biçimi).
  final BorderRadius borderRadius;

  @override
  bool get isOutline => false;

  @override
  SoftInputBorder copyWith({
    BorderSide? borderSide,
    BorderRadius? borderRadius,
  }) {
    return SoftInputBorder(
      borderSide: borderSide ?? this.borderSide,
      borderRadius: borderRadius ?? this.borderRadius,
    );
  }

  @override
  EdgeInsetsGeometry get dimensions => EdgeInsets.all(borderSide.width);

  @override
  SoftInputBorder scale(double t) => SoftInputBorder(
    borderSide: borderSide.scale(t),
    borderRadius: borderRadius * t,
  );

  @override
  Path getInnerPath(Rect rect, {TextDirection? textDirection}) {
    return Path()..addRRect(
      borderRadius
          .resolve(textDirection)
          .toRRect(rect)
          .deflate(borderSide.width),
    );
  }

  @override
  Path getOuterPath(Rect rect, {TextDirection? textDirection}) {
    return Path()..addRRect(borderRadius.resolve(textDirection).toRRect(rect));
  }

  @override
  void paintInterior(
    Canvas canvas,
    Rect rect,
    Paint paint, {
    TextDirection? textDirection,
  }) {
    canvas.drawRRect(borderRadius.resolve(textDirection).toRRect(rect), paint);
  }

  @override
  bool get preferPaintInterior => true;

  @override
  ShapeBorder? lerpFrom(ShapeBorder? a, double t) {
    if (a is SoftInputBorder) {
      return SoftInputBorder(
        borderSide: BorderSide.lerp(a.borderSide, borderSide, t),
        borderRadius: BorderRadius.lerp(a.borderRadius, borderRadius, t)!,
      );
    }
    return super.lerpFrom(a, t);
  }

  @override
  ShapeBorder? lerpTo(ShapeBorder? b, double t) {
    if (b is SoftInputBorder) {
      return SoftInputBorder(
        borderSide: BorderSide.lerp(borderSide, b.borderSide, t),
        borderRadius: BorderRadius.lerp(borderRadius, b.borderRadius, t)!,
      );
    }
    return super.lerpTo(b, t);
  }

  /// Çerçeveyi, çizgi kalınlığı kutunun İÇİNDE kalacak biçimde çizer; böylece
  /// dolgu ile çizgi arasında boşluk ya da taşma olmaz. Etiket boşluğu
  /// (gap) parametreleri bilinçli yok sayılır: etiket çerçevede çentik açmaz.
  @override
  void paint(
    Canvas canvas,
    Rect rect, {
    double? gapStart,
    double gapExtent = 0.0,
    double gapPercentage = 0.0,
    TextDirection? textDirection,
  }) {
    if (borderSide.style == BorderStyle.none) return;
    final rrect = borderRadius
        .resolve(textDirection)
        .toRRect(rect)
        .deflate(borderSide.width / 2);
    canvas.drawRRect(rrect, borderSide.toPaint());
  }

  @override
  bool operator ==(Object other) {
    if (identical(this, other)) return true;
    if (other.runtimeType != runtimeType) return false;
    return other is SoftInputBorder &&
        other.borderSide == borderSide &&
        other.borderRadius == borderRadius;
  }

  @override
  int get hashCode => Object.hash(borderSide, borderRadius);
}
