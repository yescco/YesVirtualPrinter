using System.Text;
using Microsoft.Extensions.Logging;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Commands;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Infrastructure;
using YesVirtualPrinter.Infrastructure.Windows;
using YesVirtualPrinter.TestSupport.Harness;

namespace YesVirtualPrinter.IntegrationTests.Printing;

public sealed class BundledPostScriptCliTests
{
    private static readonly TimeSpan CliTimeout = TimeSpan.FromSeconds(8);

    [Fact]
    public async Task AppCli_RenderPs_WithValidMultiPagePostScript_EmitsValidPngPagesAndZeroExitCode()
    {
        using var tempDir = new TempDirectoryScope("cli-render-ps-ok");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string inputPrnPath = tempDir.GetPath("input.prn");
        string pagesDir = tempDir.GetPath("pages");
        string outputPattern = Path.Combine(pagesDir, "page_%04d.png");
        const string multiPagePostScript =
            "%!PS-Adobe-3.0\n" +
            "/Helvetica findfont 18 scalefont setfont\n" +
            "72 700 moveto (Page 1) show showpage\n" +
            "72 700 moveto (Page 2) show showpage\n" +
            "%%EOF\n";

        await File.WriteAllTextAsync(inputPrnPath, multiPagePostScript, Encoding.ASCII, ct);

        IReadOnlyList<string> args = GhostscriptCommandBuilder.BuildBundledProcessArguments(inputPrnPath, outputPattern, 150);
        ProcessRunner runner = CreateProcessRunner(logGuard);
        ProcessRunResult result = await runner.RunAsync(CreateAppRunRequest(args), ct);

        result.TimedOut.ShouldBeFalse($"Process timed out. StdErr: {result.StandardError}");
        result.ExitCode.ShouldBe(0, $"Expected exit code 0, got {result.ExitCode}. StdErr: {result.StandardError}");

        string[] pngFiles =
        [
            .. Directory.EnumerateFiles(pagesDir, "page_*.png").Order(StringComparer.OrdinalIgnoreCase),
        ];
        pngFiles.Length.ShouldBeGreaterThanOrEqualTo(2);

        byte[] expectedPngHeader = [0x89, 0x50, 0x4E, 0x47];
        foreach (string pngFile in pngFiles)
        {
            byte[] bytes = await File.ReadAllBytesAsync(pngFile, ct);
            bytes.Length.ShouldBeGreaterThan(8);
            bytes[..4].ShouldBe(expectedPngHeader);

            SKImageInfo info = SKBitmap.DecodeBounds(pngFile);
            info.Width.ShouldBeGreaterThan(0);
            info.Height.ShouldBeGreaterThan(0);
        }

        logGuard.AssertClean();
    }

    [Theory]
    [InlineData("-dNOSAFER")]
    [InlineData("--permit-file-all=*")]
    public async Task AppCli_RenderPs_WithUnsafeSwitch_FailsNonZeroWithErrorAndWritesNoPages(string unsafeSwitch)
    {
        using var tempDir = new TempDirectoryScope("cli-render-ps-unsafe");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string inputPrnPath = tempDir.GetPath("input.prn");
        string pagesDir = tempDir.GetPath("pages");
        string outputPattern = Path.Combine(pagesDir, "page_%04d.png");
        await File.WriteAllTextAsync(inputPrnPath, "%!PS-Adobe-3.0\nshowpage\n%%EOF\n", Encoding.ASCII, ct);

        string[] args =
        [
            "--render-ps",
            unsafeSwitch,
            "-dBATCH",
            "-dNOPAUSE",
            "-sDEVICE=png16m",
            $"-sOutputFile={outputPattern}",
            inputPrnPath,
        ];

        ProcessRunner runner = CreateProcessRunner(logGuard);
        ProcessRunResult result = await runner.RunAsync(CreateAppRunRequest(args), ct);

        result.TimedOut.ShouldBeFalse();
        result.ExitCode.ShouldNotBe(0);
        result.StandardError.ShouldNotBeNullOrWhiteSpace();
        if (Directory.Exists(pagesDir))
        {
            Directory.EnumerateFiles(pagesDir, "*.png").ShouldBeEmpty();
        }

        logGuard.AssertClean();
    }

