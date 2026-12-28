// sqbey elitclub - paket seviyesinde DPI atlatma (WinDivert 2.2 kullanir)
//  1) TLS ClientHello'yu SNI'nin ortasindan iki TCP parcasina boler, ters sirada yollar
//  2) Once DPI'yi sasirtmak icin bozuk checksum'li sahte bir ClientHello yollar
//  3) QUIC'i (UDP 443) dusurur, tarayici TCP'ye doner
//  4) DNS sorgularini (IPv4) Yandex DNS 1253 portuna yonlendirir
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

static partial class Sqbey
{
    [DllImport("WinDivert.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    static extern IntPtr WinDivertOpen(string filtre, int katman, short oncelik, ulong bayrak);
    [DllImport("WinDivert.dll", SetLastError = true)]
    static extern bool WinDivertRecv(IntPtr h, byte[] paket, uint boyut, out uint okunan, byte[] adres);
    [DllImport("WinDivert.dll", SetLastError = true)]
    static extern bool WinDivertSend(IntPtr h, byte[] paket, uint boyut, out uint yazilan, byte[] adres);
    [DllImport("WinDivert.dll")]
    static extern bool WinDivertHelperCalcChecksums(byte[] paket, uint boyut, byte[] adres, ulong bayrak);

    delegate void Yollayici(byte[] paket, byte[] adres);

    static readonly byte[] DnsSunucu = { 77, 88, 8, 8 };
    const int DnsPort = 1253;
    const byte SahteTtl = 5;
    static long Baglanti, Quic; // arayuzdeki sayaclar
    // Yerel port -> sorgunun asil gittigi DNS sunucusu
    static readonly Dictionary<int, byte[]> DnsAsil = new Dictionary<int, byte[]>();

    static int Oku16(byte[] p, int i) { return (p[i] << 8) | p[i + 1]; }
    static void Yaz16(byte[] p, int i, int v) { p[i] = (byte)(v >> 8); p[i + 1] = (byte)v; }

    static void Isle(byte[] p, byte[] adres, Yollayici yolla)
    {
        bool v6 = (p[0] >> 4) == 6;
        int ipBoy = v6 ? 40 : (p[0] & 15) * 4;
        int protokol = v6 ? p[6] : p[9];
        bool disari = ((BitConverter.ToUInt32(adres, 8) >> 17) & 1) == 1;

        if (protokol == 17)
        {
            UdpIsle(p, adres, ipBoy, v6, disari, yolla);
            return;
        }
        if (protokol != 6) { yolla(p, adres); return; }
        if (!disari) { TtlOgren(p, v6); yolla(p, adres); return; }

        int veri = ipBoy + (p[ipBoy + 12] >> 4) * 4;
        int uzunluk = p.Length - veri;
        if (Oku16(p, ipBoy + 2) == 80) { HttpIsle(p, adres, veri, v6, yolla); return; }
        // Sadece ClientHello ile ilgileniyoruz (TLS handshake, tip 1)
        if (uzunluk < 6 || p[veri] != 0x16 || p[veri + 5] != 0x01) { yolla(p, adres); return; }

        int sniBoy;
        int sni = SniBul(p, veri, out sniBoy);
        // Secili uygulama disindaki siteye dokunma
        if (sni >= 0 && !Secili(Encoding.ASCII.GetString(p, sni, sniBoy))) { yolla(p, adres); return; }
        System.Threading.Interlocked.Increment(ref Baglanti);
        int yontem = Yontem;
        if (yontem != 1)
        {
            if (sni >= 0) SahteYolla(p, adres, veri, v6, sni, sniBoy, yontem < 3, yolla);
            // Buyuk ClientHello: alan adi sonraki pakette, DPI'ye hazir sahte paket yolla
            else HazirSahteYolla(p, adres, veri, v6, yontem < 3, yolla);
        }

        int kes = sni >= 0 && yontem != 3 ? sni - veri + sniBoy / 2 : 2;
        // parcalar sondan basa yollanir
        yolla(Parca(p, adres, veri, v6, kes, uzunluk - kes), adres);
        if (yontem == 2 && kes > 1)
        {
            yolla(Parca(p, adres, veri, v6, 1, kes - 1), adres);
            yolla(Parca(p, adres, veri, v6, 0, 1), adres);
        }
        else yolla(Parca(p, adres, veri, v6, 0, kes), adres);
    }

    // Host satirindaki alan adini iki pakete boler
    static void HttpIsle(byte[] p, byte[] adres, int veri, bool v6, Yollayici yolla)
    {
        int uzunluk = p.Length - veri;
        int yer = Encoding.ASCII.GetString(p, veri, uzunluk).IndexOf("\r\nHost: ", StringComparison.OrdinalIgnoreCase);
        int kes = yer + 10;
        if (yer < 0 || kes >= uzunluk) { yolla(p, adres); return; }
        string satir = Encoding.ASCII.GetString(p, veri + yer + 8, uzunluk - yer - 8);
        int son = satir.IndexOf('\r');
        if (son > 0 && !Secili(satir.Substring(0, son))) { yolla(p, adres); return; }
        p[veri + yer + 2] = (byte)'h'; p[veri + yer + 4] = (byte)'S'; // "Host" -> "hoSt"
        System.Threading.Interlocked.Increment(ref Baglanti);
        yolla(Parca(p, adres, veri, v6, kes, uzunluk - kes), adres);
        yolla(Parca(p, adres, veri, v6, 0, kes), adres);
    }

    // Verilen alan adiyla en kucuk gecerli ClientHello
    static byte[] ClientHello(string alan)
    {
        var tls = new List<byte> { 0x16, 3, 1, 0, 0, 1, 0, 0, 0, 3, 3 };
        tls.AddRange(new byte[32]);                          // random
        tls.Add(0);                                          // session id yok
        tls.AddRange(new byte[] { 0, 2, 0x13, 0x01, 1, 0 }); // sifre + sikistirma
        int n = alan.Length;
        tls.AddRange(new byte[] { 0, (byte)(n + 9), 0, 0, 0, (byte)(n + 5), 0, (byte)(n + 3), 0, 0, (byte)n });
        tls.AddRange(Encoding.ASCII.GetBytes(alan));
        tls[4] = (byte)(tls.Count - 5);
        tls[8] = (byte)(tls.Count - 9);
        return tls.ToArray();
    }

    static void HazirSahteYolla(byte[] p, byte[] adres, int veri, bool v6, bool bozuk, Yollayici yolla)
    {
        byte[] tls = ClientHello("www.w3.org");
        var sahte = new byte[veri + tls.Length];
        Buffer.BlockCopy(p, 0, sahte, 0, veri);
        Buffer.BlockCopy(tls, 0, sahte, veri, tls.Length);
        if (v6) Yaz16(sahte, 4, sahte.Length - 40);
        else Yaz16(sahte, 2, sahte.Length);
        sahte[v6 ? 7 : 8] = Ttl(p, v6);
        var a = (byte[])adres.Clone();
        WinDivertHelperCalcChecksums(sahte, (uint)sahte.Length, a, 0);
        if (bozuk) sahte[(v6 ? 40 : (p[0] & 15) * 4) + 16] ^= 0xFF;
        yolla(sahte, a);
    }

    static readonly string[] YontemAdlari = { "Standart", "Sade", "Güçlü", "GoodbyeDPI tarzı", "Otomatik TTL" };
    static volatile int Yontem;

    // 0: her site, 1: sadece Discord, 2: sadece Roblox
    static volatile int Mod;
    static readonly string[][] ModAlanlari = {
        new string[0],
        new[] { "discord.com", "discord.gg", "discordapp.com", "discordapp.net", "discord.media" },
        new[] { "roblox.com", "rbxcdn.com", "rbx.com" }
    };

    static bool Secili(string alan)
    {
        int mod = Mod;
        if (mod == 0) return true;
        alan = alan.ToLowerInvariant();
        foreach (string s in ModAlanlari[mod])
            if (alan == s || alan.EndsWith("." + s)) return true;
        return false;
    }

    // Sunucunun SYN-ACK paketindeki TTL'den kac atlama uzakta oldugu tahmin edilir
    static readonly Dictionary<string, byte> Uzaklik = new Dictionary<string, byte>();

    static void TtlOgren(byte[] p, bool v6)
    {
        int ttl = p[v6 ? 7 : 8];
        int baslangic = ttl <= 64 ? 64 : ttl <= 128 ? 128 : 255;
        if (Uzaklik.Count > 2000) Uzaklik.Clear();
        Uzaklik[BitConverter.ToString(p, v6 ? 8 : 12, v6 ? 16 : 4)] = (byte)(baslangic - ttl);
    }

    // Sahte paketin omru: otomatik yontemde sunucuya ulasmadan bitecek kadar
    static byte Ttl(byte[] p, bool v6)
    {
        byte atlama;
        if (Yontem != 4 || !Uzaklik.TryGetValue(BitConverter.ToString(p, v6 ? 24 : 16, v6 ? 16 : 4), out atlama))
            return SahteTtl;
        return (byte)Math.Max(1, Math.Min(10, atlama - 2));
    }

    static void UdpIsle(byte[] p, byte[] adres, int ipBoy, bool v6, bool disari, Yollayici yolla)
    {
        int kaynak = Oku16(p, ipBoy);
        int hedef = Oku16(p, ipBoy + 2);
        if (disari && hedef == 443) { System.Threading.Interlocked.Increment(ref Quic); return; } // QUIC dusur
        if (v6)
        {
            if (disari && hedef == 53) Dns6Sor((byte[])p.Clone(), (byte[])adres.Clone(), yolla);
            else yolla(p, adres);
            return;
        }

        if (disari && hedef == 53)
        {
            var asil = new byte[4];
            Buffer.BlockCopy(p, 16, asil, 0, 4);
            DnsAsil[kaynak] = asil;
            Buffer.BlockCopy(DnsSunucu, 0, p, 16, 4);
            Yaz16(p, ipBoy + 2, DnsPort);
        }
        else if (!disari && kaynak == DnsPort)
        {
            byte[] asil;
            if (DnsAsil.TryGetValue(hedef, out asil))
            {
                Buffer.BlockCopy(asil, 0, p, 12, 4);
                Yaz16(p, ipBoy, 53);
            }
        }
        WinDivertHelperCalcChecksums(p, (uint)p.Length, adres, 0);
        yolla(p, adres);
    }

    // IPv6 DNS sorgusu yerine gitmez: icerigi IPv4 ile Yandex'e sorulur,
    // cevap sanki asil IPv6 sunucudan gelmis gibi bilgisayara geri verilir.
    static void Dns6Sor(byte[] p, byte[] adres, Yollayici yolla)
    {
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            var sorgu = new byte[p.Length - 48];
            Buffer.BlockCopy(p, 48, sorgu, 0, sorgu.Length);
            try
            {
                using (var udp = new System.Net.Sockets.UdpClient())
                {
                    udp.Client.ReceiveTimeout = 4000;
                    udp.Send(sorgu, sorgu.Length, new System.Net.IPEndPoint(new System.Net.IPAddress(DnsSunucu), DnsPort));
                    var kimden = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
                    byte[] cevap = udp.Receive(ref kimden);
                    byte[] paket = Dns6Cevap(p, cevap);
                    adres[10] &= 0xFD; // Outbound bitini kapat: gelen paket
                    WinDivertHelperCalcChecksums(paket, (uint)paket.Length, adres, 0);
                    yolla(paket, adres);
                }
            }
            catch (System.Net.Sockets.SocketException) { } // cevap yok, Windows tekrar sorar
        });
    }

