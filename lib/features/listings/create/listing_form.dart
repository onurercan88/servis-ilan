import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../core/theme/app_theme.dart';
import '../../../core/utils/validators.dart';
import '../../../models/models.dart';
import '../../../providers/core_providers.dart';
import '../../../shared/widgets/form_fields.dart';
import 'listing_draft.dart';

/// Sihirbazın 2. adımı: ilan türüne göre alanlar.
class ListingFormFields extends ConsumerStatefulWidget {
  const ListingFormFields({super.key, required this.draft});

  final ListingDraft draft;

  @override
  ConsumerState<ListingFormFields> createState() => _ListingFormFieldsState();
}

class _ListingFormFieldsState extends ConsumerState<ListingFormFields> {
  ListingDraft get draft => widget.draft;

  static const _gap = SizedBox(height: AppSpacing.md);

  Widget _number(
    TextEditingController controller,
    String label, {
    FormFieldValidator<String>? validator,
    String? suffix,
  }) => TextFormField(
    controller: controller,
    keyboardType: TextInputType.number,
    inputFormatters: [
      FilteringTextInputFormatter.digitsOnly,
      LengthLimitingTextInputFormatter(7),
    ],
    decoration: InputDecoration(labelText: label, suffixText: suffix),
    validator: validator,
  );

  List<Widget> _vehicle() => [
    const FieldLabel('Araç tipi'),
    SingleChips<VehicleType>(
      values: VehicleType.values,
      labelOf: (v) => v.label,
      selected: draft.vehicleType,
      onChanged: (v) => setState(() => draft.vehicleType = v!),
    ),
    _gap,
    _number(
      draft.capacity,
      draft.type == ListingType.vehicleWanted
          ? 'Yolcu kapasitesi'
          : 'Araç kapasitesi (kişi)',
      validator: validateCapacity,
    ),
    if (draft.type == ListingType.vehicleSeeking) ...[
      _gap,
      _number(
        draft.modelYear,
        'Araç model yılı',
        validator: (v) => validateModelYear(v, ref.read(clockProvider)()),
      ),
    ],
  ];

  List<Widget> _fromTo() => [
    const FieldLabel('Nereden?'),
    ProvinceField(
      value: draft.province,
      onChanged: (v) => setState(() {
        if (v != draft.province) draft.districts = [];
        draft.province = v;
      }),
    ),
    _gap,
    DistrictsField(
      province: draft.province,
      selected: draft.districts,
      onChanged: (v) => setState(() => draft.districts = v),
    ),
    const FieldLabel('Nereye?'),
    ProvinceField(
      value: draft.toProvince,
      onChanged: (v) => setState(() {
        if (v != draft.toProvince) draft.toDistricts = [];
        draft.toProvince = v;
      }),
    ),
    _gap,
    DistrictsField(
      province: draft.toProvince,
      selected: draft.toDistricts,
      onChanged: (v) => setState(() => draft.toDistricts = v),
    ),
  ];

  List<Widget> _region() => [
    const FieldLabel('Çalışma bölgesi'),
    ProvinceField(
      value: draft.province,
      onChanged: (v) => setState(() {
        if (v != draft.province) draft.districts = [];
        draft.province = v;
      }),
    ),
    _gap,
    DistrictsField(
      label: 'İlçeler (boş bırakılırsa tümü)',
      province: draft.province,
      selected: draft.districts,
      onChanged: (v) => setState(() => draft.districts = v),
    ),
  ];

  List<Widget> _route() => [
    const FieldLabel('Güzergâh'),
    TextFormField(
      controller: draft.route,
      validator: validateNoPhone,
      maxLength: 80,
      decoration: const InputDecoration(
        labelText: 'Örn. Kadıköy – Maslak',
        counterText: '',
      ),
    ),
  ];

  List<Widget> _days() => [
    const FieldLabel('Çalışma günleri'),
    MultiChips<WorkDay>(
      values: WorkDay.values,
      labelOf: (d) => d.label,
      selected: draft.days,
      onChanged: (v) => setState(() => draft.days = v),
    ),
  ];

  List<Widget> _hours() => [
    FieldLabel(
      draft.type!.isWanted ? 'Çalışma saatleri' : 'Müsait olduğunuz saatler',
    ),
    Row(
      children: [
        Expanded(
          child: TimeField(
            label: 'Başlangıç saati',
            minutes: draft.startMinute,
            onChanged: (v) => setState(() => draft.startMinute = v),
          ),
        ),
        const SizedBox(width: AppSpacing.md),
        Expanded(
          child: TimeField(
            label: 'Bitiş saati',
            minutes: draft.endMinute,
            onChanged: (v) => setState(() => draft.endMinute = v),
          ),
        ),
      ],
    ),
  ];

