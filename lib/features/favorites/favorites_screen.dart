import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../providers/favorites_provider.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/listing_card.dart';

class FavoritesScreen extends ConsumerWidget {
  const FavoritesScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) => Scaffold(
    appBar: AppBar(title: const Text('Favorilerim')),
    body: AsyncView(
      value: ref.watch(favoriteListingsProvider),
      onRetry: () => ref.invalidate(favoriteListingsProvider),
      builder: (listings) => listings.isEmpty
          ? const SingleChildScrollView(
              child: EmptyState(
                icon: Icons.favorite_border,
                title: 'Henüz favoriniz yok',
                message: 'İlan detayındaki kalp simgesine dokunun.',
              ),
            )
          : SingleChildScrollView(
              padding: const EdgeInsets.all(16),
              child: ListingColumn(listings),
            ),
    ),
  );
}
