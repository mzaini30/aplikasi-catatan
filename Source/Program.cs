using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PustakaCatatan
{
    public class NoteModel
    {
        public string id { get; set; }
        public string filename { get; set; }
        public string title { get; set; }
        public string body { get; set; }
        public List<string> tags { get; set; }
        public string created { get; set; }
        public string modified { get; set; }
        public bool pinned { get; set; }

        public NoteModel()
        {
            tags = new List<string>();
        }
    }

    public class TrashItemModel
    {
        public string filename { get; set; }
        public string title { get; set; }
        public string deletedAt { get; set; }
        public List<string> tags { get; set; }
        public string preview { get; set; }

        public TrashItemModel()
        {
            tags = new List<string>();
        }
    }

    internal static class SimpleZipWriter
    {
        private class EntryRecord
        {
            public string Name;
            public uint Crc32;
            public uint CompressedSize;
            public uint UncompressedSize;
            public uint Offset;
            public ushort Method;
            public ushort ModTime;
            public ushort ModDate;
        }

        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int j = 0; j < 8; j++)
                {
                    if ((c & 1) != 0)
                    {
                        c = 0xEDB88320u ^ (c >> 1);
                    }
                    else
                    {
                        c >>= 1;
                    }
                }
                table[i] = c;
            }
            return table;
        }

        private static uint ComputeCrc32(byte[] data)
        {
            uint crc = 0xFFFFFFFFu;
            for (int i = 0; i < data.Length; i++)
            {
                crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            }
            return crc ^ 0xFFFFFFFFu;
        }

        private static byte[] CompressDeflate(byte[] raw)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (DeflateStream ds = new DeflateStream(ms, CompressionMode.Compress, true))
                {
                    ds.Write(raw, 0, raw.Length);
                }
                return ms.ToArray();
            }
        }

        private static void ToDosDateTime(DateTime dt, out ushort dosTime, out ushort dosDate)
        {
            int year = dt.Year < 1980 ? 1980 : (dt.Year > 2107 ? 2107 : dt.Year);
            dosTime = (ushort)(((dt.Hour & 0x1F) << 11) | ((dt.Minute & 0x3F) << 5) | ((dt.Second / 2) & 0x1F));
            dosDate = (ushort)((((year - 1980) & 0x7F) << 9) | ((dt.Month & 0x0F) << 5) | (dt.Day & 0x1F));
        }

        public static byte[] CreateZip(Dictionary<string, byte[]> entries)
        {
            UTF8Encoding utf8 = new UTF8Encoding(false);
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                List<EntryRecord> records = new List<EntryRecord>();
                ushort modTime, modDate;
                ToDosDateTime(DateTime.Now, out modTime, out modDate);

                foreach (KeyValuePair<string, byte[]> kv in entries)
                {
                    string entryName = kv.Key.Replace('\\', '/').TrimStart('/');
                    byte[] nameBytes = utf8.GetBytes(entryName);
                    byte[] rawData = kv.Value ?? new byte[0];
                    uint crc = ComputeCrc32(rawData);

                    byte[] payload = rawData;
                    ushort method = 0; // Store
                    if (rawData.Length > 64)
                    {
                        byte[] deflated = CompressDeflate(rawData);
                        if (deflated.Length < rawData.Length)
                        {
                            payload = deflated;
                            method = 8; // Deflate
                        }
                    }

                    uint localOffset = (uint)ms.Position;

                    // Local file header
                    bw.Write((uint)0x04034B50);
                    bw.Write((ushort)20); // version needed
                    bw.Write((ushort)0x0800); // UTF-8 flag
                    bw.Write(method);
                    bw.Write(modTime);
                    bw.Write(modDate);
                    bw.Write(crc);
                    bw.Write((uint)payload.Length);
                    bw.Write((uint)rawData.Length);
                    bw.Write((ushort)nameBytes.Length);
                    bw.Write((ushort)0); // extra len
                    bw.Write(nameBytes);
                    bw.Write(payload);

                    EntryRecord rec = new EntryRecord();
                    rec.Name = entryName;
                    rec.Crc32 = crc;
                    rec.CompressedSize = (uint)payload.Length;
                    rec.UncompressedSize = (uint)rawData.Length;
                    rec.Offset = localOffset;
                    rec.Method = method;
                    rec.ModTime = modTime;
                    rec.ModDate = modDate;
                    records.Add(rec);
                }

                uint centralDirOffset = (uint)ms.Position;
                foreach (EntryRecord rec in records)
                {
                    byte[] nameBytes = utf8.GetBytes(rec.Name);
                    // Central directory file header
                    bw.Write((uint)0x02014B50);
                    bw.Write((ushort)20); // version made by
                    bw.Write((ushort)20); // version needed
                    bw.Write((ushort)0x0800); // UTF-8 flag
                    bw.Write(rec.Method);
                    bw.Write(rec.ModTime);
                    bw.Write(rec.ModDate);
                    bw.Write(rec.Crc32);
                    bw.Write(rec.CompressedSize);
                    bw.Write(rec.UncompressedSize);
                    bw.Write((ushort)nameBytes.Length);
                    bw.Write((ushort)0); // extra len
                    bw.Write((ushort)0); // comment len
                    bw.Write((ushort)0); // disk start
                    bw.Write((ushort)0); // internal attr
                    bw.Write((uint)0); // external attr
                    bw.Write(rec.Offset);
                    bw.Write(nameBytes);
                }

                uint centralDirSize = (uint)ms.Position - centralDirOffset;

                // End of central directory record
                bw.Write((uint)0x06054B50);
                bw.Write((ushort)0); // disk num
                bw.Write((ushort)0); // cd start disk
                bw.Write((ushort)records.Count);
                bw.Write((ushort)records.Count);
                bw.Write(centralDirSize);
                bw.Write(centralDirOffset);
                bw.Write((ushort)0); // comment len

                bw.Flush();
                return ms.ToArray();
            }
        }
    }

    internal static class Program
    {
        private class HttpRequest
        {
            public string Method;
            public string Path;
            public string Body;
        }

        private static readonly object StoreLock = new object();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly HashSet<string> ReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };
        private static readonly HashSet<string> AllowedImageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg"
        };
        private const string AgentsGuideFilename = "AGENTS.md";

        private static string NotesDir;
        private static string TrashDir;
        private static string AssetsDir;
        private static TcpListener Listener;
        private static int ServerPort;
        private static volatile bool Running = true;
        private static byte[] IndexHtmlBytes;
        private static NotifyIcon TrayIcon;
        private static Control UiInvoker;
        private static Mutex InstanceMutex;
        private static string InstancePortFile;

        [STAThread]
        public static void Main(string[] args)
        {
            bool openBrowser = true;
            string portFile = null;
            bool allowMulti = false;

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--no-browser", StringComparison.OrdinalIgnoreCase))
                {
                    openBrowser = false;
                }
                else if (string.Equals(args[i], "--allow-multi", StringComparison.OrdinalIgnoreCase))
                {
                    allowMulti = true;
                }
                else if (string.Equals(args[i], "--port-file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    portFile = args[++i];
                }
            }

            try
            {
                NotesDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Catatan");
                TrashDir = Path.Combine(NotesDir, ".trash");
                AssetsDir = Path.Combine(NotesDir, "assets");

                // Single-instance check (skip only when explicitly running isolated test/multi mode)
                if (!allowMulti && string.IsNullOrEmpty(portFile))
                {
                    string folderKey = ComputeShortHash(Path.GetFullPath(NotesDir).ToLowerInvariant());
                    string mutexName = "Local\\PustakaCatatan_" + folderKey;
                    InstancePortFile = Path.Combine(Path.GetTempPath(), "pustaka-catatan-" + folderKey + ".port");

                    bool createdNew;
                    InstanceMutex = new Mutex(true, mutexName, out createdNew);
                    if (!createdNew)
                    {
                        int existingPort = ReadLiveExistingPort(InstancePortFile);
                        if (existingPort > 0)
                        {
                            if (openBrowser)
                            {
                                OpenBrowserPort(existingPort);
                            }
                            return;
                        }
                        // Stale mutex owner or unreachable port: continue starting fresh
                        try { InstanceMutex.Close(); } catch { }
                        InstanceMutex = null;
                    }
                }

                IndexHtmlBytes = LoadEmbeddedResource("index.html");
                EnsureNotesFolderAndSeed();

                Listener = new TcpListener(IPAddress.Loopback, 0);
                Listener.Start();
                ServerPort = ((IPEndPoint)Listener.LocalEndpoint).Port;

                if (!string.IsNullOrEmpty(portFile))
                {
                    File.WriteAllText(portFile, ServerPort.ToString(), Utf8NoBom);
                }

                if (!string.IsNullOrEmpty(InstancePortFile))
                {
                    try
                    {
                        File.WriteAllText(InstancePortFile, ServerPort.ToString(), Utf8NoBom);
                    }
                    catch
                    {
                    }
                }

                Thread serverThread = new Thread(AcceptLoop);
                serverThread.IsBackground = true;
                serverThread.Start();

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                UiInvoker = new Control();
                IntPtr handle = UiInvoker.Handle;

                SetupTrayIcon();

                if (openBrowser)
                {
                    OpenBrowser();
                }

                Application.Run();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Gagal menjalankan Pustaka Catatan:\n\n" + ex.Message,
                    "Pustaka Catatan",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
            finally
            {
                Cleanup();
            }
        }

        private static string ComputeShortHash(string input)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Utf8NoBom.GetBytes(input ?? ""));
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 8 && i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        private static int ReadLiveExistingPort(string portFilePath)
        {
            try
            {
                if (string.IsNullOrEmpty(portFilePath) || !File.Exists(portFilePath))
                {
                    return 0;
                }
                string text = File.ReadAllText(portFilePath, Encoding.UTF8).Trim();
                int port;
                if (!int.TryParse(text, out port) || port <= 0 || port > 65535)
                {
                    return 0;
                }
                using (TcpClient probe = new TcpClient())
                {
                    IAsyncResult ar = probe.BeginConnect(IPAddress.Loopback, port, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(800, false);
                    if (ok && probe.Connected)
                    {
                        probe.EndConnect(ar);
                        return port;
                    }
                }
            }
            catch
            {
            }
            return 0;
        }

        private static byte[] LoadEmbeddedResource(string resourceName)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null)
                {
                    throw new InvalidOperationException("Resource tidak ditemukan: " + resourceName);
                }

                using (MemoryStream ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        private static void SetupTrayIcon()
        {
            TrayIcon = new NotifyIcon();
            TrayIcon.Icon = CreateAppIcon();
            TrayIcon.Text = "Pustaka Catatan (Port " + ServerPort + ")";
            TrayIcon.Visible = true;

            ContextMenu menu = new ContextMenu();

            MenuItem openItem = new MenuItem(
                "Buka di Browser (127.0.0.1:" + ServerPort + ")",
                (s, e) => OpenBrowser()
            );
            openItem.DefaultItem = true;

            MenuItem folderItem = new MenuItem(
                "Buka Folder Catatan",
                (s, e) => OpenNotesFolder()
            );

            MenuItem sepItem = new MenuItem("-");

            MenuItem exitItem = new MenuItem(
                "Keluar / Matikan Server",
                (s, e) => TriggerShutdown()
            );

            menu.MenuItems.Add(openItem);
            menu.MenuItems.Add(folderItem);
            menu.MenuItems.Add(sepItem);
            menu.MenuItems.Add(exitItem);

            TrayIcon.ContextMenu = menu;
            TrayIcon.DoubleClick += (s, e) => OpenBrowser();
        }

        private static Icon CreateAppIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(Color.FromArgb(165, 59, 28)))
                using (GraphicsPath path = RoundedRect(new Rectangle(2, 2, 28, 28), 6))
                {
                    g.FillPath(bg, path);
                }

                using (Pen linePen = new Pen(Color.FromArgb(255, 253, 248), 2.4f))
                using (SolidBrush dotBrush = new SolidBrush(Color.FromArgb(255, 253, 248)))
                {
                    g.DrawLine(linePen, 10, 21, 21, 11);
                    g.FillEllipse(dotBrush, 6, 17, 8, 8);
                    g.FillEllipse(dotBrush, 18, 7, 8, 8);
                }

                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void OpenBrowser()
        {
            OpenBrowserPort(ServerPort);
        }

        private static void OpenBrowserPort(int port)
        {
            try
            {
                string url = "http://127.0.0.1:" + port + "/";
                ProcessStartInfo psi = new ProcessStartInfo(url);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch
            {
            }
        }

        private static void OpenNotesFolder()
        {
            try
            {
                Directory.CreateDirectory(NotesDir);
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + NotesDir + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch
            {
            }
        }

        private static void TriggerShutdown()
        {
            Running = false;

            try
            {
                if (Listener != null)
                {
                    Listener.Stop();
                }
            }
            catch
            {
            }

            if (UiInvoker != null && UiInvoker.IsHandleCreated)
            {
                try
                {
                    UiInvoker.BeginInvoke((MethodInvoker)(() =>
                    {
                        Cleanup();
                        Application.Exit();
                        Environment.Exit(0);
                    }));
                    return;
                }
                catch
                {
                }
            }

            Cleanup();
            Environment.Exit(0);
        }

        private static void Cleanup()
        {
            Running = false;

            try
            {
                if (Listener != null)
                {
                    Listener.Stop();
                }
            }
            catch
            {
            }

            try
            {
                if (TrayIcon != null)
                {
                    TrayIcon.Visible = false;
                    TrayIcon.Dispose();
                    TrayIcon = null;
                }
            }
            catch
            {
            }

            try
            {
                if (!string.IsNullOrEmpty(InstancePortFile) && File.Exists(InstancePortFile))
                {
                    File.Delete(InstancePortFile);
                }
            }
            catch
            {
            }

            try
            {
                if (InstanceMutex != null)
                {
                    InstanceMutex.ReleaseMutex();
                    InstanceMutex.Close();
                    InstanceMutex = null;
                }
            }
            catch
            {
            }
        }

        private static bool IsIgnoredMarkdownFile(string filePath)
        {
            return string.Equals(Path.GetFileName(filePath), AgentsGuideFilename, StringComparison.OrdinalIgnoreCase);
        }

        private static void EnsureAgentsGuideUnlocked()
        {
            Directory.CreateDirectory(NotesDir);
            string agentsPath = Path.Combine(NotesDir, AgentsGuideFilename);
            if (File.Exists(agentsPath))
            {
                return;
            }

            string guide =
                "# Panduan Agen AI untuk Folder Catatan (Pustaka Catatan)\n\n" +
                "Folder ini adalah ruang penyimpanan utama aplikasi **Pustaka Catatan** (`START.exe`), sebuah aplikasi catatan lokal bergaya wiki (mirip TiddlyWiki). Ikuti aturan di bawah ini saat membaca, membuat, mengubah, atau merapikan catatan milik pengguna.\n\n" +
                "## 1. Struktur Folder\n\n" +
                "- `Catatan/*.md` : Berkas catatan aktif milik pengguna (UTF-8 tanpa BOM, akhiran baris LF `\\n`).\n" +
                "- `Catatan/AGENTS.md` : Berkas panduan ini. **Diabaikan** oleh aplikasi dan tidak muncul sebagai kartu catatan.\n" +
                "- `Catatan/assets/` : Berkas gambar lokal (`.png`, `.jpg`, `.jpeg`, `.gif`, `.webp`, `.bmp`, `.svg`) yang dirujuk dari catatan.\n" +
                "- `Catatan/.trash/` : Tempat sampah untuk catatan yang dihapus. **Jangan** perlakukan berkas di `.trash/` sebagai catatan aktif kecuali pengguna meminta memulihkannya.\n\n" +
                "## 2. Format YAML Frontmatter (Wajib Dijaga)\n\n" +
                "Setiap berkas catatan menggunakan frontmatter berikut di bagian paling atas:\n\n" +
                "```markdown\n" +
                "---\n" +
                "id: slug-unik-huruf-kecil\n" +
                "title: Judul Catatan\n" +
                "tags: tag1, tag2\n" +
                "created: 2026-12-09T06:30:00+08:00\n" +
                "modified: 2026-12-09T06:30:00+08:00\n" +
                "pinned: false\n" +
                "---\n\n" +
                "Isi catatan dalam format Markdown...\n" +
                "```\n\n" +
                "Aturan field:\n" +
                "- `id`: unik di seluruh folder (huruf kecil, angka, tanda `-`, maks 48 karakter). **Jangan mengubah `id`** catatan yang sudah ada.\n" +
                "- `title`: judul yang tampil di aplikasi dan menjadi target `[[wiki-link]]`.\n" +
                "- `tags`: daftar tag dipisah koma (tanpa awalan `#`), misalnya `tags: proyek, ide`. Kosongkan (`tags: `) jika belum ada tag.\n" +
                "- `created` & `modified`: format ISO-8601 dengan zona waktu lokal (`yyyy-MM-ddTHH:mm:sszzz`). Perbarui `modified` setiap kali mengubah isi catatan.\n" +
                "- `pinned`: `true` atau `false`.\n\n" +
                "## 3. Penamaan Berkas\n\n" +
                "- Nama berkas `.md` sebaiknya mengikuti `title` (misalnya `Rencana Proyek.md`), hindari karakter terlarang Windows (`\\ / : * ? \" < > |`) dan nama terlarang (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`COM9`, `LPT1`–`LPT9`).\n" +
                "- Jangan membuat catatan bernama `AGENTS.md`.\n" +
                "- Simpan semua catatan dalam encoding **UTF-8 tanpa BOM**.\n\n" +
                "## 4. Sintaks Khusus Pustaka Catatan\n\n" +
                "- **Wiki-link**: `[[Judul Catatan]]` atau dengan label tampilan `[[Judul Catatan|teks tautan]]`. Pencocokan judul bersifat tidak peka huruf besar/kecil (*case-insensitive*).\n" +
                "- **Transklusi (Sisipan Isi)**: tulis `{{Judul Catatan}}` pada satu baris tersendiri untuk menampilkan isi catatan lain di dalam catatan ini.\n" +
                "- **Mengganti Judul**: jika kamu mengubah `title` sebuah catatan, perbarui juga semua rujukan `[[Judul Lama]]`, `[[Judul Lama|...]]`, dan `{{Judul Lama}}` di berkas `.md` lain (kecuali di dalam blok kode ```` ``` ````).\n" +
                "- **Gambar Lokal**: simpan berkas gambar di `Catatan/assets/` lalu rujuk dengan `![deskripsi](/assets/nama-file.png)` (atau `![deskripsi](assets/nama-file.png)`).\n" +
                "- **Daftar Tugas (Checklist)**: gunakan `- [ ] tugas` dan `- [x] selesai` agar bisa dicentang langsung di aplikasi.\n" +
                "- **Daftar Isi Otomatis (TOC)**: gunakan heading `#`, `##`, atau `###` secara terstruktur; catatan dengan 2+ heading otomatis menampilkan Daftar Isi.\n" +
                "- **Highlight & Coret**: `==sorotan==` dan `~~coret~~` didukung.\n\n" +
                "## 5. Konvensi Fitur Khusus\n\n" +
                "- **Catatan Harian**: berjudul `YYYY-MM-DD` (contoh `2026-12-09`) dengan tag `harian`.\n" +
                "- **Template**: catatan yang diberi tag `template` otomatis muncul di menu Template aplikasi dan mendukung placeholder `{{tanggal}}` serta `{{waktu}}`. Jika ada catatan bertag `template` berjudul `Harian`, aplikasi memakainya sebagai template default Catatan Harian.\n\n" +
                "## 6. Keamanan & Sinkronisasi\n\n" +
                "- **Hapus Aman**: bila pengguna meminta menghapus catatan, pindahkan berkas `.md` ke `Catatan/.trash/` alih-alih menghapus permanen, kecuali pengguna secara eksplisit meminta hapus permanen.\n" +
                "- **Sinkronisasi Otomatis**: `START.exe` mendeteksi perubahan berkas `.md` di folder ini secara otomatis dalam beberapa detik, sehingga editanmu akan langsung muncul di browser pengguna.\n";

            File.WriteAllText(agentsPath, guide, Utf8NoBom);
        }

        private static void EnsureNotesFolderAndSeed()
        {
            lock (StoreLock)
            {
                bool existed = Directory.Exists(NotesDir);
                Directory.CreateDirectory(NotesDir);
                EnsureAgentsGuideUnlocked();
                if (existed)
                {
                    return;
                }

                string now = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz");

                NoteModel welcome = new NoteModel();
                welcome.id = "selamat-datang";
                welcome.title = "Selamat Datang";
                welcome.tags = new List<string> { "panduan", "mulai" };
                welcome.created = now;
                welcome.modified = now;
                welcome.pinned = true;
                welcome.body =
                    "Ini adalah ruang catatan pribadimu yang berjalan lokal dari **START.exe**. Semua catatan disimpan sebagai berkas Markdown (`.md`) di dalam folder **Catatan**.\n\n" +
                    "## Mulai Cepat\n\n" +
                    "- Baca [[Cara Menghubungkan Catatan]] untuk mengenal tautan, backlink, dan sisipan.\n" +
                    "- Lihat contoh daftar tugas di [[Daftar Ide]].\n" +
                    "- Klik tautan bergaris putus seperti [[Catatan Pertamamu]] untuk langsung membuatnya.\n" +
                    "- Klik **Peta Hubungan** di bagian atas untuk melihat grafik antar catatan.\n" +
                    "- Tempel gambar (`Ctrl+V`) atau seret berkas gambar langsung ke editor untuk menyimpannya di `Catatan/assets/`.\n\n" +
                    "> Tip: Tekan `Ctrl+P` untuk Command Palette, `Ctrl+K` untuk mencari, `Alt+D` untuk Catatan Harian, atau `Alt+N` untuk catatan baru.";
                SaveNoteUnlocked(welcome, null);

                NoteModel guide = new NoteModel();
                guide.id = "cara-menghubungkan-catatan";
                guide.title = "Cara Menghubungkan Catatan";
                guide.tags = new List<string> { "panduan", "sintaks" };
                guide.created = now;
                guide.modified = now;
                guide.pinned = false;
                guide.body =
                    "Kekuatan utama catatan bergaya wiki adalah hubungan antar gagasan. Berikut cara menautkan catatan:\n\n" +
                    "1. **Tautan biasa**: ketik `[[Nama Catatan]]`, misalnya [[Selamat Datang]]. Saat mengetik `[[` di editor, daftar saran otomatis muncul.\n" +
                    "2. **Tautan dengan label**: ketik `[[Daftar Ide|lihat ide saya]]` untuk menampilkan teks berbeda.\n" +
                    "3. **Sisipan isi (Transklusi)**: tulis `{{Nama Catatan}}` pada satu baris tersendiri untuk menampilkan isi catatan lain di dalam catatan ini.\n" +
                    "4. **Rujukan Balik (Backlinks)**: lihat bagian **Dirujuk oleh** di bawah setiap kartu untuk mengetahui catatan mana saja yang mengarah ke sini.\n\n" +
                    "## Contoh Sisipan\n\n" +
                    "{{Daftar Ide}}";
                SaveNoteUnlocked(guide, null);

                NoteModel ideas = new NoteModel();
                ideas.id = "daftar-ide";
                ideas.title = "Daftar Ide";
                ideas.tags = new List<string> { "ide", "tugas" };
                ideas.created = now;
                ideas.modified = now;
                ideas.pinned = false;
                ideas.body =
                    "Daftar tugas di bawah ini bisa dicentang langsung tanpa masuk ke mode edit:\n\n" +
                    "- [x] Jalankan START.exe di port lokal acak\n" +
                    "- [ ] Buat catatan baru tentang [[Rencana Proyek]]\n" +
                    "- [ ] Coba ubah judul catatan dan lihat tautan diperbarui otomatis\n" +
                    "- [ ] Cek tampilan **Peta Hubungan** dan mode Gelap/Terang\n\n" +
                    "Kembali ke [[Selamat Datang]].";
                SaveNoteUnlocked(ideas, null);
            }
        }

        private static string ComputeFolderSignatureUnlocked(out int noteCount, out int trashCount)
        {
            Directory.CreateDirectory(NotesDir);
            string[] files = Directory.GetFiles(NotesDir, "*.md", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            noteCount = 0;

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < files.Length; i++)
            {
                if (IsIgnoredMarkdownFile(files[i]))
                {
                    continue;
                }
                noteCount++;
                try
                {
                    FileInfo fi = new FileInfo(files[i]);
                    sb.Append(fi.Name).Append('|').Append(fi.Length).Append('|').Append(fi.LastWriteTimeUtc.Ticks).Append('\n');
                }
                catch
                {
                }
            }

            trashCount = 0;
            if (Directory.Exists(TrashDir))
            {
                string[] trashFiles = Directory.GetFiles(TrashDir, "*.md", SearchOption.TopDirectoryOnly);
                Array.Sort(trashFiles, StringComparer.OrdinalIgnoreCase);
                trashCount = trashFiles.Length;
                sb.Append("--TRASH--\n");
                for (int i = 0; i < trashFiles.Length; i++)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(trashFiles[i]);
                        sb.Append(fi.Name).Append('|').Append(fi.LastWriteTimeUtc.Ticks).Append('\n');
                    }
                    catch
                    {
                    }
                }
            }

            return ComputeShortHash(sb.ToString());
        }

        private static List<NoteModel> LoadAllNotesUnlocked()
        {
            Directory.CreateDirectory(NotesDir);
            List<NoteModel> notes = new List<NoteModel>();
            string[] files = Directory.GetFiles(NotesDir, "*.md", SearchOption.TopDirectoryOnly);
            HashSet<string> usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
                if (IsIgnoredMarkdownFile(file))
                {
                    continue;
                }
                try
                {
                    NoteModel note = ParseMarkdownFile(file);
                    if (string.IsNullOrEmpty(note.id) || usedIds.Contains(note.id))
                    {
                        note.id = GenerateUniqueId(note.title, usedIds);
                    }
                    usedIds.Add(note.id);
                    notes.Add(note);
                }
                catch
                {
                }
            }

            notes.Sort((a, b) =>
            {
                if (a.pinned != b.pinned)
                {
                    return a.pinned ? -1 : 1;
                }
                return string.Compare(b.modified ?? "", a.modified ?? "", StringComparison.Ordinal);
            });

            return notes;
        }

        private static List<TrashItemModel> LoadTrashItemsUnlocked()
        {
            List<TrashItemModel> items = new List<TrashItemModel>();
            if (!Directory.Exists(TrashDir))
            {
                return items;
            }

            string[] files = Directory.GetFiles(TrashDir, "*.md", SearchOption.TopDirectoryOnly);
            foreach (string file in files)
            {
                try
                {
                    NoteModel parsed = ParseMarkdownFile(file);
                    FileInfo fi = new FileInfo(file);
                    string body = (parsed.body ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                    if (body.Length > 140)
                    {
                        body = body.Substring(0, 140).Trim() + "...";
                    }

                    TrashItemModel item = new TrashItemModel();
                    item.filename = fi.Name;
                    item.title = parsed.title;
                    item.deletedAt = fi.LastWriteTime.ToString("yyyy-MM-ddTHH:mm:sszzz");
                    item.tags = parsed.tags ?? new List<string>();
                    item.preview = body;
                    items.Add(item);
                }
                catch
                {
                }
            }

            items.Sort((a, b) => string.Compare(b.deletedAt ?? "", a.deletedAt ?? "", StringComparison.Ordinal));
            return items;
        }

        private static NoteModel ParseMarkdownFile(string path)
        {
            string raw = File.ReadAllText(path, Encoding.UTF8);
            string filename = Path.GetFileName(path);
            string baseName = Path.GetFileNameWithoutExtension(path);
            FileInfo fi = new FileInfo(path);

            NoteModel note = new NoteModel();
            note.filename = filename;
            note.title = baseName;
            note.id = Slugify(baseName);
            note.created = fi.CreationTime.ToString("yyyy-MM-ddTHH:mm:sszzz");
            note.modified = fi.LastWriteTime.ToString("yyyy-MM-ddTHH:mm:sszzz");
            note.pinned = false;
            note.body = raw;

            string normalized = raw.Replace("\r\n", "\n");
            if (normalized.StartsWith("---\n"))
            {
                int endIdx = normalized.IndexOf("\n---\n", 4, StringComparison.Ordinal);
                int bodyStart = -1;

                if (endIdx != -1)
                {
                    bodyStart = endIdx + 5;
                }
                else if (normalized.EndsWith("\n---"))
                {
                    endIdx = normalized.Length - 4;
                    bodyStart = normalized.Length;
                }

                if (endIdx != -1)
                {
                    string header = normalized.Substring(4, endIdx - 4);
                    string[] lines = header.Split('\n');

                    foreach (string line in lines)
                    {
                        int colonIdx = line.IndexOf(':');
                        if (colonIdx <= 0)
                        {
                            continue;
                        }

                        string key = line.Substring(0, colonIdx).Trim().ToLowerInvariant();
                        string val = line.Substring(colonIdx + 1).Trim();

                        if (key == "id")
                        {
                            if (!string.IsNullOrEmpty(val))
                            {
                                note.id = val;
                            }
                        }
                        else if (key == "title")
                        {
                            if (!string.IsNullOrEmpty(val))
                            {
                                note.title = UnquoteYaml(val);
                            }
                        }
                        else if (key == "created")
                        {
                            if (!string.IsNullOrEmpty(val))
                            {
                                note.created = val;
                            }
                        }
                        else if (key == "modified")
                        {
                            if (!string.IsNullOrEmpty(val))
                            {
                                note.modified = val;
                            }
                        }
                        else if (key == "pinned")
                        {
                            note.pinned = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                        }
                        else if (key == "tags")
                        {
                            note.tags = ParseTags(val);
                        }
                    }

                    string body = bodyStart >= normalized.Length ? "" : normalized.Substring(bodyStart);
                    if (body.StartsWith("\n"))
                    {
                        body = body.Substring(1);
                    }
                    note.body = body;
                }
            }

            if (string.IsNullOrEmpty(note.id))
            {
                note.id = Slugify(baseName);
            }
            if (string.IsNullOrEmpty(note.title))
            {
                note.title = baseName;
            }

            return note;
        }

        private static string UnquoteYaml(string val)
        {
            if (val.Length >= 2 &&
                ((val.StartsWith("\"") && val.EndsWith("\"")) ||
                 (val.StartsWith("'") && val.EndsWith("'"))))
            {
                return val.Substring(1, val.Length - 2).Replace("\\\"", "\"");
            }
            return val;
        }

        private static List<string> ParseTags(string raw)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(raw))
            {
                return result;
            }

            string trimmed = raw.Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
            {
                trimmed = trimmed.Substring(1, trimmed.Length - 2);
            }

            string[] parts = trimmed.Split(',');
            foreach (string part in parts)
            {
                string tag = part.Trim().Trim('"', '\'').TrimStart('#').Trim();
                if (!string.IsNullOrEmpty(tag) && !result.Contains(tag))
                {
                    result.Add(tag);
                }
            }

            return result;
        }

        private static string FormatMarkdownFile(NoteModel note)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("---\n");
            sb.Append("id: ").Append(SanitizeHeaderValue(note.id)).Append("\n");
            sb.Append("title: ").Append(SanitizeHeaderValue(note.title)).Append("\n");
            sb.Append("tags: ").Append(note.tags == null ? "" : string.Join(", ", note.tags.ToArray())).Append("\n");
            sb.Append("created: ").Append(note.created ?? DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz")).Append("\n");
            sb.Append("modified: ").Append(note.modified ?? DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz")).Append("\n");
            sb.Append("pinned: ").Append(note.pinned ? "true" : "false").Append("\n");
            sb.Append("---\n\n");
            sb.Append((note.body ?? "").Replace("\r\n", "\n"));
            return sb.ToString();
        }

        private static string SanitizeHeaderValue(string s)
        {
            return (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        private static string Slugify(string text)
        {
            string s = (text ?? "catatan").ToLowerInvariant();
            s = Regex.Replace(s, "[^a-z0-9]+", "-").Trim('-');
            if (string.IsNullOrEmpty(s))
            {
                s = "catatan";
            }
            if (s.Length > 48)
            {
                s = s.Substring(0, 48).Trim('-');
            }
            return s;
        }

        private static string GenerateUniqueId(string title, HashSet<string> existing)
        {
            string baseId = Slugify(title);
            string candidate = baseId;
            int counter = 2;

            while (existing.Contains(candidate))
            {
                candidate = baseId + "-" + counter;
                counter++;
            }

            return candidate;
        }

        private static string SanitizeFilename(string title)
        {
            string trimmed = (title ?? "Catatan").Trim();
            char[] invalidChars = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder();

            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (Array.IndexOf(invalidChars, c) >= 0 || c == '\r' || c == '\n')
                {
                    sb.Append(' ');
                }
                else
                {
                    sb.Append(c);
                }
            }

            string clean = Regex.Replace(sb.ToString(), "\\s+", " ").Trim().TrimEnd('.');
            if (string.IsNullOrEmpty(clean))
            {
                clean = "Catatan";
            }
            if (clean.Length > 80)
            {
                clean = clean.Substring(0, 80).Trim().TrimEnd('.');
            }
            if (ReservedNames.Contains(clean))
            {
                clean = clean + "_catatan";
            }

            return clean;
        }

        private static bool IsSafeFileSegment(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            if (name.Contains("..") || name.Contains("/") || name.Contains("\\") || name.Contains(":"))
            {
                return false;
            }
            return true;
        }

        private static string ChooseAvailableFilename(string title, string currentFilename)
        {
            string baseName = SanitizeFilename(title);
            string candidate = baseName + ".md";
            int counter = 2;

            while (true)
            {
                if (!string.Equals(candidate, AgentsGuideFilename, StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(currentFilename) &&
                        string.Equals(candidate, currentFilename, StringComparison.OrdinalIgnoreCase))
                    {
                        return candidate;
                    }

                    string fullPath = Path.Combine(NotesDir, candidate);
                    if (!File.Exists(fullPath))
                    {
                        return candidate;
                    }
                }

                candidate = baseName + " (" + counter + ").md";
                counter++;
            }
        }

        private static void SaveNoteUnlocked(NoteModel note, string oldFilename)
        {
            Directory.CreateDirectory(NotesDir);
            string filename = ChooseAvailableFilename(note.title, oldFilename);
            string fullPath = Path.Combine(NotesDir, filename);
            string content = FormatMarkdownFile(note);
            File.WriteAllText(fullPath, content, Utf8NoBom);

            if (!string.IsNullOrEmpty(oldFilename) &&
                !string.Equals(oldFilename, filename, StringComparison.OrdinalIgnoreCase))
            {
                string oldPath = Path.Combine(NotesDir, oldFilename);
                if (File.Exists(oldPath))
                {
                    try
                    {
                        File.Delete(oldPath);
                    }
                    catch
                    {
                    }
                }
            }

            note.filename = filename;
        }

        private static void MoveToTrashUnlocked(string fullNotePath, string originalFilename)
        {
            if (!File.Exists(fullNotePath))
            {
                return;
            }
            Directory.CreateDirectory(TrashDir);
            string baseName = Path.GetFileNameWithoutExtension(originalFilename);
            string candidate = baseName + ".md";
            string destPath = Path.Combine(TrashDir, candidate);
            if (File.Exists(destPath))
            {
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                candidate = baseName + "_" + stamp + ".md";
                destPath = Path.Combine(TrashDir, candidate);
                int idx = 2;
                while (File.Exists(destPath))
                {
                    candidate = baseName + "_" + stamp + "_" + idx + ".md";
                    destPath = Path.Combine(TrashDir, candidate);
                    idx++;
                }
            }

            File.Move(fullNotePath, destPath);
            try
            {
                File.SetLastWriteTime(destPath, DateTime.Now);
            }
            catch
            {
            }
        }

        private static int RenameWikiLinksAcrossNotesUnlocked(string oldTitle, string newTitle, string excludeId)
        {
            if (string.IsNullOrEmpty(oldTitle) ||
                string.IsNullOrEmpty(newTitle) ||
                string.Equals(oldTitle, newTitle, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            int updatedCount = 0;
            List<NoteModel> notes = LoadAllNotesUnlocked();
            string escapedOld = Regex.Escape(oldTitle);
            Regex linkRegex = new Regex("\\[\\[\\s*" + escapedOld + "\\s*(\\|[^\\[\\]\\n]+)?\\]\\]", RegexOptions.IgnoreCase);
            Regex transcludeRegex = new Regex("\\{\\{\\s*" + escapedOld + "\\s*\\}\\}", RegexOptions.IgnoreCase);

            foreach (NoteModel note in notes)
            {
                if (note.id == excludeId)
                {
                    continue;
                }

                string body = note.body ?? "";
                bool changed = false;
                string[] parts = Regex.Split(body, "(```[\\s\\S]*?```)");

                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i].StartsWith("```"))
                    {
                        continue;
                    }

                    string replaced = linkRegex.Replace(parts[i], m =>
                    {
                        changed = true;
                        string alias = m.Groups[1].Success ? m.Groups[1].Value : "";
                        return "[[" + newTitle + alias + "]]";
                    });

                    string replaced2 = transcludeRegex.Replace(replaced, m =>
                    {
                        changed = true;
                        return "{{" + newTitle + "}}";
                    });

                    parts[i] = replaced2;
                }

                if (changed)
                {
                    note.body = string.Join("", parts);
                    note.modified = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz");
                    SaveNoteUnlocked(note, note.filename);
                    updatedCount++;
                }
            }

            return updatedCount;
        }

        private static string GetMimeTypeForExtension(string ext)
        {
            switch ((ext ?? "").ToLowerInvariant())
            {
                case ".png": return "image/png";
                case ".jpg":
                case ".jpeg": return "image/jpeg";
                case ".gif": return "image/gif";
                case ".webp": return "image/webp";
                case ".bmp": return "image/bmp";
                case ".svg": return "image/svg+xml";
                default: return "application/octet-stream";
            }
        }

        private static string ExtensionFromDataUriMime(string mime)
        {
            switch ((mime ?? "").ToLowerInvariant())
            {
                case "image/png": return ".png";
                case "image/jpeg":
                case "image/jpg": return ".jpg";
                case "image/gif": return ".gif";
                case "image/webp": return ".webp";
                case "image/bmp": return ".bmp";
                case "image/svg+xml": return ".svg";
                default: return ".png";
            }
        }

        private static byte[] BuildBackupZipUnlocked()
        {
            Directory.CreateDirectory(NotesDir);
            Dictionary<string, byte[]> entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            string[] mdFiles = Directory.GetFiles(NotesDir, "*.md", SearchOption.TopDirectoryOnly);
            foreach (string f in mdFiles)
            {
                try
                {
                    entries["Catatan/" + Path.GetFileName(f)] = File.ReadAllBytes(f);
                }
                catch
                {
                }
            }

            if (Directory.Exists(AssetsDir))
            {
                string[] assetFiles = Directory.GetFiles(AssetsDir, "*.*", SearchOption.TopDirectoryOnly);
                foreach (string f in assetFiles)
                {
                    try
                    {
                        entries["Catatan/assets/" + Path.GetFileName(f)] = File.ReadAllBytes(f);
                    }
                    catch
                    {
                    }
                }
            }

            return SimpleZipWriter.CreateZip(entries);
        }

        private static void AcceptLoop()
        {
            while (Running)
            {
                try
                {
                    TcpClient client = Listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
                catch (SocketException)
                {
                    if (!Running)
                    {
                        break;
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                }
            }
        }

        private static void HandleClient(object state)
        {
            TcpClient client = (TcpClient)state;
            try
            {
                client.ReceiveTimeout = 15000;
                client.SendTimeout = 15000;

                using (client)
                using (NetworkStream stream = client.GetStream())
                {
                    HttpRequest req = ReadHttpRequest(stream);
                    if (req == null)
                    {
                        return;
                    }

                    RouteRequest(req, stream);
                }
            }
            catch
            {
            }
        }

        private static HttpRequest ReadHttpRequest(NetworkStream stream)
        {
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[4096];
            int headerEnd = -1;

            while (headerEnd == -1)
            {
                int read = stream.Read(buf, 0, buf.Length);
                if (read <= 0)
                {
                    return null;
                }

                ms.Write(buf, 0, read);
                if (ms.Length > 65536)
                {
                    return null;
                }

                byte[] rawBuf = ms.GetBuffer();
                int len = (int)ms.Length;
                for (int i = 0; i <= len - 4; i++)
                {
                    if (rawBuf[i] == 13 && rawBuf[i + 1] == 10 && rawBuf[i + 2] == 13 && rawBuf[i + 3] == 10)
                    {
                        headerEnd = i;
                        break;
                    }
                }
            }

            byte[] allBytes = ms.ToArray();
            string headerText = Encoding.ASCII.GetString(allBytes, 0, headerEnd);
            string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0)
            {
                return null;
            }

            string[] requestLine = lines[0].Split(' ');
            if (requestLine.Length < 2)
            {
                return null;
            }

            string method = requestLine[0].ToUpperInvariant();
            string rawPath = requestLine[1];
            int queryIdx = rawPath.IndexOf('?');
            string path = queryIdx < 0 ? rawPath : rawPath.Substring(0, queryIdx);

            int contentLength = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0)
                {
                    string hName = lines[i].Substring(0, colon).Trim();
                    string hVal = lines[i].Substring(colon + 1).Trim();
                    int parsed;
                    if (string.Equals(hName, "Content-Length", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(hVal, out parsed) &&
                        parsed >= 0)
                    {
                        contentLength = parsed;
                    }
                }
            }

            if (contentLength > 16777216)
            {
                return null;
            }

            int bodyOffset = headerEnd + 4;
            int alreadyRead = allBytes.Length - bodyOffset;
            byte[] bodyBytes = new byte[contentLength];

            if (contentLength > 0)
            {
                int toCopy = Math.Min(alreadyRead, contentLength);
                if (toCopy > 0)
                {
                    Buffer.BlockCopy(allBytes, bodyOffset, bodyBytes, 0, toCopy);
                }

                int totalRead = toCopy;
                while (totalRead < contentLength)
                {
                    int n = stream.Read(bodyBytes, totalRead, contentLength - totalRead);
                    if (n <= 0)
                    {
                        break;
                    }
                    totalRead += n;
                }
            }

            HttpRequest req = new HttpRequest();
            req.Method = method;
            req.Path = path;
            req.Body = contentLength <= 0 ? "" : Encoding.UTF8.GetString(bodyBytes);
            return req;
        }

        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 20971520;
            return serializer;
        }

        private static void RouteRequest(HttpRequest req, NetworkStream stream)
        {
            if (req.Method == "GET" && (req.Path == "/" || req.Path == "/index.html"))
            {
                WriteResponse(stream, 200, "OK", "text/html; charset=utf-8", IndexHtmlBytes, null);
                return;
            }

            if (req.Method == "GET" && req.Path == "/favicon.ico")
            {
                WriteResponse(stream, 204, "No Content", "image/x-icon", new byte[0], null);
                return;
            }

            // Serve local uploaded images from Catatan/assets/
            if (req.Method == "GET" && req.Path.StartsWith("/assets/"))
            {
                string fileName = Uri.UnescapeDataString(req.Path.Substring("/assets/".Length)).Trim();
                if (!IsSafeFileSegment(fileName))
                {
                    WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Nama berkas tidak valid." } });
                    return;
                }

                string fullPath = Path.Combine(AssetsDir, fileName);
                if (!File.Exists(fullPath))
                {
                    WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Gambar tidak ditemukan." } });
                    return;
                }

                string ext = Path.GetExtension(fullPath);
                string mime = GetMimeTypeForExtension(ext);
                string extra = string.Equals(ext, ".svg", StringComparison.OrdinalIgnoreCase)
                    ? "Content-Security-Policy: sandbox\r\n"
                    : null;
                byte[] imgBytes = File.ReadAllBytes(fullPath);
                WriteResponse(stream, 200, "OK", mime, imgBytes, extra);
                return;
            }

            // Upload image asset (base64 JSON)
            if (req.Method == "POST" && req.Path == "/api/assets")
            {
                Dictionary<string, object> data = ParseJsonObject(req.Body);
                string rawData = GetString(data, "data", "");
                string origName = GetString(data, "filename", "gambar.png");

                if (string.IsNullOrEmpty(rawData))
                {
                    WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Data gambar kosong." } });
                    return;
                }

                string detectedExt = Path.GetExtension(origName);
                string base64Part = rawData;

                Match dataUriMatch = Regex.Match(rawData, "^data:([^;]+);base64,(.+)$", RegexOptions.Singleline);
                if (dataUriMatch.Success)
                {
                    string mime = dataUriMatch.Groups[1].Value.Trim();
                    base64Part = dataUriMatch.Groups[2].Value.Trim();
                    if (string.IsNullOrEmpty(detectedExt))
                    {
                        detectedExt = ExtensionFromDataUriMime(mime);
                    }
                }

                if (string.IsNullOrEmpty(detectedExt) || !AllowedImageExts.Contains(detectedExt))
                {
                    detectedExt = ".png";
                }

                byte[] bytes;
                try
                {
                    bytes = Convert.FromBase64String(base64Part);
                }
                catch
                {
                    WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Format gambar base64 tidak valid." } });
                    return;
                }

                if (bytes.Length == 0 || bytes.Length > 10485760)
                {
                    WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Ukuran gambar maksimal 10 MB." } });
                    return;
                }

                string stem = Slugify(Path.GetFileNameWithoutExtension(origName));
                if (stem.Length > 32)
                {
                    stem = stem.Substring(0, 32).Trim('-');
                }
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                string savedName;

                lock (StoreLock)
                {
                    Directory.CreateDirectory(AssetsDir);
                    savedName = stamp + "-" + stem + detectedExt.ToLowerInvariant();
                    string destPath = Path.Combine(AssetsDir, savedName);
                    int idx = 2;
                    while (File.Exists(destPath))
                    {
                        savedName = stamp + "-" + stem + "-" + idx + detectedExt.ToLowerInvariant();
                        destPath = Path.Combine(AssetsDir, savedName);
                        idx++;
                    }
                    File.WriteAllBytes(destPath, bytes);
                }

                Dictionary<string, object> res = new Dictionary<string, object>();
                res.Add("ok", true);
                res.Add("filename", savedName);
                res.Add("url", "/assets/" + Uri.EscapeDataString(savedName));
                WriteJson(stream, 201, res);
                return;
            }

            // Export full Catatan/ + assets/ backup as ZIP
            if (req.Method == "GET" && req.Path == "/api/export/zip")
            {
                byte[] zipBytes;
                lock (StoreLock)
                {
                    zipBytes = BuildBackupZipUnlocked();
                }

                string zipName = "PustakaCatatan-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".zip";
                string extra = "Content-Disposition: attachment; filename=\"" + zipName + "\"\r\n";
                WriteResponse(stream, 200, "OK", "application/zip", zipBytes, extra);
                return;
            }

            if (req.Method == "GET" && req.Path == "/api/health")
            {
                int noteCount;
                int trashCount;
                string signature;
                lock (StoreLock)
                {
                    signature = ComputeFolderSignatureUnlocked(out noteCount, out trashCount);
                }

                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload.Add("ok", true);
                payload.Add("port", ServerPort);
                payload.Add("folder", NotesDir);
                payload.Add("noteCount", noteCount);
                payload.Add("trashCount", trashCount);
                payload.Add("signature", signature);
                WriteJson(stream, 200, payload);
                return;
            }

            if (req.Method == "GET" && req.Path == "/api/notes")
            {
                List<NoteModel> notes;
                lock (StoreLock)
                {
                    notes = LoadAllNotesUnlocked();
                }

                WriteJson(stream, 200, notes);
                return;
            }

            if (req.Method == "POST" && req.Path == "/api/notes")
            {
                Dictionary<string, object> data = ParseJsonObject(req.Body);
                string title = GetString(data, "title", "Catatan Baru").Trim();
                if (string.IsNullOrEmpty(title))
                {
                    title = "Catatan Baru";
                }
                string body = GetString(data, "body", "");
                List<string> tags = GetStringList(data, "tags");
                bool pinned = GetBool(data, "pinned", false);

                NoteModel createdNote;
                lock (StoreLock)
                {
                    List<NoteModel> existing = LoadAllNotesUnlocked();
                    HashSet<string> usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (NoteModel n in existing)
                    {
                        usedIds.Add(n.id);
                    }

                    string now = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz");
                    NoteModel note = new NoteModel();
                    note.id = GenerateUniqueId(title, usedIds);
                    note.title = title;
                    note.body = body;
                    note.tags = tags;
                    note.created = now;
                    note.modified = now;
                    note.pinned = pinned;

                    createdNote = note;
                    SaveNoteUnlocked(createdNote, null);
                }

                WriteJson(stream, 201, createdNote);
                return;
            }

            if (req.Path.StartsWith("/api/notes/") && (req.Method == "PUT" || req.Method == "DELETE"))
            {
                string id = Uri.UnescapeDataString(req.Path.Substring("/api/notes/".Length)).Trim();
                if (!IsSafeFileSegment(id))
                {
                    WriteJson(stream, 400, new Dictionary<string, object> { { "error", "ID catatan tidak valid." } });
                    return;
                }

                if (req.Method == "PUT")
                {
                    Dictionary<string, object> data = ParseJsonObject(req.Body);
                    string newTitle = GetString(data, "title", "").Trim();
                    if (string.IsNullOrEmpty(newTitle))
                    {
                        WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Judul catatan tidak boleh kosong." } });
                        return;
                    }

                    string newBody = GetString(data, "body", "");
                    List<string> newTags = GetStringList(data, "tags");
                    bool newPinned = GetBool(data, "pinned", false);
                    bool renameLinks = GetBool(data, "renameLinks", true);

                    NoteModel target = null;
                    int updatedLinks = 0;

                    lock (StoreLock)
                    {
                        List<NoteModel> allNotes = LoadAllNotesUnlocked();
                        foreach (NoteModel n in allNotes)
                        {
                            if (string.Equals(n.id, id, StringComparison.OrdinalIgnoreCase))
                            {
                                target = n;
                                break;
                            }
                        }

                        if (target == null)
                        {
                            WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Catatan tidak ditemukan." } });
                            return;
                        }

                        string oldTitle = target.title;
                        string oldFilename = target.filename;

                        target.title = newTitle;
                        target.body = newBody;
                        target.tags = newTags;
                        target.pinned = newPinned;
                        target.modified = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz");

                        SaveNoteUnlocked(target, oldFilename);

                        if (renameLinks && !string.Equals(oldTitle, newTitle, StringComparison.OrdinalIgnoreCase))
                        {
                            updatedLinks = RenameWikiLinksAcrossNotesUnlocked(oldTitle, newTitle, target.id);
                        }
                    }

                    Dictionary<string, object> result = new Dictionary<string, object>();
                    result.Add("note", target);
                    result.Add("updatedLinks", updatedLinks);
                    WriteJson(stream, 200, result);
                    return;
                }

                if (req.Method == "DELETE")
                {
                    lock (StoreLock)
                    {
                        List<NoteModel> allNotes = LoadAllNotesUnlocked();
                        NoteModel target = null;
                        foreach (NoteModel n in allNotes)
                        {
                            if (string.Equals(n.id, id, StringComparison.OrdinalIgnoreCase))
                            {
                                target = n;
                                break;
                            }
                        }

                        if (target == null)
                        {
                            WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Catatan tidak ditemukan." } });
                            return;
                        }

                        string filePath = Path.Combine(NotesDir, target.filename);
                        MoveToTrashUnlocked(filePath, target.filename);
                    }

                    Dictionary<string, object> ok = new Dictionary<string, object>();
                    ok.Add("ok", true);
                    ok.Add("trashed", true);
                    WriteJson(stream, 200, ok);
                    return;
                }
            }

            // Trash endpoints
            if (req.Method == "GET" && req.Path == "/api/trash")
            {
                List<TrashItemModel> items;
                lock (StoreLock)
                {
                    items = LoadTrashItemsUnlocked();
                }
                WriteJson(stream, 200, items);
                return;
            }

            if (req.Method == "POST" && req.Path == "/api/trash/restore")
            {
                Dictionary<string, object> data = ParseJsonObject(req.Body);
                string fileName = GetString(data, "filename", "").Trim();
                if (!IsSafeFileSegment(fileName))
                {
                    WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Nama berkas sampah tidak valid." } });
                    return;
                }

                NoteModel restored;
                lock (StoreLock)
                {
                    string trashPath = Path.Combine(TrashDir, fileName);
                    if (!File.Exists(trashPath))
                    {
                        WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Berkas tidak ditemukan di tempat sampah." } });
                        return;
                    }

                    List<NoteModel> existing = LoadAllNotesUnlocked();
                    HashSet<string> usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (NoteModel n in existing)
                    {
                        usedIds.Add(n.id);
                    }

                    restored = ParseMarkdownFile(trashPath);
                    if (string.IsNullOrEmpty(restored.id) || usedIds.Contains(restored.id))
                    {
                        restored.id = GenerateUniqueId(restored.title, usedIds);
                    }
                    restored.modified = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz");
                    SaveNoteUnlocked(restored, null);
                    File.Delete(trashPath);
                }

                WriteJson(stream, 200, restored);
                return;
            }

            if (req.Method == "DELETE" && req.Path == "/api/trash")
            {
                int deleted = 0;
                lock (StoreLock)
                {
                    if (Directory.Exists(TrashDir))
                    {
                        string[] files = Directory.GetFiles(TrashDir, "*.md", SearchOption.TopDirectoryOnly);
                        foreach (string f in files)
                        {
                            try
                            {
                                File.Delete(f);
                                deleted++;
                            }
                            catch
                            {
                            }
                        }
                    }
                }
                WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true }, { "deleted", deleted } });
                return;
            }

            if (req.Method == "DELETE" && req.Path.StartsWith("/api/trash/"))
            {
                string fileName = Uri.UnescapeDataString(req.Path.Substring("/api/trash/".Length)).Trim();
                if (!IsSafeFileSegment(fileName))
                {
                    WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Nama berkas tidak valid." } });
                    return;
                }

                lock (StoreLock)
                {
                    string trashPath = Path.Combine(TrashDir, fileName);
                    if (!File.Exists(trashPath))
                    {
                        WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Berkas tidak ditemukan di tempat sampah." } });
                        return;
                    }
                    File.Delete(trashPath);
                }

                WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true } });
                return;
            }

            if (req.Method == "POST" && req.Path == "/api/open-folder")
            {
                OpenNotesFolder();
                WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true } });
                return;
            }

            if (req.Method == "POST" && req.Path == "/api/shutdown")
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true } });
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Thread.Sleep(250);
                    TriggerShutdown();
                });
                return;
            }

            WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Endpoint tidak ditemukan." } });
        }

        private static Dictionary<string, object> ParseJsonObject(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return new Dictionary<string, object>();
            }

            try
            {
                object obj = CreateSerializer().DeserializeObject(json);
                Dictionary<string, object> dict = obj as Dictionary<string, object>;
                return dict ?? new Dictionary<string, object>();
            }
            catch
            {
                return new Dictionary<string, object>();
            }
        }

        private static string GetString(Dictionary<string, object> dict, string key, string fallback)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                return val.ToString();
            }
            return fallback;
        }

        private static bool GetBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                if (val is bool)
                {
                    return (bool)val;
                }

                bool parsed;
                if (bool.TryParse(val.ToString(), out parsed))
                {
                    return parsed;
                }
            }
            return fallback;
        }

        private static List<string> GetStringList(Dictionary<string, object> dict, string key)
        {
            List<string> result = new List<string>();
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                IEnumerable enumerable = val as IEnumerable;
                if (enumerable != null && !(val is string))
                {
                    foreach (object item in enumerable)
                    {
                        if (item != null)
                        {
                            string s = item.ToString().Trim().TrimStart('#').Trim();
                            if (!string.IsNullOrEmpty(s) && !result.Contains(s))
                            {
                                result.Add(s);
                            }
                        }
                    }
                }
            }
            return result;
        }

        private static void WriteJson(NetworkStream stream, int statusCode, object payload)
        {
            string reason = statusCode == 200 ? "OK" :
                statusCode == 201 ? "Created" :
                statusCode == 400 ? "Bad Request" :
                "Not Found";

            string json = CreateSerializer().Serialize(payload);
            byte[] bytes = Utf8NoBom.GetBytes(json);
            WriteResponse(stream, statusCode, reason, "application/json; charset=utf-8", bytes, null);
        }

        private static void WriteResponse(NetworkStream stream, int statusCode, string statusText, string contentType, byte[] body, string extraHeaders)
        {
            string header =
                "HTTP/1.1 " + statusCode + " " + statusText +
                "\r\nContent-Type: " + contentType +
                "\r\nContent-Length: " + body.Length +
                "\r\n" + (extraHeaders ?? "") +
                "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";

            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (body.Length > 0)
            {
                stream.Write(body, 0, body.Length);
            }
            stream.Flush();
        }
    }
}
