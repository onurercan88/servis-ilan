import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/config/app_config.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';

class WelcomeScreen extends ConsumerWidget {
  const WelcomeScreen({super.key});

  static const _benefits = [
    (Icons.airport_shuttle_outlined, 'Firmalar araç, şoför ve hostes bulur'),
    (Icons.badge_outlined, 'Şoförler ve araç sahipleri iş bulur'),
    (Icons.shield_outlined, 'Telefon numaranız onayınız olmadan görünmez'),
  ];

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    return Scaffold(
      body: SafeArea(
        child: LayoutBuilder(
          builder: (context, constraints) => SingleChildScrollView(
            padding: const EdgeInsets.all(24),
            child: ConstrainedBox(
              constraints: BoxConstraints(
                minHeight: constraints.maxHeight - 48,
              ),
              child: Column(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Column(
                    children: [
                      const SizedBox(height: 24),
                      const AppLogo(size: 84),
                      const SizedBox(height: 20),
                      Text(
                        AppConfig.appName,
                        style: theme.textTheme.headlineMedium?.copyWith(
                          fontWeight: FontWeight.w800,
                        ),
                      ),
                      const SizedBox(height: 8),
                      Text(
                        'Servis taşımacılığında ilan ve iş platformu',
                        textAlign: TextAlign.center,
                        style: theme.textTheme.bodyLarge?.copyWith(
                          color: theme.colorScheme.onSurfaceVariant,
                        ),
                      ),
                      const SizedBox(height: 32),
                      for (final (icon, text) in _benefits)
                        ListTile(
                          contentPadding: EdgeInsets.zero,
                          leading: Icon(icon, color: theme.colorScheme.primary),
                          title: Text(text),
                        ),
                    ],
                  ),
                  Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      const SizedBox(height: 24),
                      FilledButton(
                        onPressed: () => context.push('/register'),
                        child: const Text('Üye Ol'),
                      ),
                      const SizedBox(height: 10),
                      OutlinedButton(
                        onPressed: () => context.push('/login'),
                        child: const Text('Giriş Yap'),
                      ),
                      const SizedBox(height: 4),
                      TextButton(
                        onPressed: () {
                          final router = GoRouter.of(context);
                          ref.read(sessionProvider.notifier).continueAsGuest();
                          router.go('/home');
                        },
                        child: const Text('Üye olmadan ilanlara göz at'),
                      ),
                    ],
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}