    static byte[] Dns6Cevap(byte[] sorgu, byte[] cevap)
    {
        var p = new byte[48 + cevap.Length];
        p[0] = 0x60; p[6] = 17; p[7] = 64;
        Yaz16(p, 4, 8 + cevap.Length);
        Buffer.BlockCopy(sorgu, 24, p, 8, 16);  // kaynak = sorulan sunucu
        Buffer.BlockCopy(sorgu, 8, p, 24, 16);  // hedef = bu bilgisayar
        Yaz16(p, 40, 53);
        Yaz16(p, 42, Oku16(sorgu, 40));
        Yaz16(p, 44, 8 + cevap.Length);
        Buffer.BlockCopy(cevap, 0, p, 48, cevap.Length);
        return p;
    }

    // ClientHello icindeki sunucu adinin (SNI) paketteki yerini bulur, yoksa -1
    static int SniBul(byte[] p, int veri, out int boy)
    {
        boy = 0;
        int i = veri + 5 + 4 + 2 + 32; // kayit, handshake, surum, random
        if (i >= p.Length) return -1;
        i += 1 + p[i];                 // session id
        if (i + 2 > p.Length) return -1;
        i += 2 + Oku16(p, i);          // sifre takimlari
        if (i >= p.Length) return -1;
        i += 1 + p[i];                 // sikistirma
        i += 2;                        // uzanti toplam boyu
        while (i + 4 <= p.Length)
        {
            int tip = Oku16(p, i), n = Oku16(p, i + 2);
            if (tip == 0)
            {
                if (i + 9 > p.Length) return -1;
                int ad = Oku16(p, i + 7);
                if (ad < 1 || i + 9 + ad > p.Length) return -1;
                boy = ad;
                return i + 9;
            }
            i += 4 + n;
        }
        return -1;
    }

