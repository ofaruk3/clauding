using System.Diagnostics;

namespace Clauding;

/// <summary>
/// Crash guard. While Clauding runs, its terminals have no taskbar button of their own (the group has one) and may
/// carry a coloured border. If Clauding died without a clean quit, those windows would stay unreachable from the
/// taskbar. So the tray app starts a small copy of itself (--watchdog &lt;pid&gt;) that only waits; when the tray app
/// is gone and the list of managed windows is still on disk (a clean quit deletes it), it gives the windows back.
/// </summary>
static class Bekci
{
    static string Dosya => Path.Combine(Ayarlar.Klasoru, "managed-windows.txt");
    static Process? surec;
    static string son = "";

    public static void Baslat()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe == null) return;
            surec = Process.Start(new ProcessStartInfo(exe, $"--watchdog {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Exception e) { Kayit.Yaz("watchdog could not start: " + e.Message); }
    }

    /// <summary>The windows the watchdog should give back if we die. Written only when the list changes.</summary>
    public static void Yaz(IEnumerable<IntPtr> pencereler)
    {
        var metin = string.Join("\n", pencereler.Select(h => h.ToInt64()));
        if (metin == son) return;
        son = metin;
        try
        {
            Directory.CreateDirectory(Ayarlar.Klasoru);
            var gecici = Dosya + ".tmp";
            File.WriteAllText(gecici, metin);
            File.Move(gecici, Dosya, true);
        }
        catch { }
    }

    /// <summary>Clean quit or update: nothing to give back, and the watchdog must not hold the exe during an update.</summary>
    public static void Durdur()
    {
        try { File.Delete(Dosya); } catch { }
        son = "";
        try { if (surec is { HasExited: false }) surec.Kill(); } catch { }
    }

    /// <summary>--watchdog &lt;pid&gt;: wait for the tray app, then clean up after it if it did not quit cleanly.</summary>
    public static int Calistir(string pidMetni)
    {
        if (!int.TryParse(pidMetni, out var pid)) return 1;
        try { using var p = Process.GetProcessById(pid); p.WaitForExit(); }
        catch (ArgumentException) { } // already gone
        Thread.Sleep(400); // a clean quit deletes the list right before it exits
        int n = GeriVer();
        if (n > 0) Kayit.Yaz($"watchdog: Clauding ({pid}) ended without a clean quit, gave back {n} terminals");
        return 0;
    }

    /// <summary>Taskbar button back, border colour cleared. Returns how many windows were given back.</summary>
    public static int GeriVer()
    {
        string[] satirlar;
        try { if (!File.Exists(Dosya)) return 0; satirlar = File.ReadAllLines(Dosya); }
        catch { return 0; }
        int n = 0;
        foreach (var s in satirlar)
        {
            if (!long.TryParse(s, out var v)) continue;
            var h = new IntPtr(v);
            if (!N.IsWindow(h)) continue;
            Gorev.Goster(h);
            int def = unchecked((int)0xFFFFFFFF);
            N.DwmSetWindowAttribute(h, N.DWMWA_BORDER_COLOR, ref def, 4);
            n++;
        }
        try { File.Delete(Dosya); } catch { }
        son = "";
        return n;
    }
}
