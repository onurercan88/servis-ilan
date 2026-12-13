import '../models/models.dart';

/// Moderation servisi (ilan onayı) ve yönetici işlemleri. Yetki kontrolü
/// sunucudadır; yetkisiz istek `forbidden` hatası verir.
abstract class ModerationRepository {
  /// Onay bekleyen ilanlar, en eskiden yeniye ([Listing.submittedAt]).
  /// Oturum sahibinin kendi ilanları dahil değildir (onaylayamaz). Yalnızca
  /// moderatör ve yönetici.
  Future<List<Listing>> pending();

  /// [pending] ile aynı kapsamdaki ilan sayısı (rozet için).
  Future<int> pendingCount();

  /// İlanı onaylar; 14 günlük süre bu andan başlar ve sahibine bildirim gider.
  /// Kendi ilanını onaylayamaz. [submittedAt] yetkilinin ekranda gördüğü
  /// gönderim zamanıdır: ilan bu arada yeniden gönderilmişse karar verilmez
  /// (`conflict`).
  Future<Listing> approve(String listingId, {DateTime? submittedAt});

  /// İlanı reddeder; [reason] zorunludur (kırpıldıktan sonra 5-300 karakter)
  /// ve sahibine bildirimle iletilir. Kendi ilanını reddedemez.
  /// [submittedAt] için [approve] ile aynı kural geçerlidir.
  Future<Listing> reject(
    String listingId,
    String reason, {
    DateTime? submittedAt,
  });

  /// Yetkili hesaplar: yönetici(ler) önce, sonra moderatörler (ada göre).
  /// Yalnızca yönetici.
  Future<List<User>> moderators();

  /// Telefon rakamları ya da ad (firma adı dahil) parçasıyla kullanıcı arar;
  /// boş sorguda boş liste döner. Yönetici hesaplar `staffRole` ile görünür.
  /// Yalnızca yönetici.
  Future<List<Account>> searchUsers(String query);

  /// Moderatör yetkisi verir ya da alır ve kullanıcıya bildirim gönderir.
  /// Yönetici hesabı üzerinde işlem yapılamaz. Yalnızca yönetici.
  Future<User> setModerator(String userId, bool enabled);
}
