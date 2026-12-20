# BridgeAIArcGISPro

 Kendalikan ArcGIS Pro yang **sedang terbuka** dengan kalimat biasa, lewat asisten AI seperti Claude Code, Google Antigravity, atau ChatGPT desktop.

> "Pindahkan skala ke pojok kiri bawah peta."
> "Font judul terlalu besar, kecilkan 1 pt."
> "Ubah garis jalan rencana jadi hijau putus-putus."
> "Tambahkan legenda berlatar putih di pojok kanan bawah peta."
> "Pasang grid koordinat tiap 30 menit, format derajat-menit."
> "Warnai kabupaten menurut produksi padi, lima kelas."
> "Samakan gaya semua layout dengan layout Bali."

Hasilnya langsung terlihat di jendela ArcGIS Pro.

*English: an ArcGIS Pro add-in plus an MCP server that let an AI assistant inspect and edit the layout and symbology of the open project. Run `install.ps1`, restart Pro, then ask your assistant to ping ArcGIS Pro.*

## Yang dibutuhkan

- Windows dan ArcGIS Pro berlisensi. Dikembangkan dan dicoba di **ArcGIS Pro 3.5**; versi lain belum diuji.
- Aplikasi AI yang bisa menjalankan server MCP lokal (stdio) di komputer yang sama:

  | Aplikasi | Status |
  |---|---|
  | Claude Code, Google Antigravity | Sudah dicoba |
  | ChatGPT desktop, Codex CLI, ekstensi IDE Codex | Mendukung MCP lokal menurut OpenAI; **belum dicoba** dengan toolkit ini |
  | ChatGPT di browser | **Tidak bisa**, hanya menerima server jarak jauh |

- .NET 8 SDK, **hanya** kalau Anda membangun add-in sendiri dari kode sumber. Paket rilis sudah berisi add-in jadi.

Python tidak perlu dipasang. Server memakai Python bawaan ArcGIS Pro.

## Pemasangan

