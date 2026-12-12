import 'dart:io' show Platform;

import 'package:flutter_test/flutter_test.dart' show addTearDown;
import 'package:integration_test/integration_test.dart';

import '../test/helpers.dart' as helpers;
import '../test/widget_test.dart' as flows;

/// `test/widget_test.dart` içindeki akışları simülatörde, emülatörde ya da
/// cihazda çalıştırır ve ekran görüntülerini alır:
///
/// `flutter drive --driver=test_driver/integration_test.dart
/// --target=integration_test/app_flow_test.dart`
void main() {
  final binding = IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  var count = 0;

  // Android'de Flutter yüzeyi bitmap'e çizilemez; ekran görüntüsünden önce
  // görüntü yüzeyine çevrilmesi gerekir (iOS'ta gerekmez). Çeviri her testin
  // sonunda kendiliğinden geri alındığı için her testte bir kez yapılır.
  // Testler `variant: ios` ile koştuğundan `defaultTargetPlatform` burada hep
  // iOS görünür; gerçek platform `Platform.isAndroid` ile anlaşılır.
  var surfaceIsImage = false;

  helpers.snapshot = (name) async {
    if (Platform.isAndroid) {
      if (!surfaceIsImage) {
        await binding.convertFlutterSurfaceToImage();
        surfaceIsImage = true;
        addTearDown(() => surfaceIsImage = false);
      }
      // Belgeye göre çeviriden sonra bir kare çizilmeden görüntü alınmaz.
      // Son kare görüntü yüzeyine biraz geç ulaştığından, onay penceresi gibi
      // az önce kapanan öğeler görüntüde kalabiliyordu (emülatörde 16 ve 17
      // numaralı görüntüler). Bir kare çizip kısa süre bekleyerek önlenir.
      await binding.pump();
      await Future<void>.delayed(const Duration(milliseconds: 300));
    }
    final number = (++count).toString().padLeft(2, '0');
    await binding.takeScreenshot('$number-$name');
  };
  flows.main();
}