  List<Widget> _licenses() {
    final required = draft.type == ListingType.driverWanted;
    return [
      FieldLabel(required ? 'Aranan ehliyet sınıfı' : 'Ehliyet sınıfı'),
      if (required)
        SingleChips<LicenseClass>(
          values: LicenseClass.values,
          labelOf: (c) => c.label,
          selected: draft.requiredLicense,
          onChanged: (v) => setState(() => draft.licenses = {v!}),
        )
      else
        MultiChips<LicenseClass>(
          values: LicenseClass.values,
          labelOf: (c) => c.label,
          selected: draft.licenses,
          onChanged: (v) => setState(() => draft.licenses = v),
        ),
      SwitchListTile.adaptive(
        contentPadding: EdgeInsets.zero,
        title: Text(required ? 'SRC belgesi şart' : 'SRC belgem var'),
        value: draft.src,
        onChanged: (v) => setState(() => draft.src = v),
      ),
      SwitchListTile.adaptive(
        contentPadding: EdgeInsets.zero,
        title: Text(
          required ? 'Psikoteknik belgesi şart' : 'Psikoteknik belgem var',
        ),
        value: draft.psychotechnic,
        onChanged: (v) => setState(() => draft.psychotechnic = v),
      ),
    ];
  }

  List<Widget> _experience(String label, String noneLabel) => [
    FieldLabel(label),
    SingleChips<Experience>(
      values: Experience.values,
      labelOf: (e) => e == Experience.none ? noneLabel : e.label,
      selected: draft.experience,
      onChanged: (v) => setState(() => draft.experience = v!),
    ),
  ];

  List<Widget> _salary() => [
    FieldLabel(
      draft.type!.isWanted
          ? 'Aylık ücret (opsiyonel)'
          : 'Aylık ücret beklentisi (opsiyonel)',
    ),
    Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Expanded(
          child: _number(
            draft.salaryMin,
            'En az',
            suffix: 'TL',
            validator: validateSalaryAmount,
          ),
        ),
        const SizedBox(width: AppSpacing.md),
        Expanded(
          child: _number(
            draft.salaryMax,
            'En çok',
            suffix: 'TL',
            validator: (value) {
              final min = int.tryParse(draft.salaryMin.text);
              final max = int.tryParse(value ?? '');
              return validateSalaryAmount(value) ??
                  (min != null && max != null && max < min
                      ? 'En azdan küçük olamaz'
                      : null);
            },
          ),
        ),
      ],
    ),
  ];

  List<Widget> _description() => [
    const FieldLabel('Açıklama'),
    TextFormField(
      controller: draft.description,
      minLines: 3,
      maxLines: 6,
      maxLength: 500,
      textCapitalization: TextCapitalization.sentences,
      decoration: const InputDecoration(
        hintText: 'Eklemek istedikleriniz (telefon numarası yazmayın)',
      ),
      validator: validateNoPhone,
    ),
  ];

  List<Widget> _fields() => switch (draft.type!) {
    ListingType.vehicleWanted => [
      ..._vehicle(),
      ..._fromTo(),
      ..._days(),
      ..._hours(),
      const FieldLabel('İşe başlama tarihi'),
      DateField(
        label: 'Tarih (opsiyonel)',
        value: draft.startDate,
        first: ref.read(clockProvider)(),
        onChanged: (v) => setState(() => draft.startDate = v),
      ),
    ],
    ListingType.driverWanted => [
      ..._licenses(),
      ..._region(),
      ..._route(),
      ..._hours(),
    ],
    ListingType.hostessWanted => [
      ..._region(),
      ..._route(),
      ..._days(),
      ..._hours(),
      ..._experience('Deneyim şartı', 'Şart yok'),
    ],
    ListingType.vehicleSeeking => [
      ..._vehicle(),
      ..._region(),
      ..._days(),
      ..._hours(),
      ..._experience('Deneyim', 'Deneyimsiz'),
    ],
    ListingType.driverSeeking => [
      ..._licenses(),
      ..._experience('Deneyim', 'Deneyimsiz'),
      ..._region(),
      ..._days(),
      ..._hours(),
    ],
    ListingType.hostessSeeking => [
      ..._region(),
      ..._days(),
      ..._hours(),
      ..._experience('Deneyim', 'Deneyimsiz'),
    ],
  };

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      ..._fields(),
      ..._salary(),
      ..._description(),
      const FieldLabel('İlan başlığı (opsiyonel)'),
      TextFormField(
        controller: draft.title,
        validator: validateNoPhone,
        maxLength: 80,
        textCapitalization: TextCapitalization.sentences,
        decoration: const InputDecoration(
          hintText: 'Boş bırakırsanız otomatik oluşturulur',
          counterText: '',
        ),
      ),
    ],
  );
}
