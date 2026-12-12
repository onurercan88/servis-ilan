import 'dart:io';
import 'dart:math' as math;
import 'dart:ui' as ui;

import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/core/theme/app_theme.dart';
import 'package:servis_ilan/features/search/filter_sheet.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/search_provider.dart';
import 'package:servis_ilan/shared/widgets/form_fields.dart';

/// Tema katmanı testleri: yazı tipi, WCAG kontrastı, değişken font ağırlığı,
/// Dynamic Type ve dokunma hedefleri.
///
/// Ayrıntılı kontrast tablosu için:
/// `flutter test test/theme_test.dart --dart-define=THEME_VERBOSE=true`

const _verbose = bool.fromEnvironment('THEME_VERBOSE');
const _fontPath = 'assets/fonts/Nunito-wght.ttf';

// --- WCAG 2.x kontrast yardımcıları ----------------------------------------

double _linear(double c) =>
    c <= 0.03928 ? c / 12.92 : math.pow((c + 0.055) / 1.055, 2.4).toDouble();

double _luminance(Color c) =>
    0.2126 * _linear(c.r) + 0.7152 * _linear(c.g) + 0.0722 * _linear(c.b);

/// Yarı saydam [fg] rengini [bg] üstüne bindirir.
Color _over(Color fg, Color bg) => Color.alphaBlend(fg, bg);

double _contrast(Color fg, Color bg) {
  final opaqueBg = _over(bg, const Color(0xFFFFFFFF));
  final a = _luminance(_over(fg, opaqueBg));
  final b = _luminance(opaqueBg);
  final hi = math.max(a, b);
  final lo = math.min(a, b);
  return (hi + 0.05) / (lo + 0.05);
}

class _Pair {
  const _Pair(this.name, this.fg, this.bg, this.min);
  final String name;
  final Color fg;
  final Color bg;
  final double min;
}

