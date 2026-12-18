// Arama kutusu ve filtre sayfası her tuş vuruşunda istek atmaz; eski yanıt
// yenisini ezmez, eski istek yarıda kesilir.
import 'dart:async';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/core/theme/app_theme.dart';
import 'package:servis_ilan/features/search/search_screen.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/repository_providers.dart';
import 'package:servis_ilan/providers/search_provider.dart';
import 'package:servis_ilan/repositories/api/api_listing_repositories.dart';
import 'package:servis_ilan/repositories/search_repository.dart';
import 'package:servis_ilan/services/api_client.dart';
import 'package:servis_ilan/services/token_storage.dart';

import 'helpers.dart';

/// Gelen her aramayı kaydeder; sonucu testin verdiği [Completer] belirler.
class _RecordingSearch implements SearchRepository {
  final calls = <SearchFilter>[];
  final _gates = <Completer<List<Listing>>>[];

  /// Doluysa her arama beklemeden bu sonucu döner.
  List<Listing>? instant = const [];

  @override
  Future<List<Listing>> search(SearchFilter filter) {
    calls.add(filter);
    final instantly = instant;
    if (instantly != null) return Future.value(instantly);
    final gate = Completer<List<Listing>>();
    _gates.add(gate);
    return gate.future;
  }

  void complete(int index, List<Listing> result) =>
      _gates[index].complete(result);
}

/// Sonuçları izleyen (böylece sağlayıcıları canlı tutan) en küçük ağaç.
Future<ProviderContainer> _mount(
  WidgetTester tester,
  SearchRepository search,
) async {
  await tester.pumpWidget(
    ProviderScope(
      retry: (_, _) => null,
      overrides: [searchRepositoryProvider.overrideWithValue(search)],
      child: Consumer(
        builder: (context, ref, _) {
          ref.watch(searchResultsProvider);
          return const SizedBox();
        },
      ),
    ),
  );
  await tester.pump();
  return ProviderScope.containerOf(tester.element(find.byType(Consumer)));
}

void _type(ProviderContainer container, String text) {
  container
      .read(searchFilterProvider.notifier)
      .update(container.read(searchFilterProvider).copyWith(query: text));
}

