using Windows.UI;

namespace LedgerVault.App.WinUI.Services;

/// <summary>
/// Native chart color palette configuration synchronized with Obsidian Vault theme tokens.
/// Prepared for LiveCharts2 / SkiaSharp native rendering (zero embedded browser dependency).
/// </summary>
public sealed record NativeChartPalette(
    Color BrandAccent,
    Color SignatureBrass,
    Color Income,
    Color Expense,
    Color Warning,
    Color Transfer,
    Color GridLine,
    Color AxisText,
    Color Surface)
{
    public static NativeChartPalette Light { get; } = new(
        BrandAccent: Color.FromArgb(255, 0x1E, 0x3A, 0x5F),
        SignatureBrass: Color.FromArgb(255, 0x9A, 0x6B, 0x2F),
        Income: Color.FromArgb(255, 0x16, 0x65, 0x34),
        Expense: Color.FromArgb(255, 0x9F, 0x12, 0x39),
        Warning: Color.FromArgb(255, 0x9A, 0x5B, 0x13),
        Transfer: Color.FromArgb(255, 0x1E, 0x40, 0xAF),
        GridLine: Color.FromArgb(255, 0xDF, 0xD9, 0xCE),
        AxisText: Color.FromArgb(255, 0x57, 0x53, 0x4E),
        Surface: Color.FromArgb(255, 0xFF, 0xFE, 0xFA));

    public static NativeChartPalette Dark { get; } = new(
        BrandAccent: Color.FromArgb(255, 0x3B, 0x82, 0xF6),
        SignatureBrass: Color.FromArgb(255, 0xD4, 0xA5, 0x5A),
        Income: Color.FromArgb(255, 0x4A, 0xDE, 0x80),
        Expense: Color.FromArgb(255, 0xFB, 0x71, 0x85),
        Warning: Color.FromArgb(255, 0xEA, 0xB3, 0x08),
        Transfer: Color.FromArgb(255, 0x7D, 0xD3, 0xFC),
        GridLine: Color.FromArgb(255, 0x2D, 0x31, 0x3B),
        AxisText: Color.FromArgb(255, 0xA3, 0x9E, 0x93),
        Surface: Color.FromArgb(255, 0x1A, 0x1C, 0x21));

    public static NativeChartPalette ForTheme(bool isDark) => isDark ? Dark : Light;
}
