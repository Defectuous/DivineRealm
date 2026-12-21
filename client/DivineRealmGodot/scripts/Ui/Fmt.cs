namespace DivineRealm.Client.Ui;

/// <summary>Text formatting shared by the panels.</summary>
public static class Fmt
{
    /// <summary>Short human number: 1,234 / 12.3k / 4.56M / 7.8B.</summary>
    public static string Num(double value) => Math.Abs(value) switch
    {
        >= 1e9 => $"{value / 1e9:0.##}B",
        >= 1e6 => $"{value / 1e6:0.##}M",
        >= 1e4 => $"{value / 1e3:0.#}k",
        _ => $"{value:N0}",
    };

    /// <summary>"42m 10s", "3h 05m" or "2.5 days".</summary>
    public static string Duration(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{t.TotalDays:0.#} days"
        : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m"
        : $"{t.Minutes}m {t.Seconds:00}s";
}
