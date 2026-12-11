/// File Upload servisi. Dosyalar API üzerinden güvenli alana yazılır;
/// dönen değer görselin adresidir.
abstract class FileUploadRepository {
  Future<String> uploadImage(List<int> bytes, String fileName);
}
