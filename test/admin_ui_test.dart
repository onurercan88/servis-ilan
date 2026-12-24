import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/app.dart';
import 'package:servis_ilan/core/config/app_config.dart';
import 'package:servis_ilan/core/errors/app_exception.dart';
import 'package:servis_ilan/core/router/app_router.dart';
import 'package:servis_ilan/models/models.dart';
import 'package:servis_ilan/providers/core_providers.dart';
import 'package:servis_ilan/providers/listing_providers.dart';
import 'package:servis_ilan/providers/repository_providers.dart';
import 'package:servis_ilan/providers/session_provider.dart';
import 'package:servis_ilan/providers/settings_provider.dart';
import 'package:servis_ilan/repositories/mock/mock_database.dart';
import 'package:servis_ilan/repositories/mock/mock_listing_repositories.dart';
import 'package:servis_ilan/repositories/mock/mock_moderation_repository.dart';
import 'package:servis_ilan/services/key_value_store.dart';

import 'helpers.dart';

// Demo hesaplar (OTP 123456).
const _admin = 'u-admin';
const _moderator = 'u-moderator';

// Demo bekleyen ilanlar: en eskiden yeniye.
const _first = 'Kadıköy – Kozyatağı personel servisi için minibüs aranıyor';
const _second = 'Çankaya bölgesinde okul servisi hostesliği yaparım';
const _third = '27 kişilik midibüsle öğrenci servisi yapılır';

Finder _input(String label) => find.widgetWithText(TextFormField, label);

/// Sebep alanındaki imlecin alt kenarı (ekran koordinatı).
double _caretBottom(WidgetTester tester) {
  final editable = tester
      .state<EditableTextState>(
        find.descendant(
          of: _input('Sebep'),
          matching: find.byType(EditableText),
        ),
      )
      .renderEditable;
  final length = tester
      .widget<TextFormField>(_input('Sebep'))
      .controller!
      .text
      .length;
  final caret = editable.getLocalRectForCaret(TextPosition(offset: length));
  return editable.localToGlobal(caret.bottomCenter).dy;
}

/// Onay sayısı ucu hata veren sunucuyu taklit eder.
class _FlakyModeration extends MockModerationRepository {
  _FlakyModeration(super.db);

  var failing = true;

  @override
  Future<int> pendingCount() => failing
      ? Future.error(
          const AppException(
            'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edin.',
            code: 'network',
          ),
        )
      : super.pendingCount();
}

/// Oturum açmış hâlde başlatmak için hazırlanmış depo.
Future<MemoryStore> _storeFor(
  String userId, {
  Future<void> Function(MockDatabase db)? prepare,
}) async {
  final store = MemoryStore();
  final db = await openDatabase(store);
  db.sessionUserId = userId;
  await prepare?.call(db);
  await db.save();
  return store;
}

Future<void> _pumpAs(
  WidgetTester tester,
  String userId, {
  Size size = iPhone,
  Future<void> Function(MockDatabase db)? prepare,
}) async {
  final store = await _storeFor(userId, prepare: prepare);
  await pumpApp(tester, store: store, size: size);
}

ProviderContainer _container(WidgetTester tester) =>
    ProviderScope.containerOf(tester.element(find.byType(ServisIlanApp)));

MockDatabase _db(WidgetTester tester) =>
    _container(tester).read(mockDatabaseProvider);

/// Menüden değil adresle gider (yetki korumasını sınamak için).
Future<void> _goTo(WidgetTester tester, String path) async {
  _container(tester).read(routerProvider).go(path);
  await tester.pumpAndSettle();
}

String _currentPath(WidgetTester tester) =>
    _container(tester)
        .read(routerProvider)
        .routeInformationProvider
        .value
        .uri
        .path;

Future<void> _openAccount(WidgetTester tester) =>
    tapOn(tester, navigationItem('Hesabım'));

/// Ekrandaki ilk bulunan yazının üst kenarı (sıra denetimi için).
double _top(WidgetTester tester, String text) =>
    tester.getTopLeft(find.text(text).first).dy;

Finder _snack(String text) =>
    find.descendant(of: find.byType(SnackBar), matching: find.text(text));

ListingInput _ownListing() => const ListingInput(
  title: 'Moderatörün kendi ilanı',
  area: ServiceArea(province: 'İstanbul', districts: ['Üsküdar']),
  workDays: WorkDay.weekdays,
  startMinute: 7 * 60,
  endMinute: 16 * 60,
  contact: ContactPreference(allowCall: true),
  details: HostessSeekingDetails(ownExperience: Experience.none),
);

