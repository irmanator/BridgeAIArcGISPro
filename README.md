# BridgeAIArcGISPro

Kontrol ArcGIS Pro yang **sedang terbuka** dengan kalimat biasa. Anda mengetik permintaan ke asisten AI, lalu hasilnya langsung berubah di layar ArcGIS Pro.

> "Pindahkan skala ke pojok kiri bawah peta."
> "Font judul terlalu besar, kecilkan 1 pt."
> "Ubah garis jalan rencana jadi hijau putus-putus."
> "Tambahkan legenda berlatar putih di pojok kanan bawah peta."
> "Pasang grid koordinat tiap 30 menit, format derajat-menit."
> "Warnai kabupaten menurut produksi padi, lima kelas."
> "Samakan gaya semua layout dengan layout Bali."

Anda tetap bisa memakai menu ArcGIS Pro seperti biasa. Alat ini hanya menambah satu cara lagi: menyuruh AI mengerjakan petamu pada ArcGIS menggunakan kalimat biasa.

*English: an ArcGIS Pro add-in plus an MCP server that let an AI assistant inspect and edit the layout and symbology of the open project. Run `install.ps1`, restart Pro, then ask your assistant to ping ArcGIS Pro.*

## Cara kerjanya, singkat

Ada tiga bagian yang saling bicara di komputer yang sama:

1. **Aplikasi AI Desktop, seperti Claude Code (sayangnya wajib Claude Pro), Antigravity Desktop, ChatGPT Desktop, LM Studio, Ollama, dan lain-lain** (tempat Anda mengetik permintaan).
2. **Penghubung kecil** yang dipasang oleh paket ini.
3. **ArcGIS Pro** yang sedang terbuka, dengan satu tambahan kecil (add-in) bernama *AI Bridge*.

Anda tidak perlu memahami bagian 2 dan 3. Cukup ikuti langkah pemasangan di bawah, sekali saja.

## Sebelum mulai: siapkan tiga hal

