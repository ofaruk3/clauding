using System.Text.Json;
using Microsoft.Win32;

namespace Clauding;

/// <summary>
/// The 0.1.3 additions around the tiling core:
/// - crash guard (Bekci): terminals get their taskbar button back if Clauding dies;
/// - re-tile after sleep / lock / remote connect, when Windows tends to shuffle windows;
/// - update check every 12 hours (and after waking up), each version announced once;
/// - Windows notification when a Claude needs you while you are in another app;
/// - reopen the conversations that were open last time (claude --resume &lt;id&gt;), e.g. after a restart;
/// - optional usage meter in the top bar.
/// </summary>
sealed partial class Yonetici
{
    readonly System.Windows.Forms.Timer uyanZ = new() { Interval = 2000 };
    readonly System.Windows.Forms.Timer saatlikZ = new() { Interval = 60 * 60 * 1000 };
    readonly System.Windows.Forms.Timer kotaZ = new() { Interval = 5 * 60 * 1000 };
    bool kapaniyor; // Windows is shutting down or we are closing the terminals ourselves: closed windows stay reopenable
    IntPtr balonHedef;
    readonly Dictionary<IntPtr, DateTime> sonBildirim = new();
    Kota.Deger? kota;
    ToolStripMenuItem? geriAcMenu;
    PowerModeChangedEventHandler? gucOlay;
    SessionSwitchEventHandler? oturumOlay;
    SessionEndingEventHandler? kapanisOlay;

    /// <summary>Called once from Basla().</summary>
    void EklerBasla()
    {
        Bekci.Baslat();

        uyanZ.Tick += (_, _) => { uyanZ.Stop(); Kayit.Yaz("woke up / unlocked: re-tiling"); DizIste(); SahneIste(); _ = GuncellemeZamani(); };
        gucOlay = (_, e) => { if (e.Mode == PowerModes.Resume) uyanZ.Start(); };
        oturumOlay = (_, e) =>
        {
            if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) uyanZ.Start();
        };
        kapanisOlay = (_, _) => { kapaniyor = true; OturumlariYaz(); };
        SystemEvents.PowerModeChanged += gucOlay;
        SystemEvents.SessionSwitch += oturumOlay;
        SystemEvents.SessionEnding += kapanisOlay;

        saatlikZ.Tick += (_, _) => _ = GuncellemeZamani();
        saatlikZ.Start();

        kotaZ.Tick += (_, _) => _ = KotaYenile();
        if (ayar.KotaGoster) { kotaZ.Start(); _ = KotaYenile(); }

        tepsi.BalloonTipClicked += (_, _) => BalonTiklandi();
        tepsi.BalloonTipClosed += (_, _) => balonHedef = IntPtr.Zero;

