import 'package:material_ui/material_ui.dart';

import '../../core/utils/formatters.dart';
import '../../models/models.dart';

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
            padding: const EdgeInsets.symmetric(horizontal: 14),
            child: Column(
              children: [
                for (final (index, (label, value)) in rows.indexed) ...[
                  if (index > 0) const Divider(),
                  MergeSemantics(
                    child: Padding(
                      padding: const EdgeInsets.symmetric(vertical: 12),
                      child: Row(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Expanded(
                            flex: 2,
                            child: Text(
                              label,
                              style: theme.textTheme.bodyMedium?.copyWith(
                                color: theme.colorScheme.onSurfaceVariant,
                              ),
                            ),
                          ),
                          const SizedBox(width: 12),
                          Expanded(
                            flex: 3,
                            child: Text(
                              value,
                              style: theme.textTheme.bodyMedium?.copyWith(
                                fontWeight: FontWeight.w600,
                              ),
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                ],
              ],
            ),
          ),
        ),
        if (description.isNotEmpty) ...[
          const SizedBox(height: 12),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(14),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text('Açıklama', style: theme.textTheme.titleSmall),
                  const SizedBox(height: 6),
                  Text(description),
                ],
              ),
            ),
          ),
        ],
      ],
    );
  }
}
