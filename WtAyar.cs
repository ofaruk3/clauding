using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Clauding;

/// <summary>
/// Turning a Windows Terminal window out of focus mode from outside. WT has no command-line action for it
/// and JSON fragments may not bind keys (microsoft/terminal#16185), so Clauding adds one key chord for
/// Terminal.ToggleFocusMode to the user's WT settings (backup first), then presses it in each window.
/// Focus mode is read from the window itself: its DRAG_BAR_WINDOW_CLASS child (the title bar drag area)
/// is hidden while the title bar is hidden.
/// </summary>
static class WtAyar
{
    public const string Akor = "ctrl+alt+shift+f24";
    const string Kimlik = "Terminal.ToggleFocusMode";

    static IEnumerable<string> AyarDosyalari()
    {
        var yerel = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var p in new[]
        {
            Path.Combine(yerel, @"Packages\Microsoft.WindowsTerminal_8wekyb3d8bbwe\LocalState\settings.json"),
            Path.Combine(yerel, @"Packages\Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe\LocalState\settings.json"),
            Path.Combine(yerel, @"Microsoft\Windows Terminal\settings.json"),
        })
            if (File.Exists(p)) yield return p;
    }

    /// <summary>Title bar hidden = focus mode (or WT full screen). Unknown layout = false, so we never toggle blind.</summary>
    public static bool OdakModunda(IntPtr h)
    {
        var bar = N.FindWindowEx(h, IntPtr.Zero, "DRAG_BAR_WINDOW_CLASS", null);
        return bar != IntPtr.Zero && !N.IsWindowVisible(bar);
    }

    /// <summary>Makes sure every WT settings file binds <see cref="Akor"/> to focus mode. true = ready; eklendi = a file was changed (WT needs a moment to reload).</summary>
    public static bool KisayolHazirla(out bool eklendi)
    {
        eklendi = false;
        bool herhangi = false;
        foreach (var yol in AyarDosyalari())
        {
            try
            {
                var metin = File.ReadAllText(yol);
                if (metin.Contains(Akor, StringComparison.OrdinalIgnoreCase)) { herhangi = true; continue; }
                var yeni = Ekle(metin);
                if (yeni == null || !GecerliMi(yeni)) { Kayit.Yaz("wt focus key: could not edit " + yol); continue; }
                var yedek = yol + ".before-clauding";
                if (!File.Exists(yedek)) File.Copy(yol, yedek);
                var gecici = yol + ".clauding-tmp"; // write whole, then swap: WT must never read a half-written file
                File.WriteAllText(gecici, yeni, new UTF8Encoding(false));
                File.Move(gecici, yol, true);
                Kayit.Yaz("wt focus key added: " + yol);
                eklendi = herhangi = true;
            }
            catch (Exception e) { Kayit.Yaz("wt focus key failed: " + e.Message); }
        }
        return herhangi;
    }

    /// <summary>Puts our entry first in "keybindings" (or the older "actions"); creates "keybindings" if neither exists.</summary>
    internal static string? Ekle(string metin)
    {
        const string girdi = "{ \"id\": \"" + Kimlik + "\", \"keys\": \"" + Akor + "\" }";
        foreach (var ad in new[] { "keybindings", "actions" })
        {
            var m = Regex.Match(metin, "\"" + ad + "\"\\s*:\\s*\\[");
            if (!m.Success) continue;
            int i = m.Index + m.Length;
            int j = i; while (j < metin.Length && char.IsWhiteSpace(metin[j])) j++;
            bool bos = j < metin.Length && metin[j] == ']';
            return metin.Insert(i, "\n        " + girdi + (bos ? "\n    " : ","));
        }
        int k = metin.IndexOf('{');
        return k < 0 ? null : metin.Insert(k + 1, "\n    \"keybindings\": [ " + girdi + " ],");
    }

    static bool GecerliMi(string metin)
    {
        try
        {
            using var _ = JsonDocument.Parse(metin, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return true;
        }
        catch { return false; }
    }

    /// <summary>Press the chord in the foreground window (Ctrl+Alt+Shift+F24 never reaches the shell; WT eats bound keys).</summary>
    public static void AkorBas()
    {
        Keys[] mod = { Keys.ControlKey, Keys.Menu, Keys.ShiftKey };
        foreach (var k in mod) N.TusIn(k, false);
        N.TusIn(Keys.F24, false); N.TusIn(Keys.F24, true);
        for (int i = mod.Length - 1; i >= 0; i--) N.TusIn(mod[i], true);
    }
}
