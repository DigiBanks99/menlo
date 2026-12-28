using System.Globalization;
using System.Text.RegularExpressions;

namespace Menlo.Ui.Tests.Utilities;

/// <summary>
/// Works out the contrast of each status text colour from <c>tokens.css</c>, on every surface it is used on: WCAG 2.2
/// asks 4.5:1 for normal text (success criterion 1.4.3), and the ratio isn't rounded.
/// </summary>
public sealed partial class TokenContrastTests
{
    private const double Minimum = 4.5;
    private static readonly string[] Statuses = ["success", "warning", "error", "info"];
    private static readonly IReadOnlyDictionary<string, string> Tokens = ReadTokens();

    [Test]
    [MatrixDataSource]
    public void EachStatusTextColourIsReadableOnEverySurface(
        [Matrix("success", "warning", "error", "info")] string status,
        [Matrix("surface", "bg", "surface-alt")] string surface,
        [Matrix(false, true)] bool dark)
    {
        Colour text = Resolve($"--mnl-{status}-text", dark);

        Contrast(text, Resolve($"--mnl-{surface}", dark)).ShouldBeGreaterThanOrEqualTo(Minimum);
    }

    [Test]
    [MatrixDataSource]
    public void EachStatusTextColourIsReadableOnItsSoftTint(
        [Matrix("success", "warning", "error", "info")] string status,
        [Matrix("surface", "bg")] string surface,
        [Matrix(false, true)] bool dark)
    {
        Colour tint = Resolve($"--mnl-{status}-soft", dark).Over(Resolve($"--mnl-{surface}", dark));

        Contrast(Resolve($"--mnl-{status}-text", dark), tint).ShouldBeGreaterThanOrEqualTo(Minimum);
    }

    // A chosen row, such as in MnlPicker
    [Test]
    [MatrixDataSource]
    public void EachStatusTextColourIsReadableOnTheAccentTint(
        [Matrix("success", "warning", "error", "info")] string status,
        [Matrix(false, true)] bool dark)
    {
        Colour tint = Resolve("--mnl-accent-soft", dark).Over(Resolve("--mnl-surface", dark));

        Contrast(Resolve($"--mnl-{status}-text", dark), tint).ShouldBeGreaterThanOrEqualTo(Minimum);
    }

    [Test]
    public void TheContrastIsWorkedOutAsWcagDoes()
    {
        Contrast(Colour.Hex("#000000"), Colour.Hex("#ffffff")).ShouldBe(21, tolerance: 0.001);
        Contrast(Colour.Hex("#777777"), Colour.Hex("#ffffff")).ShouldBe(4.478, tolerance: 0.001);
        Statuses.ShouldAllBe(status => Tokens.ContainsKey($"--mnl-{status}-text"));
    }

    private static double Contrast(Colour one, Colour other)
    {
        (double light, double dark) = one.Luminance > other.Luminance ? (one.Luminance, other.Luminance) : (other.Luminance, one.Luminance);
        return (light + 0.05) / (dark + 0.05);
    }

    // Reads the kinds of value the tokens use: a hex, var(), light-dark() and a mix with transparent
    private static Colour Resolve(string token, bool dark) => Value(Tokens[token], dark);

    private static Colour Value(string value, bool dark)
    {
        if (value.StartsWith('#'))
        {
            return Colour.Hex(value);
        }

        if (VarPattern().Match(value) is { Success: true } reference)
        {
            return Resolve(reference.Groups[1].Value, dark);
        }

        if (ThemePattern().Match(value) is { Success: true } themes)
        {
            return Value(themes.Groups[dark ? 2 : 1].Value, dark);
        }

        if (TintPattern().Match(value) is { Success: true } tint)
        {
            double share = double.Parse(tint.Groups[2].Value, CultureInfo.InvariantCulture) / 100;
            return Value(tint.Groups[1].Value, dark) with { Alpha = share };
        }

        throw new NotSupportedException($"The test can't read the colour '{value}'.");
    }

    private static Dictionary<string, string> ReadTokens()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Menlo.slnx")))
        {
            folder = folder.Parent;
        }

        string css = File.ReadAllText(Path.Combine(folder.ShouldNotBeNull().FullName, "src/ui/Menlo.Ui/wwwroot/css/tokens.css"));
        return TokenPattern().Matches(css).ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value.Trim());
    }

    [GeneratedRegex(@"^\s*(--[\w-]+):\s*([^;]+);", RegexOptions.Multiline)]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"^var\((--[\w-]+)\)$")]
    private static partial Regex VarPattern();

    [GeneratedRegex(@"^light-dark\((#\w+), (#\w+)\)$")]
    private static partial Regex ThemePattern();

    [GeneratedRegex(@"^color-mix\(in srgb, (var\(--[\w-]+\)) (\d+)%, transparent\)$")]
    private static partial Regex TintPattern();

    private sealed record Colour(double Red, double Green, double Blue, double Alpha = 1)
    {
        public double Luminance => (0.2126 * Linear(Red)) + (0.7152 * Linear(Green)) + (0.0722 * Linear(Blue));

        public static Colour Hex(string hex) => new(Channel(hex, 1), Channel(hex, 3), Channel(hex, 5));

        public Colour Over(Colour below) => new(Blend(Red, below.Red), Blend(Green, below.Green), Blend(Blue, below.Blue));

        private double Blend(double above, double below) => (above * Alpha) + (below * (1 - Alpha));

        private static double Channel(string hex, int start) => Convert.ToInt32(hex.Substring(start, 2), 16) / 255d;

        private static double Linear(double channel) =>
            channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
    }
}
