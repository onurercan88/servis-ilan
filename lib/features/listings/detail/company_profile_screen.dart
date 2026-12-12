import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../core/theme/app_theme.dart';
import '../../../providers/listing_providers.dart';
import '../../../shared/widgets/common.dart';
import '../../../shared/widgets/listing_card.dart';

class CompanyProfileScreen extends ConsumerWidget {
  const CompanyProfileScreen({super.key, required this.companyId});

  final String companyId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final theme = Theme.of(context);
    void retry() {
      ref.invalidate(companyProvider(companyId));
      ref.invalidate(companyListingsProvider(companyId));
    }

    return Scaffold(
      appBar: AppBar(title: const Text('Firma Profili')),
      body: AsyncView(
        value: ref.watch(companyProvider(companyId)),
        onRetry: retry,
        builder: (company) {
          if (company == null) {
            return const EmptyState(
              icon: Icons.business_outlined,
              title: 'Firma bulunamadı',
            );
          }
          return ListView(
            padding: const EdgeInsets.fromLTRB(
              AppSpacing.page,
              AppSpacing.sm,
              AppSpacing.page,
              AppSpacing.xxl,
            ),
            children: [
              Card(
                child: Padding(
                  padding: const EdgeInsets.all(AppSpacing.xxl),
                  child: Column(
                    children: [
                      UserAvatar(
                        name: company.name,
                        imageUrl: company.logoUrl,
                        radius: 44,
                        isCompany: true,
                      ),
                      const SizedBox(height: AppSpacing.lg),
                      Text(
                        company.name,
                        textAlign: TextAlign.center,
                        style: theme.textTheme.headlineSmall,
                      ),
                      const SizedBox(height: AppSpacing.xs),
                      Text(
                        '${company.province} / ${company.district}',
                        textAlign: TextAlign.center,
                        style: theme.textTheme.bodyLarge?.copyWith(
                          color: theme.colorScheme.onSurfaceVariant,
                        ),
                      ),
                    ],
                  ),
                ),
              ),
              const SectionHeader('Yayındaki ilanlar'),
              AsyncView(
                value: ref.watch(companyListingsProvider(companyId)),
                onRetry: retry,
                builder: (listings) => listings.isEmpty
                    ? const Text('Yayında ilanı yok.')
                    : ListingColumn(listings),
              ),
            ],
          );
        },
      ),
    );
  }
}
