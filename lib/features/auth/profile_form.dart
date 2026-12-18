import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/errors/app_exception.dart';
import '../../core/theme/app_theme.dart';
import '../../core/utils/validators.dart';
import '../../models/models.dart';
import '../../providers/core_providers.dart';
import '../../providers/repository_providers.dart';
import '../../shared/widgets/common.dart';
import '../../shared/widgets/form_fields.dart';

/// Üyelik ve profil düzenleme formlarının ortak durumu.
class ProfileDraft {
  ProfileDraft(this.role);

  factory ProfileDraft.fromAccount(Account account) {
    final draft = ProfileDraft(account.user.role);
    draft.fullName.text = account.user.fullName;
    draft.companyName.text = account.company?.name ?? '';
    draft.province = account.user.province;
    draft.district = account.user.district;
    draft.imageUrl = account.imageUrl;
    final driver = account.driver;
    if (driver != null) {
      final vehicle = driver.vehicle;
      draft.hasVehicle = vehicle != null;
      if (vehicle != null) {
        draft.vehicleType = vehicle.type;
        draft.capacity.text = '${vehicle.capacity}';
        draft.modelYear.text = '${vehicle.modelYear}';
      }
      draft.licenses = driver.licenseClasses.toSet();
      draft.hasSrc = driver.hasSrc;
      draft.hasPsychotechnic = driver.hasPsychotechnic;
      draft.experience = driver.experience;
    }
    final hostess = account.hostess;
    if (hostess != null) {
      draft.preferredDistricts = hostess.preferredArea.districts;
      draft.experience = hostess.experience;
      draft.startMinute = hostess.startMinute;
      draft.endMinute = hostess.endMinute;
    }
    return draft;
  }

  final UserRole role;
  final companyName = TextEditingController();
  final fullName = TextEditingController();
  final capacity = TextEditingController();
  final modelYear = TextEditingController();
  String? province;
  String? district;
  String? imageUrl;

  /// Fotoğraf yüklenirken true: gönderme düğmeleri kapatılır.
  final uploading = ValueNotifier(false);

  bool hasVehicle = false;
  VehicleType vehicleType = VehicleType.minibus;
  Set<LicenseClass> licenses = {};
  bool hasSrc = false;
  bool hasPsychotechnic = false;
  Experience experience = Experience.none;

  List<String> preferredDistricts = [];
  int startMinute = 6 * 60;
  int endMinute = 18 * 60;

  /// Metin alanı dışındaki zorunlu seçimler.
  bool get selectionsValid =>
      province != null &&
      district != null &&
      (role != UserRole.driver || licenses.isNotEmpty) &&
      (role != UserRole.hostess || preferredDistricts.isNotEmpty);

  DriverProfile? get driverProfile => role != UserRole.driver
      ? null
      : DriverProfile(
          vehicle: hasVehicle
              ? Vehicle(
                  type: vehicleType,
                  capacity: int.parse(capacity.text),
                  modelYear: int.parse(modelYear.text),
                )
              : null,
          licenseClasses: LicenseClass.values.where(licenses.contains).toList(),
          hasSrc: hasSrc,
          hasPsychotechnic: hasPsychotechnic,
          experience: experience,
        );

  HostessProfile? get hostessProfile => role != UserRole.hostess
      ? null
      : HostessProfile(
          preferredArea: ServiceArea(
            province: province!,
            districts: preferredDistricts,
          ),
          experience: experience,
          startMinute: startMinute,
          endMinute: endMinute,
        );

  void dispose() {
    companyName.dispose();
    fullName.dispose();
    capacity.dispose();
    modelYear.dispose();
    uploading.dispose();
  }
}

/// Hesap türüne göre alanlar. Bir [Form] içinde kullanılır.
class ProfileFields extends ConsumerStatefulWidget {
  const ProfileFields({
    super.key,
    required this.draft,
    required this.showErrors,
  });

  final ProfileDraft draft;

