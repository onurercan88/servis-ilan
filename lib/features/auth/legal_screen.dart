import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../shared/widgets/common.dart';

/// Taslak metinler. Yayından önce hukuk danışmanınca hazırlanan metinlerle
/// değiştirilmelidir.
class LegalScreen extends StatelessWidget {
  const LegalScreen({super.key, required this.document});

  /// `privacy` veya `terms`.
  final String document;

  static const _privacy = [
    (
      'Toplanan veriler',
      'Ad soyad, telefon numarası, il/ilçe, mesleki bilgiler (ehliyet, belge, '
          'deneyim, araç) ve isteğe bağlı fotoğraf/logo.',
    ),
    (
      'İşleme amacı',
      'Üyeliğin oluşturulması, ilanların yayınlanması, ilan sahipleriyle '
          'iletişim kurulması ve güvenliğin sağlanması.',
    ),
    (
      'Telefon numarasının paylaşımı',
      'Numaranız yalnızca ilan yayınlarken verdiğiniz açık onayla ve giriş '
          'yapmış üyelere gösterilir. Onayınızı ilanı düzenleyerek geri '
          'çekebilirsiniz.',
    ),
    (
      'Haklarınız',
      '6698 sayılı KVKK’nın 11. maddesi kapsamında verilerinize erişme, '
          'düzeltme ve silme haklarına sahipsiniz. Hesap ayarlarından '
          'hesabınızı silebilirsiniz.',
    ),
  ];

  static const _terms = [
    (
      'İlan sorumluluğu',
      'İlan içeriklerinin doğruluğundan ilan sahibi sorumludur.',
    ),
    (
      'Yasak içerikler',
      'Yanıltıcı, hukuka aykırı, ayrımcı veya başkasına ait bilgi içeren '
          'ilanlar yayından kaldırılır.',
    ),
    (
      'Platformun rolü',
      'Platform yalnızca tarafları buluşturur; iş sözleşmesinin tarafı '
          'değildir.',
    ),
  ];

  @override
  Widget build(BuildContext context) {
    final isPrivacy = document == 'privacy';
    final theme = Theme.of(context);
    return Scaffold(
      appBar: AppBar(
        title: Text(isPrivacy ? 'Aydınlatma Metni' : 'Kullanım Koşulları'),
      ),
      body: SafeArea(
        child: ListView(
          padding: const EdgeInsets.fromLTRB(
            AppSpacing.page,
            AppSpacing.sm,
            AppSpacing.page,
            AppSpacing.xxl,
          ),
          children: [
            const InfoBanner(
              text: 'Bu metin taslaktır; yayın öncesinde güncellenecektir.',
            ),
            for (final (title, body) in isPrivacy ? _privacy : _terms) ...[
              const SizedBox(height: AppSpacing.lg),
              Card(
                child: Padding(
                  padding: const EdgeInsets.all(AppSpacing.xl),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(title, style: theme.textTheme.titleMedium),
                      const SizedBox(height: AppSpacing.sm),
                      Text(body, style: theme.textTheme.bodyMedium),
                    ],
                  ),
                ),
              ),
            ],
          ],
        ),
      ),
    );
  }
}
