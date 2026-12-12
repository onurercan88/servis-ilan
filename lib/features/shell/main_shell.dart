import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';

/// Dört sekmeli alt navigasyon.
class MainShell extends StatelessWidget {
  const MainShell({super.key, required this.shell});

  final StatefulNavigationShell shell;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;
    final isDark = theme.brightness == Brightness.dark;
    // "İlan Ver" diğerlerinden belirgin: dolu hap. Açık temada yumuşak, renkli
    // bir gölge taşır; koyu temada gölge yoktur (yüzey rengiyle ayrışır).
    // 24 simge + 2x20 yatay, 24 + 2x4 dikey dolgu: M3 gösterge hapının (64x32)
    // boyutudur; seçiliyken gösterge dolu hapın arkasında halka gibi sızmaz.
    Widget publishIcon(bool selected) => Container(
      padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 4),
      decoration: BoxDecoration(
        color: scheme.primary,
        borderRadius: AppRadius.pillBorder,
        boxShadow: isDark
            ? null
            : [
                BoxShadow(
                  color: scheme.primary.withValues(alpha: 0.28),
                  blurRadius: selected ? 16 : 10,
                  offset: const Offset(0, 4),
                ),
              ],
      ),
      child: Icon(Icons.add_rounded, color: scheme.onPrimary),
    );

    return Scaffold(
      body: shell,
      bottomNavigationBar: NavigationBar(
        selectedIndex: shell.currentIndex,
        onDestinationSelected: (index) =>
            shell.goBranch(index, initialLocation: index == shell.currentIndex),
        destinations: [
          const NavigationDestination(
            icon: Icon(Icons.home_outlined),
            selectedIcon: Icon(Icons.home),
            label: 'Ana Sayfa',
          ),
          const NavigationDestination(
            icon: Icon(Icons.search),
            selectedIcon: Icon(Icons.manage_search),
            label: 'İlan Ara',
          ),
          NavigationDestination(
            icon: publishIcon(false),
            selectedIcon: publishIcon(true),
            label: 'İlan Ver',
          ),
          const NavigationDestination(
            icon: Icon(Icons.person_outline),
            selectedIcon: Icon(Icons.person),
            label: 'Hesabım',
          ),
        ],
      ),
    );
  }
}
