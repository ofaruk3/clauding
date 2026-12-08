using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;

namespace Clauding;

/// <summary>
/// Notification panel: what a Claude wants to show you (images, a video, a link, a file, a note) as cards, the jobs
/// each Claude runs as progress rings, and the day's finished jobs as a constellation, on the edge of a display.
///
/// Anything can feed it by dropping a JSON file into %APPDATA%\Clauding\notify\inbox\ (write name.tmp, then rename
/// it to name.json). One event per file:
///   {"olay":"not", "id"?, "seviye":"bak"|"bilgi", "tur":"gorsel"|"video"|"link"|"dosya"|"metin", "oturum", "baslik",
///    "metin", "gorseller":[path or https url...], "video":path, "link":url, "dosya":path}
///      bak = opens the panel (unless turned off or a full-screen app is in front); bilgi = only counts on the handle
///   {"olay":"gorev", "id", "oturum", "baslik", "yuzde":0-100|null, "adim", "adimlar", "alt", "bitti":true|false}
///      same id updates the job; bitti turns it into a star
///   {"olay":"sil", "id"}   {"olay":"temizle"}   {"olay":"ac"}   {"olay":"kapat"}
/// State (today's stars, cards, running jobs) is kept in notify\state.json.
/// </summary>
sealed class Bildirimler : IDisposable
{
    public static string Klasor => Path.Combine(Ayarlar.Klasoru, "notify");
    public static string GelenKutusu => Path.Combine(Klasor, "inbox");
    /// <summary>Heartbeat: touched while the panel runs, so writers (goster.py) know someone is reading the inbox.</summary>
    public static string NabizDosyasi => Path.Combine(Klasor, "alive");
    static string DurumYolu => Path.Combine(Klasor, "state.json");
    const int NotSiniri = 50;
    static readonly TimeSpan GorevOmru = TimeSpan.FromHours(2);

    readonly Ayarlar ayar;
    readonly Action ayarKaydet;
    readonly BildirimPaneli panel;
    FileSystemWatcher? izleyici;
    volatile bool gelenVar = true;
    readonly System.Windows.Forms.Timer tik = new() { Interval = 250 };
    readonly System.Windows.Forms.Timer kaydetZ = new() { Interval = 800 };
    DateTime sonTarama, sonBakim;
    Durum d;
    bool calisiyor;

    sealed class Durum
    {
        public string Gun { get; set; } = "";
        public int Okunmamis { get; set; }
        public List<JsonObject> Notlar { get; set; } = new();
        public List<JsonObject> Gorevler { get; set; } = new();
        public List<JsonObject> Yildizlar { get; set; } = new();
    }

    /// <param name="ayarKaydet">saves settings (the handle's place); the --notify-panel test run keeps it in memory only</param>
    public Bildirimler(Ayarlar ayar, Action? ayarKaydet = null)
    {
        this.ayar = ayar;
        this.ayarKaydet = ayarKaydet ?? (() => { });
        d = Yukle();
        panel = new BildirimPaneli(ayar);
        panel.Hazir += () => panel.Gonder(DurumMesaji());
        panel.Mesaj += SayfaMesaji;
        panel.Acildi += () => { if (d.Okunmamis != 0) { d.Okunmamis = 0; KaydetIste(); } };
        panel.Kapandi += TutamacGuncelle;
        tik.Tick += (_, _) => Tik();
        kaydetZ.Tick += (_, _) => { kaydetZ.Stop(); Kaydet(); };
        Application.ApplicationExit += (_, _) => { if (kaydetZ.Enabled) { kaydetZ.Stop(); Kaydet(); } Nabiz(false); };
        if (ayar.BildirimPaneli) Baslat();
    }

    public bool Acik => panel.Acik;

