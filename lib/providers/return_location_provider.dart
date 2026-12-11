import 'package:flutter_riverpod/flutter_riverpod.dart';

/// Misafirden giriş istendiğinde bulunduğu sayfa; doğrulamadan sonra oraya
/// dönülür.
class ReturnLocation extends Notifier<String?> {
  @override
  String? build() => null;

  void remember(String location) => state = location;

  /// Saklanan sayfayı döner ve unutur.
  String? take() {
    final location = state;
    state = null;
    return location;
  }
}

final returnLocationProvider = NotifierProvider<ReturnLocation, String?>(
  ReturnLocation.new,
);
