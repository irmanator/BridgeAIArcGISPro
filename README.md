# ArcGIS Pro Live MCP

Atur layout ArcGIS Pro yang **sedang terbuka** dengan kalimat biasa, lewat asisten AI seperti Claude Code atau Google Antigravity.

> "Pindahkan skala ke pojok kiri bawah peta."
> "Font judul terlalu besar, kecilkan 1 pt."
> "Ubah garis jalan rencana jadi hijau putus-putus."
> "Tambahkan grid koordinat tiap 30 menit."

Hasilnya langsung terlihat di jendela ArcGIS Pro.

*English: an ArcGIS Pro add-in plus an MCP server that let an AI assistant inspect and edit the layout and symbology of the open project. Run `install.ps1`, restart Pro, then ask your assistant to ping ArcGIS Pro.*

## Yang dibutuhkan

- Windows dan ArcGIS Pro berlisensi. Dikembangkan dan dicoba di **ArcGIS Pro 3.5**; versi lain belum diuji.
- Aplikasi AI yang mendukung MCP lokal (stdio): Claude Code, Google Antigravity, dan sejenisnya.
- .NET 8 SDK, **hanya** kalau Anda membangun add-in sendiri dari kode sumber. Paket rilis sudah berisi add-in jadi.

Python tidak perlu dipasang. Server memakai Python bawaan ArcGIS Pro.

## Pemasangan

1. Unduh paket rilis lalu ekstrak, atau clone repositori ini.
2. Tutup ArcGIS Pro.
3. Buka PowerShell di folder tersebut, lalu jalankan salah satu:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1 -Register Claude
   ```

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1 -Register Antigravity
   ```

   Untuk aplikasi lain, jalankan `install.ps1` tanpa `-Register`. Skrip menampilkan potongan konfigurasi untuk disalin.
4. Buka ulang ArcGIS Pro (dengan proyek) dan aplikasi AI Anda.
5. Minta: **"ping ArcGIS Pro"**. Kalau nama proyek Anda muncul, pemasangan berhasil.

Untuk mencopot: `uninstall.ps1`.

## Perintah

| Kelompok | Tool |
|---|---|
| Melihat isi | `arcgis_ping`, `arcgis_list_layouts`, `arcgis_list_elements`, `arcgis_list_layers`, `arcgis_query` |
| Menata layout | `arcgis_move_element`, `arcgis_resize_element`, `arcgis_set_text_style`, `arcgis_open_layout` |
| Simbol dan label | `arcgis_set_layer_color`, `arcgis_set_layer_labels` |
| Pengaturan lain | `arcgis_get_definition`, `arcgis_set_definition` (definisi CIM mentah, termasuk grid) |
| Batal, simpan, ekspor | `arcgis_undo_last`, `arcgis_save_project`, `arcgis_export_layout` |
| Peta dan analisis | `arcgis_zoom_to`, `arcgis_run_gp` |

## Status pengujian

Semua 18 tool diuji langsung di ArcGIS Pro 3.5.3 (lisensi Advanced) pada proyek uji kecil.

- **Geoprocessing:** Buffer, Clip, Merge, Dissolve, Intersect, Union, Erase, SpatialJoin, Project, Select, AddField, CalculateField, Statistics. Untuk Buffer, Clip, Merge, Dissolve, Intersect, Erase, dan CalculateField, luas atau panjang hasilnya dicocokkan dengan jawaban yang diketahui. `arcgis_run_gp` menerima tool lain juga, tetapi belum dicoba satu per satu, dan tetap tunduk pada tingkat lisensi Anda.
- **Pengaman:** menimpa dan menghapus data ditolak tanpa izin khusus.
- **Undo:** definisi layer dan elemen layout kembali persis.

Belum diuji: data besar, geodatabase enterprise, ArcGIS Pro versi lain, dan komputer lain. Rencana berikutnya ada di [ROADMAP.md](ROADMAP.md).

## Hal yang perlu diketahui

- **Simpan sendiri.** Perubahan tidak disimpan otomatis. Coba dulu di salinan proyek.
- **Membatalkan.** Minta "batalkan perubahan terakhir" (`arcgis_undo_last`). Riwayatnya hilang saat Pro ditutup, dan Ctrl+Z belum tentu berlaku.
- **Geoprocessing tidak bisa dibatalkan.** Tool hapus/truncate diblokir dan data lama tidak ditimpa, kecuali asisten mengirim izin khusus. Ini pengaman dasar, bukan jaminan: tool lain tetap bisa mengubah data.
- **Belum bisa** membuat elemen layout baru (legenda, skala batang, teks). Perintah warna hanya untuk layer bersimbol tunggal.
- **Satuan.** Posisi memakai satuan halaman (biasanya mm) dari pojok kiri bawah; ukuran font dalam pt.

## Keamanan dan privasi

- Add-in hanya menerima koneksi dari komputer yang sama (`127.0.0.1:5005`), dengan token acak per pengguna di `%USERPROFILE%\.cli-anything\arcgis-bridge.token`. Permintaan dari halaman web ditolak.
- Add-in ini sendiri tidak mengirim data ke internet. Namun apa pun yang dibaca asisten (nama layer, isi atribut, teks layout) **diteruskan ke penyedia AI yang Anda pakai**. Periksa aturan instansi sebelum memakainya pada data terbatas.
- Asisten bertindak dengan hak akses Windows Anda. Baca dulu sebelum menyetujui perintahnya.

## Kalau tidak tersambung

1. Pastikan ArcGIS Pro terbuka dengan sebuah proyek.
2. Pastikan add-in muncul di **Project > Add-In Manager**. Kebijakan kantor bisa memblokir add-in tanpa tanda tangan digital.
3. Baca log di `%USERPROFILE%\.cli-anything\arcgis-bridge.log`.

## Cara kerja

```
Asisten AI --MCP/stdio--> mcp_server.py --127.0.0.1:5005--> add-in di dalam ArcGIS Pro --> proyek terbuka
```

Repositori ini juga memuat CLI tanpa jendela (`cli_anything_arcgis_pro/`) dari proyek asal, untuk memproses `.aprx` di disk.

## Lisensi dan asal

Apache-2.0, lihat [LICENSE](LICENSE). Ini turunan dari [Jasper0122/CLI-Anything-Arcgis-Pro](https://github.com/Jasper0122/CLI-Anything-Arcgis-Pro) **v0.1.0** (commit `26a7d3e`), versi yang dirilis dengan Apache-2.0. Versi asal yang lebih baru memakai lisensi berbeda (PolyForm Noncommercial) dan kodenya **tidak** dipakai di sini; jangan menyalin kode dari sana. Daftar perubahan: [CHANGES.md](CHANGES.md).

Proyek komunitas, tidak berafiliasi dengan Esri. ArcGIS adalah merek dagang Esri.