    void Baslat()
    {
        if (calisiyor) return;
        calisiyor = true;
        try
        {
            Directory.CreateDirectory(GelenKutusu);
            // leftovers from a long time ago (Clauding was closed) are not news any more
            foreach (var f in Directory.GetFiles(GelenKutusu))
                try { if (DateTime.Now - File.GetLastWriteTime(f) > TimeSpan.FromHours(6)) File.Delete(f); } catch { }
            izleyici = new FileSystemWatcher(GelenKutusu, "*.json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
            izleyici.Created += (_, _) => gelenVar = true;
            izleyici.Renamed += (_, _) => gelenVar = true;
            izleyici.Changed += (_, _) => gelenVar = true;
            izleyici.EnableRaisingEvents = true;
        }
        catch (Exception e) { Kayit.Yaz("notify: inbox watcher failed, polling only: " + e.Message); }
        gelenVar = true;
        Nabiz(true);
        tik.Start();
        panel.Baslat();
        TutamacGuncelle();
    }

    void Durdur()
    {
        if (!calisiyor) return;
        calisiyor = false;
        Nabiz(false);
        tik.Stop();
        izleyici?.Dispose(); izleyici = null;
        panel.Durdur();
    }

    /// <summary>Settings changed (on/off, display, edge, language...).</summary>
    public void AyarDegisti()
    {
        if (!ayar.BildirimPaneli) { Durdur(); return; }
        Baslat();
        panel.Gonder(DurumMesaji());
        panel.Yerlestir();
        TutamacGuncelle();
    }

    /// <summary>Shortcut / tray: open or close.</summary>
    public void Degistir()
    {
        if (!ayar.BildirimPaneli) { ayar.BildirimPaneli = true; ayarKaydet(); Baslat(); }
        panel.Degistir();
    }

    // ---------- every 250 ms ----------

    void Tik()
    {
        var simdi = DateTime.Now;
        if (gelenVar || simdi - sonTarama > TimeSpan.FromSeconds(4)) { gelenVar = false; sonTarama = simdi; GelenleriOku(); }
        if (simdi - sonBakim > TimeSpan.FromSeconds(30)) { sonBakim = simdi; Bakim(); Nabiz(true); }
        panel.Denetle();
    }

    void GelenleriOku()
    {
        string[] dosyalar;
        try { dosyalar = Directory.GetFiles(GelenKutusu, "*.json"); } catch { return; }
        Array.Sort(dosyalar, StringComparer.Ordinal); // writers name files by time
        foreach (var f in dosyalar)
        {
            string metin;
            try { metin = File.ReadAllText(f); File.Delete(f); }
            catch (IOException) { continue; } // still being written: next round
            catch (Exception e) { Kayit.Yaz($"notify: could not take {Path.GetFileName(f)}: {e.Message}"); continue; }
            try
            {
                if (JsonNode.Parse(metin.TrimStart('﻿')) is JsonObject o) Isle(o);
            }
            catch (Exception e) { Kayit.Yaz($"notify: bad event {Path.GetFileName(f)}: {e.Message}"); }
        }
    }

    /// <summary>New day: yesterday's stars go; jobs nobody updated for 2 hours are dropped.</summary>
    static void Nabiz(bool canli)
    {
        try
        {
            if (canli) File.WriteAllText(NabizDosyasi, Environment.ProcessId.ToString());
            else if (File.Exists(NabizDosyasi)) File.Delete(NabizDosyasi);
        }
        catch { }
    }

    void Bakim()
    {
        var bugun = Bugun();
        if (d.Gun != bugun)
        {
            d.Gun = bugun;
            if (d.Yildizlar.Count > 0) { d.Yildizlar.Clear(); panel.Gonder(new { t = "yeniGun" }); }
            KaydetIste();
        }
        long sinir = Ms(DateTime.Now - GorevOmru);
        foreach (var g in d.Gorevler.Where(g => Sayi(g, "son") < sinir).ToList())
        {
            d.Gorevler.Remove(g);
            panel.Gonder(new { t = "gorevSil", id = Yazi(g, "id") });
            KaydetIste();
        }
        TutamacGuncelle();
    }

    // ---------- events from the inbox ----------

    public void Isle(JsonObject o)
    {
        switch (Yazi(o, "olay"))
        {
            case "not": NotEkle(o); break;
            case "gorev": GorevAl(o); break;
            case "sil": Sil(Yazi(o, "id") ?? ""); break;
            case "temizle": Temizle(); break;
            case "ac": panel.Ac(oto: false); break;
            case "kapat": panel.Kapat(); break;
        }
    }

    void NotEkle(JsonObject o)
    {
        var id = Yazi(o, "id") is { Length: > 0 } i ? i : "n" + Guid.NewGuid().ToString("N")[..10];
        var tur = Yazi(o, "tur") ?? "metin";
        var n = new JsonObject
        {
            ["id"] = id,
            ["seviye"] = Yazi(o, "seviye") == "bilgi" ? "bilgi" : "bak",
            ["oturum"] = Yazi(o, "oturum") ?? "Claude",
            ["baslik"] = Kisalt(Yazi(o, "baslik") ?? "", 200),
            ["metin"] = Kisalt(Yazi(o, "metin") ?? "", 2000),
            ["zaman"] = Ms(DateTime.Now),
            ["goruldu"] = false,
            ["sonra"] = false,
        };
        switch (tur)
        {
            case "gorsel":
                var liste = new JsonArray();
                if (o["gorseller"] is JsonArray a)
                    foreach (var x in a)
                        if (Medya(x is JsonValue v && v.TryGetValue<string>(out var s) ? s : x is JsonObject xo ? Yazi(xo, "yol") : null) is { } m) liste.Add(m);
                if (liste.Count == 0) tur = "metin"; else n["gorseller"] = liste;
                break;
            case "video":
                if (Medya(Yazi(o, "video")) is { } vid) n["video"] = vid; else tur = "metin";
                break;
            case "link":
                var link = Yazi(o, "link");
                if (link != null && (link.StartsWith("https://") || link.StartsWith("http://"))) n["link"] = link; else tur = "metin";
                break;
            case "dosya":
                var yol = Yazi(o, "dosya");
                if (!string.IsNullOrWhiteSpace(yol)) n["dosya"] = new JsonObject { ["ad"] = Path.GetFileName(yol.TrimEnd('\\', '/')), ["yol"] = yol }; else tur = "metin";
                break;
            default: tur = "metin"; break;
        }
        n["tur"] = tur;
        if (Yazi(n, "baslik") == "" && Yazi(n, "metin") == "" && tur == "metin") return;

        int eski = d.Notlar.FindIndex(x => Yazi(x, "id") == id);
        if (eski >= 0) d.Notlar[eski] = n; else d.Notlar.Add(n);
        while (d.Notlar.Count > NotSiniri)
        {
            var at = d.Notlar.FirstOrDefault(x => x["sonra"]?.GetValue<bool>() != true) ?? d.Notlar[0];
            d.Notlar.Remove(at);
            panel.Gonder(new { t = "notSil", id = Yazi(at, "id") });
        }
        if (!panel.Acik) d.Okunmamis++;
        panel.Gonder(new { t = "not", n });
        if (Yazi(n, "seviye") == "bak" && ayar.BildirimOtoAc) panel.Ac(oto: true);
        KaydetIste();
        TutamacGuncelle();
    }

    void GorevAl(JsonObject o)
    {
        var id = Yazi(o, "id");
        if (string.IsNullOrEmpty(id)) return;
        var simdi = DateTime.Now;
        var g = d.Gorevler.FirstOrDefault(x => Yazi(x, "id") == id);
        bool yeni = g == null;
        g ??= new JsonObject { ["id"] = id, ["bas"] = Ms(simdi), ["baslik"] = "", ["oturum"] = "Claude" };
        foreach (var k in new[] { "oturum", "baslik", "alt" })
            if (o.ContainsKey(k)) g[k] = Kisalt(Yazi(o, k) ?? "", 160);
        if (o.ContainsKey("yuzde")) g["yuzde"] = o["yuzde"] is JsonValue y && y.TryGetValue<double>(out var yz) ? Math.Clamp(yz, 0, 100) : null;
        foreach (var k in new[] { "adim", "adimlar" })
            if (o[k] is JsonValue v && v.TryGetValue<double>(out var s)) g[k] = Math.Max(0, (int)s);
        g["son"] = Ms(simdi);
        bool bitti = o["bitti"] is JsonValue b && b.TryGetValue<bool>(out var bb) && bb;
        if (bitti)
        {
            g["bitti"] = true;
            double dk = Math.Max(1, (Ms(simdi) - Sayi(g, "bas")) / 60000.0);
            g["sure"] = Math.Round(dk, 1);
            g["saat"] = simdi.ToString("HH:mm");
            d.Gorevler.Remove(g);
            d.Yildizlar.Add(new JsonObject { ["baslik"] = Yazi(g, "baslik"), ["oturum"] = Yazi(g, "oturum"), ["sure"] = g["sure"]!.DeepClone(), ["saat"] = g["saat"]!.DeepClone() });
        }
        else if (yeni) d.Gorevler.Add(g);
        panel.Gonder(new { t = "gorev", g });
        KaydetIste();
        TutamacGuncelle();
    }

    void Sil(string id)
    {
        if (d.Notlar.RemoveAll(x => Yazi(x, "id") == id) > 0) panel.Gonder(new { t = "notSil", id });
        if (d.Gorevler.RemoveAll(x => Yazi(x, "id") == id) > 0) panel.Gonder(new { t = "gorevSil", id });
        KaydetIste();
        TutamacGuncelle();
    }

    /// <summary>Clear the cards and the running jobs (the day's stars stay).</summary>
    public void Temizle()
    {
        d.Notlar.Clear(); d.Gorevler.Clear(); d.Okunmamis = 0;
        panel.Gonder(DurumMesaji());
        KaydetIste();
        TutamacGuncelle();
    }

    /// <summary>Settings → Try it: a card that opens the panel and a short job that turns into a star.</summary>
    public void Dene()
    {
        if (!ayar.BildirimPaneli) { ayar.BildirimPaneli = true; ayarKaydet(); Baslat(); }
        bool tr = ayar.EtkinDil == "tr";
        string id = "dene-" + DateTime.Now.ToString("HHmmss");
        Isle(new JsonObject
        {
            ["olay"] = "not", ["seviye"] = "bak", ["tur"] = "metin", ["oturum"] = "Clauding",
            ["baslik"] = tr ? "Bildirim paneli çalışıyor" : "The notification panel works",
            ["metin"] = tr ? "Claude bir şey göstermek istediğinde buraya kart olarak düşer. Kaydırınca kaybolur, tekerleğe basınca sonraya kalır."
                           : "When Claude wants to show you something it lands here as a card. Swipe it away, or middle-click to keep it for later.",
        });
        int adim = 0;
        void Gorev(bool bitti) => Isle(new JsonObject
        {
            ["olay"] = "gorev", ["id"] = id, ["oturum"] = "Clauding", ["baslik"] = tr ? "Deneme işi" : "Test job",
            ["adim"] = adim, ["adimlar"] = 4, ["alt"] = tr ? "4 adımda yıldız olur" : "becomes a star in 4 steps", ["bitti"] = bitti,
        });
        Gorev(false);
        var z = new System.Windows.Forms.Timer { Interval = 1400 };
        z.Tick += (_, _) =>
        {
            adim++;
            if (adim >= 4) { z.Stop(); z.Dispose(); Gorev(true); }
            else Gorev(false);
        };
        z.Start();
    }

    // ---------- messages from the page ----------

    void SayfaMesaji(JsonElement m)
    {
        string? Id() => m.TryGetProperty("id", out var v) ? v.GetString() : null;
        switch (m.GetProperty("t").GetString())
        {
            case "ac": panel.Ac(oto: false); break;
            case "kapat": panel.Kapat(); break;
            case "kayBasladi": panel.KayBasladi(); break;
            case "kayIsaret": panel.KayIsaret(m.GetProperty("y").GetDouble()); break;
            case "tutamacYer": ayar.BildirimTutamacKonum = Math.Clamp(m.GetProperty("oran").GetDouble(), 0, 1); ayarKaydet(); break;
            case "panelBoy": panel.PanelBoy(m.GetProperty("y").GetDouble(), m.GetProperty("h").GetDouble()); break;
            case "ipucu":
                panel.Ipucu(m.TryGetProperty("v", out var iv) && iv.GetBoolean()
                    ? new RectangleF((float)m.GetProperty("x").GetDouble(), (float)m.GetProperty("y").GetDouble(), (float)m.GetProperty("w").GetDouble(), (float)m.GetProperty("h").GetDouble())
                    : null);
                break;
            case "genis": panel.Genis(m.TryGetProperty("v", out var gv) && gv.GetBoolean()); break;
            case "tutamacBoy":
                if (m.TryGetProperty("h", out var h) && h.ValueKind == JsonValueKind.Number)
                    panel.TutamacBoy(h.GetDouble(), m.TryGetProperty("y", out var ty) && ty.ValueKind == JsonValueKind.Number ? ty.GetDouble() : -1);
                break;
            case "notKaldir": { var id = Id(); if (d.Notlar.RemoveAll(x => Yazi(x, "id") == id) > 0) KaydetIste(); break; }
            case "sonra": { var n = d.Notlar.FirstOrDefault(x => Yazi(x, "id") == Id()); if (n != null) { n["sonra"] = m.GetProperty("v").GetBoolean(); KaydetIste(); } break; }
            case "goruldu": { var n = d.Notlar.FirstOrDefault(x => Yazi(x, "id") == Id()); if (n != null) { n["goruldu"] = true; KaydetIste(); } break; }
            case "dosya": DosyaAc(m.TryGetProperty("yol", out var y) ? y.GetString() : null, m.TryGetProperty("sec", out var s) && s.GetBoolean()); break;
            case "adres":
            {
                var url = m.TryGetProperty("url", out var u) ? u.GetString() : null;
                if (url != null && (url.StartsWith("https://") || url.StartsWith("http://")))
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
                break;
            }
        }
    }

    // opening a file from a card runs it with its default app: only for things that are shown, never programs
    static readonly HashSet<string> Acilabilir = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".avif", ".svg", ".mp4", ".mov", ".webm", ".mkv", ".m4v", ".avi",
        ".mp3", ".wav", ".m4a", ".flac", ".ogg", ".pdf", ".txt", ".md", ".html", ".htm", ".json", ".csv", ".glb", ".gltf", ".stl", ".3mf", ".obj", ".fbx", ".blend",
    };

