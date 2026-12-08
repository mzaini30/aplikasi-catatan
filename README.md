# Pustaka Catatan

Aplikasi catatan lokal bergaya wiki (mirip TiddlyWiki) untuk Windows. Semua catatan disimpan sebagai berkas Markdown (`.md`) di folder `Catatan` yang otomatis dibuat di sebelah `START.exe`.

## Download

Cukup download **satu file saja** (`START.exe`) untuk langsung menjalankan aplikasinya — tidak perlu instalasi atau file tambahan lain:

[![Download START.exe](https://img.shields.io/badge/Download-START.exe-A53B1C?style=for-the-badge&logo=windows&logoColor=white)](https://github.com/mzaini30/aplikasi-catatan/raw/main/START.exe)

### Cara Menggunakan

1. Klik tombol **Download START.exe** di atas.
2. Simpan `START.exe` di folder mana saja sesuai keinginan.
3. Klik dua kali `START.exe` — aplikasi akan membuka browser lokal secara otomatis dan menampilkan ikon di system tray Windows.

## Fitur Utama

- **Aliran Catatan & Fokus Tunggal** — Buka beberapa kartu catatan sekaligus atau fokus pada satu catatan.
- **Tautan Wiki, Transklusi & Peta Hubungan** — `[[Nama Catatan]]` dengan saran otomatis & pembaruan tautan saat judul diganti, `{{Nama Catatan}}` untuk menyisipkan isi, rujukan balik (*backlinks*), dan grafik hubungan interaktif.
- **Gambar Lokal (`Ctrl+V` / Seret & Lepas)** — Tempel screenshot atau seret gambar langsung ke editor; otomatis tersimpan di `Catatan/assets/` dengan pratinjau lightbox.
- **Catatan Harian (`Alt+D`) & Template (`#template`)** — Buat jurnal harian sekali tekan dan pilih template bawaan atau kustom (`{{tanggal}}`, `{{waktu}}`).
- **Daftar Isi Otomatis & Statistik Kata** — TOC yang bisa dilipat untuk catatan panjang serta hitungan kata/karakter dan estimasi waktu baca.
- **Command Palette (`Ctrl+P`) & Pencarian Lanjutan (`Ctrl+K`)** — Lompat cepat antar catatan/perintah, filter `tag:nama` atau `#tag`, serta sorotan kata di dalam catatan.
- **Keamanan Data Lokal** — Cegah `START.exe` berjalan ganda (*single-instance*), tempat sampah `Catatan/.trash/` yang bisa dipulihkan, simpan draf otomatis (*draft recovery*), dan sinkronisasi otomatis bila file `.md` diubah dari luar.
- **Ramah Agen AI (`Catatan/AGENTS.md` & Tombol Salin Prompt AI)** — Berkas `AGENTS.md` otomatis dibuat di dalam folder `Catatan/`, plus tombol **Salin Prompt AI** di aplikasi untuk ditempel ke Terminal di folder proyek lain agar seluruh catatan proyek (seperti `PRD.md` dan catatan pengembangan) merujuk ke lokasi folder `Catatan/` aplikasi ini.
- **Cetak PDF & Backup `.zip`** — Tombol **Cetak** di setiap kartu dengan tata letak cetak rapi serta unduh seluruh catatan & gambar dalam satu berkas `.zip`.

## Landing Page & Source Code

- Halaman promosi aplikasi tersedia di [`index.html`](index.html) (siap dipublikasikan lewat GitHub Pages).
- Jika ingin mengedit atau membangun ulang `START.exe`, seluruh source code beserta skrip build (`build.bat`) tersedia di folder [`Source/`](Source/).
