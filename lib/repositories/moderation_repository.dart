import '../models/models.dart';

/// Moderation servisi (ilan onayı, şikâyetler, yayından kaldırma) ve yönetici
/// işlemleri. Yetki kontrolü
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

  /// Yayındaki (onaylı) ilanı yayından kaldırır: ilan onaylanmamış olur,
  /// [reason] (ret sebebiyle aynı kurallar) sahibine bildirilir ve açık
  /// şikâyetleri kapanır. Sahibi düzeltip yeniden gönderebilir. Kendi ilanını
  /// kaldıramaz; onaylı olmayan ilanda `invalid_state`. [submittedAt] onaydaki
  /// gibidir: ilan bu arada yeniden gönderilmişse `conflict`.
  Future<Listing> remove(
    String listingId,
    String reason, {
    DateTime? submittedAt,
  });

  /// Açık şikâyeti olan onaylı ilanlar, en uzun süredir bekleyen önce.
  /// Yetkilinin kendi ilanları dahil değildir.
  Future<List<ReportedListing>> reports();

  /// [reports] ile aynı kapsamdaki ilan sayısı (rozet için).
  Future<int> reportedCount();

  /// İlanın açık şikâyetlerini kapatır. [until] yetkilinin gördüğü en yeni
  /// şikâyetin zamanıdır: sonradan gelenler açık kalır.
  Future<void> dismissReports(String listingId, {DateTime? until});

  /// Engellenen hesaplar (ada göre). Yalnızca yönetici.
  Future<List<User>> blockedAccounts();

  /// Hesabı engeller ya da engeli kaldırır. Engellenen hesabın oturumu kapanır,
  /// ilanları görünmez olur ve moderatör yetkisi alınır. Yönetici hesabı
  /// engellenemez. Yalnızca yönetici.
  Future<User> setBlocked(String userId, bool blocked);

  /// Yetkili hesaplar: yönetici(ler) önce, sonra moderatörler (ada göre).
  /// Yalnızca yönetici.
  Future<List<User>> moderators();

  /// Telefon rakamları ya da ad (firma adı dahil) parçasıyla kullanıcı arar;
  /// boş sorguda boş liste döner. Yönetici hesaplar `staffRole` ile görünür.
  /// Telefon yalnızca tam (10 haneli) numara sorgusunda açık döner; ad ya da
  /// numara parçası aramasında maskelidir ("5** *** ** 67"). Yalnızca yönetici.
  Future<List<Account>> searchUsers(String query);

  /// Moderatör yetkisi verir ya da alır ve kullanıcıya bildirim gönderir.
  /// Yönetici hesabı üzerinde işlem yapılamaz. Yalnızca yönetici.
  Future<User> setModerator(String userId, bool enabled);
}