    void DosyaAc(string? yol, bool sec)
    {
        if (string.IsNullOrWhiteSpace(yol) || !(File.Exists(yol) || Directory.Exists(yol))) { panel.Gonder(new { t = "toast", k = "yok" }); return; }
        try
        {
            if (sec || Directory.Exists(yol) || !Acilabilir.Contains(Path.GetExtension(yol)))
                Process.Start("explorer.exe", Directory.Exists(yol) ? $"\"{yol}\"" : $"/select,\"{yol}\"");
            else Process.Start(new ProcessStartInfo(yol) { UseShellExecute = true });
        }
        catch (Exception e) { Kayit.Yaz("notify: could not open a file: " + e.Message); }
    }

    // ---------- state ----------

    object DurumMesaji() => new
    {
        t = "durum", dil = ayar.EtkinDil, kenar = ayar.BildirimKenar == "sol" ? "sol" : "sag", acik = panel.Acik, tutamacOran = ayar.BildirimTutamacKonum,
        gorevler = d.Gorevler, notlar = d.Notlar, yildizlar = d.Yildizlar, okunmamis = d.Okunmamis,
    };

    /// <summary>Show the handle on the edge always, or only while there is something on it (setting).</summary>
    void TutamacGuncelle()
    {
        bool gerekli = ayar.BildirimTutamac != "gerekince" || d.Gorevler.Count > 0 || d.Okunmamis > 0;
        panel.TutamacGerekli(calisiyor && gerekli);
    }

