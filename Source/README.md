# Source Code Pustaka Catatan

Folder ini berisi seluruh source code untuk membangun ulang `START.exe`.

## Struktur File

- `Program.cs` — Backend server HTTP lokal (`127.0.0.1`, port acak), pengelola berkas Markdown di folder `Catatan/`, sistem tray icon Windows, dan API `/api/notes`.
- `index.html` — Seluruh antarmuka web (HTML, CSS, dan JavaScript termasuk editor Markdown, wiki-link `[[...]]`, transklusi `{{...}}`, pencarian, dan peta hubungan) yang disematkan ke dalam `START.exe`.
- `build.bat` — Skrip untuk mengompilasi ulang `START.exe` tanpa perlu menginstal Visual Studio atau .NET SDK (menggunakan `csc.exe` bawaan Windows .NET Framework 4.x).

## Cara Edit & Build Ulang di Komputer Lain (Windows)

1. Edit `index.html` (untuk tampilan/fitur frontend) atau `Program.cs` (untuk server/penyimpanan backend).
2. Pastikan `START.exe` sedang tidak berjalan (matikan lewat ikon tray jika sedang aktif).
3. Jalankan `build.bat` (klik dua kali atau lewat Command Prompt).
4. File `START.exe` di folder utama akan otomatis diperbarui.