void main() {
  const step = Duration(milliseconds: 100);

  group('sağlayıcı', () {
    testWidgets('hızlı yazma tek istek atar; yazma durunca aranır', (
      tester,
    ) async {
      final search = _RecordingSearch();
      final container = await _mount(tester, search);
      expect(search.calls, hasLength(1), reason: 'açılıştaki ilk arama');

      for (final text in ['i', 'is', 'ist', 'ista', 'istan']) {
        _type(container, text);
        await tester.pump(step);
      }
      // Beş tuş vuruşu, yarım saniye: tuşlar arası bekleme dolmadı.
      expect(search.calls, hasLength(1));

      await tester.pump(searchDebounce);
      expect(search.calls, hasLength(2));
      expect(search.calls.last.query, 'istan');
    });

    testWidgets('ekrandaki süzgeç hemen güncellenir, yazılan kaybolmaz', (
      tester,
    ) async {
      final search = _RecordingSearch();
      final container = await _mount(tester, search);

      _type(container, 'kadıköy');
      expect(container.read(searchFilterProvider).query, 'kadıköy');
      expect(container.read(appliedSearchFilterProvider).query, '');
      await tester.pump(searchDebounce);
      expect(container.read(appliedSearchFilterProvider).query, 'kadıköy');
    });

    testWidgets('çip ve anahtar seçimi beklemeden aranır', (tester) async {
      final search = _RecordingSearch();
      final container = await _mount(tester, search);

      container
          .read(searchFilterProvider.notifier)
          .update(
            container
                .read(searchFilterProvider)
                .copyWith(type: () => ListingType.hostessWanted),
          );
      await tester.pump();
      expect(search.calls, hasLength(2));
      expect(search.calls.last.type, ListingType.hostessWanted);

      container
          .read(searchFilterProvider.notifier)
          .update(container.read(searchFilterProvider).copyWith(onlyNew: true));
      await tester.pump();
      expect(search.calls, hasLength(3));
    });

    testWidgets('ücret rakamları tek tek aranmaz', (tester) async {
      final search = _RecordingSearch();
      final container = await _mount(tester, search);

      for (final value in [4, 45, 450, 4500, 45000]) {
        container
            .read(searchFilterProvider.notifier)
            .update(
              container
                  .read(searchFilterProvider)
                  .copyWith(salaryMin: () => value),
            );
        await tester.pump(step);
      }
      expect(search.calls, hasLength(1));

      await tester.pump(searchDebounce);
      expect(search.calls, hasLength(2));
      expect(search.calls.last.salaryMin, 45000);
    });

    testWidgets('yazma sürerken çip seçilirse yazılan da hemen uygulanır', (
      tester,
    ) async {
      final search = _RecordingSearch();
      final container = await _mount(tester, search);

      _type(container, 'servis');
      container
          .read(searchFilterProvider.notifier)
          .update(container.read(searchFilterProvider).copyWith(onlyNew: true));
      await tester.pump();
      expect(search.calls, hasLength(2));
      expect(search.calls.last.query, 'servis');
      expect(search.calls.last.onlyNew, isTrue);

      // Bekleyen yazım artık yok: süre dolunca ikinci istek gitmez.
      await tester.pump(searchDebounce);
      expect(search.calls, hasLength(2));
    });

    testWidgets('sunucuya giden istek değişmediyse yeniden aranmaz', (
      tester,
    ) async {
      final search = _RecordingSearch();
      final container = await _mount(tester, search);

      _type(container, 'servis');
      await tester.pump(searchDebounce);
      expect(search.calls, hasLength(2));

      // Sondaki boşluk isteği değiştirmez.
      _type(container, 'servis ');
      await tester.pump(searchDebounce);
      expect(search.calls, hasLength(2));
    });

    testWidgets('ana sayfa kısayolu ve "Temizle" beklemeden uygulanır', (
      tester,
    ) async {
      final search = _RecordingSearch();
      final container = await _mount(tester, search);
      final filters = container.read(searchFilterProvider.notifier);

      // Önceki süzgeçte yalnızca metin var: yalnızca metin değişse de yazma
      // beklemesine girmez.
      _type(container, 'abc');
      await tester.pump(searchDebounce);
      expect(search.calls, hasLength(2));
      expect(search.calls.last.query, 'abc');

      filters.start(const SearchFilter());
      expect(container.read(appliedSearchFilterProvider).query, '');
      await tester.pump();
      expect(search.calls, hasLength(3));
      expect(search.calls.last.query, '');

      // Yalnızca ücret girilmişken "Temizle": ücret beklemeden kalkar, metin
      // korunur.
      filters.update(
        container
            .read(searchFilterProvider)
            .copyWith(query: 'servis', salaryMin: () => 30000),
      );
      await tester.pump(searchDebounce);
      expect(search.calls, hasLength(4));
      filters.clearFilters();
      expect(container.read(appliedSearchFilterProvider).salaryMin, isNull);
      expect(container.read(appliedSearchFilterProvider).query, 'servis');
      await tester.pump();
      expect(search.calls, hasLength(5));

      // Bekleme süresi dolunca ek istek gitmez.
      await tester.pump(searchDebounce);
      expect(search.calls, hasLength(5));
    });

    testWidgets('klavyedeki ara tuşu beklemeyi atlar', (tester) async {
      final search = _RecordingSearch();
      final container = await _mount(tester, search);

      _type(container, 'servis');
      container.read(appliedSearchFilterProvider.notifier).flush();
      await tester.pump();
      expect(search.calls, hasLength(2));
      expect(search.calls.last.query, 'servis');

      await tester.pump(searchDebounce);
      expect(search.calls, hasLength(2));
    });

    testWidgets('eski yanıt yenisinin sonucunu ezmez', (tester) async {
      final db = await openDatabase();
      final first = db.listings.values.first;
      final second = db.listings.values.last;
      final search = _RecordingSearch()..instant = null;
      final container = await _mount(tester, search);
      search.complete(0, const []);
      await tester.pump();

      // Çip seçimleri beklemeden aranır: iki istek birlikte havada kalır.
      container
          .read(searchFilterProvider.notifier)
          .update(
            container
                .read(searchFilterProvider)
                .copyWith(type: () => ListingType.hostessWanted),
          );
      await tester.pump();
      container
          .read(searchFilterProvider.notifier)
          .update(container.read(searchFilterProvider).copyWith(onlyNew: true));
      await tester.pump();
      expect(search.calls, hasLength(3));

      search.complete(2, [second]);
      await tester.pump();
      search.complete(1, [first]);
      await tester.pump();

      expect(container.read(searchResultsProvider).value, [second]);
    });
  });

  group('API', () {
    late _HoldingAdapter adapter;
    late ApiSearchRepository repository;

    setUp(() {
      adapter = _HoldingAdapter();
      repository = ApiSearchRepository(
        ApiClient(
          baseUrl: 'https://api.test',
          tokens: MemoryTokenStorage(),
          dio: Dio()..httpClientAdapter = adapter,
        ),
      );
    });

    test('yeni arama başlayınca önceki istek yarıda kesilir', () async {
      final first = repository.search(const SearchFilter(query: 'a'));
      final firstFailure = expectLater(
        first,
        throwsA(isA<AppException>().having((e) => e.code, 'code', 'cancelled')),
      );
      await pumpEventQueue();
      final second = repository.search(const SearchFilter(query: 'ab'));
      await pumpEventQueue();

      await firstFailure;
      expect(adapter.cancelled, [true, false]);

      adapter.respond(1, '[]');
      expect(await second, isEmpty);
    });

    test('tek başına süren arama iptal edilmez', () async {
      final only = repository.search(const SearchFilter(query: 'a'));
      await pumpEventQueue();
      adapter.respond(0, '[]');
      expect(await only, isEmpty);
      expect(adapter.cancelled, [false]);
    });
  });

  group('ekran', () {
    testWidgets('arama kutusuna yazarken istek yağmaz, ara tuşu bekletmez', (
      tester,
    ) async {
      final db = await openDatabase();
      final search = _RecordingSearch();
      tester.view.physicalSize = iPhone * 3;
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      final router = GoRouter(
        routes: [GoRoute(path: '/', builder: (_, _) => const SearchScreen())],
      );
      addTearDown(router.dispose);
      await tester.pumpWidget(
        ProviderScope(
          retry: (_, _) => null,
          overrides: [
            clockProvider.overrideWithValue(() => testNow),
            mockDatabaseProvider.overrideWithValue(db),
            searchRepositoryProvider.overrideWithValue(search),
          ],
          child: MaterialApp.router(
            theme: buildTheme(Brightness.light),
            routerConfig: router,
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(search.calls, hasLength(1));

      final field = find.byType(TextField);
      for (final text in ['m', 'mi', 'min', 'mini', 'minib']) {
        await tester.enterText(field, text);
        await tester.pump(step);
      }
      expect(search.calls, hasLength(1));
      await tester.pump(searchDebounce);
      expect(search.calls, hasLength(2));
      expect(search.calls.last.query, 'minib');

      await tester.enterText(field, 'minibüs');
      await tester.testTextInput.receiveAction(TextInputAction.search);
      await tester.pump();
      expect(search.calls, hasLength(3));
      expect(search.calls.last.query, 'minibüs');
    });
  });
}

/// İstekleri tutar; testin yanıtını ya da iptali bekler.
class _HoldingAdapter implements HttpClientAdapter {
  final _gates = <Completer<ResponseBody>>[];
  final cancelled = <bool>[];

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) {
    final index = _gates.length;
    final gate = Completer<ResponseBody>();
    _gates.add(gate);
    cancelled.add(false);
    cancelFuture?.then((_) {
      cancelled[index] = true;
      if (!gate.isCompleted) {
        gate.completeError(
          DioException.requestCancelled(
            requestOptions: options,
            reason: 'iptal',
          ),
        );
      }
    });
    return gate.future;
  }

  void respond(int index, String json) => _gates[index].complete(
    ResponseBody.fromString(
      json,
      200,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    ),
  );

  @override
  void close({bool force = false}) {}
}