    static Durum Yukle()
    {
        try
        {
            if (File.Exists(DurumYolu))
            {
                var s = JsonSerializer.Deserialize<Durum>(File.ReadAllText(DurumYolu)) ?? new Durum();
                if (s.Gun != Bugun()) { s.Gun = Bugun(); s.Yildizlar.Clear(); }
                long sinir = Ms(DateTime.Now - GorevOmru);
                s.Gorevler.RemoveAll(g => Sayi(g, "son") < sinir);
                return s;
            }
        }
        catch (Exception e) { Kayit.Yaz("notify: state could not be read: " + e.Message); }
        return new Durum { Gun = Bugun() };
    }

    void KaydetIste() { kaydetZ.Stop(); kaydetZ.Start(); }

    void Kaydet()
    {
        try
        {
            Directory.CreateDirectory(Klasor);
            var gecici = DurumYolu + ".tmp";
            File.WriteAllText(gecici, JsonSerializer.Serialize(d));
            File.Move(gecici, DurumYolu, true);
        }
        catch (Exception e) { Kayit.Yaz("notify: state could not be saved: " + e.Message); }
    }

    public void Dispose()
    {
        if (kaydetZ.Enabled) { kaydetZ.Stop(); Kaydet(); }
        Durdur();
        panel.Dispose();
    }

    // ---------- helpers ----------

    /// <summary>A local file → a URL the page can load (each drive is served as https://c.disk.local/...). http(s) passes as is.</summary>
    JsonObject? Medya(string? yol)
    {
        if (string.IsNullOrWhiteSpace(yol)) return null;
        if (yol.StartsWith("https://") || yol.StartsWith("http://")) return new JsonObject { ["url"] = yol, ["yol"] = "" };
        try
        {
            var tam = Path.GetFullPath(yol);
            if (tam.Length < 4 || tam[1] != ':' || !char.IsAsciiLetter(tam[0]) || !File.Exists(tam)) return null;
            var harf = char.ToLowerInvariant(tam[0]);
            panel.SurucuEkle(harf);
            var yolu = string.Join('/', tam[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));
            return new JsonObject { ["url"] = $"https://{harf}.disk.local/{yolu}", ["yol"] = tam };
        }
        catch { return null; }
    }

    static string? Yazi(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static long Sayi(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<long>(out var s) ? s : o[k] is JsonValue w && w.TryGetValue<double>(out var x) ? (long)x : 0;
    static long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();
    static string Bugun() => DateTime.Now.ToString("yyyy-MM-dd");
    static string Kisalt(string s, int n) => s.Length <= n ? s : s[..n];
}

/// <summary>
/// The panel window: topmost, never takes focus (you keep typing in your terminal), docked to the chosen display's
/// left or right edge. Closed = a slim handle on the edge (running jobs' rings + unread count). Open = the panel,
/// sliding out of the edge; the window itself never leaves its display (the slide is a region reveal plus the page
/// moving the panel by the same curve), so nothing spills onto the neighbouring display. While a picture or video
/// is viewed big, the window covers the display's work area.
/// </summary>
sealed class BildirimPaneli : WebPencere
{
    const int PanelCss = 404, TutamacCss = 40, BoslukCss = 10; // CSS px
    const int AcilisMs = 420, KapanisMs = 300;

    readonly Ayarlar ayar;
    volatile bool animVar; int animKare; // a slide is running (frames come from a timing thread, see AnimBaslat)
    readonly System.Windows.Forms.Timer bekleZ = new() { Interval = 150 };
    readonly System.Windows.Forms.Timer gosterZ = new() { Interval = 90 };
    readonly System.Windows.Forms.Timer genisZ = new() { Interval = 8 };
    readonly System.Windows.Forms.Timer kayZ = new() { Interval = 8 };
    readonly HashSet<char> suruculer = new();
    CoreWebView2? cw;
    readonly N.LowLevelProc fareCb;
    IntPtr fareKanca, oncekiOn;

    enum Kip { Kapali, Panel, Genis }
    Kip kip = Kip.Kapali;
    bool aciliyor, kapaniyor, calisiyor, tutamacGerekli, tamEkran;
    DateTime animBas, acilis, fareCikis = DateTime.MaxValue, disariKapanis, sonTamEkranBakisi;
    bool otoAcildi, fareGeldi;
    double tutamacCssH = 40, tutamacCssY = -1; // where the page drew the handle (CSS px), -1 = centred
    double panelCssY, panelCssH = -1;          // the open panel's rectangle in the window (CSS px; it grows with its content)
    RectangleF? ipucuCss;                      // the hover box next to the handle, while it shows

    public event Action? Acildi, Kapandi;

    public BildirimPaneli(Ayarlar ayar) : base("bildirim/index.html", false)
    {
        this.ayar = ayar;
        Text = "Clauding notifications";
        // what a resizing WebView2 shows before it has drawn the new size: the viewer's dark ground (see Genis)
        BackColor = Color.FromArgb(9, 8, 10);
        web.DefaultBackgroundColor = BackColor;
        bekleZ.Tick += (_, _) => KayBasladi();
        gosterZ.Tick += (_, _) => { gosterZ.Stop(); if (kip == Kip.Kapali && !kapaniyor) TutamacBolgesi(); };
        genisZ.Tick += (_, _) => GenisDenetle();
        kayZ.Tick += (_, _) => KayDenetle();
        fareCb = FareKanca;
        SystemEvents_Bagla();
    }

    public bool Acik => kip != Kip.Kapali && !kapaniyor;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_NOACTIVATE | N.WS_EX_TOPMOST;
            cp.ClassStyle &= ~0x00020000; // no CS_DROPSHADOW: it would outline the whole window while only the handle shows
            return cp;
        }
    }

    protected override void WebKur(CoreWebView2 c)
    {
        cw = c;
        foreach (var dr in DriveInfo.GetDrives()) if (dr.Name.Length >= 2 && char.IsAsciiLetter(dr.Name[0])) SurucuEkle(dr.Name[0]);
    }