    [Fact]
    public async Task AppCli_RenderPs_WithMissingInputFile_FailsNonZeroWithErrorAndWritesNoPages()
    {
        using var tempDir = new TempDirectoryScope("cli-render-ps-missing");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string missingPrnPath = tempDir.GetPath("does-not-exist.prn");
        string pagesDir = tempDir.GetPath("pages");
        string outputPattern = Path.Combine(pagesDir, "page_%04d.png");

        string[] args =
        [
            "--render-ps",
            "-dSAFER",
            "-dBATCH",
            "-dNOPAUSE",
            "-sDEVICE=png16m",
            $"-sOutputFile={outputPattern}",
            missingPrnPath,
        ];

        ProcessRunner runner = CreateProcessRunner(logGuard);
        ProcessRunResult result = await runner.RunAsync(CreateAppRunRequest(args), ct);

        result.TimedOut.ShouldBeFalse();
        result.ExitCode.ShouldNotBe(0);
        result.StandardError.ShouldNotBeNullOrWhiteSpace();
        if (Directory.Exists(pagesDir))
        {
            Directory.EnumerateFiles(pagesDir, "*.png").ShouldBeEmpty();
        }

        logGuard.AssertClean();
    }

    [Fact]
    public async Task AppCli_RenderPs_WithFullBleedColorImagesetterPage_PreservesAllFourEdgesWithoutClipping()
    {
        using var tempDir = new TempDirectoryScope("cli-render-ps-full-bleed");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string inputPrnPath = tempDir.GetPath("full-bleed-a4.prn");
        string pagesDir = tempDir.GetPath("pages");
        string outputPattern = Path.Combine(pagesDir, "page_%04d.png");
        const string fullBleedPostScript =
            "%!PS-Adobe-3.0\n" +
            "a4\n" +
            "1 0 0 setrgbcolor\n" +
            "0 0 595 842 rectfill\n" +
            "showpage\n" +
            "%%EOF\n";

        await File.WriteAllTextAsync(inputPrnPath, fullBleedPostScript, Encoding.ASCII, ct);

        IReadOnlyList<string> args = GhostscriptCommandBuilder.BuildBundledProcessArguments(inputPrnPath, outputPattern, 72);
        ProcessRunner runner = CreateProcessRunner(logGuard);
        ProcessRunResult result = await runner.RunAsync(CreateAppRunRequest(args), ct);

        result.TimedOut.ShouldBeFalse($"Process timed out. StdErr: {result.StandardError}");
        result.ExitCode.ShouldBe(0, $"Expected exit code 0, got {result.ExitCode}. StdErr: {result.StandardError}");

        string[] pngFiles =
        [
            .. Directory.EnumerateFiles(pagesDir, "page_*.png").Order(StringComparer.OrdinalIgnoreCase),
        ];
        pngFiles.Length.ShouldBe(1);

        using SKBitmap? bitmap = SKBitmap.Decode(pngFiles[0]);
        bitmap.ShouldNotBeNull();
        bitmap.Width.ShouldBe(595);
        bitmap.Height.ShouldBe(842);

        (int X, int Y)[] corners = [(0, 0), (594, 0), (0, 841), (594, 841)];
        foreach ((int x, int y) in corners)
        {
            SKColor pixel = bitmap.GetPixel(x, y);
            pixel.Red.ShouldBe((byte)255);
            pixel.Green.ShouldBe((byte)0);
            pixel.Blue.ShouldBe((byte)0);
        }

        logGuard.AssertClean();
    }

    private static ProcessRunner CreateProcessRunner(FakeLogGuard logGuard)
        => new(TimeProvider.System, logGuard.CreateLogger<ProcessRunner>());

    private static ProcessRunRequest CreateAppRunRequest(IReadOnlyList<string> args)
    {
        string hostPath = InfrastructureServiceCollectionExtensions.ResolveDefaultExecutablePath();
        if (string.Equals(Path.GetExtension(hostPath), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            return new ProcessRunRequest(hostPath, args, CliTimeout);
        }

        string appDllPath = Path.Combine(AppContext.BaseDirectory, "YesVirtualPrinter.App.dll");
        return new ProcessRunRequest("dotnet", ["exec", appDllPath, .. args], CliTimeout);
    }
}
