import 'package:material_ui/material_ui.dart';

import '../../core/config/app_config.dart';
import '../../core/theme/app_theme.dart';
import '../../shared/widgets/common.dart';

/// Kullanım koşulları TASLAĞI. Bir hukukçu onaylamadan taslak uyarısını
/// kaldırmayın. Kişisel verilerle ilgili metin burada değil, sunucudaki
/// `/gizlilik` sayfasındadır (bkz. `InfoPage.privacy`).
class TermsScreen extends StatelessWidget {
  const TermsScreen({super.key});

  static const _sections = [
    (
      'Taraflar ve kabul',
      'Bu koşullar, ${AppConfig.appName} uygulamasının işletmecisi ile üye '
          'arasındadır. İşletmecinin adı ve iletişim bilgisi uygulamanın web '
          'destek sayfasındadır. Üyelik formundaki kutuyu işaretleyip üye '
          'olduğunuzda koşulları kabul etmiş olursunuz.',
    ),
    (
      'Uygulamanın rolü',
      'Uygulama, servis taşımacılığında firmaların, araç sahiplerinin, '
          'şoförlerin ve hosteslerin ilan verip birbirine ulaştığı bir '
          'alandır. İlandaki işin, sözleşmenin ya da ödemenin tarafı '
          'değildir.\n\n'
          'Üyelerin kimliğini, ehliyetini, SRC ve psikoteknik belgelerini, '
          'araçlarını ve ilanların doğruluğunu biz doğrulamayız. Anlaşmadan '
          'önce bunları kendiniz kontrol edin.',
    ),
    (
      'Üyelik',
      '• Üye olmak için 18 yaşını doldurmuş olmalısınız.\n'
          '• Verdiğiniz bilgiler doğru ve güncel olmalıdır.\n'
          '• Firma hesabı açıyorsanız firma adına işlem yapmaya yetkili '
          'olmalısınız.\n'
          '• Hesabınızı başkasına kullandırmayın, SMS ile gelen kodu kimseyle '
          'paylaşmayın.',
    ),
    (
      'İlan ve profil kuralları',
      'İlan gerçek bir iş, araç ya da iş arama için verilir. İçeriğinden ilanı '
          'veren üye sorumludur. Şunlar yasaktır:\n\n'
          '• Yanıltıcı ya da hukuka aykırı içerik\n'
          '• Ayrımcı, aşağılayan, tehdit eden ya da müstehcen ifade ve '
          'görseller\n'
          '• Başkasına ait bilgi ya da görseli izinsiz kullanmak\n'
          '• İlan ve profil yazılarına telefon numarası yazmak\n'
          '• Aynı ilanı tekrar tekrar vermek, ilan dışı reklam yapmak\n\n'
          'Uygunsuz içeriğe ve başkalarını rahatsız eden üyelere hoşgörü '
          'göstermeyiz.',
    ),
    (
      'İnceleme, kaldırma ve engelleme',
      'İlanları yayımlanmadan önce kurallara uygunluk için inceleriz; '
          'doğruluklarını denetlemeyiz. Kurallara uymayan ilanı '
          'reddedebilir ya da sonradan yayından kaldırabiliriz; nedenini '
          'İlanlarım ekranında görürsünüz. Kuralları ağır biçimde ya da tekrar '
          'tekrar çiğneyen hesabı engelleyebiliriz. Karara itiraz etmek için '
          'destek sayfasındaki adrese yazın.\n\n'
          'Uygunsuz bir ilanı “Şikâyet Et” düğmesiyle bildirebilir, bir '
          'üyeyi engelleyip ilanlarını gizleyebilirsiniz.',
    ),
    (
      'Telefon numaraları',
      'Başka bir üyenin numarasını yalnızca ilanı için arayın ya da yazın. '
          'Numaraları toplamak, başkasına vermek ve reklam için kullanmak '
          'yasaktır.',
    ),
    (
      'Ücret',
      'Uygulama şu an ücretsizdir. İleride ücretli bir özellik eklenirse '
          'onayınız olmadan ücret alınmaz.',
    ),
    (
      'İçeriğiniz',
      'Yazdığınız ilanlar ve yüklediğiniz görseller sizindir. Bunları '
          'uygulamada gösterebilmemiz için, siz silene kadar kullanmamıza izin '
          'verirsiniz.',
    ),
    (
      'Hizmet ve sorumluluk',
      'Uygulamanın kesintisiz ya da hatasız çalışacağını garanti edemeyiz. '
          'Üyeler arasındaki anlaşma, iş ve ödemelerden doğan uyuşmazlıkların '
          'tarafı değiliz. Bu koşullar, kanunen sınırlanamayan '
          'sorumluluğumuzu ve tüketici haklarınızı ortadan kaldırmaz.',
    ),
    (
      'Üyeliği bitirme',
      'Hesabınızı istediğiniz an Hesap Ayarları ekranındaki “Hesabımı sil” '
          'satırından silebilirsiniz. İlanlarınız da silinir.',
    ),
    (
      'Kişisel veriler',
      'Kişisel verilerinizi nasıl işlediğimizi ayrı bir metin anlatır: '
          'Gizlilik Politikası ve KVKK Aydınlatma Metni. Bu koşulları kabul '
          'etmeniz, veri işlenmesine rıza verdiğiniz anlamına gelmez.',
    ),
    (
      'Değişiklikler ve uygulanacak hukuk',
      'Koşullar değişirse yeni hâli bu ekranda yayımlanır. Koşullara Türkiye '
          'Cumhuriyeti hukuku uygulanır; yetkili mahkeme ve tüketici hakem '
          'heyeti kanuna göre belirlenir.',
    ),
  ];

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Scaffold(
      appBar: AppBar(title: const Text('Kullanım Koşulları')),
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
            for (final (title, body) in _sections) ...[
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
