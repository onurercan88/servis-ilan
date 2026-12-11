import '../models/models.dart';

/// Notifications servisi. Push altyapısı eklendiğinde cihaz anahtarı kaydı da
/// burada yapılacak.
abstract class NotificationRepository {
  Future<List<AppNotification>> list();
  Future<void> markRead(String id);
  Future<void> markAllRead();
}
