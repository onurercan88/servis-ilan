// Sayfa denetimi gerçek HTTP ile sınanır. Bu dosyada testWidgets kullanmayın:
// test bağlayıcısı HttpClient'ı sahtesiyle değiştirir.
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:servis_ilan/core/config/app_config.dart';
import 'package:servis_ilan/services/contact_launcher.dart';
import 'package:url_launcher/url_launcher.dart';

void main() {
  late HttpServer server;
  late AppConfig config;
  final opened = <(Uri, LaunchMode)>[];
  final launcher = ContactLauncher((
    uri, {
    mode = LaunchMode.platformDefault,
  }) async {
    opened.add((uri, mode));
    return true;
  });

  setUp(() async {
    opened.clear();
    server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    server.listen((request) {
      request.response
        ..statusCode = request.uri.path == '/gizlilik' ? 200 : 404
        ..close();
    });
    config = AppConfig(
      useApi: true,
      apiBaseUrl: 'http://127.0.0.1:${server.port}',
    );
  });
  tearDown(() => server.close(force: true));

  test('yayındaki sayfa uygulama içi tarayıcıda açılır', () async {
    final page = config.pageUrl('/gizlilik')!;
    expect(await launcher.webPage(page), isTrue);
    expect(opened, [(page, LaunchMode.inAppBrowserView)]);
  });

  test('sayfa 404 ise ya da sunucu yoksa tarayıcı açılmaz', () async {
    expect(await launcher.webPage(config.pageUrl('/destek')!), isFalse);
    await server.close(force: true);
    expect(await launcher.webPage(config.pageUrl('/gizlilik')!), isFalse);
    expect(opened, isEmpty);
  });

  test('sayfa adresi API adresinden türer, örnek veride yoktur', () {
    const api = AppConfig(useApi: true, apiBaseUrl: 'https://api.test/v1/');
    expect('${api.pageUrl('/gizlilik')}', 'https://api.test/gizlilik');
    expect(const AppConfig(useApi: false).pageUrl('/gizlilik'), isNull);
  });
}
