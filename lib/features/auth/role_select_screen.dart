import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../models/models.dart';
import '../../shared/widgets/tonal.dart';

class RoleSelectScreen extends StatelessWidget {
  const RoleSelectScreen({super.key});

  static const _roles = [
    (
      UserRole.company,
      Icons.business_rounded,
      'Firmayım',
      'Servis aracı, şoför veya hostes arıyorum',
    ),
    (
      UserRole.driver,
      Icons.airport_shuttle_rounded,
      'Araç sahibiyim / Şoförüm',
      'Aracımla veya şoför olarak iş arıyorum',
    ),
    (
      UserRole.hostess,
      Icons.support_agent_rounded,
      'Hostesim',
      'Servis hostesi olarak iş arıyorum',
    ),
  ];

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Scaffold(
      appBar: AppBar(title: const Text('Üye Ol')),
      body: SafeArea(
        child: ListView(
          padding: const EdgeInsets.fromLTRB(
            AppSpacing.page,
            AppSpacing.sm,
            AppSpacing.page,
            AppSpacing.xxl,
          ),
          children: [
            Text(
              'Sizi en iyi hangisi tanımlıyor?',
              style: theme.textTheme.titleLarge,
            ),
            const SizedBox(height: AppSpacing.xl),
            for (final (role, icon, title, subtitle) in _roles)
              Padding(
                padding: const EdgeInsets.only(bottom: AppSpacing.lg),
                child: Card(
                  child: InkWell(
                    onTap: () => context.push('/register/${role.name}'),
                    child: Padding(
                      padding: const EdgeInsets.all(AppSpacing.xl),
                      child: Row(
                        children: [
                          TonalIcon(icon, iconSize: 28),
                          const SizedBox(width: AppSpacing.lg),
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(title, style: theme.textTheme.titleMedium),
                                const SizedBox(height: AppSpacing.xs),
                                Text(
                                  subtitle,
                                  style: theme.textTheme.bodyMedium?.copyWith(
                                    color: theme.colorScheme.onSurfaceVariant,
                                  ),
                                ),
                              ],
                            ),
                          ),
                          const SizedBox(width: AppSpacing.sm),
                          Icon(
                            Icons.chevron_right,
                            color: theme.colorScheme.onSurfaceVariant,
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
              ),
            TextButton(
              onPressed: () => context.pushReplacement('/login'),
              child: const Text('Zaten üyeyim, giriş yap'),
            ),
          ],
        ),
      ),
    );
  }
}
