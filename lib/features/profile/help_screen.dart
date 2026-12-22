import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/config/app_config.dart';
import '../../core/theme/app_theme.dart';
import '../../providers/core_providers.dart';
import '../../shared/info_page.dart';
import '../../shared/widgets/common.dart';

class HelpScreen extends ConsumerWidget {
  const HelpScreen({super.key});

  static final _questions = [
    (
      'İlanım ne kadar yayında kalır?',
      '${AppConfig.listingLifetime.inDays} gün. Süresi dolmadan veya dolduktan '
          'sonra İlanlarım ekranından yenileyebilirsiniz.',
    ),
    (
      'Telefon numaram herkese görünür mü?',
      'Hayır. Yalnızca ilan yayınlarken onay verirseniz, giriş yapmış üyeler '
          'isteyerek görüntüleyebilir.',
    ),
    (
      'İlanımı nasıl düzenler veya kaldırırım?',
      'Hesabım → İlanlarım ekranındaki düğmeleri kullanın.',
    ),
    (
      'Uygunsuz bir ilan gördüm.',
      'İlan detayındaki "Şikâyet Et" düğmesiyle bize bildirin.',
    ),
    ('Üyelik ücretli mi?', 'Hayır, bu sürümde tüm özellikler ücretsizdir.'),
  ];

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    final email = ref.watch(appConfigProvider).supportEmail;
    return Scaffold(
      appBar: AppBar(title: const Text('Yardım ve Destek')),
      body: ListView(
        padding: const EdgeInsets.fromLTRB(
          AppSpacing.page,
          AppSpacing.sm,
          AppSpacing.page,
          AppSpacing.xxl,
        ),
        children: [
          for (final (question, answer) in _questions)
            Padding(
              padding: const EdgeInsets.only(bottom: AppSpacing.md),
              child: Card(
                // Açılır satırın çizgisiz, yuvarlak biçimi temadan gelir.
                child: ExpansionTile(
                  title: Text(question),
                  childrenPadding: const EdgeInsets.fromLTRB(
                    AppSpacing.xl,
                    AppSpacing.xs,
                    AppSpacing.xl,
                    AppSpacing.xl,
                  ),
                  expandedCrossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      answer,
                      style: theme.textTheme.bodyMedium?.copyWith(
                        color: theme.colorScheme.onSurfaceVariant,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          const SizedBox(height: AppSpacing.md),
          if (email.isEmpty)
            OutlinedButton.icon(
              onPressed: () => openInfoPage(context, ref, InfoPage.support),
              icon: const Icon(Icons.support_agent),
              label: Text(InfoPage.support.title),
            )
          else
            OutlinedButton.icon(
              onPressed: () async {
                final opened = await ref
                    .read(contactLauncherProvider)
                    .email(email);
                if (!opened && context.mounted) {
                  showMessage(context, 'Destek adresi: $email');
                }
              },
              icon: const Icon(Icons.mail_outline),
              label: const Text('Destek ekibine yaz'),
            ),
        ],
      ),
    );
  }
}