void main() {
  setUpAll(() => EditableText.debugDeterministicCursor = true);

  const ios = TargetPlatformVariant(<TargetPlatform>{TargetPlatform.iOS});

  group('yetki ve rota koruması', () {
    testWidgets(
      'yetkisiz kullanıcıya Yönetim bölümü görünmez, rota korunur',
      variant: ios,
      (tester) async {
        await pumpApp(tester);
        await login(tester, 'Firma');
        await _openAccount(tester);

        expect(find.text('İlanlarım'), findsOneWidget);
        expect(find.text('Yönetim'), findsNothing);
        expect(find.text('İlan onayları'), findsNothing);
        expect(find.text('Moderatörler'), findsNothing);

        for (final path in [
          '/yonetim',
          '/yonetim/onaylar',
          '/yonetim/onaylar/l-17',
          '/yonetim/moderatorler',
        ]) {
          await _goTo(tester, path);
          expect(_currentPath(tester), '/home', reason: path);
          expect(find.text('Yeni eklenen ilanlar'), findsOneWidget);
          expect(find.text('İlanı incele'), findsNothing, reason: path);
          expect(find.text('Moderatörler'), findsNothing, reason: path);
        }
      },
    );

    testWidgets(
      'misafir yönetim yoluna gidemez, giriş ekranı açılır',
      variant: ios,
      (tester) async {
        await pumpApp(tester);
        await tapOn(tester, find.text('Üye olmadan ilanlara göz at'));

        await _goTo(tester, '/yonetim/onaylar');
        expect(_currentPath(tester), '/login');
        expect(find.text('İlan onayları'), findsNothing);
      },
    );

    testWidgets(
      'moderatör Moderatörler satırını görmez, rotası reddedilir',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _moderator);
        await _openAccount(tester);

        expect(find.text('Yönetim'), findsOneWidget);
        expect(find.text('İlan onayları'), findsOneWidget);
        expect(find.text('Moderatörler'), findsNothing);

        await _goTo(tester, '/yonetim/moderatorler');
        expect(_currentPath(tester), '/home');
        expect(find.text('Yeni eklenen ilanlar'), findsOneWidget);

        // Onay kuyruğu moderatöre açıktır.
        await _goTo(tester, '/yonetim/onaylar');
        expect(_currentPath(tester), '/yonetim/onaylar');
        expect(find.text(_first), findsOneWidget);
      },
    );

    testWidgets(
      'yönetici telefonla giriş yapar; iki satırı da görür',
      variant: ios,
      (tester) async {
        await pumpApp(tester);
        await tapOn(tester, find.text('Giriş Yap'));
        await tester.enterText(_input('Cep telefonu'), '0500 000 00 00');
        await tapOn(tester, find.text('Kod Gönder'));
        await tester.enterText(find.byType(TextField).last, AppConfig.mockOtp);
        await tester.pumpAndSettle();

        await _openAccount(tester);
        expect(find.text('Servisciler Burada Yönetimi'), findsOneWidget);
        expect(find.text('Yönetim'), findsOneWidget);
        expect(find.text('İlan onayları'), findsOneWidget);
        expect(find.text('Moderatörler'), findsOneWidget);
        // Bekleyen ilan sayısı rozeti.
        expect(find.text('3'), findsOneWidget);
        await snapshot('yonetici-hesabim');
      },
    );

    testWidgets('çıkış yapınca yönetim yolu kapanır', variant: ios, (
      tester,
    ) async {
      await _pumpAs(tester, _admin);
      await _goTo(tester, '/yonetim/onaylar');
      expect(find.text(_first), findsOneWidget);

      _container(tester).read(routerProvider).go('/account');
      await tester.pumpAndSettle();
      await tapOn(tester, find.text('Çıkış yap'));
      await tapOn(tester, find.widgetWithText(TextButton, 'Çıkış yap'));
      expect(find.text('Üye olmadan ilanlara göz at'), findsOneWidget);

      await _goTo(tester, '/yonetim/onaylar');
      expect(find.text('İlan onayları'), findsNothing);
    });
  });

  group('Hesabım onay satırı', () {
    testWidgets(
      'sayı alınamazsa ya da gelmediyse "Bekleyen ilan yok" yazılmaz',
      variant: ios,
      (tester) async {
        // Büyük yazıda rozet yerine alt satırdaki özet görünür.
        tester.platformDispatcher.textScaleFactorTestValue = 2;
        addTearDown(tester.platformDispatcher.clearAllTestValues);
        tester.view.physicalSize = iPhone * 3;
        tester.view.devicePixelRatio = 3;
        addTearDown(tester.view.reset);

        final store = MemoryStore();
        final db = await openDatabase(store);
        db.sessionUserId = _admin;
        final moderation = _FlakyModeration(db);
        await tester.pumpWidget(
          ProviderScope(
            retry: (_, _) => null,
            overrides: [
              appConfigProvider.overrideWithValue(
                const AppConfig(mockLatency: Duration.zero),
              ),
              clockProvider.overrideWithValue(() => testNow),
              keyValueStoreProvider.overrideWithValue(store),
              initialSettingsProvider.overrideWithValue(const AppSettings()),
              initialAccountProvider.overrideWithValue(db.accounts[_admin]),
              mockDatabaseProvider.overrideWithValue(db),
              moderationRepositoryProvider.overrideWithValue(moderation),
            ],
            child: const ServisIlanApp(),
          ),
        );
        await tester.pumpAndSettle();
        await _openAccount(tester);

        // Sunucu sayıyı veremedi: kuyruk boşmuş gibi gösterilmez.
        expect(find.text('İlan onayları'), findsOneWidget);
        expect(find.text('Bekleyen ilan yok'), findsNothing);
        expect(find.text('Sayı alınamadı'), findsOneWidget);

        // Sayı gelince gerçek değer yazılır.
        moderation.failing = false;
        _container(tester).read(dataRevisionProvider.notifier).bump();
        await tester.pumpAndSettle();
        expect(find.text('3 ilan bekliyor'), findsOneWidget);
        expect(find.text('Sayı alınamadı'), findsNothing);

        // Kuyruk gerçekten boşalınca "Bekleyen ilan yok" yazılır.
        for (final id in ['l-17', 'l-18', 'l-19']) {
          db.listings.remove(id);
        }
        _container(tester).read(dataRevisionProvider.notifier).bump();
        await tester.pumpAndSettle();
        expect(find.text('Bekleyen ilan yok'), findsOneWidget);
      },
    );
  });

  group('bekleyen ilanlar', () {
    testWidgets(
      'en eskiden yeniye sıralanır; gönderen ve süre görünür',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        await _openAccount(tester);
        await tapOn(tester, find.text('İlan onayları'));

        expect(find.textContaining('3 ilan onay bekliyor'), findsOneWidget);
        expect(_top(tester, _first), lessThan(_top(tester, _second)));
        expect(_top(tester, _second), lessThan(_top(tester, _third)));

        expect(
          find.text('Gönderen: Yıldız Turizm Taşımacılık'),
          findsOneWidget,
        );
        expect(find.text('1 gün önce gönderildi'), findsOneWidget);
        expect(find.text('5 saat önce gönderildi'), findsOneWidget);
        expect(find.text('1 saat önce gönderildi'), findsOneWidget);
        // Onaylanmış ilanlar kuyrukta yoktur.
        expect(find.text('Bekleyen ilan yok. Hepsi incelendi.'), findsNothing);
        await snapshot('onay-bekleyenler');
      },
    );

    testWidgets(
      'kuyruk boşalınca boş durum görünür ve çekerek yenilenir',
      variant: ios,
      (tester) async {
        await _pumpAs(
          tester,
          _admin,
          prepare: (db) async {
            for (final id in ['l-17', 'l-18', 'l-19']) {
              db.listings.remove(id);
            }
          },
        );
        await _goTo(tester, '/yonetim/onaylar');
        expect(
          find.text('Bekleyen ilan yok. Hepsi incelendi.'),
          findsOneWidget,
        );

        // Başka bir hesap yeni ilan göndermiş gibi: çekince listeye girer.
        final db = _db(tester);
        final source = db.listings['l-20']!;
        db.listings['l-90'] = source.copyWith(
          moderation: ModerationStatus.pending,
          rejectionReason: () => null,
          submittedAt: testNow.subtract(const Duration(minutes: 12)),
        );
        await tester.fling(
          find.byType(Scrollable).first,
          const Offset(0, 400),
          1000,
        );
        await tester.pumpAndSettle();
        expect(find.text('12 dakika önce gönderildi'), findsOneWidget);
        expect(find.text('Bekleyen ilan yok. Hepsi incelendi.'), findsNothing);
      },
    );

    testWidgets(
      'ilan inceleme ekranı: içerik ve sahip, telefon yok',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        await _goTo(tester, '/yonetim/onaylar');
        await tapOn(tester, find.text(_first));

        expect(find.text('İlanı incele'), findsOneWidget);
        expect(find.text('Yıldız Turizm Taşımacılık'), findsOneWidget);
        expect(find.text('Firma'), findsOneWidget);
        expect(find.text('Minibüs'), findsOneWidget);
        expect(
          find.text(
            'Telefonla arama ve WhatsApp onaylı. '
            'Telefon numarası bu ekranda gösterilmez.',
          ),
          findsOneWidget,
        );
        // Telefon numarası hiçbir biçimde yazılmaz.
        expect(find.textContaining('5000000001'), findsNothing);
        expect(find.textContaining('500 000 00 01'), findsNothing);
        expect(find.widgetWithText(OutlinedButton, 'Reddet'), findsOneWidget);
        expect(find.widgetWithText(FilledButton, 'Onayla'), findsOneWidget);
        await snapshot('ilan-inceleme');
      },
    );
  });

  group('onaylama ve reddetme', () {
    testWidgets(
      'onaylayınca listeye döner, ileti çıkar, sahibine bildirim gider',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        await _goTo(tester, '/yonetim/onaylar');
        await tapOn(tester, find.text(_first));

        // Önce kısa bir onay istenir; vazgeçilirse bir şey olmaz.
        await tapOn(tester, find.widgetWithText(FilledButton, 'Onayla'));
        expect(find.text('İlanı onayla'), findsOneWidget);
        await tapOn(tester, find.widgetWithText(TextButton, 'Vazgeç'));
        expect(
          _db(tester).listings['l-17']!.moderation,
          ModerationStatus.pending,
        );
        expect(find.text('İlanı incele'), findsOneWidget);

        await tapOn(tester, find.widgetWithText(FilledButton, 'Onayla'));
        await tapOn(tester, find.widgetWithText(TextButton, 'Onayla'));

        expect(find.text('İlanı incele'), findsNothing);
        expect(find.text('İlan onayları'), findsOneWidget);
        expect(
          _snack('İlan onaylandı; sahibine bildirim gönderildi.'),
          findsOneWidget,
        );
        expect(find.text(_first), findsNothing);
        expect(find.textContaining('2 ilan onay bekliyor'), findsOneWidget);

        final db = _db(tester);
        final listing = db.listings['l-17']!;
        expect(listing.moderation, ModerationStatus.approved);
        expect(listing.expiresAt, testNow.add(AppConfig.listingLifetime));
        expect(
          db.notifications['u-company']!.first.type,
          NotificationType.listingApproved,
        );
        await snapshot('ilan-onaylandi');
      },
    );

    testWidgets(
      'reddederken sebep zorunludur; hazır sebep alana yazılır',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        await _goTo(tester, '/yonetim/onaylar');
        await tapOn(tester, find.text(_second));

        await tapOn(tester, find.widgetWithText(OutlinedButton, 'Reddet'));
        expect(find.text('İlanı reddet'), findsOneWidget);
        for (final preset in [
          'Telefon numarası içeriyor',
          'Eksik ya da yanıltıcı bilgi',
          'Uygunsuz içerik',
          'Tekrar eden ilan',
          'Diğer',
        ]) {
          expect(find.widgetWithText(ChoiceChip, preset), findsOneWidget);
        }

        // Boş sebep gönderilmez.
        await tapOn(tester, find.widgetWithText(FilledButton, 'Reddet'));
        expect(find.text('Sebep en az 5 karakter olmalı'), findsOneWidget);
        expect(find.text('İlanı reddet'), findsOneWidget);
        await snapshot('red-sebebi-hata');

        // Kırpıldıktan sonra 5 karakterden kısa sebep de geçmez.
        await tester.enterText(_input('Sebep'), '  abcd  ');
        await tapOn(tester, find.widgetWithText(FilledButton, 'Reddet'));
        expect(find.text('Sebep en az 5 karakter olmalı'), findsOneWidget);
        expect(
          _db(tester).listings['l-18']!.moderation,
          ModerationStatus.pending,
        );

        // Hazır sebep alana yazılır; ayrıntı eklenebilir.
        await tapOn(tester, find.widgetWithText(ChoiceChip, 'Uygunsuz içerik'));
        TextEditingController? field() =>
            tester.widget<TextFormField>(_input('Sebep')).controller;
        expect(field()!.text, 'Uygunsuz içerik');
        expect(find.text('Sebep en az 5 karakter olmalı'), findsNothing);

        // "Diğer" alanı boşaltır.
        await tapOn(tester, find.widgetWithText(ChoiceChip, 'Diğer'));
        expect(field()!.text, isEmpty);

        await tester.enterText(_input('Sebep'), 'Uygunsuz içerik: ücret yok');
        await tapOn(tester, find.widgetWithText(FilledButton, 'Reddet'));

        expect(find.text('İlanı reddet'), findsNothing);
        expect(find.text('İlanı incele'), findsNothing);
        expect(
          _snack('İlan reddedildi; sebep sahibine iletildi.'),
          findsOneWidget,
        );
        expect(find.text(_second), findsNothing);

        final db = _db(tester);
        final listing = db.listings['l-18']!;
        expect(listing.moderation, ModerationStatus.rejected);
        expect(listing.rejectionReason, 'Uygunsuz içerik: ücret yok');
        final note = db.notifications['u-ayse']!.first;
        expect(note.type, NotificationType.listingRejected);
        expect(note.body, contains('Sebep: Uygunsuz içerik: ücret yok'));
      },
    );

    testWidgets(
      'sebep sheet’inden vazgeçilince ilan beklemeye devam eder',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        await _goTo(tester, '/yonetim/onaylar/l-19');
        await tapOn(tester, find.widgetWithText(OutlinedButton, 'Reddet'));
        await tapOn(
          tester,
          find.widgetWithText(ChoiceChip, 'Tekrar eden ilan'),
        );
        await tapOn(tester, find.widgetWithText(TextButton, 'Vazgeç'));

        expect(find.text('İlanı reddet'), findsNothing);
        expect(find.text('İlanı incele'), findsOneWidget);
        expect(
          _db(tester).listings['l-19']!.moderation,
          ModerationStatus.pending,
        );
      },
    );

    testWidgets(
      'kendi ilanını inceleyen yetkiliye düğme yerine açıklama gösterilir',
      variant: ios,
      (tester) async {
        late String ownId;
        await _pumpAs(
          tester,
          _moderator,
          prepare: (db) async {
            ownId = (await MockListingRepository(db).create(_ownListing())).id;
          },
        );
        await _goTo(tester, '/yonetim/onaylar/$ownId');

        expect(find.text('İlanı incele'), findsOneWidget);
        expect(find.text('Moderatörün kendi ilanı'), findsOneWidget);
        expect(
          find.text('Kendi ilanınızı başka bir yetkili onaylamalı.'),
          findsOneWidget,
        );
        expect(find.widgetWithText(FilledButton, 'Onayla'), findsNothing);
        expect(find.widgetWithText(OutlinedButton, 'Reddet'), findsNothing);
        // Kuyrukta da görünmez.
        await _goTo(tester, '/yonetim/onaylar');
        expect(find.text('Moderatörün kendi ilanı'), findsNothing);
      },
    );

    testWidgets(
      'başkası zaten karar verdiyse dostça hata verilir ve listeye dönülür',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        await _goTo(tester, '/yonetim/onaylar');
        await tapOn(tester, find.text(_first));

        // Bu arada başka bir yetkili ilanı onaylamış (ekran bunu bilmiyor).
        final db = _db(tester);
        db.listings['l-17'] = db.listings['l-17']!.copyWith(
          moderation: ModerationStatus.approved,
        );

        await tapOn(tester, find.widgetWithText(FilledButton, 'Onayla'));
        await tapOn(tester, find.widgetWithText(TextButton, 'Onayla'));

        expect(_snack('Bu ilan zaten değerlendirildi.'), findsOneWidget);
        expect(find.text('İlanı incele'), findsNothing);
        // Liste yenilenmiştir: değerlendirilen ilan yok.
        expect(find.text(_first), findsNothing);
        expect(find.text(_second), findsOneWidget);
      },
    );

    testWidgets(
      'reddederken başkası karar verdiyse sheet kapanır, listeye dönülür',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        await _goTo(tester, '/yonetim/onaylar');
        await tapOn(tester, find.text(_third));
        await tapOn(tester, find.widgetWithText(OutlinedButton, 'Reddet'));

        final db = _db(tester);
        db.listings['l-19'] = db.listings['l-19']!.copyWith(
          moderation: ModerationStatus.approved,
        );
        await tester.enterText(_input('Sebep'), 'Eksik bilgi var');
        await tapOn(tester, find.widgetWithText(FilledButton, 'Reddet'));

        expect(find.text('İlanı reddet'), findsNothing);
        expect(find.text('İlanı incele'), findsNothing);
        expect(_snack('Bu ilan zaten değerlendirildi.'), findsOneWidget);
        expect(db.listings['l-19']!.rejectionReason, isNull);
      },
    );

    testWidgets(
      'bulunamayan ilan için dostça ekran ve listeye dönüş',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        await _goTo(tester, '/yonetim/onaylar/l-yok');

        expect(find.text('İlan bulunamadı'), findsOneWidget);
        expect(find.widgetWithText(OutlinedButton, 'Reddet'), findsNothing);
        await tapOn(tester, find.widgetWithText(FilledButton, 'Listeye dön'));
        expect(_currentPath(tester), '/yonetim/onaylar');
        expect(find.text(_first), findsOneWidget);
      },
    );

    testWidgets(
      'daha önce değerlendirilmiş ilanda düğme çıkmaz',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        // l-20 demo veride reddedilmiştir.
        await _goTo(tester, '/yonetim/onaylar/l-20');

        expect(
          find.textContaining('Bu ilan zaten değerlendirildi: Onaylanmadı'),
          findsOneWidget,
        );
        expect(find.widgetWithText(FilledButton, 'Onayla'), findsNothing);
        expect(find.widgetWithText(OutlinedButton, 'Reddet'), findsNothing);
        await tapOn(tester, find.widgetWithText(FilledButton, 'Listeye dön'));
        expect(_currentPath(tester), '/yonetim/onaylar');
      },
    );

    testWidgets(
      'moderatör de onaylar; sahibine onaylayanın adı yazılır',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _moderator);
        await _goTo(tester, '/yonetim/onaylar');
        await tapOn(tester, find.text(_third));
        await tapOn(tester, find.widgetWithText(FilledButton, 'Onayla'));
        await tapOn(tester, find.widgetWithText(TextButton, 'Onayla'));

        final listing = _db(tester).listings['l-19']!;
        expect(listing.moderation, ModerationStatus.approved);
        expect(listing.reviewedByName, 'Zeynep A.');
      },
    );
  });

  group('moderatör yönetimi', () {
    testWidgets(
      'liste: yönetici ve moderatör, telefon maskesiz',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        await _openAccount(tester);
        await tapOn(tester, find.text('Moderatörler'));

        expect(find.text('Moderatör ekle'), findsOneWidget);
        expect(find.text('Yetkililer'), findsOneWidget);
        expect(find.text('Zeynep Aksoy'), findsOneWidget);
        expect(find.text('0500 000 00 04'), findsOneWidget);
        expect(find.text('Hostes'), findsOneWidget);
        // Yönetici listede görünür ama yetkisi alınamaz.
        expect(find.text('0500 000 00 00'), findsOneWidget);
        expect(find.text('Yönetici'), findsWidgets);
        expect(
          find.widgetWithText(TextButton, 'Yetkiyi kaldır'),
          findsOneWidget,
        );
        await snapshot('moderatorler');
      },
    );

    testWidgets(
      'arama sonucunda telefon: tam numarada açık, ad ya da parçada maskeli',
      variant: ios,
      (tester) async {
        await _pumpAs(tester, _admin);
        await _goTo(tester, '/yonetim/moderatorler');

        Future<void> search(String text) async {
          await tester.enterText(
            find.widgetWithText(TextField, 'Telefon ya da ad ile ara'),
            text,
          );
          await tester.pump(const Duration(milliseconds: 400));
          await tester.pumpAndSettle();
        }

        // Arama kutusundaki yazı da find.text ile eşleşir; yalnızca satırlardaki
        // Text bileşenlerine bakılır.
        Finder shown(String text) => find.byWidgetPredicate(
          (widget) => widget is Text && widget.data == text,
        );

        // Elif Demir yetkili listesinde değildir; telefonu yalnızca arama
        // sonucundan görünür.
        await search('0500 000 00 03');
        expect(find.text('Elif Demir'), findsOneWidget);
        expect(shown('0500 000 00 03'), findsOneWidget);

        await search('elif');
        expect(find.text('Elif Demir'), findsOneWidget);
        expect(shown('5** *** ** 03'), findsOneWidget);
        expect(shown('0500 000 00 03'), findsNothing);

        await search('500 000');
        expect(shown('5** *** ** 03'), findsOneWidget);
        expect(shown('0500 000 00 03'), findsNothing);
      },
    );

    testWidgets('ara, yetki ver, yetkiyi kaldır', variant: ios, (tester) async {
      await _pumpAs(tester, _admin);
      await _goTo(tester, '/yonetim/moderatorler');

      Future<void> search(String text) async {
        await tester.enterText(
          find.widgetWithText(TextField, 'Telefon ya da ad ile ara'),
          text,
        );
        await tester.pump(const Duration(milliseconds: 400));
        await tester.pumpAndSettle();
      }

      // Telefonla ara; sıfırlı yazım da olur.
      await search('0500 000 00 03');
      expect(find.text('Elif Demir'), findsOneWidget);
      expect(find.widgetWithText(FilledButton, 'Yetki ver'), findsOneWidget);
      await snapshot('moderator-arama');

      await tapOn(tester, find.widgetWithText(FilledButton, 'Yetki ver'));
      expect(
        _snack('Elif Demir artık moderatör. Kendisine bildirim gönderildi.'),
        findsOneWidget,
      );
      final db = _db(tester);
      expect(db.accounts['u-hostess']!.staffRole, StaffRole.moderator);
      expect(
        db.notifications['u-hostess']!.first.type,
        NotificationType.staffRoleChanged,
      );
      // Sonuç satırı ve yetkili listesi güncellenir.
      expect(find.text('Zaten moderatör'), findsOneWidget);
      expect(find.widgetWithText(FilledButton, 'Yetki ver'), findsNothing);
      expect(
        find.widgetWithText(TextButton, 'Yetkiyi kaldır'),
        findsNWidgets(2),
      );

      // Adla ara: yönetici "Yönetici" etiketiyle gelir, yetki verilemez.
      await search('yönetici');
      expect(find.text('Servisciler Burada Yönetimi'), findsOneWidget);
      expect(find.widgetWithText(FilledButton, 'Yetki ver'), findsNothing);

      // Bulunamayan arama.
      await search('zzzz');
      expect(find.text('Eşleşen kullanıcı bulunamadı.'), findsOneWidget);

      // Aramayı temizle.
      await tapOn(tester, find.byTooltip('Aramayı temizle'));
      expect(find.text('Eşleşen kullanıcı bulunamadı.'), findsNothing);

      // Yetkiyi kaldır: önce onay istenir. Liste ada göre: yönetici, Elif,
      // Zeynep.
      await tapOn(
        tester,
        find.widgetWithText(TextButton, 'Yetkiyi kaldır').first,
      );
      expect(
        find.textContaining('artık ilanları onaylayıp reddedemeyecek'),
        findsOneWidget,
      );
      await tapOn(tester, find.widgetWithText(TextButton, 'Vazgeç'));
      expect(db.accounts['u-hostess']!.staffRole, StaffRole.moderator);

      await tapOn(
        tester,
        find.widgetWithText(TextButton, 'Yetkiyi kaldır').first,
      );
      // Onay diyaloğunun düğmesi en sonda.
      await tapOn(
        tester,
        find.widgetWithText(TextButton, 'Yetkiyi kaldır').last,
      );
      expect(db.accounts['u-hostess']!.staffRole, StaffRole.none);
      expect(
        _snack('Elif Demir için moderatör yetkisi kaldırıldı.'),
        findsOneWidget,
      );
      expect(
        db.notifications['u-hostess']!.first.title,
        'Moderatör yetkiniz kaldırıldı',
      );
    });

    testWidgets('yetki verilen kullanıcı kuyruğu görür', variant: ios, (
      tester,
    ) async {
      await _pumpAs(tester, _admin);
      await _goTo(tester, '/yonetim/moderatorler');
      await tester.enterText(
        find.widgetWithText(TextField, 'Telefon ya da ad ile ara'),
        'Elif',
      );
      await tester.pump(const Duration(milliseconds: 400));
      await tester.pumpAndSettle();
      await tapOn(tester, find.widgetWithText(FilledButton, 'Yetki ver'));

      // Yönetici çıkar, Elif girer: Yönetim bölümü açılmıştır.
      _container(tester).read(routerProvider).go('/account');
      await tester.pumpAndSettle();
      await tapOn(tester, find.text('Çıkış yap'));
      await tapOn(tester, find.widgetWithText(TextButton, 'Çıkış yap'));
      await tapOn(tester, find.text('Giriş Yap'));
      await tapOn(tester, find.text('Hostes demo'));
      await tapOn(tester, find.text('Kod Gönder'));
      await tester.enterText(find.byType(TextField).last, AppConfig.mockOtp);
      await tester.pumpAndSettle();
      await _openAccount(tester);

      expect(find.text('Yönetim'), findsOneWidget);
      expect(find.text('İlan onayları'), findsOneWidget);
      expect(find.text('Moderatörler'), findsNothing);
    });

    testWidgets(
      'boş durum: yalnızca yönetici varsa açıklama görünür',
      variant: ios,
      (tester) async {
        await _pumpAs(
          tester,
          _admin,
          prepare: (db) async {
            db.accounts[_moderator] = db.accounts[_moderator]!.withStaffRole(
              StaffRole.none,
            );
          },
        );
        await _goTo(tester, '/yonetim/moderatorler');
        expect(find.textContaining('Henüz moderatör yok'), findsOneWidget);
        expect(find.widgetWithText(TextButton, 'Yetkiyi kaldır'), findsNothing);
      },
    );
  });

  // Küçük ekran + büyük yazı + koyu tema (+ açık klavye): taşma olmamalı.
  for (final scale in [1.0, 2.0]) {
    testWidgets(
      'yönetim ekranları taşmadan çizilir (yazı x$scale)',
      variant: ios,
      (tester) async {
        tester.platformDispatcher.textScaleFactorTestValue = scale;
        tester.platformDispatcher.platformBrightnessTestValue = Brightness.dark;
        addTearDown(tester.platformDispatcher.clearAllTestValues);

        await _pumpAs(tester, _admin, size: const Size(375, 667));

        Future<void> check(String screen) async {
          final scrollables = find.byType(Scrollable);
          if (scrollables.evaluate().isNotEmpty) {
            await tester.drag(
              scrollables.first,
              const Offset(0, -3000),
              warnIfMissed: false,
            );
            await tester.pumpAndSettle();
          }
          expect(tester.takeException(), isNull, reason: screen);
          await snapshot('yonetim-x${scale.toInt()}-$screen');
          // Sonraki adımdaki dokunuşlar için başa dön.
          if (scrollables.evaluate().isNotEmpty) {
            await tester.drag(
              scrollables.first,
              const Offset(0, 3000),
              warnIfMissed: false,
            );
            await tester.pumpAndSettle();
          }
        }

        await _openAccount(tester);
        await check('hesabim');

        await tapOn(tester, find.text('İlan onayları'));
        await check('onaylar');

        await tapOn(tester, find.text(_first));
        await check('inceleme');

        // Sebep sheet'i açık klavyeyle.
        await tapOn(tester, find.widgetWithText(OutlinedButton, 'Reddet'));
        await check('red-sheet');
        tester.view.viewInsets = const FakeViewPadding(bottom: 300 * 3);
        await tester.pumpAndSettle();
        await tester.showKeyboard(_input('Sebep'));
        await tester.enterText(
          _input('Sebep'),
          'Çok uzun bir sebep yazısı. ' * 6,
        );
        await tester.pumpAndSettle();
        // Sebep zorunlu: yazarken imleç klavyenin altında kalmamalı.
        expect(
          _caretBottom(tester),
          lessThanOrEqualTo(tester.view.physicalSize.height / 3 - 300),
          reason: 'imleç klavyenin altında',
        );
        await check('red-sheet-klavye');
        await tapOn(tester, find.widgetWithText(FilledButton, 'Reddet'));
        expect(tester.takeException(), isNull, reason: 'red gönderimi');
        tester.view.viewInsets = FakeViewPadding.zero;
        await tester.pumpAndSettle();

        await _goTo(tester, '/yonetim/moderatorler');
        await check('moderatorler');
        await tester.enterText(
          find.widgetWithText(TextField, 'Telefon ya da ad ile ara'),
          'a',
        );
        await tester.enterText(
          find.widgetWithText(TextField, 'Telefon ya da ad ile ara'),
          'Ay',
        );
        await tester.pump(const Duration(milliseconds: 400));
        await tester.pumpAndSettle();
        await check('moderator-arama');
      },
    );
  }
}
