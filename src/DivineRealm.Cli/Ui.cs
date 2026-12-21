namespace DivineRealm.Cli;

/// <summary>Small helpers for coloured console output.</summary>
internal static class Ui
{
    // C# vs Python: `internal` means "visible only inside this project", a bit like a
    // leading underscore on a module name, but enforced by the compiler.

    public static void Title(string text)
    {
        Console.WriteLine();
        Write(text, ConsoleColor.Yellow);
        Console.WriteLine();
        Console.WriteLine(new string('─', Math.Min(text.Length, 70)));
    }

    public static void Good(string text) => Line(text, ConsoleColor.Green);
    public static void Bad(string text) => Line(text, ConsoleColor.Red);
    public static void Info(string text) => Line(text, ConsoleColor.Cyan);
    public static void Dim(string text) => Line(text, ConsoleColor.DarkGray);

    public static void Line(string text, ConsoleColor color)
    {
        Write(text, color);
        Console.WriteLine();
    }

    public static void Write(string text, ConsoleColor color)
    {
        ConsoleColor previous = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.Write(text);
        Console.ForegroundColor = previous;
    }

    /// <summary>Prints "label: value" with the label padded so values line up.</summary>
    public static void Field(string label, string value, int width = 16)
    {
        Write(label.PadRight(width), ConsoleColor.Gray);
        Console.WriteLine(value);
    }

    /// <summary>Short human number: 1,234 / 12.3k / 4.56M / 7.8B.</summary>
    public static string Num(double value) => Math.Abs(value) switch
    {
        >= 1e9 => $"{value / 1e9:0.##}B",
        >= 1e6 => $"{value / 1e6:0.##}M",
        >= 1e4 => $"{value / 1e3:0.#}k",
        _ => $"{value:N0}",
    };

    /// <summary>A 10-character bar for a 0..1 value, e.g. "███████░░░".</summary>
    public static string Bar(double fraction)
    {
        int filled = (int)Math.Round(Math.Clamp(fraction, 0, 1) * 10);
        return new string('█', filled) + new string('░', 10 - filled);
    }
}
