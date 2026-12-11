import 'package:integration_test/integration_test.dart';

import '../test/helpers.dart' as helpers;
import '../test/widget_test.dart' as flows;

/// `test/widget_test.dart` içindeki akışları simülatörde ya da cihazda
/// çalıştırır ve ekran görüntülerini alır:
///
/// `flutter drive --driver=test_driver/integration_test.dart
/// --target=integration_test/app_flow_test.dart`
void main() {
  final binding = IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  var count = 0;
  helpers.snapshot = (name) async {
    final number = (++count).toString().padLeft(2, '0');
    await binding.takeScreenshot('$number-$name');
  };
  flows.main();
}