        oturumYazZ.Tick += (_, _) => { oturumYazZ.Stop(); OturumlariYaz(); };
        OturumlariYukle();
        int n = GeriAcilabilir().Count;
        if (n > 0)
        {
            Kayit.Yaz($"{n} conversations from last time can be reopened");
            TepsiMenusunuYenile();
            if (sira.Count == 0) Balon(Metin.T("geriAcBalon", n), ToolTipIcon.Info, BALON_GERIAC);
        }
    }

    void EklerBitir()
    {
        Bekci.Durdur();
        if (gucOlay != null) SystemEvents.PowerModeChanged -= gucOlay;
        if (oturumOlay != null) SystemEvents.SessionSwitch -= oturumOlay;
        if (kapanisOlay != null) SystemEvents.SessionEnding -= kapanisOlay;
        OturumlariYaz();
    }

    // ---------- balloons that do something when clicked ----------

    static readonly IntPtr BALON_GERIAC = new(-1);

    void Balon(string metin, ToolTipIcon ikon, IntPtr hedef, string? baslik = null)
    {
        balonHedef = hedef;
        tepsi.ShowBalloonTip(6000, baslik ?? "Clauding", metin, ikon);
    }

    void BalonTiklandi()
    {
        var h = balonHedef;
        balonHedef = IntPtr.Zero;
        if (h == BALON_GERIAC) { GeriAc(); return; }
        if (!Yonetilen(h)) return;
        if (N.IsIconic(h))
        {
            if (grupKucuk && !ayrik.Contains(h)) GizleGoster(); // the whole group was hidden: bring it all back
            else N.ShowWindow(h, N.SW_RESTORE);
        }
        N.SetForegroundWindow(h);
        DizIste(true);
    }

    // ---------- notifications ----------

    /// <summary>Only when you are not looking at the group: inside it the coloured corners already tell you.</summary>
    void BildirimGonder(IntPtr h, string durum)
    {
        if (ayar.Bildirim == "kapali" || duraklat) return;
        if (durum == "bitti" && ayar.Bildirim != "hepsi") return;
        if (durum is not ("izin" or "bitti")) return;
        var on = N.GetAncestor(N.GetForegroundWindow(), N.GA_ROOT);
        bool grupta = !grupKucuk && (sira.Contains(on) || on == sahneAna.Handle || on == sahneIkinci.Handle);
        if (grupta && !N.IsIconic(h)) return;
        if (sonBildirim.TryGetValue(h, out var t) && (DateTime.Now - t).TotalSeconds < 20) return; // one per window per 20 s
        sonBildirim[h] = DateTime.Now;
        var ad = basliklar.GetValueOrDefault(h, "Claude");
        if (ClaudeBasligi(ad)) ad = ad[2..].Trim();
        if (ad.Length == 0) ad = "Claude";
        Balon(Metin.T(durum == "izin" ? "bildirimIzin" : "bildirimBitti"), durum == "izin" ? ToolTipIcon.Warning : ToolTipIcon.Info, h, ad);
    }

    // ---------- updates ----------

    async Task GuncellemeZamani()
    {
        if (!ayar.GuncellemeDenetle || Surum.HazirSurum != null) return;
        if ((DateTime.UtcNow - ayar.SonDenetim).TotalHours < 12) return;
        await GuncellemeDenetle(false);
    }

    // ---------- reopen last conversations ----------

    sealed class OturumKaydi
    {
        public string Sid { get; set; } = "";
        public string Klasor { get; set; } = "";
        public string Baslik { get; set; } = "";
        public long Pencere { get; set; }
        public DateTime Zaman { get; set; }
    }

    static string OturumDosyasi => Path.Combine(Ayarlar.Klasoru, "sessions.json");
    readonly Dictionary<string, OturumKaydi> oturumlar = new();
    readonly System.Windows.Forms.Timer oturumYazZ = new() { Interval = 1500 };

    void OturumlariYukle()
    {
        try
        {
            if (!File.Exists(OturumDosyasi)) return;
            var l = JsonSerializer.Deserialize<List<OturumKaydi>>(File.ReadAllText(OturumDosyasi)) ?? new();
            foreach (var o in l.Where(o => o.Sid != "" && (DateTime.Now - o.Zaman).TotalDays < 7)) oturumlar[o.Sid] = o;
        }
        catch (Exception e) { Kayit.Yaz("sessions.json could not be read: " + e.Message); }
    }

    void OturumlariYaz()
    {
        try
        {
            Directory.CreateDirectory(Ayarlar.Klasoru);
            var gecici = OturumDosyasi + ".tmp";
            File.WriteAllText(gecici, JsonSerializer.Serialize(oturumlar.Values.OrderByDescending(o => o.Zaman).ToList(), new JsonSerializerOptions { WriteIndented = true }));
            File.Move(gecici, OturumDosyasi, true);
        }
        catch (Exception e) { Kayit.Yaz("sessions.json could not be saved: " + e.Message); }
    }

    /// <summary>A hook told us which conversation runs in this window.</summary>
    void OturumGordu(IntPtr h, string sid, string cwd)
    {
        // a window shows one conversation at a time: /clear or /resume inside it replaces the old one
        foreach (var eski in oturumlar.Values.Where(o => o.Pencere == h.ToInt64() && o.Sid != sid).ToList()) oturumlar.Remove(eski.Sid);
        var ad = basliklar.GetValueOrDefault(h, "");
        if (ClaudeBasligi(ad)) ad = ad[2..].Trim();
        oturumlar.TryGetValue(sid, out var o);
        o ??= new OturumKaydi { Sid = sid };
        o.Pencere = h.ToInt64();
        if (cwd != "") o.Klasor = cwd;
        if (ad != "" && ad != "Claude Code") o.Baslik = ad;
        o.Zaman = DateTime.Now;
        oturumlar[sid] = o;
        oturumYazZ.Stop(); oturumYazZ.Start();
    }

    /// <summary>The window went away. You closed it yourself → do not offer it again. Shutdown / our own close → keep it.</summary>
    readonly List<DateTime> gidisler = new();

    void OturumPenceresiGitti(IntPtr h)
    {
        if (kapaniyor) return;
        var v = h.ToInt64();
        var simdi = DateTime.Now;
        gidisler.RemoveAll(t => (simdi - t).TotalSeconds > 3);
        gidisler.Add(simdi);
        var z = new System.Windows.Forms.Timer { Interval = 2000 };
        z.Tick += (_, _) =>
        {
            z.Stop(); z.Dispose();
            if (kapaniyor || N.IsWindow(h)) return;
            // several Claude windows gone within seconds = Windows Terminal crashed or was closed as a whole, not you
            // closing a conversation: keep them reopenable
            if (gidisler.Count(t => Math.Abs((t - simdi).TotalSeconds) <= 3) > 1) return;
            int n = 0;
            foreach (var o in oturumlar.Values.Where(o => o.Pencere == v).ToList()) { oturumlar.Remove(o.Sid); n++; }
            if (n > 0) { oturumYazZ.Stop(); oturumYazZ.Start(); }
        };
        z.Start();
    }

    /// <summary>Conversations from last time whose window is gone (and whose folder still exists).</summary>
    List<OturumKaydi> GeriAcilabilir() => oturumlar.Values
        .Where(o =>
        {
            var h = new IntPtr(o.Pencere);
            bool yasiyor = N.IsWindow(h) && N.Sinif(h) is N.TerminalSinifi or N.KonsolSinifi;
            return !yasiyor && Directory.Exists(o.Klasor);
        })
        .OrderBy(o => o.Zaman).ToList();

    void GeriAc()
    {
        var liste = GeriAcilabilir();
        if (liste.Count == 0) return;
        if (!ayar.Komut.TrimStart().StartsWith("claude", StringComparison.OrdinalIgnoreCase))
        {
            Balon(Metin.T("geriAcKomut"), ToolTipIcon.Warning, IntPtr.Zero);
            return;
        }
        int acilan = 0;
        foreach (var o in liste)
        {
            oturumlar.Remove(o.Sid); // it registers again with its first hook signal
            if (Terminal.Ac(ayar, o.Klasor, out var hata, $"{ayar.Komut.Trim()} --resume {o.Sid}")) acilan++;
            else Kayit.Yaz($"reopen {o.Sid} failed: {hata}");
        }
        OturumlariYaz();
        Kayit.Yaz($"reopened {acilan}/{liste.Count} conversations");
        TepsiMenusunuYenile();
    }

    /// <summary>Tray menu entry, only when there is something to reopen.</summary>
    void GeriAcMenusu(ContextMenuStrip m)
    {
        int n = basladi ? GeriAcilabilir().Count : 0;
        geriAcMenu = null;
        if (n == 0) return;
        geriAcMenu = new ToolStripMenuItem(Metin.T("geriAc", n), null, (_, _) => GeriAc());
        m.Items.Add(geriAcMenu);
    }

    // ---------- which terminals ----------

    /// <summary>On: every Windows Terminal window joins. Off: back to the ones running Claude (or started by us).</summary>
    void TumTerminallerAyari(bool acik)
    {
        ayar.TumTerminaller = acik;
        if (acik)
        {
            var yeni = new List<IntPtr>();
            N.EnumWindows((h, _) => { if (Uygun(h) && !sira.Contains(h)) yeni.Add(h); return true; }, IntPtr.Zero);
            foreach (var h in yeni) Ekle(h);
        }
        else
        {
            foreach (var h in sira.Where(h => N.Sinif(h) == N.TerminalSinifi && !terminaller.Contains(h)).ToList())
            {
                if (ClaudeBasligi(N.Baslik(h).Trim())) terminaller.Add(h);
                else Cikar(h);
            }
        }
        DizIste(true);
    }

    // ---------- usage meter ----------

    async Task KotaYenile()
    {
        if (!ayar.KotaGoster) { if (kota != null) { kota = null; SahneIste(); } return; }
        var k = await Kota.Oku();
        kota = k;
        SahneIste();
    }

    object? KotaVerisi() => !ayar.KotaGoster || kota == null ? null : new
    {
        bes = kota.Bes, hafta = kota.Hafta,
        besSifir = kota.BesSifir?.ToUnixTimeSeconds(), haftaSifir = kota.HaftaSifir?.ToUnixTimeSeconds(),
        besSaat = SifirSaati(kota.BesSifir), haftaSaat = SifirSaati(kota.HaftaSifir),
    };

    /// <summary>Reset time in the PC's own time zone and clock format, exactly as the taskbar clock writes it
    /// ("10:49 PM" or "22:49"); a short day name in front when it is not today. Formatted by Windows itself, because
    /// the app is built with InvariantGlobalization and .NET's cultures cannot see the region settings.</summary>
    static string? SifirSaati(DateTimeOffset? t)
    {
        if (t == null) return null;
        var y = t.Value.ToLocalTime().DateTime;
        var st = new SistemZamani { Yil = (ushort)y.Year, Ay = (ushort)y.Month, HaftaGunu = (ushort)y.DayOfWeek, Gun = (ushort)y.Day, Saat = (ushort)y.Hour, Dakika = (ushort)y.Minute };
        var b = new System.Text.StringBuilder(64);
        if (GetTimeFormatEx(null, 0x2 /*TIME_NOSECONDS*/, ref st, null, b, b.Capacity) == 0) return y.ToString("HH:mm");
        var saat = b.ToString();
        if (y.Date == DateTime.Today) return saat;
        b.Clear();
        return GetDateFormatEx(null, 0, ref st, "ddd", b, b.Capacity, null) == 0 ? saat : b + " " + saat;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct SistemZamani { public ushort Yil, Ay, HaftaGunu, Gun, Saat, Dakika, Saniye, Milisaniye; }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetTimeFormatEx(string? yerel, uint bayrak, ref SistemZamani t, string? bicim, System.Text.StringBuilder cikti, int n);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetDateFormatEx(string? yerel, uint bayrak, ref SistemZamani t, string? bicim, System.Text.StringBuilder cikti, int n, string? takvim);

    void KotaAyari(bool acik)
    {
        ayar.KotaGoster = acik;
        if (acik) { kotaZ.Start(); _ = KotaYenile(); }
        else { kotaZ.Stop(); kota = null; SahneIste(); }
    }
}
