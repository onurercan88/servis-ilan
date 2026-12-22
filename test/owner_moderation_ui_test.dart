import 'dart:io';

import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/core/theme/app_theme.dart';
import 'package:servis_ilan/features/listings/create/create_listing_screen.dart';
import 'package:servis_ilan/features/listings/detail/listing_detail_screen.dart';
import 'package:servis_ilan/features/listings/my_listings_screen.dart';
import 'package:servis_ilan/features/notifications/notifications_screen.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/repositories/mock/mock_moderation_repository.dart';
import 'package:servis_ilan/services/key_value_store.dart';
import 'package:servis_ilan/shared/widgets/listing_card.dart';
import 'package:servis_ilan/shared/widgets/moderation_widgets.dart';
import 'package:servis_ilan/shared/widgets/tonal.dart';

// Demo hesaplar ve ilanlar (mock_seed).
const _company = 'u-company'; // l-17 onay bekliyor
const _driver = 'u-driver'; // l-20 onaylanmadı
const _hostess = 'u-hostess';
const _moderator = 'u-moderator';
const _admin = 'u-admin';
const _pendingId = 'l-17';
const _rejectedId = 'l-20';

final _now = DateTime(2026, 12, 11, 12);

const _small = Size(375, 667);
const _iPhone = Size(390, 844);

Future<MockDatabase> _database() =>
    MockDatabase.open(store: MemoryStore(), clock: () => _now);

/// Ekranı gerçek uygulamadaki yollarla açar. Altında geri dönülecek bir sayfa
/// vardır. Uygulamanın yönlendiricisine bağlı değildir.
Future<GoRouter> _open(
  WidgetTester tester,
  String location,
  MockDatabase db, {
  required String userId,
  Size size = _iPhone,
  Brightness brightness = Brightness.light,
  double textScale = 1,
}) async {
  tester.view.physicalSize = size * 3;
  tester.view.devicePixelRatio = 3;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(tester.view.reset);
  addTearDown(tester.platformDispatcher.clearAllTestValues);

  db.sessionUserId = userId;
  final router = GoRouter(
    routes: [
      GoRoute(
        path: '/',
        builder: (_, _) => const Scaffold(body: Text('alt sayfa')),
      ),
      GoRoute(
        path: '/listing/:id',
        builder: (_, state) =>
            ListingDetailScreen(listingId: state.pathParameters['id']!),
      ),
      GoRoute(
        path: '/listing/:id/edit',
        builder: (_, state) =>
            EditListingScreen(listingId: state.pathParameters['id']!),
      ),
      GoRoute(path: '/create', builder: (_, _) => const CreateListingScreen()),
      GoRoute(
        path: '/my-listings',
        builder: (_, _) => const MyListingsScreen(),
      ),
      GoRoute(
        path: '/notifications',
        builder: (_, _) => const NotificationsScreen(),
      ),
    ],
  );
  addTearDown(router.dispose);

  await tester.pumpWidget(
    ProviderScope(
      retry: (_, _) => null,
      overrides: [
        clockProvider.overrideWithValue(() => _now),
        keyValueStoreProvider.overrideWithValue(db.store),
        mockDatabaseProvider.overrideWithValue(db),
        initialAccountProvider.overrideWithValue(db.accounts[userId]),
      ],
      child: MaterialApp.router(
        theme: buildTheme(brightness),
        routerConfig: router,
      ),
    ),
  );
  await tester.pumpAndSettle();
  router.push(location);
  await tester.pumpAndSettle();
  return router;
}

/// Alttaki iletiyi kapatıp görünür hale getirerek dokunur.
Future<void> _tap(WidgetTester tester, Finder finder) async {
  final messenger = find.byType(ScaffoldMessenger);
  if (messenger.evaluate().isNotEmpty) {
    tester
        .state<ScaffoldMessengerState>(messenger.first)
        .removeCurrentSnackBar();
    await tester.pumpAndSettle();
  }
  await tester.ensureVisible(finder);
  await tester.pumpAndSettle();
  await tester.tap(finder);
  await tester.pumpAndSettle();
}

