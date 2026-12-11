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

Future<_Source> _open(WidgetTester tester) async {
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
        home: Consumer(
          builder: (context, ref, _) => AsyncView<String>(
            value: ref.watch(provider),
            onRetry: () => ref.invalidate(provider),
            builder: Text.new,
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
}
