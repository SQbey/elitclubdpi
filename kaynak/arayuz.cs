// sqbey elitclub - arayuz
// Developer: sqbey  |  elitclub
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("sqbey elitclub")]
[assembly: AssemblyProduct("sqbey elitclub")]
[assembly: AssemblyCompany("elitclub")]
[assembly: AssemblyCopyright("(c) 2026 sqbey. Tüm hakları saklıdır.")]
[assembly: AssemblyVersion("4.2.0.0")]
[assembly: AssemblyFileVersion("4.2.0.0")]

static partial class Sqbey
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr LoadLibrary(string yol);
    [DllImport("WinDivert.dll")]
    static extern bool WinDivertShutdown(IntPtr h, int nasil);
    [DllImport("WinDivert.dll")]
    static extern bool WinDivertClose(IntPtr h);
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr h, int mesaj, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
    static extern IntPtr IpucuYaz(IntPtr h, int mesaj, IntPtr w, string metin);

    const string Ad = "sqbey elitclub";
    const string GosterSinyali = "Global\\sqbey-elitclub-goster";

    static IntPtr tutamac;
    static Thread dongu;
    static volatile bool calisiyor;

    static string KurulumKlasoru
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Ad); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (Array.IndexOf(args, "--test") >= 0) return Test();

        SetProcessDPIAware();
        Application.EnableVisualStyles();

        int i = Array.IndexOf(args, "--onizleme");
        if (i >= 0 && i + 1 < args.Length) return Onizleme(args[i + 1], Array.IndexOf(args, "acik") >= 0);

        // --dene site dosya : penceresiz site denemesi (program acikken kontrol icin)
        i = Array.IndexOf(args, "--dene");
        if (i >= 0 && i + 2 < args.Length)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var f = new AnaPencere(false, false))
                File.WriteAllText(args[i + 2], f.SiteSonucu(AnaPencere.AlanAdi(args[i + 1]), 0));
            return 0;
        }

        var kim = new WindowsPrincipal(WindowsIdentity.GetCurrent());
        if (!kim.IsInRole(WindowsBuiltInRole.Administrator))
        {
            try
            {
                var bilgi = new ProcessStartInfo(Application.ExecutablePath, string.Join(" ", args));
                bilgi.Verb = "runas";
                Process.Start(bilgi);
                return 0;
            }
            catch (Win32Exception) { return Hata("Yönetici izni verilmedi."); }
        }

        bool tek;
        using (new Mutex(true, "Global\\sqbey-elitclub", out tek))
        {
            if (!tek)
            {
                // ikinci kez acilirsa calisan pencereyi one getir
                using (var sinyal = new EventWaitHandle(false, EventResetMode.AutoReset, GosterSinyali)) sinyal.Set();
                return 0;
            }
            try { Hazirla(); }
            catch (Exception e) { return Hata("Dosyalar açılamadı: " + e.Message); }
            Application.Run(new AnaPencere(true, Array.IndexOf(args, "--tepsi") >= 0));
            Durdur();
        }
        return 0;
    }

    static int Hata(string mesaj)
    {
        MessageBox.Show(mesaj, Ad, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return 1;
    }

    // Gomulu WinDivert dosyalarini sadece yoneticinin yazabildigi klasore cikarir
    static void Hazirla()
    {
        Directory.CreateDirectory(KurulumKlasoru);
        foreach (string ad in new[] { "WinDivert.dll", "WinDivert64.sys", "LICENSE-windivert.txt" })
        {
            byte[] veri = Kaynak(ad);
            string yol = Path.Combine(KurulumKlasoru, ad);
            if (File.Exists(yol) && Convert.ToBase64String(File.ReadAllBytes(yol)) == Convert.ToBase64String(veri)) continue;
            File.WriteAllBytes(yol, veri);
        }
        if (LoadLibrary(Path.Combine(KurulumKlasoru, "WinDivert.dll")) == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    static byte[] Kaynak(string ad)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ad))
        using (var m = new MemoryStream())
        {
            s.CopyTo(m);
            return m.ToArray();
        }
    }

    static int Calistir(string program, string arguman)
    {
        var bilgi = new ProcessStartInfo(program, arguman) { UseShellExecute = false, CreateNoWindow = true };
        using (Process p = Process.Start(bilgi))
        {
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    static bool OtomatikVar()
    {
        return Calistir("schtasks.exe", "/query /tn \"" + Ad + "\"") == 0;
    }

    // Windows acilisinda baslatma. Gorev, Program Files'taki kopyayi calistirir.
    static bool OtomatikAyarla(bool ac)
    {
        if (!ac) return Calistir("schtasks.exe", "/delete /tn \"" + Ad + "\" /f") == 0;

        string kopya = Path.Combine(KurulumKlasoru, Ad + ".exe");
        if (!string.Equals(Application.ExecutablePath, kopya, StringComparison.OrdinalIgnoreCase))
            File.Copy(Application.ExecutablePath, kopya, true);

        string komut =
            "$ErrorActionPreference='Stop';" +
            "$e=New-ScheduledTaskAction -Execute '" + kopya.Replace("'", "''") + "' -Argument '--tepsi';" +
            "$t=New-ScheduledTaskTrigger -AtLogOn -User ([Security.Principal.WindowsIdentity]::GetCurrent().Name);" +
            "$s=New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit 0;" +
            "Register-ScheduledTask -TaskName '" + Ad + "' -Action $e -Trigger $t -Settings $s -RunLevel Highest -Force";
        return Calistir("powershell.exe", "-NoProfile -Command \"" + komut + "\"") == 0;
    }

    static string Baslat(bool dns)
    {
        tutamac = WinDivertOpen(Filtre(dns), 0, 0, 0);
        if (tutamac == new IntPtr(-1))
            return "WinDivert açılamadı, hata kodu " + Marshal.GetLastWin32Error() + ".";

        Interlocked.Exchange(ref Baglanti, 0);
        Interlocked.Exchange(ref Quic, 0);
        calisiyor = true;
        // IPv6 DNS sorgulari ayni anda gelince sirada bekleyip zaman asimina ugramasin
        ThreadPool.SetMinThreads(64, 64);
        Calistir("ipconfig.exe", "/flushdns"); // onceden kalan sahte DNS cevaplari silinsin
        IntPtr h = tutamac;
        dongu = new Thread(delegate() { Dongu(h); }) { IsBackground = true };
        dongu.Start();
        return null;
    }

    static void Durdur()
    {
        if (!calisiyor) return;
        calisiyor = false;
        WinDivertShutdown(tutamac, 1); // yeni paket alma, kuyruktakiler bitsin
        dongu.Join(2000);
        WinDivertClose(tutamac);
    }

    static void Dongu(IntPtr h)
    {
        Yollayici yolla = delegate(byte[] p, byte[] a)
        {
            uint n;
            WinDivertSend(h, p, (uint)p.Length, out n, a);
        };
        var tampon = new byte[65535];
        var adres = new byte[80];
        while (true)
        {
            uint boy;
            if (!WinDivertRecv(h, tampon, (uint)tampon.Length, out boy, adres))
            {
                if (!calisiyor) return;
                Thread.Sleep(10);
                continue;
            }
            var paket = new byte[boy];
            Buffer.BlockCopy(tampon, 0, paket, 0, (int)boy);
            // Beklenmedik bir paket motoru durdurmasin: oldugu gibi gecir
            try { Isle(paket, (byte[])adres.Clone(), yolla); }
            catch (IndexOutOfRangeException) { yolla(paket, adres); }
            catch (ArgumentException) { yolla(paket, adres); }
        }
    }

    static int Onizleme(string dosya, bool acik)
    {
        using (var f = new AnaPencere(false, false))
        {
            f.OnizlemeAcik = acik;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-4000, -4000);
            f.Show();
            Application.DoEvents();
            using (var b = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height));
                b.Save(dosya, ImageFormat.Png);
            }
        }
        return 0;
    }

    sealed class AnaPencere : Form
    {
        // Az renk: siyah zemin, beyaz/gri yazi, tek vurgu rengi altin
        static readonly Color Zemin = Color.FromArgb(14, 14, 18);
        static readonly Color Altin = Color.FromArgb(226, 186, 92);
        static readonly Color Gri = Color.FromArgb(125, 125, 138);
        static readonly Color Cizgi = Color.FromArgb(52, 52, 62);

        static readonly Rectangle Kucult = new Rectangle(256, 8, 32, 30);
        static readonly Rectangle Kapat = new Rectangle(296, 8, 32, 30);
        static readonly Rectangle Guc = new Rectangle(105, 140, 130, 130);
        static readonly Rectangle TestDugme = new Rectangle(44, 494, 252, 36);
        static readonly Rectangle DnsSatir = new Rectangle(44, 544, 252, 28);
        static readonly Rectangle OtoSatir = new Rectangle(44, 576, 252, 28);
        static readonly Rectangle ModCubugu = new Rectangle(44, 348, 252, 34);
        static readonly Rectangle SiteKutusu = new Rectangle(44, 452, 252, 32);
        static readonly string[] ModAdlari = { "Her site", "Discord", "Roblox" };
        readonly TextBox site = new TextBox();
        static readonly Color Yuzey = Color.FromArgb(24, 24, 31);
        const int Genislik = 340, Yukseklik = 638;
        const string AyarAnahtari = @"HKEY_CURRENT_USER\Software\sqbey elitclub";

        bool testte, ustunde;
        string sonuc;
        string ping = "—";
        int sayac;

        public bool OnizlemeAcik;

        readonly bool gercek;
        bool gizliBasla, dns = true, oto;
        float olcek = 1;
        DateTime basladi;
        readonly NotifyIcon tepsi;
        readonly System.Windows.Forms.Timer saat = new System.Windows.Forms.Timer();

        public AnaPencere(bool gercekCalisma, bool tepsideBasla)
        {
            gercek = gercekCalisma;
            gizliBasla = tepsideBasla;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) olcek = g.DpiX / 96f;

            olcek = Math.Min(olcek, Screen.PrimaryScreen.WorkingArea.Height / (float)Yukseklik);

            Text = Ad;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size((int)(Genislik * olcek), (int)(Yukseklik * olcek));
            BackColor = Zemin;
            DoubleBuffered = true;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            site.BorderStyle = BorderStyle.None;
            site.BackColor = Yuzey;
            site.ForeColor = Color.White;
            site.TextAlign = HorizontalAlignment.Center;
            site.Font = new Font("Segoe UI", 13 * olcek, GraphicsUnit.Pixel);
            site.Bounds = new Rectangle((int)((SiteKutusu.X + 10) * olcek), (int)((SiteKutusu.Y + 7) * olcek),
                                        (int)((SiteKutusu.Width - 20) * olcek), (int)(20 * olcek));
            site.TabStop = false;
            site.HandleCreated += delegate { IpucuYaz(site.Handle, 0x1501, new IntPtr(1), "Açılmayan siteyi yaz"); };
            site.KeyDown += delegate(object o, KeyEventArgs k)
            {
                if (k.KeyCode != Keys.Enter) return;
                k.SuppressKeyPress = true;
                if (!testte) TestEt();
            };
            Controls.Add(site);

            if (!gercek) return;
            oto = OtomatikVar();
            // Windows ile baslatilan kopya eski kalmasin
            string kopya = Path.Combine(KurulumKlasoru, Ad + ".exe");
            if (oto && !string.Equals(Application.ExecutablePath, kopya, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Copy(Application.ExecutablePath, kopya, true); }
                catch (IOException) { } // kopya su an calisiyor olabilir
            }
            dns = (Registry.GetValue(AyarAnahtari, "Dns", 1) as int? ?? 1) != 0;
            Mod = Math.Max(0, Math.Min(2, Registry.GetValue(AyarAnahtari, "Mod", 0) as int? ?? 0));
            Yontem = Math.Max(0, Math.Min(YontemAdlari.Length - 1, Registry.GetValue(AyarAnahtari, "Yontem", 0) as int? ?? 0));

            var menu = new ContextMenuStrip();
            menu.Items.Add("Göster", null, delegate { Goster(); });
            menu.Items.Add("Başlat / Durdur", null, delegate { GucBas(); });
            menu.Items.Add("Çıkış", null, delegate { Close(); });
            tepsi = new NotifyIcon { Icon = Icon, Text = Ad, ContextMenuStrip = menu, Visible = true };
            tepsi.DoubleClick += delegate { Goster(); };

            saat.Interval = 1000;
            saat.Tick += delegate
            {
                if (!Visible) return; // tepsideyken arka planda is yapma
                if (sayac % 3 == 0) PingOlc();
                sayac++;
            };
            var sinyal = new EventWaitHandle(false, EventResetMode.AutoReset, GosterSinyali);
            ThreadPool.RegisterWaitForSingleObject(sinyal, delegate { Arayuzde(Goster); }, null, -1, false);
            saat.Start();
        }

        // --tepsi ile acilinca pencere gorunmeden calismaya baslar
        protected override void SetVisibleCore(bool deger)
        {
            if (gizliBasla)
            {
                gizliBasla = false;
                CreateHandle();
                GucBas();
                deger = false;
            }
            base.SetVisibleCore(deger);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (gercek && !calisiyor) GucBas();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (tepsi != null) tepsi.Dispose();
            base.OnFormClosed(e);
        }

        void Arayuzde(Action is_)
        {
            try { BeginInvoke(is_); }
            catch (InvalidOperationException) { } // pencere kapanmis
        }

        void PingOlc()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                string deger = "—";
                try
                {
                    using (var p = new Ping())
                    {
                        PingReply c = p.Send("1.1.1.1", 1500);
                        if (c.Status == IPStatus.Success) deger = c.RoundtripTime + " ms";
                    }
                }
                catch (PingException) { }
                ping = deger;
                Arayuzde(Invalidate);
            });
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = new Point((int)(e.X / olcek), (int)(e.Y / olcek));
            bool guc = Guc.Contains(p);
            Cursor = guc || ModCubugu.Contains(p) || TestDugme.Contains(p) || DnsSatir.Contains(p) || OtoSatir.Contains(p)
                     || Kapat.Contains(p) || Kucult.Contains(p) ? Cursors.Hand : Cursors.Default;
            if (guc != ustunde) { ustunde = guc; Invalidate(); }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (GraphicsPath yol = Yuvarlak(new Rectangle(0, 0, Width, Height), (int)(24 * olcek)))
                Region = new Region(yol);
        }

        void Goster()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        void GucBas()
        {
            if (calisiyor) { Durdur(); sonuc = null; }
            else
            {
                string hata = Baslat(dns);
                if (hata != null) Hata(hata);
                else { basladi = DateTime.Now; sayac = 1; if (gercek) { PingOlc(); } }
            }
            Invalidate();
        }

        void Kaydet()
        {
            Registry.SetValue(AyarAnahtari, "Dns", dns ? 1 : 0);
            Registry.SetValue(AyarAnahtari, "Yontem", Yontem);
            Registry.SetValue(AyarAnahtari, "Mod", Mod);
        }

        static bool Acilir(string adres)
        {
            try
            {
                var istek = (HttpWebRequest)WebRequest.Create(adres);
                istek.Proxy = null;
                istek.KeepAlive = false;
                istek.Timeout = 6000;
                istek.UserAgent = "Mozilla/5.0";
                using (istek.GetResponse()) return true;
            }
            catch (WebException e)
            {
                if (e.Response == null) return false;
                e.Response.Close();
                return true; // sunucu cevap verdi, engel yok
            }
        }

        // Siteleri dener; acilmayan varsa diger yontemlere gecer, en iyisini secer
        void TestEt()
        {
            if (!calisiyor) GucBas();
            if (!calisiyor) return;
            testte = true;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string alan = AlanAdi(site.Text);
            if (alan.Length > 0) { SiteDene(alan); return; }
            int ilk = Yontem;
            new Thread(delegate()
            {
                int enIyi = ilk, enIyiPuan = -1;
                string enIyiMetin = "";
                for (int k = 0; k < YontemAdlari.Length; k++)
                {
                    Yontem = (ilk + k) % YontemAdlari.Length;
                    Bildir("Deneniyor: " + YontemAdlari[Yontem] + "...");
                    bool roblox = Acilir("https://www.roblox.com/");
                    bool discord = Acilir("https://discord.com/");
                    int puan = (roblox ? 1 : 0) + (discord ? 1 : 0);
                    if (puan > enIyiPuan)
                    {
                        enIyiPuan = puan;
                        enIyi = Yontem;
                        enIyiMetin = "Roblox " + (roblox ? "✓" : "✗") + "    Discord " + (discord ? "✓" : "✗");
                    }
                    if (puan == 2) break;
                }
                Yontem = enIyi;
                if (enIyiPuan == 0)
                    enIyiMetin = Acilir("https://www.google.com/") ? "Bu ağ engelini geçemedim ✗" : "İnternet bağlantısı yok gibi";
                Bildir(enIyiMetin);
                testte = false;
            }) { IsBackground = true }.Start();
        }

        // "https://www.ornek.com/sayfa" -> "www.ornek.com"
        public static string AlanAdi(string yazilan)
        {
            string s = yazilan.Trim().ToLowerInvariant();
            int i = s.IndexOf("://");
            if (i >= 0) s = s.Substring(i + 3);
            i = s.IndexOfAny(new[] { '/', '?', '#', ':' });
            return i >= 0 ? s.Substring(0, i) : s;
        }

        // Yazilan siteyi dener, acilmazsa nedenini soyler
        void SiteDene(string alan)
        {
            Mod = 0;
            int ilk = Yontem;
            new Thread(delegate()
            {
                Bildir("Deneniyor: " + alan);
                string cevap = SiteSonucu(alan, ilk);
                Bildir(cevap);
                testte = false;
            }) { IsBackground = true }.Start();
        }

        public string SiteSonucu(string alan, int ilk)
        {
            IPAddress ip = null;
            try
            {
                Calistir("ipconfig.exe", "/flushdns");
                foreach (IPAddress a in Dns.GetHostAddresses(alan))
                    if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) { ip = a; break; }
            }
            catch (System.Net.Sockets.SocketException) { }
            catch (ArgumentException) { }
            if (ip == null) return "Bu adres bulunamadı, doğru mu yazdın?";
            if (ip.ToString() == "195.175.254.2") return "DNS engeli: DNS yönlendirmeyi aç";

            using (var c = new System.Net.Sockets.TcpClient())
            {
                try
                {
                    if (!c.ConnectAsync(ip, 443).Wait(5000)) return "IP engeli ya da site kapalı: VPN gerekir";
                }
                catch (AggregateException) { return "IP engeli ya da site kapalı: VPN gerekir"; }
            }

            for (int k = 0; k < YontemAdlari.Length; k++)
            {
                Yontem = (ilk + k) % YontemAdlari.Length;
                Bildir("Deneniyor: " + YontemAdlari[Yontem] + "...");
                if (Acilir("https://" + alan + "/")) return "Açıldı ✓  tarayıcıda dene";
            }
            Yontem = ilk;
            return "Bu filtre geçilemedi: VPN gerekir";
        }

        void Bildir(string metin)
        {
            sonuc = metin;
            try { BeginInvoke((Action)delegate { Kaydet(); Invalidate(); }); }
            catch (InvalidOperationException) { } // pencere kapanmis
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            var p = new Point((int)(e.X / olcek), (int)(e.Y / olcek));

            if (Kapat.Contains(p)) Close();
            else if (Kucult.Contains(p)) Hide();
            else if (testte && p.Y >= 120) return; // test bitene kadar ayar degismesin
            else if (TestDugme.Contains(p)) TestEt();
            else if (ModCubugu.Contains(p))
            {
                Mod = Math.Min(2, (p.X - ModCubugu.X) / (ModCubugu.Width / 3));
                sonuc = Mod == 0 ? null : "Sadece " + ModAdlari[Mod] + " bağlantılarında çalışır";
                Kaydet();
                Invalidate();
            }
            else if (Guc.Contains(p)) GucBas();
            else if (DnsSatir.Contains(p))
            {
                dns = !dns;
                Kaydet();
                if (calisiyor) { Durdur(); GucBas(); } // yeni ayarla yeniden baslat
                Invalidate();
            }
            else if (OtoSatir.Contains(p))
            {
                Cursor = Cursors.WaitCursor;
                try
                {
                    if (OtomatikAyarla(!oto)) oto = !oto;
                    else Hata("Otomatik başlatma ayarlanamadı.");
                }
                catch (Exception hata) { Hata(hata.Message); }
                Cursor = Cursors.Default;
                Invalidate();
            }
            else if (p.Y < 120)
            {
                ReleaseCapture();
                SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.ScaleTransform(olcek, olcek);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            bool acik = calisiyor || OnizlemeAcik;
            Color renk = acik ? Altin : Gri;

            g.Clear(Zemin);
            using (var kenar = new Pen(Cizgi, 1))
            using (var yol = Yuvarlak(new Rectangle(0, 0, Genislik - 1, Yukseklik - 1), 24))
                g.DrawPath(kenar, yol);
            Yazi(g, "—", 14, false, Gri, Kucult, StringAlignment.Center);
            Yazi(g, "✕", 14, false, Gri, Kapat, StringAlignment.Center);

            // marka
            using (var firca = new SolidBrush(Altin))
                g.FillPolygon(firca, new[] {
                    new Point(152, 66), new Point(149, 42), new Point(161, 52), new Point(170, 36),
                    new Point(179, 52), new Point(191, 42), new Point(188, 66) });
            Yazi(g, "elitclub", 34, true, Color.White, new RectangleF(0, 72, Genislik, 46), StringAlignment.Center);

            // guc dugmesi
            if (acik)
                for (int k = 3; k >= 1; k--)
                    using (var isik = new SolidBrush(Color.FromArgb(12, Altin)))
                        g.FillEllipse(isik, Rectangle.Inflate(Guc, k * 6, k * 6));
            using (var dolgu = new SolidBrush(ustunde ? Color.FromArgb(36, 36, 46) : Yuzey)) g.FillEllipse(dolgu, Guc);
            using (var halka = new Pen(acik ? Altin : Cizgi, 3)) g.DrawEllipse(halka, Guc);
            using (var simge = new Pen(renk, 7) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawArc(simge, 145, 180, 50, 50, -60, 300);
                g.DrawLine(simge, 170, 172, 170, 201);
            }

            Yazi(g, acik ? "Açık" : "Kapalı", 20, true, acik ? Altin : Gri,
                 new RectangleF(0, 288, Genislik, 30), StringAlignment.Center);
            string alt = sonuc ?? (acik ? "Şimdi siteye girebilirsin" : "Açmak için düğmeye bas");
            Yazi(g, alt, 12, false, Gri, new RectangleF(0, 318, Genislik, 22), StringAlignment.Center);

            // nerede calissin
            using (var yol = Yuvarlak(ModCubugu, 34))
            using (var dolgu = new SolidBrush(Yuzey))
                g.FillPath(dolgu, yol);
            for (int k = 0; k < 3; k++)
            {
                var bolum = new Rectangle(ModCubugu.X + k * 84, ModCubugu.Y, 84, ModCubugu.Height);
                if (k == Mod)
                    using (var yol = Yuvarlak(Rectangle.Inflate(bolum, -3, -3), 28))
                    using (var dolgu = new SolidBrush(Altin))
                        g.FillPath(dolgu, yol);
                Yazi(g, ModAdlari[k], 12, k == Mod, k == Mod ? Zemin : Gri, bolum, StringAlignment.Center);
            }

            // site kutusu
            using (var yol = Yuvarlak(SiteKutusu, 16))
            using (var dolgu = new SolidBrush(Yuzey))
                g.FillPath(dolgu, yol);

            // ping
            using (var yol = Yuvarlak(new Rectangle(44, 392, 252, 48), 16))
            using (var dolgu = new SolidBrush(Yuzey))
                g.FillPath(dolgu, yol);
            int ms;
            bool olculdu = int.TryParse(ping.Replace(" ms", ""), out ms);
            Color pingRengi = !olculdu ? Gri : ms < 60 ? Color.FromArgb(96, 210, 140) : ms < 120 ? Altin : Color.FromArgb(224, 104, 96);
            string nasil = !olculdu ? "ölçülüyor" : ms < 60 ? "iyi" : ms < 120 ? "orta" : "yüksek";
            using (var nokta = new SolidBrush(pingRengi)) g.FillEllipse(nokta, 62, 411, 10, 10);
            Yazi(g, "Ping  •  " + nasil, 12, false, Gri, new RectangleF(80, 392, 120, 48), StringAlignment.Near);
            Yazi(g, ping, 20, true, Color.White, new RectangleF(160, 392, 120, 48), StringAlignment.Far);

            using (var yol = Yuvarlak(TestDugme, 36))
            using (var kalem = new Pen(testte ? Cizgi : Altin, 1.5f))
                g.DrawPath(kalem, yol);
            Yazi(g, testte ? "Deneniyor..." : "Dene ve düzelt", 12, true, testte ? Gri : Altin,
                 TestDugme, StringAlignment.Center);

            Anahtar(g, DnsSatir, "DNS yönlendirme", dns);
            Anahtar(g, OtoSatir, "Windows ile başlat", oto);

            Yazi(g, "developer sqbey  •  © 2026", 10, false, Gri,
                 new RectangleF(0, 612, Genislik, 18), StringAlignment.Center);
        }

        static void Yazi(Graphics g, string metin, float boy, bool kalin, Color renk, RectangleF alan, StringAlignment hiza)
        {
            using (var yazi = new Font("Segoe UI", boy, kalin ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var firca = new SolidBrush(renk))
            using (var bicim = new StringFormat { Alignment = hiza, LineAlignment = StringAlignment.Center })
                g.DrawString(metin, yazi, firca, alan, bicim);
        }

        static GraphicsPath Yuvarlak(Rectangle r, int c)
        {
            var yol = new GraphicsPath();
            yol.AddArc(r.X, r.Y, c, c, 180, 90);
            yol.AddArc(r.Right - c, r.Y, c, c, 270, 90);
            yol.AddArc(r.Right - c, r.Bottom - c, c, c, 0, 90);
            yol.AddArc(r.X, r.Bottom - c, c, c, 90, 90);
            yol.CloseFigure();
            return yol;
        }

        static void Anahtar(Graphics g, Rectangle satir, string metin, bool acik)
        {
            Yazi(g, metin, 12, false, Color.Gainsboro, new RectangleF(satir.X, satir.Y, 200, satir.Height), StringAlignment.Near);
            var hap = new Rectangle(satir.Right - 34, satir.Y + 6, 34, 16);
            using (var yol = Yuvarlak(hap, 16))
            using (var dolgu = new SolidBrush(acik ? Altin : Cizgi))
                g.FillPath(dolgu, yol);
            g.FillEllipse(Brushes.White, acik ? hap.Right - 14 : hap.X + 2, hap.Y + 2, 12, 12);
        }
    }
}