  /// Gönderme denendiyse seçim alanlarının hataları gösterilir.
  final bool showErrors;

  @override
  ConsumerState<ProfileFields> createState() => _ProfileFieldsState();
}

class _ProfileFieldsState extends ConsumerState<ProfileFields> {
  ProfileDraft get draft => widget.draft;

  String? _selectionError(bool missing) =>
      widget.showErrors && missing ? 'Bu alan zorunlu' : null;

  Future<void> _pickPhoto() async {
    // Seçici açıkken ya da yükleme sürerken ikinci dokunuş yok sayılır.
    if (draft.uploading.value) return;
    setState(() => draft.uploading.value = true);
    try {
      final photo = await ref.read(photoPickerProvider).pick();
      if (photo != null) {
        final url = await ref
            .read(fileUploadRepositoryProvider)
            .uploadImage(photo.bytes, photo.name);
        draft.imageUrl = url;
      }
    } catch (error) {
      if (mounted) {
        showMessage(
          context,
          error is AppException ? error.message : 'Fotoğraf seçilemedi.',
        );
      }
    } finally {
      if (mounted) setState(() => draft.uploading.value = false);
    }
  }

  Widget _photo(String label) => Padding(
    padding: const EdgeInsets.only(top: AppSpacing.xl),
    child: Row(
      children: [
        UserAvatar(
          name: label,
          imageUrl: draft.imageUrl,
          radius: 32,
          isCompany: draft.role == UserRole.company,
        ),
        const SizedBox(width: AppSpacing.lg),
        Expanded(
          child: Wrap(
            spacing: AppSpacing.xs,
            children: [
              TextButton.icon(
                onPressed: draft.uploading.value ? null : _pickPhoto,
                icon: const Icon(Icons.photo_library_outlined),
                label: Text(draft.uploading.value ? 'Yükleniyor…' : label),
              ),
              if (draft.imageUrl != null)
                TextButton(
                  onPressed: () => setState(() => draft.imageUrl = null),
                  child: const Text('Kaldır'),
                ),
            ],
          ),
        ),
      ],
    ),
  );

  Widget _name(TextEditingController controller, String label, bool full) =>
      Padding(
        padding: const EdgeInsets.only(top: AppSpacing.lg),
        child: TextFormField(
          controller: controller,
          textCapitalization: TextCapitalization.words,
          textInputAction: TextInputAction.next,
          autofillHints: full ? const [AutofillHints.name] : null,
          decoration: InputDecoration(labelText: label),
          // Ad, ilanlarda herkese görünür.
          validator: (value) =>
              (full ? validateFullName(value) : validateRequired(value)) ??
              validateNoPhone(value),
        ),
      );

  List<Widget> _location() => [
    const SizedBox(height: AppSpacing.lg),
    ProvinceField(
      value: draft.province,
      errorText: _selectionError(draft.province == null),
      onChanged: (value) => setState(() {
        if (value == draft.province) return;
        draft.province = value;
        draft.district = null;
        draft.preferredDistricts = [];
      }),
    ),
    const SizedBox(height: AppSpacing.lg),
    DistrictField(
      province: draft.province,
      value: draft.district,
      errorText: _selectionError(draft.district == null),
      onChanged: (value) => setState(() => draft.district = value),
    ),
  ];

