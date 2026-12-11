import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../models/models.dart';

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
          padding: const EdgeInsets.all(20),
          children: [
            Text(
              'Sizi en iyi hangisi tanımlıyor?',
              style: theme.textTheme.titleLarge?.copyWith(
                fontWeight: FontWeight.w700,
              ),
            ),
            const SizedBox(height: 16),
            for (final (role, icon, title, subtitle) in _roles)
              Padding(
                padding: const EdgeInsets.only(bottom: 12),
                child: Card(
                  child: InkWell(
                    onTap: () => context.push('/register/${role.name}'),
                    child: Padding(
                      padding: const EdgeInsets.all(20),
                      child: Row(
                        children: [
                          Icon(
                            icon,
                            size: 40,
                            color: theme.colorScheme.primary,
                          ),
                          const SizedBox(width: 16),
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(title, style: theme.textTheme.titleMedium),
                                const SizedBox(height: 4),
                                Text(
                                  subtitle,
                                  style: theme.textTheme.bodyMedium?.copyWith(
                                    color: theme.colorScheme.onSurfaceVariant,
                                  ),
                                ),
                              ],
                            ),
                          ),
                          const Icon(Icons.chevron_right),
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