    /// <summary>Serve drive X: as https://x.disk.local/ so cards can show local pictures and videos.</summary>
    public void SurucuEkle(char harf)
    {
        harf = char.ToLowerInvariant(harf);
        if (cw == null || !suruculer.Add(harf)) return;
        try { cw.SetVirtualHostNameToFolderMapping($"{harf}.disk.local", $"{char.ToUpperInvariant(harf)}:\\", CoreWebView2HostResourceAccessKind.Allow); }
        catch { suruculer.Remove(harf); }
    }

    public void Baslat() { calisiyor = true; TutamacYenile(); }

    public void Durdur()
    {
        calisiyor = false;
        AnimDurdur(); KancaKaldir();
        if (kip != Kip.Kapali) { kip = Kip.Kapali; aciliyor = kapaniyor = false; Gonder(new { t = "mod", v = "kapali" }); }
        Hide();
    }

    public void TutamacGerekli(bool v) { if (tutamacGerekli != v) { tutamacGerekli = v; TutamacYenile(); } }

    // ---------- where ----------

    Screen Ekran() => Screen.AllScreens.FirstOrDefault(s => s.DeviceName == ayar.BildirimEkran) ?? Screen.PrimaryScreen ?? Screen.AllScreens[0];
    bool Sagda => ayar.BildirimKenar != "sol";

    static double Olcek(Screen s)
    {
        try
        {
            var m = MonitorFromPoint(new N.POINT { X = s.Bounds.X + s.Bounds.Width / 2, Y = s.Bounds.Y + s.Bounds.Height / 2 }, 2);
            if (GetDpiForMonitor(m, 0, out uint dx, out _) == 0 && dx > 0) return dx / 96.0;
        }
        catch { }
        return 1;
    }

    Rectangle PanelYeri()
    {
        var e = Ekran(); var a = e.WorkingArea; double k = Olcek(e);
        int w = (int)Math.Round(PanelCss * k), m = (int)Math.Round(BoslukCss * k);
        return new Rectangle(Sagda ? a.Right - m - w : a.Left + m, a.Top + m, w, a.Height - 2 * m);
    }

    /// <summary>Closed: the same window pushed out by the gap, so the handle sits on the display's edge
    /// (the open panel keeps its gap). Only a move, never a resize: the page does not repaint.</summary>
    Rectangle KapaliYeri()
    {
        var p = PanelYeri(); var a = Ekran().WorkingArea;
        p.X = Sagda ? a.Right - p.Width : a.Left;
        return p;
    }

    /// <summary>
    /// The window always has the panel's size; closed, only the handle's part of it is shown (a region), so opening
    /// never has to resize the page (a resize makes WebView2 repaint late and the slide would be lost).
    /// Square on the docked side, rounded inside.
    /// </summary>
    void TutamacBolgesi()
    {
        double k = Olcek(Ekran());
        int w = (int)Math.Round(TutamacCss * k), h = (int)Math.Ceiling(tutamacCssH * k), r = (int)Math.Round(10 * k);
        int y = tutamacCssY >= 0 ? (int)Math.Floor(tutamacCssY * k) : (Height - h) / 2;
        int x = Sagda ? Width - w : 0;
        var hr = Sagda ? CreateRoundRectRgn(x, y, x + w + 2 * r, y + h + 1, 2 * r, 2 * r) : CreateRoundRectRgn(x - 2 * r, y, x + w + 1, y + h + 1, 2 * r, 2 * r);
        var yeni = Region.FromHrgn(hr);
        DeleteObject(hr);
        if (ipucuCss is { } ip)
        {
            int ix = (int)Math.Floor(ip.X * k), iy = (int)Math.Floor(ip.Y * k), iw = (int)Math.Ceiling(ip.Width * k), ih = (int)Math.Ceiling(ip.Height * k);
            var ir = CreateRoundRectRgn(ix, iy, ix + iw + 1, iy + ih + 1, 2 * r, 2 * r);
            using (var ek = Region.FromHrgn(ir)) yeni.Union(ek);
            DeleteObject(ir);
        }
        var eski = Region;
        Region = yeni;
        eski?.Dispose();
        Cerceve(false);
    }

    /// <summary>Display or edge setting changed, or the displays did.</summary>
    public void Yerlestir()
    {
        Gonder(GenisYeri());
        if (kip == Kip.Panel && !aciliyor && !kapaniyor) Bounds = PanelYeri();
        else if (kip == Kip.Genis) Bounds = Ekran().WorkingArea;
        else if (kip == Kip.Kapali && !kapaniyor) { if (Visible) Bounds = KapaliYeri(); TutamacYenile(); }
    }

    void SystemEvents_Bagla() => Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => { if (!IsDisposed) BeginInvoke(Yerlestir); };

    /// <summary>The page shows (or hides) the hover box beside the handle: show that part of the window too.</summary>
    public void Ipucu(RectangleF? r)
    {
        ipucuCss = r;
        if (kip == Kip.Kapali && Visible && !kapaniyor && !gosterZ.Enabled) TutamacBolgesi();
    }

    /// <summary>The open panel's rectangle changed (a card came or went): clip the window to it.</summary>
    public void PanelBoy(double y, double h)
    {
        panelCssY = Math.Max(0, y); panelCssH = h;
        if (kip == Kip.Panel && !aciliyor && !kapaniyor) Gorunen(Width);
    }

    /// <summary>The panel's rectangle in window pixels (whole window until the page has said).</summary>
    Rectangle PanelIci() => PanelIci(Size);
    Rectangle PanelIci(Size s)
    {
        if (panelCssH <= 0) return new Rectangle(0, 0, s.Width, s.Height);
        double k = Olcek(Ekran());
        int y = (int)Math.Round(panelCssY * k), h = Math.Min(s.Height - y, (int)Math.Ceiling(panelCssH * k));
        return new Rectangle(0, y, s.Width, Math.Max(1, h));
    }

    Rectangle PanelEkrani() { var p = PanelIci(); p.Offset(Location); return p; }

    /// <summary>The open panel on the screen, whatever size the window has right now (the viewer makes it bigger).</summary>
    Rectangle PanelEkranYeri() { var p = PanelYeri(); var i = PanelIci(p.Size); i.Offset(p.Location); return i; }

    public void TutamacBoy(double h, double y)
    {
        tutamacCssH = Math.Max(24, h); tutamacCssY = y;
        if (kip == Kip.Kapali && Visible && !kapaniyor && !gosterZ.Enabled) TutamacBolgesi();
    }

