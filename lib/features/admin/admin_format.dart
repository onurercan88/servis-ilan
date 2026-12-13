import '../../core/errors/app_exception.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';

/// "5 saat önce gönderildi". Saat farkı gerçek zamandan hesaplanır; 7 günden
/// eski gönderimlerde tarih yazılır.
String formatSubmitted(DateTime submittedAt, DateTime now) {
  final elapsed = now.difference(submittedAt);
  if (elapsed.inMinutes < 1) return 'Az önce gönderildi';
  if (elapsed.inMinutes < 60) {
    return '${elapsed.inMinutes} dakika önce gönderildi';
  }
  if (elapsed.inHours < 24) return '${elapsed.inHours} saat önce gönderildi';
  if (elapsed.inDays < 7) return '${elapsed.inDays} gün önce gönderildi';
  return '${formatDate(submittedAt)} tarihinde gönderildi';
}

/// İlan sahibinin hesap türü. Telefon gibi özel bilgiler ilanda yer almaz;
/// tür, ilan tipinden bellidir.
UserRole ownerRole(Listing listing) {
  if (listing.type.isWanted) return UserRole.company;
  return listing.type == ListingType.hostessSeeking
      ? UserRole.hostess
      : UserRole.driver;
}

/// İlan sahibinin iletişim tercihi (numara kendisi gösterilmez).
String contactSummary(ContactPreference contact) {
  if (contact.allowCall && contact.allowWhatsApp) {
    return 'Telefonla arama ve WhatsApp onaylı';
  }
  if (contact.allowCall) return 'Telefonla arama onaylı';
  if (contact.allowWhatsApp) return 'Yalnızca WhatsApp onaylı';
  return 'Telefon numarası paylaşılmıyor';
}

/// Karar ekranında yeniden denemenin anlamı olmayan hatalar: ilan silinmiş,
/// başkası karar vermiş ya da yetki kalkmış. Ekrandan listeye dönülür.
bool isFinalReviewError(Object error) =>
    error is AppException &&
    (error.code == 'invalid_state' ||
        error.code == 'not_found' ||
        error.code == 'forbidden');

/// Yetkili incelerken sahibi ilanı yeniden göndermiş: ekrandan çıkılmaz, güncel
/// hali getirilip yeniden incelenir.
bool isStaleReviewError(Object error) =>
    error is AppException && error.code == 'conflict';