    static byte[] Parca(byte[] p, byte[] adres, int veri, bool v6, int basla, int adet)
    {
        var yeni = new byte[veri + adet];
        Buffer.BlockCopy(p, 0, yeni, 0, veri);
        Buffer.BlockCopy(p, veri + basla, yeni, veri, adet);

        if (v6) Yaz16(yeni, 4, yeni.Length - 40);
        else Yaz16(yeni, 2, yeni.Length);

        int tcp = v6 ? 40 : (p[0] & 15) * 4;
        uint sira = (uint)((Oku16(p, tcp + 4) << 16) | Oku16(p, tcp + 6)) + (uint)basla;
        Yaz16(yeni, tcp + 4, (int)(sira >> 16));
        Yaz16(yeni, tcp + 6, (int)(sira & 0xFFFF));

        WinDivertHelperCalcChecksums(yeni, (uint)yeni.Length, adres, 0);
        return yeni;
    }

    // Alan adi degistirilmis, TTL'i kisa kopya: DPI gorur, sunucuya ulasmaz.
    static void SahteYolla(byte[] p, byte[] adres, int veri, bool v6, int sni, int sniBoy, bool bozuk, Yollayici yolla)
    {
        var sahte = (byte[])p.Clone();
        var ad = Encoding.ASCII.GetBytes("www.w3.org");
        for (int i = 0; i < sniBoy; i++) sahte[sni + i] = ad[i % ad.Length];
        sahte[v6 ? 7 : 8] = Ttl(p, v6);
        var a = (byte[])adres.Clone();
        WinDivertHelperCalcChecksums(sahte, (uint)sahte.Length, a, 0);
        int tcp = v6 ? 40 : (p[0] & 15) * 4;
        if (bozuk) sahte[tcp + 16] ^= 0xFF;
        yolla(sahte, a);
    }

