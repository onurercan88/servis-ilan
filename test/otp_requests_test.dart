import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/providers/otp_provider.dart';

import 'helpers.dart';

void main() {
  group('OtpRequests', () {
    late List<String> sent;
    late DateTime now;
    late OtpRequests requests;

    setUp(() {
      sent = [];
      now = DateTime(2026, 12, 13, 12);
      requests = OtpRequests((phone) async {
        sent.add(phone);
      }, clock: () => now);
    });

    test(
      'geçerli kod varken yeniden SMS istemez, kalan süreyi döner',
      () async {
        final first = await requests.ensureSent('5001112233');
        expect(first, (sent: true, resendIn: const Duration(seconds: 60)));

        now = now.add(const Duration(seconds: 20));
        final second = await requests.ensureSent('5001112233');
        expect(second, (sent: false, resendIn: const Duration(seconds: 40)));

        now = now.add(const Duration(minutes: 2));
        final third = await requests.ensureSent('5001112233');
        expect(third, (sent: false, resendIn: Duration.zero));
        expect(sent, ['5001112233']);
      },
    );

    test('kod eskiyince ve başka numarada yeni SMS ister', () async {
      await requests.ensureSent('5001112233');
      await requests.ensureSent('5004445566');
      now = now.add(OtpRequests.reuseFor);
      expect((await requests.ensureSent('5001112233')).sent, isTrue);
      expect(sent, ['5001112233', '5004445566', '5001112233']);
    });

    test('cihaz saati geri alınırsa eski kayda güvenilmez', () async {
      await requests.ensureSent('5001112233');
      now = now.subtract(const Duration(hours: 1));
      expect((await requests.ensureSent('5001112233')).sent, isTrue);
    });

    test('kullanılan koddan sonra yeni SMS istenir', () async {
      await requests.ensureSent('5001112233');
      requests.consumed('5001112233');
      expect((await requests.ensureSent('5001112233')).sent, isTrue);
      expect(sent, hasLength(2));
    });

    test('"Tekrar gönder" her durumda yeni SMS ister', () async {
      await requests.ensureSent('5001112233');
      expect((await requests.send('5001112233')).sent, isTrue);
      expect(sent, hasLength(2));
    });

    test('başarısız istek hatırlanmaz', () async {
      var fail = true;
      final flaky = OtpRequests((phone) async {
        if (fail) throw StateError('gönderilemedi');
        sent.add(phone);
      }, clock: () => now);

      await expectLater(flaky.ensureSent('5001112233'), throwsStateError);
      fail = false;
      expect((await flaky.ensureSent('5001112233')).sent, isTrue);
      expect(sent, hasLength(1));
    });
  });

  const ios = TargetPlatformVariant(<TargetPlatform>{TargetPlatform.iOS});

  testWidgets(
    'aynı numarayla geri dönülünce ikinci SMS istenmez',
    variant: ios,
    (tester) async {
      await pumpApp(tester);
      await tapOn(tester, find.text('Giriş Yap'));
      await tester.enterText(
        find.widgetWithText(TextFormField, 'Cep telefonu'),
        '0509 999 99 99',
      );
      await tapOn(tester, find.text('Kod Gönder'));
      expect(find.text(otpStillValidMessage), findsNothing);

      await tapOn(tester, find.byType(BackButton));
      // tapOn açık bildirimi kaldırır; aşağıdaki bildirim görülsün diye tap.
      await tester.tap(find.text('Kod Gönder'));
      await tester.pumpAndSettle();
      expect(find.text(otpStillValidMessage), findsOneWidget);
      expect(find.textContaining('Tekrar gönder ('), findsOneWidget);
    },
  );

  testWidgets('giriş yapılınca kod kullanılmış sayılır', variant: ios, (
    tester,
  ) async {
    await pumpApp(tester);
    await login(tester, 'Firma');
    await logout(tester);

    await login(tester, 'Firma');
    expect(find.text(otpStillValidMessage), findsNothing);
    expect(navigationItem('Hesabım'), findsOneWidget);
  });
}
