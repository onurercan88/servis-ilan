import '../models/models.dart';

/// Listings servisi. Listeleme metotları yalnızca onaylı ve yayındaki ilanları
/// döner ([mine] hariç).
abstract class ListingRepository {
  /// Onaylanmamış (bekleyen ya da reddedilen) ilanı yalnızca sahibi ve
  /// yetkililer görür; başkası için null döner.
  Future<Listing?> getById(String id);
  Future<List<Listing>> latest({int? limit});
  Future<List<Listing>> byProvince(String province, {int? limit});
  Future<List<Listing>> featured({int? limit});
  Future<List<Listing>> byCompany(String companyId);

  /// Oturum sahibinin tüm ilanları (onay durumundan bağımsız).
  Future<List<Listing>> mine();

  /// Yeni ilan onaya gider (`pending`); yönetici ilanı doğrudan onaylanır.
  Future<Listing> create(ListingInput input);

  /// İçerik değişirse ilan yeniden onaya gider; reddedilmiş ilan da bu yoldan
  /// düzenlenip yeniden gönderilir. Yalnızca iletişim izni kapatılırsa onay
  /// durumu korunur (bkz. [ListingInput.keepsApprovalOf]).
  Future<Listing> update(String id, ListingInput input);
  Future<void> delete(String id);

  /// Yayından kaldırır.
  Future<Listing> unpublish(String id);

  /// Süreyi bugünden itibaren yeniden başlatır ve yayına alır. Yalnızca
  /// onaylı ilanda çalışır; onay bekleyen ya da reddedilen ilanda hata verir.
  Future<Listing> renew(String id);

  /// Yetkili istek; ilan sahibi onay vermediyse hata fırlatır.
  Future<ContactInfo> revealContact(String id);

  Future<void> report(String id, ReportReason reason, String note);
}
