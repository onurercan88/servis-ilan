import 'dart:io';

import 'package:integration_test/integration_test_driver_extended.dart';

/// Simülatörden gelen ekran görüntülerini diske yazar.
Future<void> main() => integrationDriver(
  onScreenshot: (name, bytes, [args]) async {
    final file = await File('simulator/akis/$name.png').create(recursive: true);
    await file.writeAsBytes(bytes);
    return true;
  },
);
