import '../models/models.dart';

/// Listings servisi. Listeleme metotları yalnızca yayındaki ilanları döner
/// ([mine] hariç).
abstract class ListingRepository {
  Future<Listing?> getById(String id);
  Future<List<Listing>> latest({int? limit});
  Future<List<Listing>> byProvince(String province, {int? limit});
  Future<List<Listing>> featured({int? limit});
  Future<List<Listing>> byCompany(String companyId);

  /// Oturum sahibinin tüm ilanları.
  Future<List<Listing>> mine();

  Future<Listing> create(ListingInput input);
  Future<Listing> update(String id, ListingInput input);
  Future<void> delete(String id);

  /// Yayından kaldırır.
  Future<Listing> unpublish(String id);

  /// Süreyi bugünden itibaren yeniden başlatır ve yayına alır.
  Future<Listing> renew(String id);

  /// Yetkili istek; ilan sahibi onay vermediyse hata fırlatır.
  Future<ContactInfo> revealContact(String id);

  Future<void> report(String id, ReportReason reason, String note);
}
