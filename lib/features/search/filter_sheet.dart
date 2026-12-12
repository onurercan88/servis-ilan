import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../models/models.dart';
import '../../providers/search_provider.dart';
import '../../shared/widgets/form_fields.dart';

/// Seçimler anında uygulanır; bir filtreyi değiştirmek diğerlerini bozmaz.
class FilterSheet extends ConsumerStatefulWidget {
  const FilterSheet({super.key});

  @override
  ConsumerState<FilterSheet> createState() => _FilterSheetState();
}

class _FilterSheetState extends ConsumerState<FilterSheet> {
  late final _salaryMin = TextEditingController(
    text: ref.read(searchFilterProvider).salaryMin?.toString() ?? '',
  );
  late final _salaryMax = TextEditingController(
    text: ref.read(searchFilterProvider).salaryMax?.toString() ?? '',
  );

  @override
  void dispose() {
    _salaryMin.dispose();
    _salaryMax.dispose();
    super.dispose();
  }

  Widget _salaryField(
    TextEditingController controller,
    String label,
    ValueChanged<int?> onChanged,
  ) => Expanded(
    child: TextField(
      controller: controller,
      keyboardType: TextInputType.number,
      inputFormatters: [
        FilteringTextInputFormatter.digitsOnly,
        LengthLimitingTextInputFormatter(7),
      ],
      decoration: InputDecoration(labelText: label, suffixText: 'TL'),
      onChanged: (value) => onChanged(int.tryParse(value)),
    ),
  );

  /// Alt çubuk: normal yazıda "Temizle" ve birincil düğme yan yana durur.
  /// Yazı çok büyüyünce yan yana sığmaz, etiket iki satıra bölünüp hapın
  /// yuvarlak ucuna taşardı; o zaman düğmeler alt alta, tam genişlikte dizilir.
  Widget _bottomActions({required int? count, required VoidCallback onClear}) {
    final large = MediaQuery.textScalerOf(context).scale(16) > 16 * 1.4;
    final show = FilledButton(
      onPressed: () => Navigator.pop(context),
      child: Text(
        count == null ? 'Sonuçları göster' : '$count ilanı göster',
        textAlign: TextAlign.center,
      ),
    );
    final clear = TextButton(onPressed: onClear, child: const Text('Temizle'));
    if (large) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          show,
          const SizedBox(height: AppSpacing.xs),
          clear,
        ],
      );
    }
    return Row(
      children: [
        clear,
        const SizedBox(width: AppSpacing.md),
        Expanded(child: show),
      ],
    );
  }

  @override
  Widget build(BuildContext context) {
    final filter = ref.watch(searchFilterProvider);
    final controller = ref.read(searchFilterProvider.notifier);
    final count = ref.watch(searchResultsProvider).value?.length;
    final update = controller.update;
    final theme = Theme.of(context);

    return Padding(
      padding: EdgeInsets.only(bottom: MediaQuery.viewInsetsOf(context).bottom),
      child: FractionallySizedBox(
        heightFactor: 0.92,
        child: Column(
          children: [
            Text('Filtreler', style: theme.textTheme.titleLarge),
            Expanded(
              child: SingleChildScrollView(
                padding: const EdgeInsets.fromLTRB(
                  AppSpacing.page,
                  AppSpacing.xs,
                  AppSpacing.page,
                  AppSpacing.lg,
                ),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    const FieldLabel('İlan kategorisi'),
                    SingleChips<ListingType>(
                      values: ListingType.values,
                      labelOf: (t) => t.label,
                      selected: filter.type,
                      allowClear: true,
                      onChanged: (v) => update(filter.copyWith(type: () => v)),
                    ),
                    const FieldLabel('Konum'),
                    ProvinceField(
                      value: filter.province,
                      onChanged: (v) =>
                          update(filter.copyWith(province: () => v)),
                    ),
                    const SizedBox(height: AppSpacing.md),
                    DistrictsField(
                      province: filter.province,
                      selected: filter.districts,
                      onChanged: (v) => update(filter.copyWith(districts: v)),
                    ),
                    const FieldLabel('Araç tipi'),
                    SingleChips<VehicleType>(
                      values: VehicleType.values,
                      labelOf: (v) => v.label,
                      selected: filter.vehicleType,
                      allowClear: true,
                      onChanged: (v) =>
                          update(filter.copyWith(vehicleType: () => v)),
                    ),
                    const FieldLabel('Araç kapasitesi'),
                    SingleChips<CapacityRange>(
                      values: CapacityRange.values,
                      labelOf: (v) => v.label,
                      selected: filter.capacity,
                      allowClear: true,
                      onChanged: (v) =>
                          update(filter.copyWith(capacity: () => v)),
                    ),
                    const FieldLabel('Çalışma saati (başlangıç)'),
                    SingleChips<TimeBand>(
                      values: TimeBand.values,
                      labelOf: (v) => v.label,
                      selected: filter.timeBand,
                      allowClear: true,
                      onChanged: (v) =>
                          update(filter.copyWith(timeBand: () => v)),
                    ),
                    const FieldLabel('Deneyim'),
                    SingleChips<Experience>(
                      values: Experience.values,
                      labelOf: (v) => v.label,
                      selected: filter.experience,
                      allowClear: true,
                      onChanged: (v) =>
                          update(filter.copyWith(experience: () => v)),
                    ),
                    SwitchListTile.adaptive(
                      contentPadding: EdgeInsets.zero,
                      title: const Text('Yeni eklenenler'),
                      subtitle: const Text('Son 3 günde yayınlananlar'),
                      value: filter.onlyNew,
                      onChanged: (v) => update(filter.copyWith(onlyNew: v)),
                    ),
                    const FieldLabel('Aylık ücret aralığı'),
                    Row(
                      children: [
                        _salaryField(
                          _salaryMin,
                          'En az',
                          (v) => update(
                            ref
                                .read(searchFilterProvider)
                                .copyWith(salaryMin: () => v),
                          ),
                        ),
                        const SizedBox(width: AppSpacing.md),
                        _salaryField(
                          _salaryMax,
                          'En çok',
                          (v) => update(
                            ref
                                .read(searchFilterProvider)
                                .copyWith(salaryMax: () => v),
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: AppSpacing.sm),
                    Text(
                      'Ücret filtresi seçilirse ücret belirtmeyen ilanlar '
                      'gösterilmez.',
                      style: theme.textTheme.bodySmall?.copyWith(
                        color: theme.colorScheme.onSurfaceVariant,
                      ),
                    ),
                  ],
                ),
              ),
            ),
            SafeArea(
              top: false,
              child: Padding(
                padding: const EdgeInsets.fromLTRB(
                  AppSpacing.page,
                  AppSpacing.sm,
                  AppSpacing.page,
                  AppSpacing.md,
                ),
                child: _bottomActions(
                  count: count,
                  onClear: () {
                    controller.clearFilters();
                    _salaryMin.clear();
                    _salaryMax.clear();
                  },
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
