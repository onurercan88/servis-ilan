import '../core/utils/formatters.dart';
import 'enums.dart';
import 'listing_details.dart';
import 'salary_range.dart';
import 'service_area.dart';

/// İlan sahibinin iletişim onayı (KVKK açık rıza).
class ContactPreference {
  const ContactPreference({this.allowCall = false, this.allowWhatsApp = false});

  factory ContactPreference.fromJson(Map<String, dynamic> json) =>
      ContactPreference(
        allowCall: json['allowCall'] as bool? ?? false,
        allowWhatsApp: json['allowWhatsApp'] as bool? ?? false,
      );

  final bool allowCall;
  final bool allowWhatsApp;

  bool get sharesPhone => allowCall || allowWhatsApp;

  Map<String, dynamic> toJson() => {
    'allowCall': allowCall,
    'allowWhatsApp': allowWhatsApp,
  };
}

/// Kullanıcının oluşturduğu/düzenlediği içerik (API istek gövdesi).
class ListingInput {
  const ListingInput({
    required this.title,
    required this.area,
    required this.workDays,
    required this.startMinute,
    required this.endMinute,
    required this.details,
    this.destination,
    this.routeNote = '',
    this.salary,
    this.description = '',
    this.contact = const ContactPreference(),
  });

  final String title;

  /// Çalışma bölgesi; araç aranan ilanlarda "Nereden".
  final ServiceArea area;

  /// Yalnızca güzergâhlı ilanlarda "Nereye".
  final ServiceArea? destination;
  final String routeNote;
  final List<WorkDay> workDays;
  final int startMinute;
  final int endMinute;
  final SalaryRange? salary;
  final String description;
  final ContactPreference contact;
  final ListingDetails details;

  ListingType get type => details.type;

  ListingInput copyWith({ContactPreference? contact}) => ListingInput(
    title: title,
    area: area,
    destination: destination,
    routeNote: routeNote,
    workDays: workDays,
    startMinute: startMinute,
    endMinute: endMinute,
    salary: salary,
    description: description,
    contact: contact ?? this.contact,
    details: details,
  );

  Map<String, dynamic> toJson() => {
    'title': title,
    'area': area.toJson(),
    'destination': destination?.toJson(),
    'routeNote': routeNote,
    'workDays': [for (final d in workDays) d.name],
    'startTime': formatMinutes(startMinute),
    'endTime': formatMinutes(endMinute),
    'salary': salary?.toJson(),
    'description': description,
    'contact': contact.toJson(),
    'details': details.toJson(),
  };
}

/// Yayındaki ilan. Telefon numarası bilerek yer almaz; ayrı ve yetkili bir
/// istekle (`revealContact`) alınır.
class Listing {
  const Listing({
    required this.id,
    required this.ownerId,
    required this.ownerName,
    required this.content,
    required this.createdAt,
    required this.publishedAt,
    required this.expiresAt,
    this.companyId,
    this.ownerImageUrl,
    this.status = ListingStatus.published,
    this.isFeatured = false,
  });

  factory Listing.fromJson(Map<String, dynamic> json) => Listing(
    id: json['id'] as String,
    ownerId: json['ownerId'] as String,
    ownerName: json['ownerName'] as String,
    companyId: json['companyId'] as String?,
    ownerImageUrl: json['ownerImageUrl'] as String?,
    status: enumByName(ListingStatus.values, json['status']),
    isFeatured: json['isFeatured'] as bool? ?? false,
    createdAt: DateTime.parse(json['createdAt'] as String),
    publishedAt: DateTime.parse(json['publishedAt'] as String),
    expiresAt: DateTime.parse(json['expiresAt'] as String),
    content: _contentFromJson(json),
  );

  static ListingInput _contentFromJson(Map<String, dynamic> json) {
    final destination = json['destination'] as Map<String, dynamic>?;
    final salary = json['salary'] as Map<String, dynamic>?;
    return ListingInput(
      title: json['title'] as String,
      area: ServiceArea.fromJson(json['area'] as Map<String, dynamic>),
      destination: destination == null
          ? null
          : ServiceArea.fromJson(destination),
      routeNote: json['routeNote'] as String? ?? '',
      workDays: [
        for (final name in json['workDays'] as List? ?? [])
          enumByName(WorkDay.values, name),
      ],
      startMinute: parseMinutes(json['startTime'] as String),
      endMinute: parseMinutes(json['endTime'] as String),
      salary: salary == null ? null : SalaryRange.fromJson(salary),
      description: json['description'] as String? ?? '',
      contact: ContactPreference.fromJson(
        json['contact'] as Map<String, dynamic>? ?? const {},
      ),
      details: ListingDetails.fromJson(json['details'] as Map<String, dynamic>),
    );
  }

  final String id;
  final String ownerId;

  /// Herkese açık ad: firmalarda firma adı, bireylerde "Ad S.".
  final String ownerName;
  final String? companyId;
  final String? ownerImageUrl;
  final ListingInput content;
  final DateTime createdAt;
  final DateTime publishedAt;
  final DateTime expiresAt;
  final ListingStatus status;
  final bool isFeatured;

  String get title => content.title;
  ListingType get type => content.type;
  ListingDetails get details => content.details;
  ServiceArea get area => content.area;
  ServiceArea? get destination => content.destination;

  /// "Ataşehir → Sarıyer" ya da serbest güzergâh notu.
  String? get route {
    final to = destination;
    if (to != null) return '${area.shortName} → ${to.shortName}';
    return content.routeNote.isEmpty ? null : content.routeNote;
  }

  ListingState stateAt(DateTime now) {
    if (status == ListingStatus.unpublished) return ListingState.unpublished;
    return expiresAt.isAfter(now) ? ListingState.active : ListingState.expired;
  }

  /// Verilmeyen alanlar korunur; görseli kaldırmak için `() => null`.
  Listing copyWith({
    ListingInput? content,
    DateTime? publishedAt,
    DateTime? expiresAt,
    ListingStatus? status,
    String? ownerName,
    String? Function()? ownerImageUrl,
  }) => Listing(
    id: id,
    ownerId: ownerId,
    ownerName: ownerName ?? this.ownerName,
    companyId: companyId,
    ownerImageUrl: ownerImageUrl != null ? ownerImageUrl() : this.ownerImageUrl,
    content: content ?? this.content,
    createdAt: createdAt,
    publishedAt: publishedAt ?? this.publishedAt,
    expiresAt: expiresAt ?? this.expiresAt,
    status: status ?? this.status,
    isFeatured: isFeatured,
  );

  Map<String, dynamic> toJson() => {
    'id': id,
    'ownerId': ownerId,
    'ownerName': ownerName,
    'companyId': companyId,
    'ownerImageUrl': ownerImageUrl,
    'status': status.name,
    'isFeatured': isFeatured,
    'createdAt': createdAt.toIso8601String(),
    'publishedAt': publishedAt.toIso8601String(),
    'expiresAt': expiresAt.toIso8601String(),
    ...content.toJson(),
  };
}

/// Yetkili istekle dönen iletişim bilgisi.
class ContactInfo {
  const ContactInfo({
    required this.phone,
    required this.allowCall,
    required this.allowWhatsApp,
  });

  factory ContactInfo.fromJson(Map<String, dynamic> json) => ContactInfo(
    phone: json['phone'] as String,
    allowCall: json['allowCall'] as bool,
    allowWhatsApp: json['allowWhatsApp'] as bool,
  );

  final String phone;
  final bool allowCall;
  final bool allowWhatsApp;
}
