import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../providers/core_providers.dart';
import 'widgets/common.dart';

/// Sunucudaki herkese açık bilgi sayfaları (`server/site`). Metinler yalnızca
/// orada durur; uygulama sayfayı açar.
enum InfoPage {
  privacy('/gizlilik', 'Gizlilik Politikası ve KVKK Aydınlatma Metni'),
  support('/destek', 'Destek sayfası');

  const InfoPage(this.path, this.title);

  final String path;
  final String title;
}

/// Sayfayı açar; açılamazsa nedenini söyler ve yeniden denemeyi önerir.
Future<void> openInfoPage(BuildContext context, WidgetRef ref, InfoPage page) =>
    ref.read(inFlightProvider).run(() async {
      final url = ref.read(appConfigProvider).pageUrl(page.path);
      final launcher = ref.read(contactLauncherProvider);
      if (url == null) {
        showMessage(
          context,
          'Bu deneme sürümü örnek veriyle çalışır. “${page.title}” yalnızca '
          'sunucuya bağlı sürümde açılır.',
        );
        return;
      }
      while (!await launcher.webPage(url)) {
        if (!context.mounted) return;
        final retry = await confirm(
          context,
          title: 'Sayfa açılamadı',
          message:
              '“${page.title}” şu an açılamıyor. İnternet bağlantınızı kontrol '
              'edip yeniden deneyin. Sorun sürerse sayfayı daha sonra şu '
              'adresten açabilirsiniz: $url',
          confirmLabel: 'Tekrar dene',
        );
        if (!retry) return;
      }
    }, key: 'info-page');

/// Kişisel veri sunucuya gitmeden önce görünen kısa bilgilendirme. Onay
/// istemez: aydınlatma metni kabul edilmez, okunur.
class PrivacyNotice extends ConsumerWidget {
  const PrivacyNotice({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      Text(
        'Kişisel verilerinizi nasıl işlediğimizi aydınlatma metninde anlattık.',
        style: Theme.of(context).textTheme.bodyMedium,
      ),
      TextButton(
        onPressed: () => openInfoPage(context, ref, InfoPage.privacy),
        // Bağlantı üstteki cümleyle aynı hizada başlasın.
        style: TextButton.styleFrom(padding: EdgeInsets.zero),
        child: const Text('KVKK Aydınlatma Metni'),
      ),
    ],
  );
}