/// Bir temadaki başlıca renk çiftleri. Metin >= 4,5; arayüz bileşeni >= 3.
List<_Pair> _pairs(ThemeData t) {
  final s = t.colorScheme;
  final tones = t.extension<AppTones>()!;
  final page = t.scaffoldBackgroundColor;
  final card = t.cardTheme.color!;
  final dialog = t.dialogTheme.backgroundColor!;
  final input = t.inputDecorationTheme.fillColor!;
  final nav = t.navigationBarTheme.backgroundColor!;
  final snack = t.snackBarTheme.backgroundColor!;
  const text = 4.5;
  const comp = 3.0;

  // Bileşen sınırları: alan çerçevesi ve çip çerçevesi (seçilmemiş / seçili).
  final inputEdge = t.inputDecorationTheme.enabledBorder!.borderSide.color;
  final chipSide = t.chipTheme.side! as WidgetStateProperty<BorderSide?>;
  final chipEdge = chipSide.resolve(<WidgetState>{})!.color;
  final chipEdgeSelected = chipSide.resolve({WidgetState.selected})!.color;
  final chipFill = t.chipTheme.color!.resolve(<WidgetState>{})!;
  final chipFillSelected = t.chipTheme.color!.resolve({WidgetState.selected})!;
  final segmentedEdge = t.segmentedButtonTheme.style!.side!
      .resolve(<WidgetState>{})!
      .color;

  final surfaces = <String, Color>{
    'sayfa': page,
    'kart': card,
    'diyalog': dialog,
    'giriş dolgusu': input,
  };

  return [
    // Ana metin ve ikincil metin.
    for (final e in surfaces.entries) ...[
      _Pair('onSurface / ${e.key}', s.onSurface, e.value, text),
      _Pair('onSurfaceVariant / ${e.key}', s.onSurfaceVariant, e.value, text),
      // Bağlantı, TextButton ve OutlinedButton etiketi (primary).
      _Pair('primary (bağlantı) / ${e.key}', s.primary, e.value, text),
      _Pair('error (hata metni) / ${e.key}', s.error, e.value, text),
      // Arayüz bileşenleri.
      _Pair(
        'primary (odak halkası, anahtar) / ${e.key}',
        s.primary,
        e.value,
        comp,
      ),
      _Pair(
        'outline (onay kutusu, anahtar kenarı) / ${e.key}',
        s.outline,
        e.value,
        comp,
      ),
      // Bileşen sınırı (WCAG 1.4.11): dolgu tek başına yüzeyden ~1,1:1
      // ayrışır; alanı ve çipi çerçeve ayırt eder.
      _Pair('giriş çerçevesi / ${e.key}', inputEdge, e.value, comp),
      _Pair('çip çerçevesi (seçilmemiş) / ${e.key}', chipEdge, e.value, comp),
      _Pair(
        'çip çerçevesi (seçili) / ${e.key}',
        chipEdgeSelected,
        e.value,
        comp,
      ),
      _Pair('segment düğme çerçevesi / ${e.key}', segmentedEdge, e.value, comp),
    ],
    // Çerçeve, kendi dolgusunun üstünde de seçilebilmeli.
    _Pair('çip çerçevesi / çip dolgusu (seçilmemiş)', chipEdge, chipFill, comp),
    _Pair(
      'çip çerçevesi / çip dolgusu (seçili)',
      chipEdgeSelected,
      chipFillSelected,
      comp,
    ),
    _Pair(
      'onSurfaceVariant / çip (seçilmemiş)',
      s.onSurfaceVariant,
      t.chipTheme.color!.resolve(<WidgetState>{})!,
      text,
    ),
    _Pair(
      'onSurfaceVariant / seçili kap',
      s.onSurfaceVariant,
      s.secondaryContainer,
      text,
    ),
    _Pair(
      'primary (bağlantı) / seçili kap',
      s.primary,
      s.secondaryContainer,
      text,
    ),
    // Birincil düğme ve tonal kaplar.
    _Pair('onPrimary / primary (dolgulu düğme)', s.onPrimary, s.primary, text),
    _Pair(
      'onSecondaryContainer / secondaryContainer (seçili çip, gösterge)',
      s.onSecondaryContainer,
      s.secondaryContainer,
      text,
    ),
    _Pair(
      'onPrimaryContainer / primaryContainer',
      s.onPrimaryContainer,
      s.primaryContainer,
      text,
    ),
    _Pair(
      'onTertiaryContainer / tertiaryContainer',
      s.onTertiaryContainer,
      s.tertiaryContainer,
      text,
    ),
    _Pair('onTertiary / tertiary', s.onTertiary, s.tertiary, text),
    _Pair('onSecondary / secondary', s.onSecondary, s.secondary, text),
    _Pair('onError / error (rozet)', s.onError, s.error, text),
    _Pair(
      'onErrorContainer / errorContainer',
      s.onErrorContainer,
      s.errorContainer,
      text,
    ),
    // Durum etiketleri: pastel zemin üstünde koyu metin.
    _Pair(
      'durum: onay bekliyor',
      tones.pending.onContainer,
      tones.pending.container,
      text,
    ),
    _Pair(
      'durum: onaylandı',
      tones.approved.onContainer,
      tones.approved.container,
      text,
    ),
    _Pair(
      'durum: onaylanmadı',
      tones.rejected.onContainer,
      tones.rejected.container,
      text,
    ),
    _Pair(
      'durum: öne çıkan',
      tones.featured.onContainer,
      tones.featured.container,
      text,
    ),
    _Pair(
      'durum: WhatsApp',
      tones.whatsApp.onContainer,
      tones.whatsApp.container,
      text,
    ),
    _Pair('durum: hata', tones.error.onContainer, tones.error.container, text),
    _Pair('durum: bilgi', tones.info.onContainer, tones.info.container, text),
    _Pair(
      'durum: nötr',
      tones.neutral.onContainer,
      tones.neutral.container,
      text,
    ),
    // Alt gezinme.
    _Pair('gezinme etiketi (seçili) / çubuk', s.onSurface, nav, text),
    _Pair(
      'gezinme etiketi (seçilmemiş) / çubuk',
      s.onSurfaceVariant,
      nav,
      text,
    ),
    _Pair(
      'gezinme simgesi (seçili) / hap gösterge',
      s.onSecondaryContainer,
      s.secondaryContainer,
      comp,
    ),
    _Pair(
      'gezinme simgesi (seçilmemiş) / çubuk',
      s.onSurfaceVariant,
      nav,
      comp,
    ),
    // Anahtar, ilerleme çubuğu.
    _Pair(
      'anahtar başparmağı (kapalı) / iz',
      s.outline,
      s.surfaceContainerHighest,
      comp,
    ),
    _Pair('anahtar başparmağı (açık) / iz', s.onPrimary, s.primary, comp),
    _Pair('ilerleme / iz', s.primary, s.surfaceContainerHighest, comp),
    // Bildirim ve ipucu.
    _Pair(
      'bildirim metni / bildirim',
      t.snackBarTheme.contentTextStyle!.color!,
      snack,
      text,
    ),
    _Pair(
      'bildirim eylemi / bildirim',
      t.snackBarTheme.actionTextColor!,
      snack,
      text,
    ),
    _Pair(
      'ipucu metni / ipucu',
      t.tooltipTheme.textStyle!.color!,
      s.inverseSurface,
      text,
    ),
    // Logo: beyaz simge, mavi-lacivert geçiş.
    const _Pair(
      'logo simgesi / marka mavisi',
      Color(0xFFFFFFFF),
      AppColors.blue,
      text,
    ),
    const _Pair(
      'logo simgesi / marka lacivert',
      Color(0xFFFFFFFF),
      AppColors.navy,
      text,
    ),
    // Düz renkli düğmeler.
    const _Pair(
      'WhatsApp düğmesi',
      AppColors.onWhatsApp,
      AppColors.whatsApp,
      text,
    ),
    const _Pair(
      'öne çıkan (beyaz yazı)',
      AppColors.onFeatured,
      AppColors.featured,
      text,
    ),
  ];
}

// --- TTF okuma yardımcıları (değişken font ve Türkçe karakter kanıtı) -----

Map<String, int> _tables(ByteData bd, Uint8List data) {
  final count = bd.getUint16(4);
  return {
    for (var i = 0; i < count; i++)
      String.fromCharCodes(data.sublist(12 + i * 16, 16 + i * 16)): bd
          .getUint32(12 + i * 16 + 8),
  };
}

