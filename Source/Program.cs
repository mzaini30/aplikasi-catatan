using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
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

        private static string NotesDir;
        private static TcpListener Listener;
        private static int ServerPort;
        private static volatile bool Running = true;
        private static byte[] IndexHtmlBytes;
        private static NotifyIcon TrayIcon;
        private static Control UiInvoker;

        [STAThread]
        public static void Main(string[] args)
        {
            bool openBrowser = true;
            string portFile = null;

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--no-browser", StringComparison.OrdinalIgnoreCase))
                {
                    openBrowser = false;
                }
                else if (string.Equals(args[i], "--port-file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    portFile = args[++i];
                }
            }

            try
            {
                IndexHtmlBytes = LoadEmbeddedResource("index.html");
                NotesDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Catatan");
                EnsureNotesFolderAndSeed();

                Listener = new TcpListener(IPAddress.Loopback, 0);
                Listener.Start();
                ServerPort = ((IPEndPoint)Listener.LocalEndpoint).Port;

                if (!string.IsNullOrEmpty(portFile))
                {
                    File.WriteAllText(portFile, ServerPort.ToString(), Utf8NoBom);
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
            try
            {
                string url = "http://127.0.0.1:" + ServerPort + "/";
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
        }

        private static void EnsureNotesFolderAndSeed()
        {
            lock (StoreLock)
            {
                if (Directory.Exists(NotesDir))
                {
                    return;
                }

                Directory.CreateDirectory(NotesDir);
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
                    "- Klik **Peta Hubungan** di bagian atas untuk melihat grafik antar catatan.\n\n" +
                    "> Tip: Tekan `Ctrl+K` untuk mencari catatan kapan saja, atau `Alt+N` untuk membuat catatan baru.";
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

        private static List<NoteModel> LoadAllNotesUnlocked()
        {
            Directory.CreateDirectory(NotesDir);
            List<NoteModel> notes = new List<NoteModel>();
            string[] files = Directory.GetFiles(NotesDir, "*.md", SearchOption.TopDirectoryOnly);
            HashSet<string> usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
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

        private static string ChooseAvailableFilename(string title, string currentFilename)
        {
            string baseName = SanitizeFilename(title);
            string candidate = baseName + ".md";
            int counter = 2;

            while (true)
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
                client.ReceiveTimeout = 10000;
                client.SendTimeout = 10000;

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

            if (contentLength > 10485760)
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
            serializer.MaxJsonLength = 16777216;
            return serializer;
        }

        private static void RouteRequest(HttpRequest req, NetworkStream stream)
        {
            if (req.Method == "GET" && (req.Path == "/" || req.Path == "/index.html"))
            {
                WriteResponse(stream, 200, "OK", "text/html; charset=utf-8", IndexHtmlBytes);
                return;
            }

            if (req.Method == "GET" && req.Path == "/favicon.ico")
            {
                WriteResponse(stream, 204, "No Content", "image/x-icon", new byte[0]);
                return;
            }

            if (req.Method == "GET" && req.Path == "/api/health")
            {
                int noteCount;
                lock (StoreLock)
                {
                    noteCount = LoadAllNotesUnlocked().Count;
                }

                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload.Add("ok", true);
                payload.Add("port", ServerPort);
                payload.Add("folder", NotesDir);
                payload.Add("noteCount", noteCount);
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
                if (string.IsNullOrEmpty(id) || id.Contains("..") || id.Contains("/") || id.Contains("\\"))
                {
                    Dictionary<string, object> err = new Dictionary<string, object>();
                    err.Add("error", "ID catatan tidak valid.");
                    WriteJson(stream, 400, err);
                    return;
                }

                if (req.Method == "PUT")
                {
                    Dictionary<string, object> data = ParseJsonObject(req.Body);
                    string newTitle = GetString(data, "title", "").Trim();
                    if (string.IsNullOrEmpty(newTitle))
                    {
                        Dictionary<string, object> err = new Dictionary<string, object>();
                        err.Add("error", "Judul catatan tidak boleh kosong.");
                        WriteJson(stream, 400, err);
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
                            Dictionary<string, object> err = new Dictionary<string, object>();
                            err.Add("error", "Catatan tidak ditemukan.");
                            WriteJson(stream, 404, err);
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
                            Dictionary<string, object> err = new Dictionary<string, object>();
                            err.Add("error", "Catatan tidak ditemukan.");
                            WriteJson(stream, 404, err);
                            return;
                        }

                        string filePath = Path.Combine(NotesDir, target.filename);
                        if (File.Exists(filePath))
                        {
                            File.Delete(filePath);
                        }
                    }

                    Dictionary<string, object> ok = new Dictionary<string, object>();
                    ok.Add("ok", true);
                    WriteJson(stream, 200, ok);
                    return;
                }
            }

            if (req.Method == "POST" && req.Path == "/api/open-folder")
            {
                OpenNotesFolder();
                Dictionary<string, object> ok = new Dictionary<string, object>();
                ok.Add("ok", true);
                WriteJson(stream, 200, ok);
                return;
            }

            if (req.Method == "POST" && req.Path == "/api/shutdown")
            {
                Dictionary<string, object> ok = new Dictionary<string, object>();
                ok.Add("ok", true);
                WriteJson(stream, 200, ok);
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Thread.Sleep(250);
                    TriggerShutdown();
                });
                return;
            }

            Dictionary<string, object> notFound = new Dictionary<string, object>();
            notFound.Add("error", "Endpoint tidak ditemukan.");
            WriteJson(stream, 404, notFound);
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
            WriteResponse(stream, statusCode, reason, "application/json; charset=utf-8", bytes);
        }

        private static void WriteResponse(NetworkStream stream, int statusCode, string statusText, string contentType, byte[] body)
        {
            string header =
                "HTTP/1.1 " + statusCode + " " + statusText +
                "\r\nContent-Type: " + contentType +
                "\r\nContent-Length: " + body.Length +
                "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";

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
