import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:servis_ilan/features/auth/phone_field.dart';

void main() {
  late TextEditingController controller;
  final form = GlobalKey<FormState>();

  Future<void> pump(WidgetTester tester) async {
    controller = TextEditingController();
    addTearDown(controller.dispose);
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Form(
            key: form,
            child: PhoneField(controller: controller),
          ),
        ),
      ),
    );
    await tester.showKeyboard(find.byType(TextField));
  }

  /// Klavyeden tek tek yazar.
  void type(WidgetTester tester, String keys) {
    for (final key in keys.split('')) {
      final text = controller.text + key;
      tester.testTextInput.updateEditingValue(
        TextEditingValue(
          text: text,
          selection: TextSelection.collapsed(offset: text.length),
        ),
      );
    }
  }

  for (final (typed, kept) in [
    ('5000000001999', '5000000001'),
    ('05000000001999', '05000000001'),
    ('+905000000001999', '+905000000001'),
    ('0500 000 00 01 99', '0500 000 00 01 '),
  ]) {
    testWidgets('"$typed" yazılınca fazla hane alınmaz', (tester) async {
      await pump(tester);
      type(tester, typed);
      expect(controller.text, kept);
      expect(form.currentState!.validate(), isTrue);
    });
  }

  testWidgets('eksik numara hata verir', (tester) async {
    await pump(tester);
    type(tester, '050000000');
    expect(form.currentState!.validate(), isFalse);
    await tester.pump();
    expect(find.textContaining('Geçerli bir cep telefonu'), findsOneWidget);
  });

  testWidgets('yapıştırılan uzun numara kırpılmaz, hata verir', (tester) async {
    await pump(tester);
    await tester.enterText(find.byType(TextField), '5000000001999');
    expect(controller.text, '5000000001999');
    expect(form.currentState!.validate(), isFalse);
  });

  testWidgets('tamamlanan numaranın başına 0 eklenebilir, hane silinebilir', (
    tester,
  ) async {
    await pump(tester);
    type(tester, '5000000001');
    await tester.enterText(find.byType(TextField), '05000000001');
    expect(controller.text, '05000000001');
    await tester.enterText(find.byType(TextField), '0500000000');
    expect(controller.text, '0500000000');
  });
}