Set<int> _cmapCodepoints(Uint8List data) {
  final bd = ByteData.sublistView(data);
  final cmap = _tables(bd, data)['cmap']!;
  final chars = <int>{};
  final subtables = bd.getUint16(cmap + 2);
  for (var i = 0; i < subtables; i++) {
    final off = cmap + bd.getUint32(cmap + 4 + i * 8 + 4);
    final format = bd.getUint16(off);
    if (format == 4) {
      final seg = bd.getUint16(off + 6) ~/ 2;
      final endsAt = off + 14;
      final startsAt = endsAt + seg * 2 + 2;
      for (var k = 0; k < seg; k++) {
        final end = bd.getUint16(endsAt + k * 2);
        final start = bd.getUint16(startsAt + k * 2);
        if (start == 0xFFFF) continue;
        for (var c = start; c <= end; c++) {
          chars.add(c);
        }
      }
    } else if (format == 12) {
      final groups = bd.getUint32(off + 12);
      for (var g = 0; g < groups; g++) {
        final start = bd.getUint32(off + 16 + g * 12);
        final end = bd.getUint32(off + 20 + g * 12);
        for (var c = start; c <= end; c++) {
          chars.add(c);
        }
      }
    }
  }
  return chars;
}

/// fvar eksenleri: etiket -> (en az, varsayılan, en çok).
Map<String, (double, double, double)> _axes(Uint8List data) {
  final bd = ByteData.sublistView(data);
  final fvar = _tables(bd, data)['fvar'];
  if (fvar == null) return {};
  final axesOffset = bd.getUint16(fvar + 4);
  final count = bd.getUint16(fvar + 8);
  final size = bd.getUint16(fvar + 10);
  double fixed(int o) => bd.getInt32(o) / 65536;
  return {
    for (var i = 0; i < count; i++)
      String.fromCharCodes(
        data.sublist(
          fvar + axesOffset + i * size,
          fvar + axesOffset + i * size + 4,
        ),
      ): (
        fixed(fvar + axesOffset + i * size + 4),
        fixed(fvar + axesOffset + i * size + 8),
        fixed(fvar + axesOffset + i * size + 12),
      ),
  };
}

// --- Ölçüm / çizim yardımcıları ---------------------------------------------

const _sample = 'Hamburg ŞÇĞİıÖÜ servis ilanı';

double _width(TextStyle style, [String text = _sample]) {
  final painter = TextPainter(
    text: TextSpan(text: text, style: style),
    textDirection: TextDirection.ltr,
  )..layout();
  return painter.width;
}

/// Yazının toplam "mürekkep" yoğunluğu (beyaz zeminde siyah yazı).
Future<double> _ink(WidgetTester tester, TextStyle style) async {
  final key = GlobalKey();
  await tester.pumpWidget(
    Directionality(
      textDirection: TextDirection.ltr,
      child: Center(
        child: RepaintBoundary(
          key: key,
          child: Container(
            color: const Color(0xFFFFFFFF),
            padding: const EdgeInsets.all(8),
            child: Text(_sample, style: style),
          ),
        ),
      ),
    ),
  );
  late double total;
  await tester.runAsync(() async {
    final boundary =
        key.currentContext!.findRenderObject()! as RenderRepaintBoundary;
    final image = await boundary.toImage(pixelRatio: 2);
    final bytes = (await image.toByteData(format: ui.ImageByteFormat.rawRgba))!
        .buffer
        .asUint8List();
    var sum = 0.0;
    for (var i = 0; i < bytes.length; i += 4) {
      sum += (255 - bytes[i]) / 255;
    }
    total = sum;
  });
  return total;
}

TextStyle _nunito(FontWeight w) => TextStyle(
  fontFamily: AppTypography.fontFamily,
  fontSize: 20,
  fontWeight: w,
  color: const Color(0xFF000000),
);