    [DllImport("WinDivert.dll", CharSet = CharSet.Ansi)]
    static extern bool WinDivertHelperCompileFilter(string filtre, int katman, IntPtr nesne, uint boyut,
                                                    IntPtr hataMetni, IntPtr hataYeri);

    // Surucu sadece bu paketleri programa verir. TCP'de yalnizca baglanti acilisindaki
    // ClientHello yakalanir; oyun trafigi programdan hic gecmez.
    static string Filtre(bool dns)
    {
        string filtre =
            "(outbound and !loopback and !impostor and tcp.DstPort == 443 and tcp.PayloadLength > 5" +
            " and tcp.Payload[0] == 0x16 and tcp.Payload[5] == 0x01)" +
            " or (outbound and !loopback and udp.DstPort == 443)" +
            // sifresiz http: yalnizca GET istekleri
            " or (outbound and !loopback and !impostor and tcp.DstPort == 80 and tcp.PayloadLength > 16" +
            " and tcp.Payload[0] == 0x47)" +
            // sunucunun uzakligini ogrenmek icin
            " or (inbound and !loopback and tcp.SrcPort == 443 and tcp.Syn and tcp.Ack)";
        if (dns)
            filtre += " or (outbound and !loopback and udp.DstPort == 53)" +
                      " or (inbound and !loopback and ip and ip.SrcAddr == 77.88.8.8 and udp.SrcPort == 1253)";
        return filtre;
    }