    void TutamacYenile()
    {
        if (kip != Kip.Kapali || kapaniyor) return;
        if (calisiyor && tutamacGerekli && !tamEkran)
        {
            if (!Visible) { Bolge(Rectangle.Empty); Bounds = KapaliYeri(); Show(); gosterZ.Stop(); gosterZ.Start(); }
            else if (!gosterZ.Enabled) TutamacBolgesi();
        }
        else if (Visible) Hide();
    }

    // ---------- open / close ----------

    public void Degistir()
    {
        if (Acik) { Kapat(); return; }
        if ((DateTime.Now - disariKapanis).TotalMilliseconds < 400) return; // the click that just closed it was on the button that toggles it
        Ac(oto: false);
    }

    public void Ac(bool oto)
    {
        if (!calisiyor) return;
        if (Acik)
        {
            if (!oto) otoAcildi = false;            // opened by hand now: stays until you close it
            else if (otoAcildi) acilis = DateTime.Now; // another card arrived: give it the full time again
            return;
        }
        if (oto && tamEkran) return; // a game or a full-screen video is in front: only the handle's counter goes up
        AnimDurdur(); kapaniyor = false; gosterZ.Stop(); ipucuCss = null;
        kip = Kip.Panel; aciliyor = true;
        otoAcildi = oto; fareGeldi = false; fareCikis = DateTime.MaxValue; acilis = DateTime.Now;
        Bolge(Rectangle.Empty);
        var yer = PanelYeri();
        if (Bounds != yer) Bounds = yer;
        if (!Visible) Show();
        N.SetWindowPos(Handle, new IntPtr(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0, N.SWP_NOMOVE | N.SWP_NOSIZE | N.SWP_NOACTIVATE);
        Gonder(GenisYeri());
        Gonder(new { t = "mod", v = "acik" });
        Gonder(new { t = "kay", v = "gir", ms = AcilisMs });
        bekleZ.Stop(); kayNokta = null; kayBaslatildi = false; kayIstek = DateTime.Now; kayZ.Stop(); kayZ.Start();
        KancaKur();
        Acildi?.Invoke();
    }

    // The page's frames reach the screen 30-50 ms after it draws them (and its first open frame is heavy: images, blurs,
    // the sky), so a region opened on the page's word used to run ahead of what was on screen: 40-50 ms of an empty dark
    // panel sliding in (measured 2026-12-08). Both starts are now read off the screen: the page draws the panel in place
    // with a tiny marker in the window's docked edge column and says where (kayIsaret); a 2 px strip of the window shows
    // just that. Marker on screen = the panel is drawn: kayBasla, the page starts its slide and drops the marker.
    // Marker gone from the screen = the slide's first frame is there: the region starts the same curve from that moment.
    Point? kayNokta; DateTime kayIstek; bool kayBaslatildi;

    public void KayIsaret(double y)
    {
        if (!aciliyor || animVar) return;
        double k = Olcek(Ekran());
        int n = Math.Max(1, (int)Math.Round(2 * k)), yy = (int)Math.Round(y * k), x = Sagda ? Width - n : 0;
        Bolge(new Rectangle(x, yy, n, (int)Math.Ceiling(6 * k)));
        kayNokta = new Point(Left + x + n / 2, Top + yy + (int)Math.Round(3 * k));
    }

    void KayDenetle()
    {
        if (!aciliyor || animVar) { kayZ.Stop(); return; }
        double ms = (DateTime.Now - kayIstek).TotalMilliseconds;
        if (!kayBaslatildi)
        {
            if (ms < 400 && !(kayNokta is { } p && EkrandaIsaret(p))) return; // never stuck closed
            kayBaslatildi = true; kayIstek = DateTime.Now;
            Gonder(new { t = "kayBasla" });
            return;
        }
        if (ms < 300 && kayNokta is { } q && EkrandaIsaret(q)) return;
        KayBasladi();
    }

    /// <summary>The screen shows the page's marker colour at p (see .genis-isaret / .kay-isaret in bildirim.css).</summary>
    bool EkrandaIsaret(Point p)
    {
        try
        {
            using (var g = Graphics.FromImage(isaretBmp)) g.CopyFromScreen(p, Point.Empty, new Size(1, 1));
            var c = isaretBmp.GetPixel(0, 0);
            return Math.Abs(c.R - IsaretRengi.R) <= 3 && Math.Abs(c.G - IsaretRengi.G) <= 3 && Math.Abs(c.B - IsaretRengi.B) <= 3;
        }
        catch { return false; }
    }

    /// <summary>The page started sliding the panel in: reveal the window by the same curve, a hair behind it.</summary>
    public void KayBasladi()
    {
        bekleZ.Stop(); kayZ.Stop();
        if (!aciliyor || animVar) return;
        animBas = DateTime.Now; AnimBaslat();
    }

    public void Kapat()
    {
        if (kip == Kip.Kapali || kapaniyor) return;
        if (kip == Kip.Genis) Genis(false);
        KancaKaldir();
        bekleZ.Stop();
        aciliyor = false; kapaniyor = true;
        animBas = DateTime.Now; AnimBaslat(); // closing: the region leads, the page follows
        Gonder(new { t = "kay", v = "cik", ms = KapanisMs });
    }

    void Kare()
    {
        double sure = aciliyor ? AcilisMs : KapanisMs;
        double gecen = (DateTime.Now - animBas).TotalMilliseconds - (aciliyor ? 8 : 0); // opening: a hair behind what is on screen
        double p = Math.Clamp(gecen / sure, 0, 1);
        double oran = aciliyor ? 1 - Math.Pow(1 - p, 4) : 1 - p * p * p; // quart out / cubic in, same as the page
        if (p < 1) { Gorunen((int)Math.Round(Width * oran)); return; }
        AnimDurdur();
        if (aciliyor) { aciliyor = false; Gorunen(Width); return; }
        kapaniyor = false;
        kip = Kip.Kapali; otoAcildi = false;
        Bolge(Rectangle.Empty);
        var kapali = KapaliYeri();
        if (Bounds != kapali) Bounds = kapali; // hidden right now: the handle comes back on the edge
        Gonder(new { t = "mod", v = "kapali" });
        Kapandi?.Invoke();
        if (calisiyor && tutamacGerekli && !tamEkran) { gosterZ.Stop(); gosterZ.Start(); }
        else Hide();
    }

    // A WinForms timer ticks at best every 15.6 ms, so the clip would step behind the page's smooth slide. For the half second
    // of a slide a small thread with a 1 ms system timer asks for a frame every ~8 ms (one at a time, never queued up).
    void AnimBaslat()
    {
        if (animVar) return;
        animVar = true;
        int nesil = ++animKare;
        new Thread(() =>
        {
            timeBeginPeriod(1);
            try
            {
                var sw = Stopwatch.StartNew(); long son = -100; int bekleyen = 0;
                while (animVar && nesil == animKare && !IsDisposed)
                {
                    if (sw.ElapsedMilliseconds - son >= 8 && Interlocked.CompareExchange(ref bekleyen, 1, 0) == 0)
                    {
                        son = sw.ElapsedMilliseconds;
                        try { BeginInvoke(() => { try { if (animVar && nesil == animKare) Kare(); } finally { Volatile.Write(ref bekleyen, 0); } }); }
                        catch { break; }
                    }
                    Thread.Sleep(1);
                }
            }
            finally { timeEndPeriod(1); }
        }) { IsBackground = true, Name = "panel slide" }.Start();
    }
    void AnimDurdur() { animVar = false; animKare++; }

    /// <summary>Show only the g pixels nearest the docked edge.</summary>
    void Gorunen(int g)
    {
        g = Math.Clamp(g, 0, Width);
        if (g == 0) { Bolge(Rectangle.Empty); return; }
        var p = PanelIci();
        int r = (int)Math.Round(12 * Olcek(Ekran()));
        var hr = CreateRoundRectRgn(p.Left, p.Top, p.Right + 1, p.Bottom + 1, 2 * r, 2 * r);
        var yeni = Region.FromHrgn(hr);
        DeleteObject(hr);
        if (g < Width) yeni.Intersect(Sagda ? new Rectangle(Width - g, 0, g, Height) : new Rectangle(0, 0, g, Height));
        var eski = Region;
        Region = yeni;
        eski?.Dispose();
        Cerceve(false);
    }

    /// <summary>null = the whole window (rounded corners and shadow come back).</summary>
    void Bolge(Rectangle? r)
    {
        var eski = Region;
        Region = r == null ? null : new Region(r.Value);
        eski?.Dispose();
        Cerceve(false);
    }

    /// <summary>Windows 11 draws a thin border around the whole window even where a region hides it: always off
    /// (the window is always clipped to the handle or the panel; the page draws the panel's own edge).</summary>
    bool? cerceve;
    void Cerceve(bool v)
    {
        if (cerceve == v || !IsHandleCreated) return;
        cerceve = v;
        int renk = v ? unchecked((int)0xFFFFFFFF) /*DWMWA_COLOR_DEFAULT*/ : unchecked((int)0xFFFFFFFE) /*DWMWA_COLOR_NONE*/;
        N.DwmSetWindowAttribute(Handle, 34 /*DWMWA_BORDER_COLOR*/, ref renk, 4);
    }

    // ---------- the big viewer ----------

    /// <summary>Where the panel sits inside the big viewer window (CSS px). Sent ahead of time: the page switches its
    /// layout itself in the very frame the window changes size (a message sent with the resize could arrive a frame
    /// late, and that frame showed the panel stretched across the whole display).</summary>
    object GenisYeri()
    {
        var e = Ekran(); var a = e.WorkingArea; var p = PanelYeri(); double k = Olcek(e);
        return new
        {
            t = "genisYer", pw = PanelCss,
            ust = Math.Round((p.Top - a.Top) / k), alt = Math.Round((a.Bottom - p.Bottom) / k),
            yan = Math.Round(Sagda ? (a.Right - p.Right) / k : (p.Left - a.Left) / k),
        };
    }

    bool genisGorunur;

    /// <summary>
    /// The big viewer. A resized WebView2 keeps showing an old frame in its top-left corner (sometimes one from well
    /// before) until the new size reaches the screen, and how long that takes varies (30-400 ms measured), so the window
    /// never shows more than the panel's own rectangle while its size is changing. Opening: the page has already dimmed
    /// the panel to the viewer's ground; the window grows showing only the panel's rectangle, where the page's big layout
    /// draws a small marker in a colour of its own (an old frame is anchored at the window's top-left, far from there);
    /// once the screen shows that colour there, the big layout really is on screen and the whole window is shown
    /// (GenisHazir). Closing: the picture fades, the window
    /// is clipped back to the (dimmed) panel and only then shrunk; the page lights the panel up after.
    /// </summary>
    public void Genis(bool v)
    {
        if (v)
        {
            if (kip != Kip.Panel || aciliyor || kapaniyor) return;
            var a = Ekran().WorkingArea;
            var pe = PanelEkranYeri(); pe.Offset(-a.X, -a.Y);
            kip = Kip.Genis; genisGorunur = false;
            Gonder(GenisYeri());
            // right after a composition, so the new region and the new size reach the screen in the same one
            N.DwmFlush();
            Yuvarlak(pe);
            isaretNokta = new Point(a.X + pe.X + pe.Width / 2, a.Y + pe.Y + (int)Math.Round(7 * Olcek(Ekran())));
            Bounds = a;
            genisBas = DateTime.Now;
            genisZ.Stop(); genisZ.Start();
        }
        else
        {
            if (kip != Kip.Genis) return;
            genisZ.Stop();
            kip = Kip.Panel;
            var a = Bounds; var pe = PanelEkranYeri(); pe.Offset(-a.X, -a.Y);
            N.DwmFlush();
            Yuvarlak(pe);           // the big frame still has the (dimmed) panel right there
            N.DwmFlush();
            Bounds = PanelYeri();   // the page lays the panel out for the small window in this same resize
            Gorunen(Width);
            Etkinlesebilir(false);
            if (genisGorunur && oncekiOn != IntPtr.Zero && N.IsWindow(oncekiOn)) N.SetForegroundWindow(oncekiOn);
            oncekiOn = IntPtr.Zero; genisGorunur = false;
            fareGeldi = true; fareCikis = DateTime.MaxValue;
        }
    }

    DateTime genisBas;
    readonly Bitmap isaretBmp = new(1, 1);
    static readonly Color IsaretRengi = Color.FromArgb(10, 40, 12); // .genis-isaret / .kay-isaret in bildirim.css

    Point isaretNokta; // on the screen: the middle of the marker the big layout draws at the top of the panel

    void GenisDenetle()
    {
        if (kip != Kip.Genis || genisGorunur) { genisZ.Stop(); return; }
        if (EkrandaIsaret(isaretNokta) || (DateTime.Now - genisBas).TotalMilliseconds > 1500) GenisHazir(); // never stuck dark
    }

    /// <summary>The big layout is on the screen: show the whole window and take the keyboard.</summary>
    void GenisHazir()
    {
        genisZ.Stop();
        if (kip != Kip.Genis || genisGorunur) return;
        genisGorunur = true;
        Bolge(null);
        Gonder(new { t = "genisGoster" });
        // Esc and the arrow keys need the keyboard while a picture is up; you clicked it, so taking focus is expected
        oncekiOn = N.GetForegroundWindow();
        Etkinlesebilir(true);
        OneAl();
    }

    void Yuvarlak(Rectangle p)
    {
        int r = (int)Math.Round(12 * Olcek(Ekran()));
        var hr = CreateRoundRectRgn(p.Left, p.Top, p.Right + 1, p.Bottom + 1, 2 * r, 2 * r);
        var yeni = Region.FromHrgn(hr);
        DeleteObject(hr);
        var eski = Region;
        Region = yeni;
        eski?.Dispose();
        Cerceve(false);
    }

    void Etkinlesebilir(bool v)
    {
        int ex = N.GetWindowLong(Handle, N.GWL_EXSTYLE);
        SetWindowLong(Handle, N.GWL_EXSTYLE, v ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE);
    }

    void OneAl()
    {
        var on = N.GetForegroundWindow();
        uint biz = GetCurrentThreadId(), onun = N.GetWindowThreadProcessId(on, out _);
        bool bagli = onun != biz && AttachThreadInput(biz, onun, true);
        try { N.SetForegroundWindow(Handle); Activate(); web.Focus(); }
        finally { if (bagli) AttachThreadInput(biz, onun, false); }
    }

    // ---------- every 250 ms: closing on its own, full-screen apps ----------

    public void Denetle()
    {
        if (!calisiyor) return;
        var simdi = DateTime.Now;
        if ((simdi - sonTamEkranBakisi).TotalMilliseconds >= 1000)
        {
            sonTamEkranBakisi = simdi;
            bool t = TamEkranOnde();
            if (t != tamEkran) { tamEkran = t; TutamacYenile(); }
        }
        if (kip != Kip.Panel || aciliyor || kapaniyor) return;
        bool icerde = PanelEkrani().Contains(Cursor.Position);
        if (icerde) { fareGeldi = true; fareCikis = DateTime.MaxValue; }
        else if (fareGeldi && fareCikis == DateTime.MaxValue) fareCikis = simdi;
        if (!otoAcildi) return;
        // opened by a card: if you never come to it, it goes after a while; once you looked, it goes soon after you leave
        if (!fareGeldi && ayar.BildirimOtoKapat > 0 && (simdi - acilis).TotalSeconds >= ayar.BildirimOtoKapat) Kapat();
        else if (fareGeldi && !icerde && (simdi - fareCikis).TotalMilliseconds >= 2500) Kapat();
    }

    /// <summary>A game or a full-screen video covers the panel's display.</summary>
    bool TamEkranOnde()
    {
        var on = N.GetForegroundWindow();
        if (on == IntPtr.Zero || on == Handle) return false;
        var sinif = N.Sinif(on);
        if (sinif is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;
        if (!N.GetWindowRect(on, out var r)) return false;
        var b = Ekran().Bounds;
        return r.L <= b.Left && r.T <= b.Top && r.R >= b.Right && r.B >= b.Bottom;
    }

    // ---------- a click anywhere else closes it ----------

    void KancaKur()
    {
        if (fareKanca != IntPtr.Zero || !ayar.BildirimDisariTik) return;
        fareKanca = N.SetWindowsHookEx(N.WH_MOUSE_LL, fareCb, N.GetModuleHandle(null), 0);
    }

    void KancaKaldir()
    {
        if (fareKanca == IntPtr.Zero) return;
        N.UnhookWindowsHookEx(fareKanca);
        fareKanca = IntPtr.Zero;
    }

    IntPtr FareKanca(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0 && kip == Kip.Panel && !aciliyor && !kapaniyor)
        {
            int msg = w.ToInt32();
            if (msg is N.WM_LBUTTONDOWN or N.WM_RBUTTONDOWN or N.WM_MBUTTONDOWN)
            {
                var p = Marshal.PtrToStructure<N.POINT>(l);
                if (!PanelEkrani().Contains(p.X, p.Y)) { disariKapanis = DateTime.Now; BeginInvoke(Kapat); }
            }
        }
        return N.CallNextHookEx(fareKanca, code, w, l);
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_DPICHANGED = 0x02E0, WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
        if (m.Msg == WM_DPICHANGED) { BeginInvoke(Yerlestir); m.Result = IntPtr.Zero; return; } // we place it ourselves
        if (m.Msg == WM_MOUSEACTIVATE && kip != Kip.Genis) { m.Result = MA_NOACTIVATE; return; }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Kapat(); return; }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        KancaKaldir();
        AnimDurdur();
        if (disposing) { bekleZ.Dispose(); gosterZ.Dispose(); genisZ.Dispose(); kayZ.Dispose(); isaretBmp.Dispose(); }
        base.Dispose(disposing);
    }