  Widget _experience() => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      const FieldLabel('Deneyim'),
      SingleChips<Experience>(
        values: Experience.values,
        labelOf: (e) => e.label,
        selected: draft.experience,
        onChanged: (value) => setState(() => draft.experience = value!),
      ),
    ],
  );

  List<Widget> _driver() => [
    const SizedBox(height: 8),
    SwitchListTile.adaptive(
      contentPadding: EdgeInsets.zero,
      title: const Text('Kendi aracım var'),
      value: draft.hasVehicle,
      onChanged: (value) => setState(() => draft.hasVehicle = value),
    ),
    if (draft.hasVehicle) ...[
      const FieldLabel('Araç tipi'),
      SingleChips<VehicleType>(
        values: VehicleType.values,
        labelOf: (v) => v.label,
        selected: draft.vehicleType,
        onChanged: (value) => setState(() => draft.vehicleType = value!),
      ),
      const SizedBox(height: AppSpacing.lg),
      TextFormField(
        controller: draft.capacity,
        keyboardType: TextInputType.number,
        inputFormatters: [FilteringTextInputFormatter.digitsOnly],
        decoration: const InputDecoration(labelText: 'Araç kapasitesi (kişi)'),
        validator: validateCapacity,
      ),
      const SizedBox(height: AppSpacing.lg),
      TextFormField(
        controller: draft.modelYear,
        keyboardType: TextInputType.number,
        inputFormatters: [FilteringTextInputFormatter.digitsOnly],
        decoration: const InputDecoration(labelText: 'Araç model yılı'),
        validator: (value) =>
            validateModelYear(value, ref.read(clockProvider)()),
      ),
    ],
    const FieldLabel('Ehliyet sınıfı'),
    MultiChips<LicenseClass>(
      values: LicenseClass.values,
      labelOf: (c) => c.label,
      selected: draft.licenses,
      onChanged: (value) => setState(() => draft.licenses = value),
    ),
    if (widget.showErrors && draft.licenses.isEmpty)
      Padding(
        padding: const EdgeInsets.only(top: AppSpacing.sm),
        child: Text(
          'En az bir ehliyet sınıfı seçin',
          // Alan hata yazısıyla aynı biçimde (tema errorStyle).
          style: Theme.of(context).textTheme.bodySmall?.copyWith(
            color: Theme.of(context).colorScheme.error,
            fontWeight: FontWeight.w600,
          ),
        ),
      ),
    SwitchListTile.adaptive(
      contentPadding: EdgeInsets.zero,
      title: const Text('SRC belgem var (opsiyonel)'),
      value: draft.hasSrc,
      onChanged: (value) => setState(() => draft.hasSrc = value),
    ),
    SwitchListTile.adaptive(
      contentPadding: EdgeInsets.zero,
      title: const Text('Psikoteknik belgem var (opsiyonel)'),
      value: draft.hasPsychotechnic,
      onChanged: (value) => setState(() => draft.hasPsychotechnic = value),
    ),
    _experience(),
  ];

  List<Widget> _hostess() => [
    const SizedBox(height: AppSpacing.lg),
    DistrictsField(
      label: 'Çalışmak istediğiniz bölgeler',
      province: draft.province,
      selected: draft.preferredDistricts,
      errorText: _selectionError(draft.preferredDistricts.isEmpty),
      onChanged: (value) => setState(() => draft.preferredDistricts = value),
    ),
    _experience(),
    const FieldLabel('Çalışma saatleri'),
    Row(
      children: [
        Expanded(
          child: TimeField(
            label: 'Başlangıç',
            minutes: draft.startMinute,
            onChanged: (v) => setState(() => draft.startMinute = v),
          ),
        ),
        const SizedBox(width: AppSpacing.md),
        Expanded(
          child: TimeField(
            label: 'Bitiş',
            minutes: draft.endMinute,
            onChanged: (v) => setState(() => draft.endMinute = v),
          ),
        ),
      ],
    ),
    _photo('Profil fotoğrafı (opsiyonel)'),
  ];

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      if (draft.role == UserRole.company) ...[
        _name(draft.companyName, 'Firma adı', false),
        _name(draft.fullName, 'Yetkili adı soyadı', true),
      ] else
        _name(draft.fullName, 'Ad soyad', true),
      ..._location(),
      if (draft.role == UserRole.company) _photo('Firma logosu (opsiyonel)'),
      if (draft.role == UserRole.driver) ..._driver(),
      if (draft.role == UserRole.hostess) ..._hostess(),
    ],
  );
}
