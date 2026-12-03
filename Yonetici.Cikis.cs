namespace Clauding;

/// <summary>
/// Quit from the tray: what happens to the open Claude terminals. Setting CikistaTerminaller:
/// "sor" asks every time, "kapat" closes them, "birak" hands them back as normal windows
/// (taskbar button, border colour cleared, Windows Terminal title bar back on).
/// Updates and Windows shutdown never come through here, they leave the terminals alone.
/// </summary>
sealed partial class Yonetici
{
    void Cik()
    {
        var acik = sira.Where(N.IsWindow).ToList();
        if (acik.Count == 0) { ExitThread(); return; }
        int calisan = acik.Count(h => faaliyet.TryGetValue(h, out var f) && f.calisiyor);

        var ne = ayar.CikistaTerminaller;
        // a remembered "close" still asks when a Claude is in the middle of something
        if (ne == "sor" || (ne == "kapat" && calisan > 0))
        {
            ne = CikisSor(acik.Count, calisan);
            if (ne == null) return;
        }

        foreach (var k in kancalar) N.UnhookWinEvent(k); // stop re-tiling and raising the group while we work
        kancalar.Clear();
        animZamanlayici.Stop();
        sahneAna.Hide(); sahneIkinci.Hide();

        if (ne == "kapat")
        {
            kapaniyor = true; // closed by us: they can be reopened next time
            OturumlariYaz();
            foreach (var h in acik) N.PostMessage(h, N.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            Kayit.Yaz($"quit: closed {acik.Count} terminals");
        }
        else NormalPencereYap(acik);
        ExitThread();
    }

    /// <summary>"close" | "leave" | null (cancel). Ticking "remember" saves the choice as the setting.</summary>
    string? CikisSor(int n, int calisan)
    {
        var kapat = new TaskDialogCommandLinkButton(Metin.T("cikisKapat"), Metin.T("cikisKapatA"));
        var birak = new TaskDialogCommandLinkButton(Metin.T("cikisBirak"), Metin.T("cikisBirakA"));
        var hatirla = new TaskDialogVerificationCheckBox(Metin.T("cikisHatirla"));
        var sayfa = new TaskDialogPage
        {
            Caption = "Clauding",
            Heading = Metin.T("cikisBaslik", n),
            Text = calisan > 0 ? Metin.T("cikisCalisan", calisan) : Metin.T("cikisMetin"),
            Icon = calisan > 0 ? TaskDialogIcon.Warning : TaskDialogIcon.None,
            Buttons = { birak, kapat, TaskDialogButton.Cancel },
            DefaultButton = birak, // the choice that loses nothing
            Verification = hatirla,
            AllowCancel = true,
        };
        var r = TaskDialog.ShowDialog(sayfa, TaskDialogStartupLocation.CenterScreen);
        string? ne = r == kapat ? "kapat" : r == birak ? "birak" : null;
        if (ne != null && hatirla.Checked) { ayar.CikistaTerminaller = ne; ayar.Kaydet(); }
        return ne;
    }

    /// <summary>Focus-mode WT windows get their title bar back; minimised ones are restored for the key press and minimised again.</summary>
    void NormalPencereYap(List<IntPtr> acik)
    {
        foreach (var h in isaret.Keys.ToList()) IsaretSil(h);
        var odakta = acik.Where(h => N.Sinif(h) == N.TerminalSinifi && WtAyar.OdakModunda(h)).ToList();
        if (odakta.Count == 0) return;
        if (!WtAyar.KisayolHazirla(out var eklendi)) { Kayit.Yaz("quit: no WT settings file, title bars stay hidden"); return; }
        if (eklendi) Thread.Sleep(1500); // WT reloads its settings file on change
        odakta = odakta.Where(N.IsWindow).ToList();

        int donen = 0;
        foreach (var h in odakta)
        {
            bool kucuk = N.IsIconic(h);
            if (kucuk) N.ShowWindow(h, N.SW_RESTORE);
            N.SetForegroundWindow(h);
            Thread.Sleep(120);
            if (N.GetAncestor(N.GetForegroundWindow(), N.GA_ROOT) != h) continue; // never type into another app
            WtAyar.AkorBas();
            Thread.Sleep(150);
            if (!WtAyar.OdakModunda(h)) donen++;
            if (kucuk) N.ShowWindow(h, 7 /*SW_SHOWMINNOACTIVE*/);
        }
        Kayit.Yaz($"quit: left {acik.Count} terminals as normal windows, title bar back on {donen}/{odakta.Count}");
    }
}
