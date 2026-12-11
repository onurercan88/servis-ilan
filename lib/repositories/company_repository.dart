import '../models/models.dart';

/// Companies servisi (herkese açık firma profili).
abstract class CompanyRepository {
  Future<Company?> getCompany(String id);
}
