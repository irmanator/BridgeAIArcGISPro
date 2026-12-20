# Roadmap

Fokus: menata layout ArcGIS Pro dengan bahasa sehari-hari. Urutan menunjukkan prioritas, bukan janji tanggal.

## 0.2: dasar
- [x] Geser, ubah ukuran, gaya teks, label, warna garis, grid dari templat
- [x] Undo, simpan, ekspor PDF
- [x] Installer untuk Claude Code, Antigravity, dan ChatGPT desktop
- [x] Tab AI Bridge: Connect dan port
- [x] Proses lama bisa dipantau dan dibatalkan

### Geoprocessing yang sudah diuji langsung di Pro

Dijalankan lewat asisten di ArcGIS Pro 3.5.3, hasilnya masuk ke peta yang terbuka.

- [x] Jarak dan potong: Buffer, Clip, Erase, Select
- [x] Tumpang susun: Intersect, Union, SpatialJoin
- [x] Gabung: Merge (termasuk shapefile dengan GeoPackage), Dissolve
- [x] Atribut: AddField, CalculateField, Statistics
- [x] Data: Project (ubah sistem koordinat), ExportFeatures, Delete (hanya dengan izin khusus)
- [x] Luas dan panjang hasil utama dicocokkan dengan jawaban yang sudah diketahui
- [x] Data skala nasional: buffer geodesik 5 km untuk 3.306 ruas jalan (3-6 menit), lalu clip 633 ruas rencana
- [x] Pengaman: menimpa dan menghapus data ditolak tanpa izin; tool yang gagal dilaporkan sebagai gagal
- [x] Proses lama: kemajuannya terpantau, bisa dibatalkan, dan perintah lain ditolak dengan pesan "sibuk"
- [x] Nama folder berspasi dan berhuruf non-ASCII

Tool lain bisa dipanggil dengan cara yang sama, tetapi belum dicoba satu per satu.

## 0.3: layout lengkap
- [x] Tambah elemen: teks, legenda, skala batang, arah utara, garis, kotak, gambar, bingkai peta
- [x] Hapus, ganti nama, kunci, sembunyikan elemen; bawa ke depan atau belakang
- [x] Ratakan dan bagi jarak beberapa elemen sekaligus
- [x] Grid: interval, font, warna, dan format derajat-menit-detik lewat perintah langsung

## 0.4: simbol dan banyak layout (sekarang)
- [x] Warna per nilai (unique values) dan bergradasi (graduated colors), ditulis sendiri
- [x] Urutan, visibilitas, dan transparansi layer
- [x] Satu perubahan untuk banyak layout; simpan dan pakai templat gaya

## 0.5: siap dipakai luas
- [ ] Uji di ArcGIS Pro 3.4 dan 3.6, serta di komputer lain
- [ ] Uji dengan ChatGPT desktop
- [ ] Uji langsung otomatis yang bisa dijalankan kontributor
- [ ] Add-in bertanda tangan digital
- [ ] Beberapa jendela Pro sekaligus dengan mudah (sekarang lewat variabel `BRIDGE_AI_HOME`)
- [ ] Skala dan cakupan bingkai peta, map series
