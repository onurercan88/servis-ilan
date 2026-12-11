import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../features/auth/legal_screen.dart';
import '../../features/auth/otp_screen.dart';
import '../../features/auth/phone_login_screen.dart';
import '../../features/auth/register_screen.dart';
import '../../features/auth/role_select_screen.dart';
import '../../features/auth/welcome_screen.dart';
import '../../features/favorites/favorites_screen.dart';
import '../../features/home/home_screen.dart';
import '../../features/listings/create/create_listing_screen.dart';
import '../../features/listings/detail/company_profile_screen.dart';
import '../../features/listings/detail/listing_detail_screen.dart';
import '../../features/listings/my_listings_screen.dart';
import '../../features/notifications/notifications_screen.dart';
import '../../features/profile/help_screen.dart';
import '../../features/profile/profile_edit_screen.dart';
import '../../features/profile/profile_screen.dart';
import '../../features/profile/settings_screen.dart';
import '../../features/search/search_screen.dart';
import '../../features/shell/main_shell.dart';
import '../../models/models.dart';
import '../../providers/session_provider.dart';

/// Misafirin de açamayacağı, oturum gerektiren yollar.
const _memberOnly = [
  '/favorites',
  '/notifications',
  '/my-listings',
  '/account/profile',
];

const _authPaths = ['/welcome', '/login', '/register', '/otp'];

bool _under(String path, List<String> roots) =>
    roots.any((root) => path == root || path.startsWith('$root/'));

final routerProvider = Provider<GoRouter>((ref) {
  final refresh = ValueNotifier(0);
  // Yalnızca yönlendirmeyi etkileyen alanlar. Her değişiklikte yenilemek,
  // profil kaydından sonra üstteki sayfanın kapanmasını geri alıyordu.
  ref.listen(
    sessionProvider.select((s) => (s.isSignedIn, s.isGuest)),
    (_, _) => refresh.value++,
  );

  final rootKey = GlobalKey<NavigatorState>();

  GoRoute page(String path, Widget Function(GoRouterState state) builder) =>
      GoRoute(
        path: path,
        parentNavigatorKey: rootKey,
        builder: (_, state) => builder(state),
      );

  StatefulShellBranch tab(String path, Widget screen) => StatefulShellBranch(
    routes: [GoRoute(path: path, builder: (_, _) => screen)],
  );

  final router = GoRouter(
    navigatorKey: rootKey,
    initialLocation: '/home',
    refreshListenable: refresh,
    redirect: (context, state) {
      final session = ref.read(sessionProvider);
      final path = state.uri.path;
      final isAuthPath = _under(path, _authPaths);

      if (session.isSignedIn) return isAuthPath ? '/home' : null;
      if (session.isGuest) {
        if (path == '/welcome') return '/home';
        return _under(path, _memberOnly) ? '/login' : null;
      }
      return isAuthPath || path.startsWith('/legal/') ? null : '/welcome';
    },
    routes: [
      StatefulShellRoute.indexedStack(
        builder: (_, _, shell) => MainShell(shell: shell),
        branches: [
          tab('/home', const HomeScreen()),
          tab('/search', const SearchScreen()),
          tab('/create', const CreateListingScreen()),
          tab('/account', const ProfileScreen()),
        ],
      ),
      page('/welcome', (_) => const WelcomeScreen()),
      page('/login', (_) => const PhoneLoginScreen()),
      page('/register', (_) => const RoleSelectScreen()),
      page(
        '/register/:role',
        (state) => RegisterScreen(
          role:
              UserRole.values.asNameMap()[state.pathParameters['role']] ??
              UserRole.company,
        ),
      ),
      GoRoute(
        path: '/otp',
        parentNavigatorKey: rootKey,
        // Doğrudan adresle açılırsa gerekli bilgi yoktur.
        redirect: (_, state) => state.extra is OtpArgs ? null : '/welcome',
        builder: (_, state) => OtpScreen(args: state.extra! as OtpArgs),
      ),
      page(
        '/legal/:document',
        (state) => LegalScreen(document: state.pathParameters['document']!),
      ),
      page(
        '/listing/:id',
        (state) => ListingDetailScreen(listingId: state.pathParameters['id']!),
      ),
      page(
        '/listing/:id/edit',
        (state) => EditListingScreen(listingId: state.pathParameters['id']!),
      ),
      page(
        '/company/:id',
        (state) => CompanyProfileScreen(companyId: state.pathParameters['id']!),
      ),
      page('/my-listings', (state) {
        final filter = state.uri.queryParameters['filter'];
        return MyListingsScreen(
          initialFilter: ListingState.values.asNameMap()[filter],
        );
      }),
      page('/favorites', (_) => const FavoritesScreen()),
      page('/notifications', (_) => const NotificationsScreen()),
      page('/account/profile', (_) => const ProfileEditScreen()),
      page('/account/settings', (_) => const SettingsScreen()),
      page('/account/help', (_) => const HelpScreen()),
    ],
  );

  ref.onDispose(() {
    router.dispose();
    refresh.dispose();
  });
  return router;
});
