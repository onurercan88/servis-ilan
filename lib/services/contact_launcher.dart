import 'package:url_launcher/url_launcher.dart';

/// Telefon ve WhatsApp açma. Cihaz desteklemiyorsa false döner.
class ContactLauncher {
  const ContactLauncher();

  Future<bool> call(String phone) =>
      _open(Uri(scheme: 'tel', path: '+90$phone'));

  Future<bool> whatsApp(String phone, String message) =>
      _open(Uri.https('wa.me', '/90$phone', {'text': message}));

  Future<bool> email(String address) =>
      _open(Uri(scheme: 'mailto', path: address));

  Future<bool> _open(Uri uri) async {
    try {
      return await launchUrl(uri, mode: LaunchMode.externalApplication);
    } catch (_) {
      return false;
    }
  }
}
