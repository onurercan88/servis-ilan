import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/providers/listing_providers.dart';
import 'package:servis_ilan/shared/widgets/common.dart';

const _offline = AppException('Bağlantı kurulamadı.');

/// Her istek, testin sonuçlandıracağı bir [Completer] bekler.
class _Source {
  final requests = <Completer<String>>[];

  Completer<String> get last => requests.last;
}

/// [AsyncView]'in üstündeki ekranı yeniden çizdirmek ve [AsyncView.dataKey]
/// değerini değiştirmek için.
class _Outside {
  final key = ValueNotifier<Object?>(null);
  final rebuilds = ValueNotifier<int>(0);

  void rebuild() => rebuilds.value++;
}

Future<_Source> _open(WidgetTester tester, [_Outside? around]) async {
  final outside = around ?? _Outside();
  final source = _Source();
  final provider = FutureProvider<String>((ref) {
    ref.watch(dataRevisionProvider);
    final request = Completer<String>();
    source.requests.add(request);
    return request.future;
  });

  await tester.pumpWidget(
    ProviderScope(
      retry: (_, _) => null,
      child: MaterialApp(
        home: ListenableBuilder(
          listenable: Listenable.merge([outside.key, outside.rebuilds]),
          builder: (context, _) => Consumer(
            builder: (context, ref, _) => AsyncView<String>(
              value: ref.watch(provider),
              dataKey: outside.key.value,
              onRetry: () => ref.invalidate(provider),
              builder: Text.new,
            ),
          ),
        ),
      ),
    ),
  );
  return source;
}

Finder get _spinner => find.byType(CircularProgressIndicator);