1. Unduh paket rilis lalu ekstrak, atau clone repositori ini.
2. Buka PowerShell di folder tersebut, lalu jalankan salah satu:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1 -Register Claude
   ```

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1 -Register Antigravity
   ```

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1 -Register ChatGPT
   ```

   Pilihan `ChatGPT` berlaku untuk ChatGPT desktop, Codex CLI, dan ekstensi IDE Codex sekaligus.

   Untuk aplikasi lain, jalankan `install.ps1` tanpa `-Register`. Skrip menampilkan potongan konfigurasi untuk disalin.
3. Tutup lalu buka lagi ArcGIS Pro (dengan proyek) dan aplikasi AI Anda.
4. Minta: **"ping ArcGIS Pro"**. Kalau nama proyek Anda muncul, pemasangan berhasil.

Untuk mencopot: `uninstall.ps1`.

## Tab AI Bridge di ArcGIS Pro

- **Connected / Connect:** tersambung otomatis setiap ArcGIS Pro dibuka. Klik untuk memutus akses asisten, klik lagi untuk menyambung.
- **Port:** bawaannya 4004 dan terkunci selama tersambung. Untuk menggantinya, putuskan dulu, ketik angka baru, lalu klik Connect. Asisten mengikutinya sendiri. Dua jendela Pro tidak bisa memakai port yang sama.

## Perintah

| Kelompok | Tool |
|---|---|
| Melihat isi | `arcgis_ping`, `arcgis_list_layouts`, `arcgis_list_elements`, `arcgis_list_layers`, `arcgis_query` |
| Menata layout | `arcgis_move_element`, `arcgis_resize_element`, `arcgis_arrange_elements` (ratakan, bagi jarak), `arcgis_set_text_style` |
| Menambah dan mengelola elemen | `arcgis_add_element` (teks, legenda, skala batang, arah utara, garis, kotak, gambar, bingkai peta), `arcgis_delete_elements`, `arcgis_set_element` (nama, kunci, tampil, depan/belakang) |
| Grid dan templat gaya | `arcgis_set_grid`, `arcgis_layout_style` |
| Simbol, label, layer | `arcgis_set_layer_color`, `arcgis_set_renderer` (per nilai, bergradasi, tunggal), `arcgis_set_layer_labels`, `arcgis_set_layer_properties` (tampil, transparansi, urutan) |
| Pengaturan lain | `arcgis_get_definition`, `arcgis_set_definition` (definisi CIM mentah, untuk hal yang belum punya perintah sendiri) |
| Batal, simpan, ekspor | `arcgis_undo_last`, `arcgis_save_project`, `arcgis_export_layout` |
| Tampilan | `arcgis_open_layout`, `arcgis_open_map`, `arcgis_zoom_to` |
| Analisis | `arcgis_run_gp`, `arcgis_gp_status` (memantau atau membatalkan proses lama) |

Perintah layout bisa berlaku untuk beberapa atau semua layout sekaligus, dan dibatalkan sekaligus juga. Templat gaya tersimpan di `%USERPROFILE%\.cli-anything\arcgis-styles`.

## Status pengujian

Diuji langsung pada versi 0.4.0 di satu komputer dengan ArcGIS Pro 3.5.3 (lisensi Advanced).

- **Layout, grid, simbol, layer:** tiap jenis elemen, format grid, cara klasifikasi, dan templat gaya dicoba pada layout A3 nyata, lalu dibatalkan dan dibandingkan dengan keadaan semula.
- **Geoprocessing:** Buffer, Clip, Merge, Dissolve, Intersect, Union, Erase, SpatialJoin, Project, Select, AddField, CalculateField, Statistics, ExportFeatures. Luas atau panjang hasil utama dicocokkan dengan jawaban yang diketahui. Tool lain bisa dipanggil, tetapi belum dicoba satu per satu, dan tunduk pada tingkat lisensi Anda.
- **Data nyata:** buffer geodesik 5 km untuk 3.306 ruas jalan (sekitar 3-6 menit), lalu clip 633 ruas, cocok dengan hitungan terpisah.
- **Pengaman:** menimpa dan menghapus data ditolak tanpa izin khusus; nama peta, layer, atau elemen yang salah ditolak dengan pesan jelas.
- **Undo:** definisi layer dan elemen layout kembali seperti semula.

Belum diuji: ArcGIS Pro versi lain, komputer lain, dan geodatabase enterprise. Rencana berikutnya ada di [ROADMAP.md](ROADMAP.md).

## Hal yang perlu diketahui

- **Simpan sendiri.** Perubahan tidak disimpan otomatis. Coba dulu di salinan proyek.
- **Membatalkan.** Minta "batalkan perubahan terakhir" (`arcgis_undo_last`). Riwayatnya hilang saat Pro ditutup, dan Ctrl+Z belum tentu berlaku.
- **Geoprocessing tidak bisa dibatalkan.** Tool hapus/truncate diblokir dan data lama tidak ditimpa, kecuali asisten mengirim izin khusus. Ini pengaman dasar, bukan jaminan: tool lain tetap bisa mengubah data.
- **Selama geoprocessing berjalan**, perintah lain ditolak dengan pesan "sedang sibuk" supaya tidak tereksekusi belakangan.
- **Templat gaya** mencocokkan elemen lewat nama. Samakan nama elemen antar-layout supaya hasilnya tepat.
- **Undo hapus elemen** dan urutan mengembalikan seluruh isi layout ke keadaan sebelum perintah itu, jadi penataan manual sesudahnya ikut hilang.
- **Satuan.** Posisi memakai satuan halaman (biasanya mm) dari pojok kiri bawah; ukuran font dalam pt.

## Keamanan dan privasi

- Add-in hanya menerima koneksi dari komputer yang sama (`127.0.0.1`, port 4004 atau pilihan Anda), dengan token acak per pengguna di `%USERPROFILE%\.cli-anything\arcgis-bridge.token`. Permintaan dari halaman web ditolak.
- Add-in ini sendiri tidak mengirim data ke internet. Namun apa pun yang dibaca asisten (nama layer, isi atribut, teks layout) **diteruskan ke penyedia AI yang Anda pakai**. Periksa aturan instansi sebelum memakainya pada data terbatas.
- Asisten bertindak dengan hak akses Windows Anda. Baca dulu sebelum menyetujui perintahnya.

## Kalau tidak tersambung

1. Pastikan ArcGIS Pro terbuka dengan sebuah proyek dan tab **AI Bridge** menampilkan **Connected**.
2. Pastikan add-in muncul di **Project > Add-In Manager**. Kebijakan kantor bisa memblokir add-in tanpa tanda tangan digital.
3. Baca log di `%USERPROFILE%\.cli-anything\arcgis-bridge.log`.

## Cara kerja

```
Asisten AI --MCP/stdio--> mcp_server.py --127.0.0.1--> add-in di dalam ArcGIS Pro --> proyek terbuka
```

Repositori ini juga memuat CLI tanpa jendela (`cli_anything_arcgis_pro/`) dari proyek asal, untuk memproses `.aprx` di disk.

## Lisensi dan asal

Apache-2.0, lihat [LICENSE](LICENSE). Ini turunan dari [Jasper0122/CLI-Anything-Arcgis-Pro](https://github.com/Jasper0122/CLI-Anything-Arcgis-Pro) **v0.1.0** (commit `26a7d3e`), versi yang dirilis dengan Apache-2.0. Versi asal yang lebih baru memakai lisensi berbeda (PolyForm Noncommercial) dan kodenya **tidak** dipakai di sini; jangan menyalin kode dari sana. Daftar perubahan: [CHANGES.md](CHANGES.md).

Proyek komunitas, tidak berafiliasi dengan Esri. ArcGIS adalah merek dagang Esri.
