import 'package:dio/dio.dart';
import 'package:url_launcher/url_launcher.dart';

/// Telefon, WhatsApp, e-posta ve bilgi sayfası açma. Açılamazsa false döner.
class ContactLauncher {
  const ContactLauncher([this._launch = launchUrl]);

  final Future<bool> Function(Uri uri, {LaunchMode mode}) _launch;

  Future<bool> call(String phone) =>
      _open(Uri(scheme: 'tel', path: '+90$phone'));

  Future<bool> whatsApp(String phone, String message) =>
      _open(Uri.https('wa.me', '/90$phone', {'text': message}));

  Future<bool> email(String address) =>
      _open(Uri(scheme: 'mailto', path: address));

  /// Sunucudaki bilgi sayfasını uygulama içi tarayıcıda açar. Tarayıcı 404
  /// yanıtını da "açıldı" saydığı için sayfa önce sorulur: yayında değilse ya da
  /// sunucuya ulaşılamıyorsa tarayıcı hiç açılmaz.
  Future<bool> webPage(Uri page) async {
    const wait = Duration(seconds: 8);
    final dio = Dio(BaseOptions(connectTimeout: wait, receiveTimeout: wait));
    try {
      await dio.headUri<void>(page);
    } catch (_) {
      return false;
    } finally {
      dio.close();
    }
    return _open(page, LaunchMode.inAppBrowserView);
  }

  Future<bool> _open(
    Uri uri, [
    LaunchMode mode = LaunchMode.externalApplication,
  ]) async {
    try {
      return await _launch(uri, mode: mode);
    } catch (_) {
      return false;
    }
  }
}