void main() {
  testWidgets('verisiz hatada "Tekrar dene" yükleme göstergesi çıkarır', (
    tester,
  ) async {
    final source = await _open(tester);
    expect(_spinner, findsOneWidget);
    source.last.completeError(_offline);
    await tester.pump();
    expect(find.text(_offline.message), findsOneWidget);
    expect(_spinner, findsNothing);

    await tester.tap(find.text('Tekrar dene'));
    await tester.pump();
    expect(_spinner, findsOneWidget);
    expect(find.text(_offline.message), findsNothing);

    // Yeniden deneme de başarısız olursa hata geri gelir.
    source.last.completeError(_offline);
    await tester.pump();
    expect(_spinner, findsNothing);
    expect(find.text('Tekrar dene'), findsOneWidget);

    // Kısa bekleme dolana kadar düğme kapalıdır (ayrıntısı aşağıdaki testte).
    await tester.pump(const Duration(seconds: 3));
    await tester.tap(find.text('Tekrar dene'));
    await tester.pump();
    expect(_spinner, findsOneWidget);
    source.last.complete('veri');
    await tester.pump();
    expect(find.text('veri'), findsOneWidget);
    expect(_spinner, findsNothing);
  });

  testWidgets('verisiz hatada girdi değişince yükleme göstergesi çıkar', (
    tester,
  ) async {
    final source = await _open(tester);
    source.last.completeError(_offline);
    await tester.pump();
    expect(find.text(_offline.message), findsOneWidget);

    ProviderScope.containerOf(tester.element(find.byType(AsyncView<String>)))
        .read(dataRevisionProvider.notifier)
        .bump();
    await tester.pump();
    expect(_spinner, findsOneWidget);
    expect(find.text(_offline.message), findsNothing);

    source.last.complete('veri');
    await tester.pump();
    expect(find.text('veri'), findsOneWidget);
  });

  testWidgets('veri varken yenileme göstergesiz sürer, eski veri kalır', (
    tester,
  ) async {
    final source = await _open(tester);
    source.last.complete('eski');
    await tester.pump();
    expect(find.text('eski'), findsOneWidget);

    ProviderScope.containerOf(tester.element(find.byType(AsyncView<String>)))
        .read(dataRevisionProvider.notifier)
        .bump();
    await tester.pump();
    expect(find.text('eski'), findsOneWidget);
    expect(_spinner, findsNothing);

    source.last.completeError(_offline);
    await tester.pump();
    expect(find.text('eski'), findsOneWidget);
    expect(find.text(_offline.message), findsNothing);
  });

  /// "Tekrar dene" düğmesinin dokunulabilir olup olmadığı.
  bool retryEnabled(WidgetTester tester) =>
      tester
          .widget<FilledButton>(
            find.widgetWithText(FilledButton, 'Tekrar dene'),
          )
          .onPressed !=
      null;

  testWidgets('"Tekrar dene" ardışık basışta yeni istek atmaz', (tester) async {
    final source = await _open(tester);
    source.last.completeError(_offline);
    await tester.pump();
    expect(source.requests, hasLength(1));

    // Aynı karede art arda dokunuş tek yeniden istek olur.
    for (var i = 0; i < 10; i++) {
      await tester.tap(find.text('Tekrar dene'));
    }
    await tester.pump();
    expect(source.requests, hasLength(2));

    // Hata hemen dönse de düğme kısa süre kapalıdır.
    source.last.completeError(_offline);
    await tester.pump();
    expect(retryEnabled(tester), isFalse);
    await tester.tap(find.text('Tekrar dene'), warnIfMissed: false);
    await tester.pump(const Duration(milliseconds: 500));
    expect(source.requests, hasLength(2));

    await tester.pump(const Duration(seconds: 2));
    expect(retryEnabled(tester), isTrue);
    await tester.tap(find.text('Tekrar dene'));
    await tester.pump();
    expect(source.requests, hasLength(3));
  });

  const busy = AppException(
    'Çok fazla deneme yaptınız.',
    code: 'rate_limited',
    retryAfter: Duration(seconds: 10),
  );

  const waitNote = 'Sunucu biraz beklemenizi istedi';

  testWidgets('sunucu bekleme süresi hata görüldüğü anda başlar', (
    tester,
  ) async {
    final source = await _open(tester);
    source.last.completeError(busy);
    await tester.pump();

    // Kullanıcı düğmeye basmadan da düğme kapalıdır ve nedeni yazılıdır.
    expect(retryEnabled(tester), isFalse);
    expect(find.textContaining(waitNote), findsOneWidget);
    await tester.tap(find.text('Tekrar dene'), warnIfMissed: false);
    await tester.pump(const Duration(seconds: 9));
    expect(retryEnabled(tester), isFalse);
    expect(source.requests, hasLength(1), reason: 'erken dokunuş istek atmaz');

    await tester.pump(const Duration(seconds: 1));
    expect(retryEnabled(tester), isTrue);
    expect(find.textContaining(waitNote), findsNothing);
    await tester.tap(find.text('Tekrar dene'));
    await tester.pump();
    expect(source.requests, hasLength(2));
  });

  testWidgets('bekleme basılan eski hatadan değil gelen yeni hatadan alınır', (
    tester,
  ) async {
    const longBusy = AppException(
      'Çok fazla deneme yaptınız.',
      code: 'rate_limited',
      retryAfter: Duration(seconds: 30),
    );
    final source = await _open(tester);
    // İlk hata ağ hatasıdır (sunucu süre bildirmedi); dokunulur.
    source.last.completeError(_offline);
    await tester.pump();
    expect(retryEnabled(tester), isTrue);
    await tester.tap(find.text('Tekrar dene'));
    await tester.pump();

    // Yanıt 429 + Retry-After: kısa (2 sn) dokunuş koruması yerine sunucunun
    // süresi uygulanır.
    source.last.completeError(longBusy);
    await tester.pump();
    expect(retryEnabled(tester), isFalse);
    await tester.pump(const Duration(seconds: 29));
    expect(retryEnabled(tester), isFalse);
    await tester.pump(const Duration(seconds: 1));
    expect(retryEnabled(tester), isTrue);
  });

  testWidgets('yeniden çizim sunucu bekleme süresini uzatmaz', (tester) async {
    final outside = _Outside();
    final source = await _open(tester, outside);
    source.last.completeError(busy);
    await tester.pump();

    await tester.pump(const Duration(seconds: 6));
    outside.rebuild();
    await tester.pump();
    expect(retryEnabled(tester), isFalse);

    // Süre ilk görülmeden 10 sn sonra biter; çizim sayısı süreyi kaydırmaz.
    await tester.pump(const Duration(seconds: 4));
    expect(retryEnabled(tester), isTrue);
  });

  testWidgets('hata değişince sunucu bekleme süresi yeniden başlar', (
    tester,
  ) async {
    final source = await _open(tester);
    source.last.completeError(busy);
    await tester.pump();
    await tester.pump(const Duration(seconds: 10));
    await tester.tap(find.text('Tekrar dene'));
    await tester.pump();

    // Yeni 429: aynı süre bu hatanın görüldüğü andan yeniden sayılır.
    source.last.completeError(busy);
    await tester.pump();
    expect(retryEnabled(tester), isFalse);
    await tester.pump(const Duration(seconds: 9));
    expect(retryEnabled(tester), isFalse);
    await tester.pump(const Duration(seconds: 1));
    expect(retryEnabled(tester), isTrue);
  });

  testWidgets('girdi (dataKey) değişince bekleme iptal olur', (tester) async {
    final outside = _Outside();
    final source = await _open(tester, outside);
    source.last.completeError(busy);
    await tester.pump();
    expect(retryEnabled(tester), isFalse);

    // Kullanıcı başka bir filtre seçti: eski girdinin bekleme süresi yeni
    // girdiyi tutmaz.
    outside.key.value = 'baska-filtre';
    await tester.pump();
    expect(retryEnabled(tester), isTrue);
    expect(find.textContaining(waitNote), findsNothing);
    await tester.tap(find.text('Tekrar dene'));
    await tester.pump();
    expect(source.requests, hasLength(2));
  });

  testWidgets('sunucu süre bildirmediyse düğme kısa süre kapalı kalır, not '
      'yazılmaz', (tester) async {
    final source = await _open(tester);
    source.last.completeError(_offline);
    await tester.pump();
    expect(retryEnabled(tester), isTrue);
    expect(find.textContaining(waitNote), findsNothing);

    await tester.tap(find.text('Tekrar dene'));
    await tester.pump();
    source.last.completeError(_offline);
    await tester.pump();
    expect(retryEnabled(tester), isFalse);
    expect(find.textContaining(waitNote), findsNothing);
  });
}