    // Surucu ve yonetici izni olmadan paket isleme kontrolu
    static int Test()
    {
        const string alan = "www.roblox.com";
        var tls = new List<byte> { 0x16, 3, 1, 0, 0, 1, 0, 0, 0, 3, 3 };
        tls.AddRange(new byte[32]);                          // random
        tls.Add(0);                                          // session id yok
        tls.AddRange(new byte[] { 0, 2, 0x13, 0x01, 1, 0 }); // sifre + sikistirma
        int n = alan.Length;
        tls.AddRange(new byte[] { 0, (byte)(n + 9), 0, 0, 0, (byte)(n + 5), 0, (byte)(n + 3), 0, 0, (byte)n });
        tls.AddRange(Encoding.ASCII.GetBytes(alan));
        tls[4] = (byte)(tls.Count - 5);
        tls[8] = (byte)(tls.Count - 9);

        var p = new byte[40 + tls.Count];
        p[0] = 0x45; Yaz16(p, 2, p.Length); p[8] = 64; p[9] = 6;
        p[12] = 10; p[15] = 2; p[16] = 128; p[19] = 3;
        Yaz16(p, 20, 50000); Yaz16(p, 22, 443); Yaz16(p, 26, 1000); p[32] = 0x50; p[33] = 0x18;
        tls.CopyTo(p, 40);

        var adres = new byte[80];
        adres[10] = 2; // Outbound biti (17)

        bool tamam = WinDivertHelperCompileFilter(Filtre(true), 0, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero)
                  && WinDivertHelperCompileFilter(Filtre(false), 0, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero);

        // Her yontemde: parcalar sira numarasina gore birlesince asil veri cikmali
        int[] beklenen = { 3, 2, 4, 3, 3 };
        for (int y = 0; y < 5; y++)
        {
            Yontem = y;
            var giden = new List<byte[]>();
            Isle((byte[])p.Clone(), adres, delegate(byte[] x, byte[] a) { giden.Add(x); });
            if (giden.Count != beklenen[y]) { tamam = false; continue; }

            var birlesik = new byte[tls.Count];
            int toplam = 0;
            for (int k = y == 1 ? 0 : 1; k < giden.Count; k++)
            {
                byte[] g = giden[k];
                int basla = Oku16(g, 26) - 1000, adet = g.Length - 40;
                Buffer.BlockCopy(g, 40, birlesik, basla, adet);
                toplam += adet;
                tamam &= Oku16(g, 2) == g.Length && (y == 3 || !Encoding.ASCII.GetString(g).Contains(alan));
            }
            tamam &= toplam == tls.Count
                  && Convert.ToBase64String(birlesik) == Convert.ToBase64String(tls.ToArray());
            if (y != 1)
                tamam &= giden[0][8] == SahteTtl && !Encoding.ASCII.GetString(giden[0]).Contains(alan);
        }
        // HTTP: Host adi iki pakete bolunmeli
        byte[] istek = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: www.roblox.com\r\n\r\n");
        var h = new byte[40 + istek.Length];
        Buffer.BlockCopy(p, 0, h, 0, 40);
        Yaz16(h, 2, h.Length); Yaz16(h, 22, 80);
        Buffer.BlockCopy(istek, 0, h, 40, istek.Length);
        var parcalar = new List<byte[]>();
        Isle(h, adres, delegate(byte[] x, byte[] a) { parcalar.Add(x); });
        tamam &= parcalar.Count == 2
              && !Encoding.ASCII.GetString(parcalar[0]).Contains(alan)
              && !Encoding.ASCII.GetString(parcalar[1]).Contains(alan)
              && parcalar[0].Length + parcalar[1].Length - 80 == istek.Length;

        // Alan adi ilk pakette yoksa hazir sahte paket + iki parca
        Yontem = 0;
        var kisa = new byte[60];
        Buffer.BlockCopy(p, 0, kisa, 0, 60);
        Yaz16(kisa, 2, 60);
        var uclu = new List<byte[]>();
        Isle(kisa, adres, delegate(byte[] x, byte[] a) { uclu.Add(x); });
        tamam &= uclu.Count == 3 && uclu[0][8] == SahteTtl
              && Encoding.ASCII.GetString(uclu[0]).Contains("www.w3.org");

        // Secili uygulama disindaki siteye dokunulmamali
        Yontem = 0;
        foreach (int mod in new[] { 1, 2 })
        {
            Mod = mod;
            var cikan = new List<byte[]>();
            Isle((byte[])p.Clone(), adres, delegate(byte[] x, byte[] a) { cikan.Add(x); });
            tamam &= cikan.Count == (mod == 2 ? 3 : 1);
        }
        Mod = 0;

        // Otomatik TTL: 10 atlama uzaktaki sunucu icin sahte paketin omru 8
        var synack = new byte[40];
        synack[0] = 0x45; synack[8] = 54; synack[9] = 6; synack[12] = 128; synack[15] = 3; synack[32] = 0x50;
        Isle(synack, new byte[80], delegate(byte[] x, byte[] a) { });
        Yontem = 4;
        var otomatik = new List<byte[]>();
        Isle((byte[])p.Clone(), adres, delegate(byte[] x, byte[] a) { otomatik.Add(x); });
        tamam &= otomatik.Count == 3 && otomatik[0][8] == 8;
        Yontem = 0;

        // IPv6 DNS cevabi: adresler ve portlar ters cevrilmeli
        var s6 = new byte[52];
        s6[0] = 0x60; s6[23] = 1; s6[39] = 2; Yaz16(s6, 40, 50001); Yaz16(s6, 42, 53);
        byte[] c6 = Dns6Cevap(s6, new byte[] { 1, 2, 3 });
        tamam &= c6.Length == 51 && c6[23] == 2 && c6[39] == 1
              && Oku16(c6, 40) == 53 && Oku16(c6, 42) == 50001 && Oku16(c6, 4) == 11 && c6[50] == 3;
        return tamam ? 0 : 1;
    }
}
