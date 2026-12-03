namespace Clauding;

/// <summary>
/// Custom panel: the user's own local HTML page (settings: OzelPanel = page path) as a drop-down that unfolds
/// from the scene's top bar over the terminals (button in the middle of the top bar, or tray → Panel).
/// Clicking anywhere else folds it back. The page's folder is served as https://panel.local/, so it can read
/// files next to it with fetch(). The page talks back with chrome.webview.postMessage:
/// {t:"odakla", ad:"&lt;title&gt;"} focuses the Claude terminal whose title contains that text.
/// We tell the page {t:"gorunur", v:true|false} so it can pause videos while folded.
/// </summary>
sealed class OzelPanelPenceresi : WebPencere
{
    const int Cerceve = 6;      // the form shows through this margin, so the side and bottom edges can be grabbed
    const int AcilisMs = 300, KapanisMs = 200;

    readonly System.Windows.Forms.Timer anim = new() { Interval = 15 };
    DateTime animBas;
    bool aciliyor, kapaniyor;

    /// <summary>open, or opening (the top-bar button shows this)</summary>
    public bool Acik => Visible && !kapaniyor;
    /// <summary>when it last folded because something else was clicked: a click on the top-bar button itself
    /// first takes focus away (folds), then arrives as "toggle" — that one must not unfold it again</summary>
    DateTime odakKaybi;
    public double OdakKaybindanBeriMs => (DateTime.Now - odakKaybi).TotalMilliseconds;
    public event Action? Degisti;

    public OzelPanelPenceresi(string dosya)
        : base(Path.GetFileName(dosya), false, Path.GetDirectoryName(Path.GetFullPath(dosya))!, "panel.local")
    {
        Text = "Clauding panel";
        MinimumSize = new Size(480, 360);
        Padding = new Padding(Cerceve, 0, Cerceve, Cerceve);
        anim.Tick += (_, _) => Kare();
    }

    public void Ac(Rectangle yer)
    {
        if (Acik) { Activate(); return; }
        kapaniyor = false;
        Bounds = yer;
        Bolge(1);
        TopMost = true;
        Show();
        Activate();
        aciliyor = true; animBas = DateTime.Now; anim.Start();
        Gonder(new { t = "gorunur", v = true });
        Degisti?.Invoke();
    }

    public void Kapat()
    {
        if (!Visible || kapaniyor) return;
        kapaniyor = true; aciliyor = false; animBas = DateTime.Now; anim.Start();
        Degisti?.Invoke();
    }

    void Kare()
    {
        double p = Math.Clamp((DateTime.Now - animBas).TotalMilliseconds / (aciliyor ? AcilisMs : KapanisMs), 0, 1);
        double oran = aciliyor ? 1 - Math.Pow(1 - p, 4) : 1 - p * p; // unfold: quart out; fold: quad in
        if (p < 1) { Bolge(Math.Max(1, (int)(Height * oran))); return; }
        anim.Stop();
        if (aciliyor) { aciliyor = false; Bolge(0); return; }
        Hide();
        Bolge(0);
        kapaniyor = false;
        Gonder(new { t = "gorunur", v = false });
        Degisti?.Invoke();
    }

    /// <summary>Reveal only the top h pixels (0 = whole window, normal rounded corners and shadow back).</summary>
    void Bolge(int h)
    {
        var eski = Region;
        Region = h <= 0 ? null : new Region(new Rectangle(0, 0, Width, h));
        eski?.Dispose();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (Visible && !kapaniyor) odakKaybi = DateTime.Now;
        Kapat(); // a drop-down: clicking anything else folds it
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Kapat(); return; }
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x84;
        if (m.Msg == WM_NCHITTEST && !aciliyor && !kapaniyor)
        {
            base.WndProc(ref m);
            var p = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
            bool sol = p.X < Cerceve, sag = p.X >= ClientSize.Width - Cerceve, alt = p.Y >= ClientSize.Height - Cerceve;
            int? h = (alt, sol, sag) switch
            {
                (true, true, _) => 16, (true, _, true) => 17, (true, _, _) => 15, (_, true, _) => 10, (_, _, true) => 11,
                _ => null,
            };
            if (h != null) m.Result = h.Value;
            return;
        }
        base.WndProc(ref m);
    }
}
