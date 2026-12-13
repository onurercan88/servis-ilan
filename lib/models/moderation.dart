import 'enums.dart';
import 'listing.dart';

/// Yetkiliye gösterilen tek şikâyet. Şikâyet edenin kimliği taşınmaz.
class ReportEntry {
  const ReportEntry({
    required this.reason,
    required this.createdAt,
    this.note = '',
  });

  factory ReportEntry.fromJson(Map<String, dynamic> json) => ReportEntry(
    reason: enumByName(ReportReason.values, json['reason']),
    note: json['note'] as String? ?? '',
    createdAt: DateTime.parse(json['createdAt'] as String),
  );

  final ReportReason reason;
  final String note;
  final DateTime createdAt;
}

/// Açık şikâyeti olan yayınlanmış ilan. [reports] en yeniden eskiye sıralıdır
/// ve en çok 20 tanedir; [reportCount] hepsini sayar.
class ReportedListing {
  const ReportedListing({
    required this.listing,
    required this.reportCount,
    required this.reports,
  });

  factory ReportedListing.fromJson(Map<String, dynamic> json) =>
      ReportedListing(
        listing: Listing.fromJson(json['listing'] as Map<String, dynamic>),
        reportCount: (json['reportCount'] as num).toInt(),
        reports: [
          for (final item in json['reports'] as List)
            ReportEntry.fromJson(item as Map<String, dynamic>),
        ],
      );

  final Listing listing;
  final int reportCount;
  final List<ReportEntry> reports;
}

/// Kullanıcının engellediği kişi; [name] ilanlarda görünen addır.
class BlockedUser {
  const BlockedUser({
    required this.userId,
    required this.name,
    required this.blockedAt,
  });

  factory BlockedUser.fromJson(Map<String, dynamic> json) => BlockedUser(
    userId: json['userId'] as String,
    name: json['name'] as String,
    blockedAt: DateTime.parse(json['blockedAt'] as String),
  );

  final String userId;
  final String name;
  final DateTime blockedAt;
}
