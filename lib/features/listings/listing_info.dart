import 'package:material_ui/material_ui.dart';

import '../../core/theme/app_theme.dart';
import '../../core/utils/formatters.dart';
import '../../models/models.dart';
import '../../shared/widgets/common.dart';

/// İlan türüne göre etiket–değer satırları (detay ve ön izleme ortak).
class ListingInfo extends StatelessWidget {
  const ListingInfo(this.listing, {super.key});

  final Listing listing;

  List<(String, String)> get _rows {
    final content = listing.content;
    final salary = content.salary?.label ?? 'Belirtilmedi';
    final area = ('Çalışma bölgesi', content.area.full);
    final route = content.routeNote.isEmpty
        ? null
        : ('Güzergâh', content.routeNote);
    final days = content.workDays.isEmpty
        ? null
        : ('Çalışma günleri', workDaysLabel(content.workDays));
    final hours = (
      'Çalışma saatleri',
      formatTimeRange(content.startMinute, content.endMinute),
    );
    String yesNo(bool value) => value ? 'Var' : 'Yok';
    String required(bool value) => value ? 'Gerekli' : 'Şart değil';
    String licenses(List<LicenseClass> list) =>
        list.map((c) => c.label).join(', ');

    return switch (content.details) {
      VehicleWantedDetails d => [
        ('Araç tipi', d.requestedType.label),
        ('Yolcu kapasitesi', '${d.passengerCapacity} kişi'),
        ('Nereden', content.area.full),
        ('Nereye', content.destination?.full ?? '-'),
        ?days,
        ('Başlangıç saati', formatMinutes(content.startMinute)),
        ('Bitiş saati', formatMinutes(content.endMinute)),
        if (d.startDate != null)
          ('İşe başlama tarihi', formatDate(d.startDate!)),
        ('Ücret', salary),
      ],
      DriverWantedDetails d => [
        ('Aranan ehliyet sınıfı', d.licenseClass.label),
        ('SRC belgesi', required(d.srcRequired)),
        ('Psikoteknik', required(d.psychotechnicRequired)),
        area,
        ?route,
        hours,
        ('Ücret', salary),
      ],
      HostessWantedDetails d => [
        area,
        ?route,
        ?days,
        hours,
        (
          'Deneyim şartı',
          d.requiredExperience == Experience.none
              ? 'Şart yok'
              : d.requiredExperience.label,
        ),
        ('Ücret', salary),
      ],
      VehicleSeekingDetails d => [
        ('Araç tipi', d.vehicle.type.label),
        ('Araç kapasitesi', '${d.vehicle.capacity} kişi'),
        ('Model yılı', '${d.vehicle.modelYear}'),
        ('Deneyim', d.ownExperience.label),
        area,
        ?days,
        ('Müsaitlik', hours.$2),
        ('Ücret beklentisi', salary),
      ],
      DriverSeekingDetails d => [
        ('Ehliyet sınıfı', licenses(d.licenseClasses)),
        ('SRC belgesi', yesNo(d.hasSrc)),
        ('Psikoteknik', yesNo(d.hasPsychotechnic)),
        ('Deneyim', d.ownExperience.label),
        area,
        ?days,
        ('Müsaitlik', hours.$2),
        ('Ücret beklentisi', salary),
      ],
      HostessSeekingDetails d => [
        ('Deneyim', d.ownExperience.label),
        area,
        ?days,
        ('Müsaitlik', hours.$2),
        ('Ücret beklentisi', salary),
      ],
    };
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final description = listing.content.description;
    final rows = _rows;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Card(
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: AppSpacing.xl),
            child: Column(
              children: [
                for (final (index, (label, value)) in rows.indexed) ...[
                  if (index > 0) const Divider(),
                  MergeSemantics(
                    child: Padding(
                      padding: const EdgeInsets.symmetric(
                        vertical: AppSpacing.md + 2,
                      ),
                      child: _DetailRow(label: label, value: value),
                    ),
                  ),
                ],
              ],
            ),
          ),
        ),
        if (description.isNotEmpty) ...[
          const SizedBox(height: AppSpacing.md),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(AppSpacing.xl),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text('Açıklama', style: theme.textTheme.titleSmall),
                  const SizedBox(height: AppSpacing.sm),
                  Text(description, style: theme.textTheme.bodyLarge),
                ],
              ),
            ),
          ),
        ],
      ],
    );
  }
}

class _DetailRow extends StatelessWidget {
  const _DetailRow({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final name = Text(
      label,
      style: theme.textTheme.bodyMedium?.copyWith(
        color: theme.colorScheme.onSurfaceVariant,
      ),
    );
    final content = Text(
      value,
      style: theme.textTheme.bodyMedium?.copyWith(fontWeight: FontWeight.w600),
    );
    // Büyük yazıda dar sütun kelimeleri böler: alt alta dizilir.
    if (isLargeText(context)) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [name, content],
      );
    }
    return Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Expanded(flex: 2, child: name),
        const SizedBox(width: AppSpacing.md),
        Expanded(flex: 3, child: content),
      ],
    );
  }
}
