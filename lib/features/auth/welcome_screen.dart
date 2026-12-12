import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/config/app_config.dart';
import '../../core/theme/app_theme.dart';
import '../../providers/session_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/tonal.dart';

class WelcomeScreen extends ConsumerWidget {
  const WelcomeScreen({super.key});

  static const _benefits = [
    (Icons.airport_shuttle_outlined, 'Firmalar araç, şoför ve hostes bulur'),
    (Icons.badge_outlined, 'Şoförler ve araç sahipleri iş bulur'),
    (Icons.shield_outlined, 'Telefon numaranız onayınız olmadan görünmez'),
  ];

  /// Ekranın üst ve alt boşluğu (her biri); en az yükseklik hesabında kullanılır.
  static const _verticalPadding = AppSpacing.xxl;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    return Scaffold(
      body: SafeArea(
        child: LayoutBuilder(
          builder: (context, constraints) => SingleChildScrollView(
            padding: const EdgeInsets.symmetric(
              horizontal: AppSpacing.page,
              vertical: _verticalPadding,
            ),
            child: ConstrainedBox(
              constraints: BoxConstraints(
                minHeight: constraints.maxHeight - 2 * _verticalPadding,
              ),
              child: Column(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Column(
                    children: [
                      const SizedBox(height: AppSpacing.xxl),
                      const AppLogo(size: 84),
                      const SizedBox(height: AppSpacing.xl),
                      Text(
                        AppConfig.appName,
                        textAlign: TextAlign.center,
                        style: theme.textTheme.headlineMedium,
                      ),
                      const SizedBox(height: AppSpacing.sm),
                      Text(
                        'Servis taşımacılığında ilan ve iş platformu',
                        textAlign: TextAlign.center,
                        style: theme.textTheme.bodyLarge?.copyWith(
                          color: theme.colorScheme.onSurfaceVariant,
                        ),
                      ),
                      const SizedBox(height: AppSpacing.xxxl),
                      Card(
                        child: Padding(
                          padding: const EdgeInsets.all(AppSpacing.lg),
                          child: Column(
                            children: [
                              for (final (index, (icon, text))
                                  in _benefits.indexed) ...[
                                if (index > 0)
                                  const SizedBox(height: AppSpacing.lg),
                                Row(
                                  children: [
                                    TonalIcon(icon),
                                    const SizedBox(width: AppSpacing.lg),
                                    Expanded(
                                      child: Text(
                                        text,
                                        style: theme.textTheme.bodyLarge,
                                      ),
                                    ),
                                  ],
                                ),
                              ],
                            ],
                          ),
                        ),
                      ),
                    ],
                  ),
                  Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      const SizedBox(height: AppSpacing.xxl),
                      FilledButton(
                        onPressed: () => context.push('/register'),
                        child: const Text('Üye Ol'),
                      ),
                      const SizedBox(height: AppSpacing.md),
                      OutlinedButton(
                        onPressed: () => context.push('/login'),
                        child: const Text('Giriş Yap'),
                      ),
                      const SizedBox(height: AppSpacing.xs),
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
