import '../models/models.dart';

/// Kullanıcının kullanıcıyı engellemesi. Engellenen kişinin ilanları
/// engelleyene listelerde, aramada, firma sayfasında ve favorilerde görünmez.
/// Tek yönlüdür; karşı tarafa bildirim gitmez.
abstract class BlockRepository {
  /// Engellenen kullanıcılar, en son engellenen önce.
  Future<List<BlockedUser>> blocked();

  /// Zaten engelliyse bir şey yapmaz. Kendini engelleyemez.
  Future<void> block(String userId);

  Future<void> unblock(String userId);
}