1. **Komputer Windows dengan ArcGIS Pro** berlisensi. Dikembangkan dan dicoba di ArcGIS Pro 3.5; versi lain belum diuji.
2. **Satu aplikasi AI yang terpasang di komputer yang sama.** Pilih salah satu:

   | Aplikasi AI Desktop | Status | Dipakai di langkah pemasangan sebagai |
   |---|---|---|
   | Claude Code (aplikasi Claude Pro di komputer, bukan situs web) | Sudah dicoba | `Claude` |
   | Google Antigravity | Sudah dicoba | `Antigravity` |
   | ChatGPT desktop, Codex CLI, ekstensi Codex di editor kode | Menurut OpenAI mendukung; **belum dicoba** dengan alat ini | `ChatGPT` |
   | ChatGPT atau Claude yang dibuka lewat **situs web** | **Tidak bisa** | |
   | Model lokal (LM Studio, Ollama, Qwen, dll) | Qwen berhasil lewat llama-ui (butuh pembungkus HTTP); LM Studio dan Ollama **belum dicoba**. Lihat [Memakai model AI lokal](#memakai-model-ai-lokal-qwen-lm-studio-ollama-dan-sejenisnya) | |

   Sebagian aplikasi AI berbayar atau punya batas pemakaian gratis. Cek aturannya di situs masing-masing.
3. **Proyek ArcGIS Pro yang bisa dibuka.** Sebaiknya **salinan** dulu, bukan proyek yang sedang dipakai bekerja.

Anda **tidak perlu** memasang Python atau .NET. Alat ini memakai Python bawaan ArcGIS Pro.

## Pemasangan, langkah demi langkah

Cukup dilakukan sekali.

**Langkah 1. Unduh paket.**
Buka halaman [Releases](https://github.com/irmanator/BridgeAIArcGISPro/releases), pilih rilis terbaru, lalu klik berkas **`BridgeAIArcGISPro-0.4.1-windows.zip`** di bagian *Assets* (sekitar 150 KB).
Jangan klik "Source code (zip)" atau tombol hijau *Code*. Berkas itu hanya berisi kode sumber dan tidak bisa langsung dipasang.

**Langkah 2. Ekstrak.**
Klik kanan berkas zip yang terunduh, pilih **Extract All...** (Ekstrak semua), lalu **Extract**. Anda akan mendapat folder `BridgeAIArcGISPro`. Buka folder itu sampai terlihat berkas bernama `install.ps1`.

**Langkah 3. Buka jendela perintah di folder itu.**
Di File Explorer, klik **kotak alamat** di bagian atas jendela (tempat tertulis jalur folder), hapus isinya, ketik `powershell`, lalu tekan **Enter**. Jendela biru atau hitam akan terbuka. Itu normal.

**Langkah 4. Jalankan satu perintah sesuai aplikasi AI Anda.**
Salin **satu** baris saja, tempel di jendela tadi (klik kanan = tempel), lalu tekan **Enter**.

Untuk Claude Code:
```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Register Claude
```

Untuk Google Antigravity:
```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Register Antigravity
```

Untuk ChatGPT desktop atau Codex:
```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Register ChatGPT
```

Kalau berhasil, tulisan terakhirnya berbunyi **Done. Restart ArcGIS Pro and your AI client...**. Kalau aplikasi AI Anda tidak ada di daftar, jalankan tanpa `-Register`: skrip menampilkan potongan pengaturan yang bisa Anda salin ke aplikasi itu.

**Langkah 4b. Muncul tulisan merah?**
Lihat bagian [Kalau ada yang tidak berjalan](#kalau-ada-yang-tidak-berjalan) di bawah.

**Langkah 5. Tutup, lalu buka ulang dua aplikasi.**
Tutup **ArcGIS Pro** sampai benar-benar hilang, lalu buka lagi dan **buka sebuah proyek**. Tutup dan buka ulang juga **aplikasi AI** Anda. Add-in hanya aktif saat ArcGIS Pro baru dibuka, jadi langkah ini tidak boleh dilewati.

**Langkah 6. Cek.**
Di ArcGIS Pro, cari tab **AI Bridge** di pita menu atas. Tombolnya harus bertuliskan **Connected**. Lalu di aplikasi AI, ketik:

> ping ArcGIS Pro

Kalau nama proyek Anda muncul di jawabannya, semuanya sudah tersambung.

## Mencoba pertama kali

Biar aman, mulai dari hal kecil di layout yang sudah ada:

1. Buka sebuah **layout** di ArcGIS Pro dan biarkan tetap tampil di layar.
2. Ketik: **"Tampilkan daftar layout dan elemennya."** Asisten akan menyebut nama-nama elemen (peta, judul, legenda, skala).
3. Ketik: **"Pindahkan skala batang ke pojok kiri bawah peta."** Lihat apakah skalanya berpindah.
4. Tidak suka hasilnya? Ketik: **"Batalkan perubahan terakhir."**

Beberapa kebiasaan yang membantu:

- **Sebut nama elemen persis seperti di Pro**, misalnya "Legend" atau "Scale Bar". Kalau ragu, minta dulu "tampilkan daftar elemennya".
- **Satu permintaan, satu hal.** Perubahan kecil lebih mudah diperiksa dan dibatalkan.
- **Simpan sendiri.** Perubahan *tidak* tersimpan otomatis. Kalau hasilnya sudah pas, simpan proyek lewat menu seperti biasa.
- **Kalau asisten meminta izin** menjalankan sesuatu, baca dulu sebelum menyetujui.

## Tab AI Bridge di ArcGIS Pro

- **Connected / Connect:** tersambung otomatis setiap ArcGIS Pro dibuka. Klik untuk memutus akses asisten, klik lagi untuk menyambung.
- **Port:** bawaannya 4004 dan terkunci selama tersambung. Untuk menggantinya, putuskan dulu, ketik angka baru, lalu klik Connect. Asisten mengikutinya sendiri. Dua jendela Pro tidak bisa memakai port yang sama. Port itu semacam "nomor pintu" penghubung; biarkan saja kalau tidak ada masalah.

## Kalau ada yang tidak berjalan

| Gejala | Kemungkinan penyebab dan cara mengatasi |
|---|---|
| Tab **AI Bridge** tidak ada di ArcGIS Pro | ArcGIS Pro belum ditutup-dibuka ulang sesudah pemasangan. Tutup sepenuhnya lalu buka lagi. Cek juga di **Project > Add-In Manager**. Kantor kadang memblokir add-in tanpa tanda tangan digital; tanyakan ke admin TI. |
| Tombol bertuliskan **Connect**, bukan Connected | Klik sekali. Kalau gagal, ganti angka port, lalu klik lagi. |
| Aplikasi AI menjawab tidak menemukan ArcGIS | Aplikasi AI belum dibuka ulang sesudah pemasangan, atau pilihan `-Register` di langkah 4 tidak cocok dengan aplikasi yang Anda pakai. Jalankan langkah 4 lagi dengan pilihan yang benar, lalu buka ulang aplikasi AI. |
| Muncul **"sedang sibuk"** | ArcGIS Pro sedang menjalankan proses analisis yang lama (misalnya buffer). Tunggu sampai selesai. |
| Jendela merah saat langkah 3 atau 4: *running scripts is disabled* | Pakai persis perintah di langkah 4, yang memuat `-ExecutionPolicy Bypass`. |
| Jendela merah: *cannot be loaded* atau Windows menandai berkas "diblokir" | Klik kanan berkas zip yang diunduh > **Properties** > centang **Unblock** > OK, lalu ekstrak ulang. |
| Perintah `claude` tidak dikenali (pilihan Claude) | Claude Code belum terpasang atau belum ada di PATH. Pasang dulu, atau pakai pilihan aplikasi lain. |

Masih buntu? Buka bagian [Issues](https://github.com/irmanator/BridgeAIArcGISPro/issues) di halaman ini dan tulis: versi ArcGIS Pro, aplikasi AI yang dipakai, langkah yang gagal, dan pesan error yang muncul (salin teksnya). Jangan sertakan data proyek yang bersifat rahasia.

Untuk mencopot, buka jendela perintah di folder paket (langkah 3), lalu jalankan:
```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```

## Memakai model AI lokal (Qwen, LM Studio, Ollama, dan sejenisnya)

Model yang berjalan di komputer sendiri, tanpa internet, **bisa** dipakai, tetapi lebih rewel daripada layanan berbayar.

**Yang sudah dicoba.** Model Qwen 35B (llama.cpp, `llama-server`) diuji lewat klien uji sendiri, bukan lewat aplikasi chat. Lima tugas layout dan layer berhasil dan hasilnya benar: memindahkan legenda ke pojok peta, mengecilkan font judul 1 pt, mewarnai garis jalan hijau putus-putus, memasang grid 30 menit, dan menampilkan daftar elemen. Tiap tugas selesai dalam sekitar 3 sampai 16 detik, dan semuanya bisa dibatalkan.

**Kelemahan yang perlu Anda tahu.** Tanpa instruksi yang tegas, model lokal kadang **tidak memanggil alat sama sekali** dan malah **mengarang jawaban**, misalnya menyebut nama proyek yang tidak ada. Dalam uji kami, perintah polos "ping ArcGIS Pro" hanya memanggil alat pada 2 dari 4 percobaan. Cara mengurangi:

- Pasang **instruksi sistem** (kolom *system prompt* di aplikasi AI Anda), misalnya:

  > Kamu asisten yang mengendalikan ArcGIS Pro yang sedang terbuka lewat tool. Pakai tool, jangan hanya menjelaskan. Panggil satu tool, baca hasilnya, baru lanjut. Jangan mengarang nama layout, layer, atau elemen: lihat dulu dengan arcgis_list_layouts, arcgis_list_elements, atau arcgis_list_layers. Kalau error, laporkan pesannya apa adanya.

- Kalau jawabannya tidak menyebut alat apa pun (tidak ada tanda "memanggil arcgis_..."), anggap itu **tebakan** dan minta ulang: "Pakai tool arcgis_ping".
- Periksa hasilnya di ArcGIS Pro, dan gunakan "Batalkan perubahan terakhir" bila perlu.

**Yang belum dicoba.** Aplikasi **LM Studio** dan **Ollama** belum diuji dengan alat ini. `install.ps1` tidak punya pilihan untuk aplikasi itu: jalankan tanpa `-Register`, lalu salin potongan pengaturan yang ditampilkan ke menu pengaturan MCP aplikasinya.

Model yang kecil atau terlalu banyak dipangkas (kuantisasi berat) umumnya lebih sering salah memilih alat. Alat ini punya 28 perintah, jadi model yang kuat memanggil fungsi (*tool calling*) sangat membantu.

### Memakai antarmuka web llama.cpp (llama-ui)

llama-ui hanya bisa menyambung ke server MCP lewat **HTTP**, sedangkan server utama kami berbicara lewat stdio. Karena itu paket ini membawa pembungkus kecil, `mcp_http.py`, yang menyajikan 28 perintah yang sama lewat HTTP. Sudah diuji langsung: llama-ui dengan Qwen 35B berhasil menampilkan daftar layout dan memindahkan legenda ke pojok peta (margin terukur tepat 5,0 mm), lalu perubahan itu dibatalkan.

1. Setelah menjalankan `install.ps1` (langkah 4 di atas), klik dua kali **`start-mcp-http.cmd`** di folder `%USERPROFILE%\.cli-anything`. Jendela hitam akan terbuka dan menampilkan alamatnya, `http://127.0.0.1:8766/mcp`. **Biarkan jendela itu terbuka** selama memakai llama-ui. Menutupnya menghentikan sambungan.
2. Di llama-ui: **Settings > Enable MCP** (nyalakan), lalu tombol **+** di kotak pesan > **MCP Servers** > **Manage MCP Servers** > **Add New Server**.
3. Isi **Server URL** dengan `http://127.0.0.1:8766/mcp`, nama bebas (misalnya `arcgis-pro`), lalu **Save**. Tulisan "28 tools available" menandakan tersambung.
4. Buka **obrolan baru** dan mulai dengan perintah yang menyebut nama alatnya, misalnya: *"Panggil tool arcgis_list_layouts, lalu sebutkan nama layout yang ada."* Pasang juga instruksi sistem di atas (**Settings > System message**).
5. llama-ui akan bertanya **"Allow use of … from arcgis-pro?"** setiap kali model mau memakai alat. Baca nama alatnya, lalu pilih **Allow once**. Pilih **Deny** kalau Anda tidak mengharapkannya.

Hal-hal yang ditemukan saat pengujian:

- **Mulailah dengan obrolan baru.** Kalau obrolan sudah berisi jawaban karangan (misalnya nama proyek palsu), Qwen cenderung mengulanginya. Dalam uji, perintah "ping ArcGIS Pro" polos di llama-ui dua kali dijawab dengan nama proyek karangan, tanpa memanggil alat, **juga setelah instruksi sistem dipasang**. Instruksi sistem membantu, tetapi yang menentukan adalah perintah yang menyebut nama alatnya. Setelah obrolan baru dengan perintah yang menyebut nama alat, Qwen memanggilnya dengan benar dan kemudian memilih sendiri `arcgis_list_elements` dan `arcgis_move_element` untuk memindahkan legenda.
- **Waktu tunggu.** Daftar 28 alat membuat prompt sekitar 7.000 token. Di komputer uji (GPU dengan sebagian model di CPU), pesan pertama butuh sekitar 15 sampai 45 detik sebelum Qwen mulai menjawab; tiap langkah sesudahnya beberapa detik. Komputer atau model lain bisa jauh lebih lambat.
- **Hanya halaman llama-ui di port 8082 dan 18082** (127.0.0.1 atau localhost) yang diizinkan memakai pembungkus ini. Halaman web lain ditolak. Kalau llama-ui Anda memakai port lain, jalankan `start-mcp-http.cmd --origin http://127.0.0.1:PORT` (ganti `PORT`). Ganti port pembungkus dengan `--port 9000`; alamat di llama-ui ikut diubah.
- **Aman:** pembungkus hanya mendengarkan di komputer ini (127.0.0.1). Token add-in ArcGIS tidak pernah lewat HTTP.
- llama-ui juga punya pilihan "server MCP lokal (stdio)" lewat opsi `--ui-mcp-proxy` pada `llama-server`. Itu belum kami coba.

## Untuk yang ingin tahu lebih detail

Bagian di bawah ini bersifat teknis. Anda boleh melewatinya.

### Daftar perintah (tool)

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

### Status pengujian

Diuji langsung pada versi 0.4.0 di satu komputer dengan ArcGIS Pro 3.5.3 (lisensi Advanced). Versi 0.4.1 hanya menambah pembungkus HTTP untuk llama-ui; add-in dan 28 perintahnya tidak berubah, dan pembungkus itu diuji terpisah di llama-ui dengan Qwen.

- **Layout, grid, simbol, layer:** tiap jenis elemen, format grid, cara klasifikasi, dan templat gaya dicoba pada layout A3 nyata, lalu dibatalkan dan dibandingkan dengan keadaan semula.
- **Geoprocessing:** Buffer, Clip, Merge, Dissolve, Intersect, Union, Erase, SpatialJoin, Project, Select, AddField, CalculateField, Statistics, ExportFeatures. Luas atau panjang hasil utama dicocokkan dengan jawaban yang diketahui. Tool lain bisa dipanggil, tetapi belum dicoba satu per satu, dan tunduk pada tingkat lisensi Anda.
- **Data nyata:** buffer geodesik 5 km untuk 3.306 ruas jalan (sekitar 3-6 menit), lalu clip 633 ruas, cocok dengan hitungan terpisah.
- **Pengaman:** menimpa dan menghapus data ditolak tanpa izin khusus; nama peta, layer, atau elemen yang salah ditolak dengan pesan jelas.
- **Undo:** definisi layer dan elemen layout kembali seperti semula.

Belum diuji: ArcGIS Pro versi lain, komputer lain, dan geodatabase enterprise. Rencana berikutnya ada di [ROADMAP.md](ROADMAP.md).

### Hal yang perlu diketahui

- **Simpan sendiri.** Perubahan tidak disimpan otomatis. Coba dulu di salinan proyek.
- **Membatalkan.** Minta "batalkan perubahan terakhir" (`arcgis_undo_last`). Riwayatnya hilang saat Pro ditutup, dan Ctrl+Z belum tentu berlaku.
- **Geoprocessing tidak bisa dibatalkan.** Tool hapus/truncate diblokir dan data lama tidak ditimpa, kecuali asisten mengirim izin khusus. Ini pengaman dasar, bukan jaminan: tool lain tetap bisa mengubah data.
- **Selama geoprocessing berjalan**, perintah lain ditolak dengan pesan "sedang sibuk" supaya tidak tereksekusi belakangan.
- **Templat gaya** mencocokkan elemen lewat nama. Samakan nama elemen antar-layout supaya hasilnya tepat.
- **Undo hapus elemen** dan urutan mengembalikan seluruh isi layout ke keadaan sebelum perintah itu, jadi penataan manual sesudahnya ikut hilang.
- **Satuan.** Posisi memakai satuan halaman (biasanya mm) dari pojok kiri bawah; ukuran font dalam pt.

### Keamanan dan privasi

- Add-in hanya menerima koneksi dari komputer yang sama (`127.0.0.1`, port 4004 atau pilihan Anda), dengan token acak per pengguna di `%USERPROFILE%\.cli-anything\arcgis-bridge.token`. Permintaan dari halaman web ditolak.
- Add-in ini sendiri tidak mengirim data ke internet. Namun apa pun yang dibaca asisten (nama layer, isi atribut, teks layout) **diteruskan ke penyedia AI yang Anda pakai**. Periksa aturan instansi sebelum memakainya pada data terbatas.
- Asisten bertindak dengan hak akses Windows Anda. Baca dulu sebelum menyetujui perintahnya.

### Kalau tidak tersambung (teknis)

1. Pastikan ArcGIS Pro terbuka dengan sebuah proyek dan tab **AI Bridge** menampilkan **Connected**.
2. Pastikan add-in muncul di **Project > Add-In Manager**. Kebijakan kantor bisa memblokir add-in tanpa tanda tangan digital.
3. Baca log di `%USERPROFILE%\.cli-anything\arcgis-bridge.log`.

### Cara kerja
```
Asisten AI --MCP/stdio--> mcp_server.py --127.0.0.1--> add-in di dalam ArcGIS Pro --> proyek terbuka
```

Repositori ini juga memuat CLI tanpa jendela (`cli_anything_arcgis_pro/`) dari proyek asal, untuk memproses `.aprx` di disk.

### Lisensi dan asal

Apache-2.0, lihat [LICENSE](LICENSE). Ini turunan dari [Jasper0122/CLI-Anything-Arcgis-Pro](https://github.com/Jasper0122/CLI-Anything-Arcgis-Pro) **v0.1.0** (commit `26a7d3e`), versi yang dirilis dengan Apache-2.0. Versi asal yang lebih baru memakai lisensi berbeda (PolyForm Noncommercial) dan kodenya **tidak** dipakai di sini; jangan menyalin kode dari sana. Daftar perubahan: [CHANGES.md](CHANGES.md).

Proyek komunitas, tidak berafiliasi dengan ESRI. ArcGIS adalah merek dagang ESRI.
