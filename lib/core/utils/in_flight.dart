/// Aynı eylemin art arda tetiklenmesini (çift dokunuş, yeniden giriş) önler.
///
/// [run], aynı anahtarla başlamış bir çağrı sürerken gelen çağrıyı çalıştırmaz
/// ve null döner. Anahtar ilk `await`'ten önce, eşzamanlı alındığı için aynı
/// karede gelen ikinci dokunuş da engellenir: düğmeyi kapatmak (`setState`)
/// yalnızca bir sonraki karede görünür ve o zamana kadar eski `onPressed`
/// çalışmaya devam eder.
class InFlight {
  final _running = <Object?>{};

  /// [key] anahtarlı bir çağrı sürüyor mu.
  bool isRunning([Object? key]) => _running.contains(key);

  Future<T?> run<T>(Future<T> Function() action, {Object? key}) async {
    if (!_running.add(key)) return null;
    try {
      return await action();
    } finally {
      _running.remove(key);
    }
  }
}