/// Ekranı sonuna kadar kaydırır; taşma varsa hata atılmış olur.
Future<void> _scrollToEnd(WidgetTester tester) async {
  final scrollables = find.byType(Scrollable);
  if (scrollables.evaluate().isNotEmpty) {
    await tester.drag(
      scrollables.first,
      const Offset(0, -3000),
      warnIfMissed: false,
    );
    await tester.pumpAndSettle();
  }
}

Finder _text(String text) => find.text(text);

const _pendingExplanation =
    'Ekibimiz ilanınızı inceliyor. Onaylanınca yayına girer ve 14 gün görünür.';

void main() {
  group('rozet ve sebep bileşenleri', () {
    setUpAll(() async {
      // Ahem yedeği her harfi yazı boyu genişliğinde çizer; rozetler gerçekte
      // tek satıra sığarken testte sarılırdı. Gerçek yazı tipi yüklenir.
      final loader = FontLoader(AppTypography.fontFamily)
        ..addFont(
          Future.value(
            ByteData.sublistView(
              File('assets/fonts/Nunito-wght.ttf').readAsBytesSync(),
            ),
          ),
        );
      await loader.load();
    });

    testWidgets('onaylı ya da yayın durumundaki ilanda rozet çizilmez', (
      tester,
    ) async {
      await tester.pumpWidget(
        MaterialApp(
          home: Column(
            children: [
              for (final state in [
                ListingState.active,
                ListingState.expired,
                ListingState.unpublished,
              ])
                ModerationBadge(state),
              const ModerationBadge(ListingState.pending),
              const ModerationBadge(ListingState.rejected),
            ],
          ),
        ),
      );
      expect(find.text('Onay bekliyor'), findsOneWidget);
      expect(find.text('Onaylanmadı'), findsOneWidget);
      expect(find.text('Yayında'), findsNothing);
      expect(find.text('Süresi doldu'), findsNothing);
    });

    testWidgets('sebep yazısı ve alt notu gösterilir', (tester) async {
      await tester.pumpWidget(
        const MaterialApp(
          home: Scaffold(
            body: RejectionNotice(
              'Telefon numarası içeriyor',
              caption: 'Zeynep A. · 10 Aralık 2026',
            ),
          ),
        ),
      );
      expect(find.text('Onaylanmama sebebi'), findsOneWidget);
      expect(find.text('Telefon numarası içeriyor'), findsOneWidget);
      expect(find.text('Zeynep A. · 10 Aralık 2026'), findsOneWidget);
    });

    testWidgets(
      'kart başlığında tarih ve yıldız rozetin dikey ortasında durur',
      (tester) async {
        final db = await _database();
        final featured = db.listings.values.firstWhere(
          (l) => l.isFeatured && l.moderation == ModerationStatus.approved,
        );
        final pending = db.listings[_pendingId]!;
        for (final scale in [1.0, 1.25]) {
          tester.platformDispatcher.textScaleFactorTestValue = scale;
          addTearDown(tester.platformDispatcher.clearAllTestValues);
          tester.view.physicalSize = _iPhone * 3;
          tester.view.devicePixelRatio = 3;
          addTearDown(tester.view.reset);
          await tester.pumpWidget(
            ProviderScope(
              overrides: [clockProvider.overrideWithValue(() => _now)],
              child: MaterialApp(
                theme: buildTheme(Brightness.light),
                home: Scaffold(
                  body: ListView(
                    padding: const EdgeInsets.all(AppSpacing.page),
                    children: [ListingCard(featured), ListingCard(pending)],
                  ),
                ),
              ),
            ),
          );
          await tester.pumpAndSettle();

          for (final listing in [featured, pending]) {
            final card = find.widgetWithText(ListingCard, listing.title);
            final badge = tester.getRect(
              find.descendant(of: card, matching: find.byType(TypeBadge)),
            );
            // Rozet tek satırda: karşılaştırma anlamlı.
            expect(
              badge.height,
              closeTo(BadgeMetrics.height(tester.element(card)), 1.0),
              reason: 'rozet tek satır: ${listing.title} x$scale',
            );
            final slots = find.descendant(
              of: card,
              matching: find.byType(BadgeRowSlot),
            );
            // Tarih her kartta, yıldız yalnızca öne çıkan kartta vardır.
            expect(slots, findsNWidgets(listing.isFeatured ? 2 : 1));
            for (final slot in slots.evaluate()) {
              final content = tester.getRect(
                find.descendant(
                  of: find.byWidget(slot.widget),
                  matching: find.byWidgetPredicate(
                    (w) => w is Text || w is Icon,
                  ),
                ),
              );
              expect(
                content.center.dy,
                closeTo(badge.center.dy, 1.0),
                reason: '${listing.title} x$scale',
              );
            }
          }
        }
      },
    );
  });

  group('ilan detayı: onay durumu', () {
    testWidgets('onay bekleyen ilan: sahibine açıklama ve yalnızca Düzenle', (
      tester,
    ) async {
      final db = await _database();
      await _open(tester, '/listing/$_pendingId', db, userId: _company);

      expect(_text('Onay bekliyor'), findsOneWidget);
      expect(_text(_pendingExplanation), findsOneWidget);
      expect(_text('Onaya gönderildi: 10 Aralık 2026'), findsOneWidget);
      // Yayın ve bitiş tarihi yoktur.
      expect(find.textContaining('Yayın tarihi'), findsNothing);
      expect(find.widgetWithText(OutlinedButton, 'Düzenle'), findsOneWidget);
      expect(_text('Süreyi uzat'), findsNothing);
      expect(_text('Yeniden yayınla'), findsNothing);

      // Yayından kaldırılacak bir şey yok; silme her zaman var.
      await _tap(tester, find.byTooltip('Diğer işlemler'));
      expect(_text('İlanı sil'), findsOneWidget);
      expect(_text('Yayından kaldır'), findsNothing);
    });

    testWidgets('onaylanmayan ilan: sebep, karar ve yeniden gönder düğmesi', (
      tester,
    ) async {
      final db = await _database();
      await _open(tester, '/listing/$_rejectedId', db, userId: _driver);

      expect(_text('Onaylanmadı'), findsOneWidget);
      expect(_text('Onaylanmama sebebi'), findsOneWidget);
      expect(
        find.textContaining('İlandaki ücret beklentisi gerçekçi görünmüyor'),
        findsOneWidget,
      );
      expect(_text('Zeynep A. · 10 Aralık 2026'), findsOneWidget);
      // Altta süre uzatma çubuğu yoktur; düğme bandın içindedir.
      expect(_text('Süreyi uzat'), findsNothing);
      expect(_text('Yeniden yayınla'), findsNothing);
      expect(_text('Düzenle'), findsNothing);

      await _tap(
        tester,
        find.widgetWithText(FilledButton, 'Düzenle ve yeniden gönder'),
      );
      expect(find.byType(EditListingScreen), findsOneWidget);
      expect(_text('İlanı Düzenle'), findsOneWidget);
    });

    testWidgets('başka bir üye onaylanmamış ilanı göremez', (tester) async {
      final db = await _database();
      await _open(tester, '/listing/$_pendingId', db, userId: _hostess);
      expect(_text('İlan bulunamadı'), findsOneWidget);
      expect(_text('Onay bekliyor'), findsNothing);
    });

    testWidgets('yetkili görür; Ara, WhatsApp, favori, şikâyet yoktur', (
      tester,
    ) async {
      final db = await _database();
      // Aynı yetkiliyle onaylı ilanda eylemler vardır: aşağıdaki yokluk
      // denetimleri bu yüzden anlamlıdır.
      final router = await _open(
        tester,
        '/listing/l-1',
        db,
        userId: _moderator,
      );
      expect(find.widgetWithText(FilledButton, 'Ara'), findsOneWidget);
      expect(find.widgetWithText(FilledButton, 'WhatsApp'), findsOneWidget);
      expect(find.byTooltip('Favorilere ekle'), findsOneWidget);
      expect(_text('Şikâyet Et'), findsOneWidget);

      router.go('/');
      router.push('/listing/$_pendingId');
      await tester.pumpAndSettle();
      expect(
        _text(
          'Bu ilan onay bekliyor. Yalnızca ilan sahibi ve yetkililer görebilir.',
        ),
        findsOneWidget,
      );
      expect(find.widgetWithText(FilledButton, 'Ara'), findsNothing);
      expect(find.widgetWithText(FilledButton, 'WhatsApp'), findsNothing);
      expect(find.byTooltip('Favorilere ekle'), findsNothing);
      expect(_text('Şikâyet Et'), findsNothing);
      expect(find.textContaining('Telefon gizli'), findsNothing);
      expect(_text('Numarayı göster'), findsNothing);
      // İlanın içeriği yine de görünür.
      expect(find.textContaining('Kadıköy'), findsWidgets);
    });

    testWidgets('yetkili onaylanmayan ilanda sebebi görür, düğme yoktur', (
      tester,
    ) async {
      final db = await _database();
      await _open(tester, '/listing/$_rejectedId', db, userId: _moderator);
      expect(
        find.textContaining('İlandaki ücret beklentisi gerçekçi görünmüyor'),
        findsOneWidget,
      );
      expect(_text('Düzenle ve yeniden gönder'), findsNothing);
      expect(find.widgetWithText(FilledButton, 'Ara'), findsNothing);
    });

    testWidgets('onaylı ilan ve kaldırılmış ilan davranışı değişmez', (
      tester,
    ) async {
      final db = await _database();
      final listing = db.listings.values.firstWhere(
        (l) =>
            l.ownerId == _hostess && l.moderation == ModerationStatus.approved,
      );
      await _open(tester, '/listing/${listing.id}', db, userId: _hostess);
      expect(_text('Süreyi uzat'), findsOneWidget);
      expect(find.byType(ModerationBadge), findsNothing);
      expect(_text('Onay bekliyor'), findsNothing);
      await _tap(tester, find.byTooltip('Diğer işlemler'));
      expect(_text('Yayından kaldır'), findsOneWidget);
    });

    testWidgets('onaylı ama yayından kaldırılmış ilan yeniden yayınlanır', (
      tester,
    ) async {
      final db = await _database();
      final listing = db.listings.values.firstWhere(
        (l) =>
            l.ownerId == _hostess && l.moderation == ModerationStatus.approved,
      );
      db.listings[listing.id] = listing.copyWith(
        status: ListingStatus.unpublished,
      );
      await _open(tester, '/listing/${listing.id}', db, userId: _hostess);
      expect(
        find.textContaining('Bu ilan yayında değil: Yayından kaldırıldı'),
        findsOneWidget,
      );
      expect(_text('Yeniden yayınla'), findsOneWidget);
      expect(_text('Onay bekliyor'), findsNothing);
    });
  });

  group('ilan verme ve düzenleme', () {
    testWidgets('yeni ilan onaya gönderilir; ileti ve durum bandı çıkar', (
      tester,
    ) async {
      final db = await _database();
      final before = db.listings.keys.toSet();
      await _open(tester, '/create', db, userId: _company);
      await _tap(tester, _text('Şoför aranıyor'));
      await _tap(tester, _text('Devam'));

      expect(find.textContaining('Adım 3/3'), findsOneWidget);
      expect(
        find.textContaining('Gönderdikten sonra ekibimiz ilanınızı inceler'),
        findsOneWidget,
      );
      expect(_text('Yayınla'), findsNothing);
      await _tap(tester, _text('Onaya gönder'));

      // İletişim onayı verilmedi: onay metinleri onaya uygun.
      expect(_text('Telefonunuz paylaşılmayacak'), findsOneWidget);
      expect(find.textContaining('onaya gönderilsin mi?'), findsOneWidget);
      await _tap(tester, _text('Yine de gönder'));

      expect(_text('İlanınız onaya gönderildi.'), findsOneWidget);
      expect(find.byType(ListingDetailScreen), findsOneWidget);
      expect(_text('Onay bekliyor'), findsOneWidget);
      expect(_text(_pendingExplanation), findsOneWidget);
      final created = db.listings.values.where((l) => !before.contains(l.id));
      expect(created.single.moderation, ModerationStatus.pending);
    });

    testWidgets('yönetici ilanı doğrudan yayınlar', (tester) async {
      final db = await _database();
      await _open(tester, '/create', db, userId: _admin);
      await _tap(tester, _text('Şoför aranıyor'));
      await _tap(tester, _text('Devam'));

      expect(
        find.textContaining('İlanınız doğrudan yayınlanır'),
        findsOneWidget,
      );
      expect(_text('Onaya gönder'), findsNothing);
      await _tap(tester, _text('Telefonla aranmayı onaylıyorum'));
      await _tap(tester, _text('Yayınla'));
      expect(
        find.textContaining('İlanınız yayında. 14 gün görünecek.'),
        findsOneWidget,
      );
    });

    testWidgets('onaylanmayan ilan düzenlenip yeniden gönderilir', (
      tester,
    ) async {
      final db = await _database();
      await _open(tester, '/listing/$_rejectedId/edit', db, userId: _driver);
      await _tap(tester, _text('Devam'));

      expect(
        find.textContaining(
          'Yeniden gönderdiğinizde ekibimiz ilanınızı tekrar',
        ),
        findsOneWidget,
      );
      await _tap(tester, _text('Yeniden gönder'));

      expect(_text('İlanınız yeniden onaya gönderildi.'), findsOneWidget);
      final saved = db.listings[_rejectedId]!;
      expect(saved.moderation, ModerationStatus.pending);
      expect(saved.rejectionReason, isNull);
    });

    testWidgets('onaylı ilanı düzenlemek yeniden onaya gönderir', (
      tester,
    ) async {
      final db = await _database();
      final listing = db.listings.values.firstWhere(
        (l) =>
            l.ownerId == _hostess && l.moderation == ModerationStatus.approved,
      );
      await _open(tester, '/listing/${listing.id}/edit', db, userId: _hostess);
      await tester.enterText(
        find.widgetWithText(TextFormField, listing.title),
        'Güncellenen hostes ilanı',
      );
      await _tap(tester, _text('Devam'));

      expect(
        find.textContaining('Kaydettiğinizde ilanınız yeniden incelenir'),
        findsOneWidget,
      );
      await _tap(tester, _text('Kaydet'));

      expect(
        _text('Değişiklikler kaydedildi. İlanınız yeniden onaya gönderildi.'),
        findsOneWidget,
      );
      expect(db.listings[listing.id]!.moderation, ModerationStatus.pending);
    });

    testWidgets('yalnızca iletişim iznini kapatmak ilanı yayında bırakır', (
      tester,
    ) async {
      final db = await _database();
      final listing = db.listings.values.firstWhere(
        (l) =>
            l.ownerId == _hostess &&
            l.stateAt(_now) == ListingState.active &&
            l.content.contact.sharesPhone,
      );
      await _open(tester, '/listing/${listing.id}/edit', db, userId: _hostess);
      await _tap(tester, _text('Devam'));
      for (final checkbox in tester.widgetList<Checkbox>(
        find.byType(Checkbox),
      )) {
        if (checkbox.value!) await _tap(tester, find.byWidget(checkbox));
      }

      expect(find.textContaining('yeniden incelenmez'), findsOneWidget);
      await _tap(tester, _text('Kaydet'));
      expect(find.textContaining('kaydedilsin mi?'), findsOneWidget);
      await _tap(tester, _text('Yine de kaydet'));

      expect(_text('İlanınız güncellendi.'), findsOneWidget);
      final saved = db.listings[listing.id]!;
      expect(saved.stateAt(_now), ListingState.active);
      expect(saved.content.contact.sharesPhone, isFalse);
    });
  });

  group('İlanlarım', () {
    for (final (size, scale) in [
      (_small, 1.0),
      (_iPhone, 1.0),
      (_small, 2.0),
    ]) {
      testWidgets(
        'durum çipleri tek satırda yatay kayar; liste yukarıda başlar '
        '($size, yazı x$scale)',
        (tester) async {
          final db = await _database();
          await _open(
            tester,
            '/my-listings',
            db,
            userId: _company,
            size: size,
            textScale: scale,
            brightness: Brightness.dark,
          );
          final labels = [
            'Tümü',
            'Aktif',
            'Onay bekleyen',
            'Onaylanmayan',
            'Süresi dolan',
            'Kaldırılan',
          ];
          // Çiplerin hepsi tek satırda: aynı üst kenar.
          final tops = {
            for (final label in labels)
              tester
                  .getTopLeft(find.widgetWithText(ChoiceChip, label))
                  .dy
                  .round(),
          };
          expect(tops, hasLength(1), reason: 'çipler tek satırda olmalı');
          // Çip bandı en çok bir çip yüksekliği (48) + dolgu kadar yer tutar:
          // ilk kart üç satırlı bandın altında değil, hemen altında başlar.
          final chipBottom = tester
              .getBottomLeft(find.widgetWithText(ChoiceChip, 'Tümü'))
              .dy;
          final firstCard = tester
              .getTopLeft(find.byType(ListingCard).first)
              .dy;
          expect(firstCard - chipBottom, lessThanOrEqualTo(24));
          // Ekran dışındaki çip kaydırınca görünür ve seçilebilir.
          await _tap(tester, find.widgetWithText(ChoiceChip, 'Kaldırılan'));
          expect(
            tester
                .widget<ChoiceChip>(
                  find.widgetWithText(ChoiceChip, 'Kaldırılan'),
                )
                .selected,
            isTrue,
          );
          expect(tester.takeException(), isNull);
        },
      );
    }

    testWidgets('süzgeçler: Onay bekleyen ve Onaylanmayan', (tester) async {
      final db = await _database();
      await _open(tester, '/my-listings', db, userId: _company);

      expect(find.widgetWithText(ChoiceChip, 'Onay bekleyen'), findsOneWidget);
      expect(find.widgetWithText(ChoiceChip, 'Onaylanmayan'), findsOneWidget);

      await _tap(tester, find.widgetWithText(ChoiceChip, 'Onay bekleyen'));
      expect(find.byType(ListingCard), findsOneWidget);
      expect(find.byType(ModerationBadge), findsOneWidget);
      expect(_text('Onay bekliyor'), findsOneWidget);
      expect(_text('Onaya gönderildi · Dün'), findsOneWidget);
      // Onay beklerken süre uzatma, yayından kaldırma ve süre sayacı yoktur.
      expect(_text('Düzenle'), findsOneWidget);
      expect(_text('Sil'), findsOneWidget);
      expect(_text('Süreyi uzat'), findsNothing);
      expect(_text('Yeniden yayınla'), findsNothing);
      expect(_text('Yayından kaldır'), findsNothing);
      expect(find.textContaining('gün kaldı'), findsNothing);

      // Şirket demosunun reddedilmiş ilanı yok.
      await _tap(tester, find.widgetWithText(ChoiceChip, 'Onaylanmayan'));
      expect(_text('Bu bölümde ilanınız yok'), findsOneWidget);
    });

    testWidgets('onaylanmayan ilanda sebep ve yeniden gönder görünür', (
      tester,
    ) async {
      final db = await _database();
      await _open(tester, '/my-listings', db, userId: _driver);

      await _tap(tester, find.widgetWithText(ChoiceChip, 'Onaylanmayan'));
      expect(find.byType(ListingCard), findsOneWidget);
      expect(_text('Onaylanmadı'), findsOneWidget);
      expect(find.byType(RejectionNotice), findsOneWidget);
      expect(
        find.textContaining('İlandaki ücret beklentisi gerçekçi görünmüyor'),
        findsOneWidget,
      );
      expect(
        find.widgetWithText(TextButton, 'Düzenle ve yeniden gönder'),
        findsOneWidget,
      );
      expect(_text('Sil'), findsOneWidget);
      expect(_text('Süreyi uzat'), findsNothing);
      expect(_text('Yeniden yayınla'), findsNothing);

      await _tap(tester, find.widgetWithText(ChoiceChip, 'Onay bekleyen'));
      expect(_text('Bu bölümde ilanınız yok'), findsOneWidget);
    });

    testWidgets('Tümü: onaylı ilan eskisi gibi süre ve uzatma gösterir', (
      tester,
    ) async {
      final db = await _database();
      await _open(tester, '/my-listings', db, userId: _driver);
      expect(find.textContaining('gün kaldı'), findsWidgets);
      expect(find.widgetWithText(TextButton, 'Süreyi uzat'), findsWidgets);
    });
  });

  group('bildirimler', () {
    testWidgets('red bildirimi sebebi gösterir; dokununca ilana gider', (
      tester,
    ) async {
      final db = await _database();
      await _open(tester, '/notifications', db, userId: _driver);

      expect(_text('İlanınız onaylanmadı'), findsOneWidget);
      expect(
        find.textContaining('ilanınız onaylanmadı. Sebep: İlandaki ücret'),
        findsOneWidget,
      );
      final icon = tester.widget<Icon>(find.byIcon(Icons.highlight_off));
      expect(icon.color, AppTones.light.rejected.onContainer);

      await _tap(tester, _text('İlanınız onaylanmadı'));
      expect(find.byType(ListingDetailScreen), findsOneWidget);
      expect(_text('Onaylanmama sebebi'), findsOneWidget);
    });

    testWidgets('onay bildirimi: başlık, gövde ve yeşil simge', (tester) async {
      final db = await _database();
      db.sessionUserId = _moderator;
      await MockModerationRepository(db).approve(_pendingId);
      final title = db.listings[_pendingId]!.title;

      await _open(tester, '/notifications', db, userId: _company);
      expect(_text('İlanınız onaylandı'), findsOneWidget);
      expect(
        find.textContaining(
          '“$title” ilanınız yayına alındı. 14 gün görünecek.',
        ),
        findsOneWidget,
      );
      final icon = tester.widget<Icon>(find.byIcon(Icons.check_circle_outline));
      expect(icon.color, AppTones.light.approved.onContainer);

      // Onaylanan ilan artık herkese açık ve sahibinde "Süreyi uzat" var.
      await _tap(tester, _text('İlanınız onaylandı'));
      expect(find.byType(ListingDetailScreen), findsOneWidget);
      expect(_text('Süreyi uzat'), findsOneWidget);
      expect(_text('Onay bekliyor'), findsNothing);
    });

    testWidgets('moderatör yetkisi bildirimi listelenir', (tester) async {
      final db = await _database();
      await _open(tester, '/notifications', db, userId: _moderator);
      expect(_text('Moderatör yetkisi verildi'), findsOneWidget);
      expect(find.byIcon(Icons.admin_panel_settings_outlined), findsOneWidget);
    });
  });

  // Küçük ekran + büyük yazı + koyu tema: taşma hatası olmamalı.
  for (final scale in [1.0, 2.0]) {
    group('taşmadan çizilir (yazı x$scale, koyu tema)', () {
      final cases = <(String, String, String, Finder? Function())>[
        ('onay bekleyen detay', '/listing/$_pendingId', _company, () => null),
        ('onaylanmayan detay', '/listing/$_rejectedId', _driver, () => null),
        ('yetkili görünümü', '/listing/$_pendingId', _moderator, () => null),
        ('İlanlarım', '/my-listings', _driver, () => null),
        (
          'İlanlarım · onaylanmayan',
          '/my-listings',
          _driver,
          () => find.widgetWithText(ChoiceChip, 'Onaylanmayan'),
        ),
        ('bildirimler', '/notifications', _driver, () => null),
        ('yeniden gönderme', '/listing/$_rejectedId/edit', _driver, () => null),
      ];
      for (final (name, location, userId, action) in cases) {
        testWidgets(name, (tester) async {
          final db = await _database();
          await _open(
            tester,
            location,
            db,
            userId: userId,
            size: _small,
            brightness: Brightness.dark,
            textScale: scale,
          );
          expect(tester.takeException(), isNull, reason: name);
          final chip = action();
          if (chip != null) await _tap(tester, chip);
          if (location.endsWith('/edit')) {
            await _tap(tester, _text('Devam'));
            expect(find.textContaining('Adım 3/3'), findsOneWidget);
          }
          await _scrollToEnd(tester);
          expect(tester.takeException(), isNull, reason: name);
        });
      }
    });
  }
}