void main() {
  late Uint8List fontBytes;

  setUpAll(() async {
    fontBytes = File(_fontPath).readAsBytesSync();
    // flutter test, pubspec'teki fontları otomatik yüklemez (Ahem kullanılır);
    // gerçek fontu uygulamadaki aile adıyla yüklüyoruz.
    final loader = FontLoader(AppTypography.fontFamily)
      ..addFont(Future.value(ByteData.sublistView(fontBytes)));
    await loader.load();
  });

  // ------------------------------------------------------------------------
  // (a) Yazı tipi
  // ------------------------------------------------------------------------
  group('Yazı tipi: Nunito', () {
    test('yazı tipi ve lisansı depoda, pubspec.yaml kaydı var', () {
      expect(File(_fontPath).existsSync(), isTrue);
      expect(File('assets/fonts/OFL.txt').existsSync(), isTrue);
      final pubspec = File('pubspec.yaml').readAsStringSync();
      expect(pubspec, contains('family: Nunito'));
      expect(pubspec, contains('asset: assets/fonts/Nunito-wght.ttf'));
    });

    for (final brightness in Brightness.values) {
      test('tüm metin rolleri Nunito kullanır (${brightness.name})', () {
        final theme = buildTheme(brightness);
        final roles = <String, TextStyle?>{
          'displayLarge': theme.textTheme.displayLarge,
          'displayMedium': theme.textTheme.displayMedium,
          'displaySmall': theme.textTheme.displaySmall,
          'headlineLarge': theme.textTheme.headlineLarge,
          'headlineMedium': theme.textTheme.headlineMedium,
          'headlineSmall': theme.textTheme.headlineSmall,
          'titleLarge': theme.textTheme.titleLarge,
          'titleMedium': theme.textTheme.titleMedium,
          'titleSmall': theme.textTheme.titleSmall,
          'bodyLarge': theme.textTheme.bodyLarge,
          'bodyMedium': theme.textTheme.bodyMedium,
          'bodySmall': theme.textTheme.bodySmall,
          'labelLarge': theme.textTheme.labelLarge,
          'labelMedium': theme.textTheme.labelMedium,
          'labelSmall': theme.textTheme.labelSmall,
        };
        roles.forEach((name, style) {
          expect(style, isNotNull, reason: name);
          expect(style!.fontFamily, 'Nunito', reason: name);
          // Sistem fontuna geri düşme tanımlı.
          expect(style.fontFamilyFallback, isNotEmpty, reason: name);
          // Harf aralığı normal, satır yüksekliği okunaklı.
          expect(style.letterSpacing, 0, reason: name);
          expect(style.height, inInclusiveRange(1.15, 1.45), reason: name);
          // fontVariations KULLANILMAZ: widget fontWeight ile kalınlaştırdığında
          // eksen değeri temadakinde kalıp sahte kalın çizilmesin.
          expect(style.fontVariations, isNull, reason: name);
        });
        // Başlıklar ağır, gövde w400-w500.
        expect(theme.textTheme.headlineMedium!.fontWeight, FontWeight.w800);
        expect(theme.textTheme.titleLarge!.fontWeight, FontWeight.w700);
        expect(theme.textTheme.bodyMedium!.fontWeight, FontWeight.w500);
        expect(theme.textTheme.bodyLarge!.fontWeight, FontWeight.w500);
      });
    }

    testWidgets('düğme, çip ve alan metinleri Nunito ile çizilir', (
      tester,
    ) async {
      await tester.pumpWidget(
        MaterialApp(
          theme: buildTheme(Brightness.light),
          home: Scaffold(
            body: Column(
              children: [
                FilledButton(onPressed: () {}, child: const Text('Ara')),
                TextButton(onPressed: () {}, child: const Text('Vazgeç')),
                const Chip(label: Text('İstanbul')),
                const TextField(
                  decoration: InputDecoration(labelText: 'Telefon'),
                ),
              ],
            ),
          ),
        ),
      );
      for (final label in ['Ara', 'Vazgeç', 'İstanbul', 'Telefon']) {
        final rich = tester.widget<RichText>(
          find
              .descendant(of: find.text(label), matching: find.byType(RichText))
              .first,
        );
        expect(rich.text.style?.fontFamily, 'Nunito', reason: label);
      }
      // Düğme etiketi ağır (w700).
      final button = tester.widget<RichText>(
        find
            .descendant(of: find.text('Ara'), matching: find.byType(RichText))
            .first,
      );
      expect(button.text.style?.fontWeight, FontWeight.w700);
    });

    test('Türkçe karakterlerin tamamı fontta var (cmap)', () {
      final chars = _cmapCodepoints(fontBytes);
      for (final ch in 'çğıİöşüÇĞÖŞÜ₺'.runes) {
        expect(chars, contains(ch), reason: String.fromCharCode(ch));
      }
      // Birleştirici nokta da var (kullanıcı verisinde i + U+0307 gelebilir).
      expect(chars, contains(0x0307));
    });

    test('Türkçe harfler Nunito ile çizilir (Ahem/tofu yedeği değil)', () {
      final style = _nunito(FontWeight.w400);
      // Ahem ya da eksik glif yedeğinde her karakter yazı boyu (20) genişliğinde
      // çıkardı; Nunito'da hiçbiri 20 değildir ve İ ile ı aynı glif değildir.
      for (final ch in 'çğıİöşüÇĞÖŞÜ'.split('')) {
        expect(_width(style, ch), isNot(closeTo(20, 0.01)), reason: ch);
      }
      expect(_width(style, 'ı'), isNot(closeTo(_width(style, 'İ'), 0.01)));
    });

    testWidgets('tema metni büyük/küçük harfe çevirmez (İ/ı korunur)', (
      tester,
    ) async {
      await tester.pumpWidget(
        MaterialApp(
          theme: buildTheme(Brightness.light),
          home: Scaffold(
            body: Column(
              children: [
                FilledButton(
                  onPressed: () {},
                  child: const Text('İş ilanı ıspanak'),
                ),
                OutlinedButton(
                  onPressed: () {},
                  child: const Text('Işık İğne'),
                ),
                FilterChip(
                  label: const Text('çığ'),
                  selected: true,
                  onSelected: (_) {},
                ),
              ],
            ),
          ),
        ),
      );
      expect(find.text('İş ilanı ıspanak'), findsOneWidget);
      expect(find.text('Işık İğne'), findsOneWidget);
      expect(find.text('çığ'), findsOneWidget);
    });
  });

  // ------------------------------------------------------------------------
  // (b) WCAG kontrastı
  // ------------------------------------------------------------------------
  group('WCAG kontrastı', () {
    for (final brightness in Brightness.values) {
      final theme = buildTheme(brightness);
      final pairs = _pairs(theme);

      for (final p in pairs) {
        test('${brightness.name}: ${p.name} >= ${p.min}:1', () {
          final ratio = _contrast(p.fg, p.bg);
          expect(
            ratio,
            greaterThanOrEqualTo(p.min),
            reason: '${p.name}: ${ratio.toStringAsFixed(2)}:1',
          );
        });
      }

      test('${brightness.name}: ayrıntılı kontrast tablosu', () {
        if (!_verbose) return;
        final b = StringBuffer('\n=== ${brightness.name} ===\n');
        for (final p in pairs) {
          b.writeln(
            '${_contrast(p.fg, p.bg).toStringAsFixed(2).padLeft(6)}  '
            '(en az ${p.min})  ${p.name}',
          );
        }
        // ignore: avoid_print
        print(b);
      });
    }

    test('öne çıkan düz renk açık yüzeyde metin/simge olarak 4,5:1', () {
      final light = buildTheme(Brightness.light);
      for (final bg in [
        light.cardTheme.color!,
        light.scaffoldBackgroundColor,
      ]) {
        expect(_contrast(AppColors.featured, bg), greaterThanOrEqualTo(4.5));
      }
    });

    test('hesap yardımcısı bilinen değerleri verir', () {
      expect(
        _contrast(const Color(0xFF000000), const Color(0xFFFFFFFF)),
        closeTo(21, 0.001),
      );
      expect(
        _contrast(const Color(0xFFFFFFFF), const Color(0xFFFFFFFF)),
        closeTo(1, 0.001),
      );
      // #767676 beyaz üstünde WCAG'nin bilinen sınır örneği (4,54:1).
      expect(
        _contrast(const Color(0xFF767676), const Color(0xFFFFFFFF)),
        closeTo(4.54, 0.01),
      );
    });
  });

  // ------------------------------------------------------------------------
  // (c) Değişken font: FontWeight gerçekten çiziliyor mu?
  // ------------------------------------------------------------------------
  group('Değişken font ağırlığı', () {
    test('dosya wght eksenli değişken fonttur (200-1000, varsayılan 200)', () {
      final axes = _axes(fontBytes);
      expect(axes.keys, contains('wght'));
      final (min, def, max) = axes['wght']!;
      expect(min, 200);
      expect(def, 200);
      expect(max, 1000);
    });

    test('FontWeight genişliği w300..w900 arasında kesin artar; w100=w200', () {
      final w = <int, double>{
        for (var v = 100; v <= 900; v += 100)
          v: _width(_nunito(FontWeight.values[v ~/ 100 - 1])),
      };
      expect(
        w[100],
        closeTo(w[200]!, 0.001),
        reason: 'w100 eksen alt sınırına (200) kenetlenir',
      );
      for (var v = 200; v < 900; v += 100) {
        expect(w[v + 100]!, greaterThan(w[v]!), reason: 'w${v + 100} > w$v');
      }
    });

    test('FontWeight, wght eksenine 1:1 eşlenir (FontVariation ile aynı)', () {
      for (final v in [300, 400, 500, 700, 800, 900]) {
        final byWeight = _width(_nunito(FontWeight.values[v ~/ 100 - 1]));
        final byAxis = _width(
          TextStyle(
            fontFamily: 'Nunito',
            fontSize: 20,
            fontVariations: [FontVariation('wght', v.toDouble())],
          ),
        );
        expect(byWeight, closeTo(byAxis, 0.01), reason: 'wght=$v');
      }
    });

    testWidgets('çizilen yazının koyuluğu ağırlıkla birlikte artar', (
      tester,
    ) async {
      final ink = <int, double>{};
      for (final v in [300, 400, 500, 600, 700, 800, 900]) {
        ink[v] = await _ink(tester, _nunito(FontWeight.values[v ~/ 100 - 1]));
      }
      for (final v in [300, 400, 500, 600, 700, 800]) {
        expect(
          ink[v + 100]!,
          greaterThan(ink[v]! * 1.03),
          reason: 'w${v + 100} w$v kadar/üzerinde koyu',
        );
      }
      // w800 en az w400'ün 1,5 katı mürekkep: yalnızca "biraz kalın" değil.
      expect(ink[800]!, greaterThan(ink[400]! * 1.5));
    });

    test(
      'tema başlık ve gövde stilleri gerçekten farklı genişlikte çizilir',
      () {
        final t = buildTheme(Brightness.light).textTheme;
        double w(TextStyle s) => _width(s.copyWith(fontSize: 18));
        // Aynı boyutta: gövde (w500) < başlık (w700) < en ağır (w800).
        expect(w(t.bodyMedium!), lessThan(w(t.titleSmall!)));
        expect(w(t.titleSmall!), lessThan(w(t.headlineMedium!)));
        // Bir widget fontWeight ile kalınlaştırırsa tema eksenine takılmaz.
        expect(
          w(t.bodyMedium!.copyWith(fontWeight: FontWeight.w800)),
          greaterThan(w(t.bodyMedium!)),
        );
        expect(
          w(t.bodyMedium!.copyWith(fontWeight: FontWeight.w800)),
          closeTo(w(t.headlineMedium!), 0.01),
        );
      },
    );
  });

  // ------------------------------------------------------------------------
  // Biçim, gölge ve boyutlar
  // ------------------------------------------------------------------------
  group('Şekil ve gölge', () {
    test('yarıçaplar tasarım yönüne uyar', () {
      expect(AppRadius.card, inInclusiveRange(20, 24));
      expect(AppRadius.input, 16);
      expect(AppRadius.dialog, 24);
      expect(AppRadius.sheet, 28);
      for (final brightness in Brightness.values) {
        final t = buildTheme(brightness);
        final card = t.cardTheme.shape! as RoundedRectangleBorder;
        expect(card.borderRadius, AppRadius.cardBorder);
        // Sert kart kenarlığı yok.
        expect(card.side, BorderSide.none);
        expect(
          (t.dialogTheme.shape! as RoundedRectangleBorder).borderRadius,
          AppRadius.dialogBorder,
        );
        expect(
          (t.bottomSheetTheme.shape! as RoundedRectangleBorder).borderRadius,
          AppRadius.sheetBorder,
        );
        // Giriş çerçevesi "outline" düzeninde değildir: yüzen etiket dolgunun
        // içinde kalır, çerçeve çizgisine oturmaz.
        final input = t.inputDecorationTheme.enabledBorder! as SoftInputBorder;
        expect(input.borderRadius, AppRadius.inputBorder);
        expect(input.isOutline, isFalse);
        expect(t.inputDecorationTheme.border, isA<SoftInputBorder>());
        expect(t.inputDecorationTheme.focusedBorder, isA<SoftInputBorder>());
        expect(t.inputDecorationTheme.errorBorder, isA<SoftInputBorder>());
        expect(t.navigationBarTheme.indicatorShape, isA<StadiumBorder>());
        expect(t.chipTheme.shape, isA<StadiumBorder>());
        for (final style in [
          t.filledButtonTheme.style!,
          t.outlinedButtonTheme.style!,
          t.textButtonTheme.style!,
        ]) {
          expect(style.shape!.resolve({}), isA<StadiumBorder>());
        }
      }
    });

    test('açık temada yumuşak gölge, koyu temada gölge yok', () {
      final light = AppShadows.card(Brightness.light);
      expect(light, isNotEmpty);
      final main = light.first;
      expect(main.blurRadius, inInclusiveRange(16, 24));
      expect(main.offset.dy, inInclusiveRange(4, 8));
      expect(main.color.a, inInclusiveRange(0.05, 0.08));
      expect(AppShadows.card(Brightness.dark), isEmpty);
      expect(AppShadows.floating(Brightness.dark), isEmpty);
      expect(AppShadows.floating(Brightness.light), isNotEmpty);
      // Koyu temada kart, sayfadan bir ton açık yüzeydir; saf siyah yok.
      final dark = buildTheme(Brightness.dark);
      expect(
        _luminance(dark.cardTheme.color!),
        greaterThan(_luminance(dark.scaffoldBackgroundColor)),
      );
      expect(dark.scaffoldBackgroundColor, isNot(const Color(0xFF000000)));
      expect(dark.cardTheme.elevation, 0);
    });

    test('tonal eklenti her iki temada kayıtlı', () {
      for (final brightness in Brightness.values) {
        final t = buildTheme(brightness);
        expect(
          t.extension<AppTones>(),
          brightness == Brightness.dark ? AppTones.dark : AppTones.light,
        );
      }
    });

    test('eski AppColors adları derlenmeye devam eder', () {
      // Değerler yumuşatıldı; alan adları korunur.
      const old = [
        AppColors.navy,
        AppColors.blue,
        AppColors.whatsApp,
        AppColors.featured,
        AppColors.lightBackground,
        AppColors.darkBackground,
        AppColors.darkSurface,
      ];
      expect(old, hasLength(7));
      expect(
        buildTheme(Brightness.light).scaffoldBackgroundColor,
        AppColors.lightBackground,
      );
      expect(
        buildTheme(Brightness.dark).scaffoldBackgroundColor,
        AppColors.darkBackground,
      );
    });
  });

  // ------------------------------------------------------------------------
  // Dokunma hedefleri ve Dynamic Type
  // ------------------------------------------------------------------------
  group('Boyutlar', () {
    Widget app(Brightness brightness, {double scale = 1}) => MaterialApp(
      theme: buildTheme(brightness),
      builder: (context, child) => MediaQuery(
        data: MediaQuery.of(context)
            .copyWith(textScaler: TextScaler.linear(scale)),
        child: child!,
      ),
      home: Scaffold(
        appBar: AppBar(
          title: const Text('Servisçiler Burada: personel servisi ilanları'),
        ),
        bottomNavigationBar: NavigationBar(
          selectedIndex: 0,
          onDestinationSelected: (_) {},
          destinations: const [
            NavigationDestination(
              icon: Icon(Icons.home_outlined),
              label: 'Ana sayfa',
            ),
            NavigationDestination(
              icon: Icon(Icons.favorite_border),
              label: 'Favoriler',
            ),
            NavigationDestination(
              icon: Icon(Icons.person_outline),
              label: 'Profil',
            ),
          ],
        ),
        body: ListView(
          padding: const EdgeInsets.all(AppSpacing.page),
          children: [
            Card(
              child: Padding(
                padding: const EdgeInsets.all(18),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    const Text('Şişli Kadıköy personel servisi'),
                    Wrap(
                      spacing: 8,
                      children: [
                        for (final (label, tone) in [
                          ('Onay bekliyor', AppTones.light.pending),
                          ('Onaylanmadı', AppTones.light.rejected),
                          ('Öne çıkan', AppTones.light.featured),
                        ])
                          Container(
                            padding: const EdgeInsets.symmetric(
                              horizontal: 10,
                              vertical: 5,
                            ),
                            decoration: BoxDecoration(
                              color: tone.container,
                              borderRadius: AppRadius.pillBorder,
                            ),
                            child: Text(
                              label,
                              style: TextStyle(color: tone.onContainer),
                            ),
                          ),
                      ],
                    ),
                  ],
                ),
              ),
            ),
            const SizedBox(height: 12),
            const TextField(
              decoration: InputDecoration(
                labelText: 'Telefon numarası',
                errorText: 'Geçerli bir numara girin',
              ),
            ),
            const SizedBox(height: 12),
            FilledButton(onPressed: () {}, child: const Text('İlanı yayınla')),
            const SizedBox(height: 8),
            OutlinedButton(onPressed: () {}, child: const Text('Vazgeç')),
            TextButton(onPressed: () {}, child: const Text('Daha sonra')),
            Wrap(
              spacing: 8,
              children: [
                ChoiceChip(
                  label: const Text('İstanbul'),
                  selected: true,
                  onSelected: (_) {},
                ),
                FilterChip(
                  label: const Text('Minibüs'),
                  selected: false,
                  onSelected: (_) {},
                ),
              ],
            ),
            const SwitchListTile(
              title: Text('Arama izni'),
              subtitle: Text('Telefonla aranabilirim'),
              value: true,
              onChanged: null,
            ),
            CheckboxListTile(
              title: const Text('Koşulları kabul ediyorum'),
              value: true,
              onChanged: (_) {},
            ),
            const ListTile(
              title: Text('Ayarlar'),
              subtitle: Text('Hesap ve bildirimler'),
              trailing: Icon(Icons.chevron_right),
            ),
          ],
        ),
      ),
    );

    for (final brightness in Brightness.values) {
      testWidgets('Dynamic Type x2: taşma olmaz (${brightness.name})', (
        tester,
      ) async {
        tester.view.physicalSize = const Size(360 * 2, 800 * 2);
        tester.view.devicePixelRatio = 2;
        addTearDown(tester.view.reset);
        await tester.pumpWidget(app(brightness, scale: 2));
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
      });
    }

    testWidgets('düğme ve çip dokunma hedefleri >= 44x44', (tester) async {
      tester.view.physicalSize = const Size(360 * 2, 800 * 2);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);
      await tester.pumpWidget(app(Brightness.light));
      await tester.pumpAndSettle();
      for (final finder in [
        find.widgetWithText(FilledButton, 'İlanı yayınla'),
        find.widgetWithText(OutlinedButton, 'Vazgeç'),
        find.widgetWithText(TextButton, 'Daha sonra'),
        find.widgetWithText(ChoiceChip, 'İstanbul'),
        find.widgetWithText(FilterChip, 'Minibüs'),
      ]) {
        final size = tester.getSize(finder);
        expect(
          size.height,
          greaterThanOrEqualTo(44),
          reason: finder.toString(),
        );
        expect(size.width, greaterThanOrEqualTo(44), reason: finder.toString());
      }
      final nav = tester.getSize(find.byType(NavigationBar));
      expect(nav.height, greaterThanOrEqualTo(44));
    });
  });

  // ------------------------------------------------------------------------
  // Alan ve çip düzeni
  // ------------------------------------------------------------------------
  group('Alan ve çip düzeni', () {
    for (final brightness in Brightness.values) {
      testWidgets('dolu alanda yüzen etiket dolgunun içinde kalır; çerçevede çentik, '
          'başlığa sokulma yok (${brightness.name})', (tester) async {
        tester.view.physicalSize = const Size(390 * 2, 844 * 2);
        tester.view.devicePixelRatio = 2;
        addTearDown(tester.view.reset);
        await tester.pumpWidget(
          MaterialApp(
            theme: buildTheme(brightness),
            home: Scaffold(
              body: ListView(
                padding: const EdgeInsets.all(AppSpacing.page),
                children: [
                  const FieldLabel('Nereden?'),
                  PickerField(label: 'İl', value: 'İstanbul', onTap: () {}),
                  const SizedBox(height: AppSpacing.lg),
                  TextFormField(
                    initialValue: '0500 000 00 01',
                    decoration: const InputDecoration(
                      labelText: 'Cep telefonu',
                    ),
                  ),
                  const SizedBox(height: AppSpacing.lg),
                  // Boş alan: etiket yer tutucu olarak içeride durur.
                  PickerField(label: 'İlçe', value: null, onTap: () {}),
                ],
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        final heading = tester.getRect(find.text('Nereden?'));
        for (final label in ['İl', 'Cep telefonu', 'İlçe']) {
          final field = tester.getRect(
            find
                .ancestor(
                  of: find.text(label),
                  matching: find.byType(InputDecorator),
                )
                .first,
          );
          final text = tester.getRect(find.text(label));
          // Etiketin tamamı dolgu kutusunun içinde (çizgi kalınlığı payıyla).
          expect(text.top, greaterThanOrEqualTo(field.top + 1), reason: label);
          expect(text.bottom, lessThanOrEqualTo(field.bottom), reason: label);
          expect(
            text.left,
            greaterThanOrEqualTo(field.left + 1),
            reason: label,
          );
          expect(text.right, lessThanOrEqualTo(field.right), reason: label);
        }
        // Başlık ile ilk alanın üst kenarı arasında FieldLabel'ın boşluğu var;
        // etiket o boşluğa taşmaz.
        final firstField = tester.getRect(
          find
              .ancestor(
                of: find.text('İl'),
                matching: find.byType(InputDecorator),
              )
              .first,
        );
        expect(
          firstField.top - heading.bottom,
          greaterThanOrEqualTo(AppSpacing.sm - 1),
        );
        expect(
          tester.getRect(find.text('İl')).top,
          greaterThan(firstField.top),
        );
      });
    }

    testWidgets(
      'çip satırları arasındaki görünür boşluk yatay boşluğa yakın; dokunma '
      'hedefleri >= 44',
      (tester) async {
        tester.view.physicalSize = const Size(390 * 2, 844 * 2);
        tester.view.devicePixelRatio = 2;
        addTearDown(tester.view.reset);
        await tester.pumpWidget(
          MaterialApp(
            theme: buildTheme(Brightness.light),
            home: Scaffold(
              body: Padding(
                padding: const EdgeInsets.all(AppSpacing.page),
                child: SingleChips<int>(
                  values: List.generate(12, (i) => i),
                  labelOf: (i) => 'Seçenek ${i + 1}',
                  selected: 2,
                  onChanged: (_) {},
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        final chips = find.byType(ChoiceChip);
        final tops = <double>{
          for (final e in chips.evaluate())
            tester.getTopLeft(find.byWidget(e.widget)).dy,
        }.toList()..sort();
        expect(tops.length, greaterThanOrEqualTo(3), reason: 'satırlar');
        final first = chips.first;
        expect(
          tester.getSize(first).height,
          greaterThanOrEqualTo(44),
          reason: 'dokunma hedefi',
        );
        // Görünen hap: ChoiceChip içindeki ilk Material.
        final visible = tester.getSize(
          find.descendant(of: first, matching: find.byType(Material)).first,
        );
        final pitch = tops[1] - tops[0];
        final verticalGap = pitch - visible.height;
        expect(verticalGap, greaterThanOrEqualTo(0), reason: 'çakışma yok');
        // Yatay aralık 8; dikey görünür aralık onun 1,5 katını (12) aşmaz.
        expect(
          verticalGap,
          lessThanOrEqualTo(AppSpacing.sm * 1.5),
          reason: 'dikey boşluk: $verticalGap',
        );
        // Dokunma hedefleri bitişik: satır adımı hedef yüksekliğinden büyük değil.
        expect(pitch, lessThanOrEqualTo(tester.getSize(first).height + 0.5));
      },
    );

    testWidgets('büyük yazıda çip satırları birbirine yapışmaz (yazı ×2)', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(390 * 2, 844 * 2);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);
      await tester.pumpWidget(
        MaterialApp(
          theme: buildTheme(Brightness.light),
          builder: (context, child) => MediaQuery(
            data: MediaQuery.of(context)
                .copyWith(textScaler: const TextScaler.linear(2)),
            child: child!,
          ),
          home: Scaffold(
            body: Padding(
              padding: const EdgeInsets.all(AppSpacing.page),
              child: SingleChips<int>(
                values: List.generate(6, (i) => i),
                labelOf: (i) => 'Seçenek numara ${i + 1}',
                selected: 2,
                onChanged: (_) {},
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      final rects = [
        for (final e in find.byType(ChoiceChip).evaluate())
          tester.getRect(find.byWidget(e.widget)),
      ]..sort((a, b) => a.top.compareTo(b.top));
      expect(rects.length, 6);
      for (var i = 1; i < rects.length; i++) {
        // Aynı satırdaki çipler yan yana, farklı satırdakiler alt alta durur;
        // alt alta olanların arasında en az yatay aralık kadar boşluk kalır.
        if (rects[i].top > rects[i - 1].bottom - 1) {
          expect(
            rects[i].top - rects[i - 1].bottom,
            greaterThanOrEqualTo(AppSpacing.sm - 0.5),
            reason: 'satır $i: çipler birbirine yapışmış',
          );
        }
      }
    });

    for (final (scale, stacked) in [(1.0, false), (2.0, true)]) {
      testWidgets('filtre sayfası alt çubuğu: yazı ×$scale → '
          '${stacked ? 'düğmeler alt alta' : 'yan yana'}', (tester) async {
        tester.view.physicalSize = const Size(390 * 2, 844 * 2);
        tester.view.devicePixelRatio = 2;
        addTearDown(tester.view.reset);
        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              searchResultsProvider.overrideWith((ref) async => <Listing>[]),
            ],
            child: MaterialApp(
              theme: buildTheme(Brightness.light),
              builder: (context, child) => MediaQuery(
                data: MediaQuery.of(context)
                    .copyWith(textScaler: TextScaler.linear(scale)),
                child: child!,
              ),
              home: const Scaffold(body: FilterSheet()),
            ),
          ),
        );
        await tester.pumpAndSettle();

        final button = find.widgetWithText(FilledButton, '0 ilanı göster');
        final clear = find.widgetWithText(TextButton, 'Temizle');
        expect(button, findsOneWidget);
        expect(clear, findsOneWidget);
        // Birincil düğme etiketi tek satırda kalır: iki satıra bölünürse
        // hapın yuvarlak ucuna taşardı.
        final label = find.descendant(
          of: button,
          matching: find.text('0 ilanı göster'),
        );
        expect(
          tester.getSize(label).height,
          lessThan(16 * scale * 1.6),
          reason: 'etiket tek satır',
        );
        final b = tester.getRect(button);
        final c = tester.getRect(clear);
        if (stacked) {
          expect(c.top, greaterThanOrEqualTo(b.bottom - 0.5));
          expect(b.width, greaterThan(390 * 0.8), reason: 'tam genişlik');
        } else {
          expect(c.right, lessThanOrEqualTo(b.left + 0.5));
          expect((c.center.dy - b.center.dy).abs(), lessThan(2));
        }
        expect(tester.takeException(), isNull);
      });
    }
  });
}
