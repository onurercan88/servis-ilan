import 'package:image_picker/image_picker.dart';

typedef PickedPhoto = ({List<int> bytes, String name});

/// Galeriden fotoğraf seçer; yüklemeden önce küçültür.
class PhotoPicker {
  const PhotoPicker();

  Future<PickedPhoto?> pick() async {
    final file = await ImagePicker().pickImage(
      source: ImageSource.gallery,
      maxWidth: 512,
      maxHeight: 512,
      imageQuality: 80,
      requestFullMetadata: false,
    );
    if (file == null) return null;
    return (bytes: await file.readAsBytes(), name: file.name);
  }
}
