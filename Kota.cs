using System.Net.Http.Headers;
using System.Text.Json;

namespace Clauding;

/// <summary>
/// Optional usage meter (setting KotaGoster, off by default). Reads the Claude Code login that is already on this
/// PC (~/.claude/.credentials.json) and asks api.anthropic.com how full the 5-hour and weekly limits are, the same
/// numbers /usage shows. Nothing is stored or sent anywhere else; an expired login is left alone (refreshing it is
/// Claude Code's job), the meter simply disappears.
/// </summary>
static class Kota
{
    public record Deger(double? Bes, double? Hafta, DateTimeOffset? BesSifir, DateTimeOffset? HaftaSifir);

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    static string Dosya => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", ".credentials.json");

    public static async Task<Deger?> Oku()
    {
        try
        {
            if (!File.Exists(Dosya)) return null;
            using var d = JsonDocument.Parse(await File.ReadAllTextAsync(Dosya));
            if (!d.RootElement.TryGetProperty("claudeAiOauth", out var o)) return null;
            var token = o.GetProperty("accessToken").GetString();
            if (string.IsNullOrEmpty(token)) return null;
            if (o.TryGetProperty("expiresAt", out var e) && e.TryGetInt64(out var ms) && DateTimeOffset.FromUnixTimeMilliseconds(ms) < DateTimeOffset.UtcNow) return null;

            using var istek = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/api/oauth/usage");
            istek.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            istek.Headers.Add("anthropic-beta", "oauth-2025-04-20");
            istek.Headers.UserAgent.ParseAdd("Clauding/" + Surum.Simdiki);
            using var yanit = await http.SendAsync(istek);
            if (!yanit.IsSuccessStatusCode) return null;
            using var j = JsonDocument.Parse(await yanit.Content.ReadAsStringAsync());
            (double?, DateTimeOffset?) Pencere(string ad)
            {
                if (!j.RootElement.TryGetProperty(ad, out var p) || p.ValueKind != JsonValueKind.Object) return (null, null);
                double? y = p.TryGetProperty("utilization", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : null;
                DateTimeOffset? s = p.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(r.GetString(), out var t) ? t : null;
                return (y, s);
            }
            var (bes, besS) = Pencere("five_hour");
            var (hafta, haftaS) = Pencere("seven_day");
            return bes == null && hafta == null ? null : new Deger(bes, hafta, besS, haftaS);
        }
        catch (Exception ex) { Kayit.Yaz("usage meter: " + ex.Message); return null; }
    }
}