    const int WS_EX_NOACTIVATE = 0x08000000;
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(N.POINT p, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int idx, int v);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool v);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
}

/// <summary>Clauding.exe --notify-panel: the panel alone with a small tray icon, to try it beside a running Clauding.</summary>
sealed class BildirimTesti : ApplicationContext
{
    readonly NotifyIcon tepsi = new();
    readonly Bildirimler b;

    public BildirimTesti()
    {
        var ayar = Ayarlar.Yukle();
        Metin.Dil = ayar.EtkinDil;
        ayar.BildirimPaneli = true;
        b = new Bildirimler(ayar);
        try { tepsi.Icon = new Icon(Path.Combine(AppContext.BaseDirectory, "icon.ico"), SystemInformation.SmallIconSize); } catch { tepsi.Icon = SystemIcons.Information; }
        tepsi.Text = "Clauding · notification panel test";
        var m = new ContextMenuStrip();
        m.Items.Add("Open / close", null, (_, _) => b.Degistir());
        m.Items.Add("Try it", null, (_, _) => b.Dene());
        m.Items.Add("Clear", null, (_, _) => b.Temizle());
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Quit", null, (_, _) => { tepsi.Visible = false; b.Dispose(); ExitThread(); });
        tepsi.ContextMenuStrip = m;
        tepsi.DoubleClick += (_, _) => b.Degistir();
        tepsi.Visible = true;
    }
}
