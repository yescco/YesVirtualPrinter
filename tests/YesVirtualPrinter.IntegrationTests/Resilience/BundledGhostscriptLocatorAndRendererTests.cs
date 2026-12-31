using System.Globalization;
using Microsoft.Extensions.Logging;
using Shouldly;
using SkiaSharp;
using Xunit;
using YesVirtualPrinter.Core.Abstractions;
using YesVirtualPrinter.Core.Commands;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Infrastructure.Rendering;
using YesVirtualPrinter.Infrastructure.Storage;
using YesVirtualPrinter.TestSupport.Harness;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.IntegrationTests.Resilience;

public sealed class BundledGhostscriptLocatorAndRendererTests
{
    [Fact]
    public async Task GhostscriptPathLocator_ExplicitConfiguredPath_TakesPriorityOverBundledAndSystemPaths()
    {
        using var tempDir = new TempDirectoryScope("gs-locator-configured");
        CancellationToken ct = TestContext.Current.CancellationToken;

        string configuredExe = await CreateDummyFileAsync(tempDir.GetPath(Path.Combine("configured", "gswin64c.exe")), ct);
        string bundledDll = await CreateDummyFileAsync(tempDir.GetPath(Path.Combine("bundled", "gsdll64.dll")), ct);
        string pathDir = Path.GetDirectoryName(await CreateDummyFileAsync(tempDir.GetPath(Path.Combine("path", "gswin64c.exe")), ct))!;
        string programFilesRoot = tempDir.GetPath("pf");
        await CreateDummyFileAsync(Path.Combine(programFilesRoot, "gs", "gs10.04.0", "bin", "gswin64c.exe"), ct);
        string userProfile = tempDir.GetPath("profile");
        await CreateDummyFileAsync(Path.Combine(userProfile, "scoop", "apps", "ghostscript", "current", "bin", "gswin64c.exe"), ct);

        var locator = new GhostscriptPathLocator(
            bundledLibraryProbe: () => bundledDll,
            pathEnvironmentProvider: () => pathDir,
            programFilesRootsProvider: () => [programFilesRoot],
            userProfileProvider: () => userProfile);

        string? resolved = locator.ResolvePath(configuredExe);

        resolved.ShouldBe(Path.GetFullPath(configuredExe));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("missing-gswin64c.exe")]
    public async Task GhostscriptPathLocator_NullOrMissingConfiguredPath_ResolvesBundledDllAheadOfSystemPaths(string? relativeMissingPath)
    {
        using var tempDir = new TempDirectoryScope("gs-locator-bundled");
        CancellationToken ct = TestContext.Current.CancellationToken;

        string? configuredPath = relativeMissingPath is null ? null : tempDir.GetPath(relativeMissingPath);
        string bundledDll = await CreateDummyFileAsync(tempDir.GetPath(Path.Combine("bundled", "gsdll64.dll")), ct);
        string pathDir = Path.GetDirectoryName(await CreateDummyFileAsync(tempDir.GetPath(Path.Combine("path", "gswin64c.exe")), ct))!;
        string programFilesRoot = tempDir.GetPath("pf");
        await CreateDummyFileAsync(Path.Combine(programFilesRoot, "gs", "gs10.04.0", "bin", "gswin64c.exe"), ct);
        string userProfile = tempDir.GetPath("profile");
        await CreateDummyFileAsync(Path.Combine(userProfile, "scoop", "apps", "ghostscript", "current", "bin", "gswin64c.exe"), ct);

        var locator = new GhostscriptPathLocator(
            bundledLibraryProbe: () => bundledDll,
            pathEnvironmentProvider: () => pathDir,
            programFilesRootsProvider: () => [programFilesRoot],
            userProfileProvider: () => userProfile);

        string? resolved = locator.ResolvePath(configuredPath);

        resolved.ShouldBe(Path.GetFullPath(bundledDll));
    }

    [Fact]
    public async Task GhostscriptPathLocator_WhenBundledReturnsNull_FallsBackToPathThenProgramFilesThenScoop()
    {
        using var tempDir = new TempDirectoryScope("gs-locator-system");
        CancellationToken ct = TestContext.Current.CancellationToken;

        string pathExe = await CreateDummyFileAsync(tempDir.GetPath(Path.Combine("path", "gswin64c.exe")), ct);
        string pathDir = Path.GetDirectoryName(pathExe)!;
        string programFilesRoot = tempDir.GetPath("pf");
        string pfExe = await CreateDummyFileAsync(Path.Combine(programFilesRoot, "gs", "gs10.04.0", "bin", "gswin64c.exe"), ct);
        string userProfile = tempDir.GetPath("profile");
        string scoopExe = await CreateDummyFileAsync(Path.Combine(userProfile, "scoop", "apps", "ghostscript", "current", "bin", "gswin64c.exe"), ct);

        var fromPathLocator = new GhostscriptPathLocator(
            bundledLibraryProbe: static () => null,
            pathEnvironmentProvider: () => pathDir,
            programFilesRootsProvider: () => [programFilesRoot],
            userProfileProvider: () => userProfile);
        fromPathLocator.ResolvePath(null).ShouldBe(pathExe);

        var fromProgramFilesLocator = new GhostscriptPathLocator(
            bundledLibraryProbe: static () => null,
            pathEnvironmentProvider: static () => string.Empty,
            programFilesRootsProvider: () => [programFilesRoot],
            userProfileProvider: () => userProfile);
        fromProgramFilesLocator.ResolvePath(null).ShouldBe(pfExe);

        var fromScoopLocator = new GhostscriptPathLocator(
            bundledLibraryProbe: static () => null,
            pathEnvironmentProvider: static () => string.Empty,
            programFilesRootsProvider: static () => [],
            userProfileProvider: () => userProfile);
        fromScoopLocator.ResolvePath(null).ShouldBe(scoopExe);
    }

    [Fact]
    public void GhostscriptPathLocator_WhenNoCandidateExists_ReturnsNull()
    {
        using var tempDir = new TempDirectoryScope("gs-locator-none");

        var locator = new GhostscriptPathLocator(
            bundledLibraryProbe: static () => null,
            pathEnvironmentProvider: static () => string.Empty,
            programFilesRootsProvider: static () => [],
            userProfileProvider: () => tempDir.GetPath("empty-profile"));

        locator.ResolvePath(null).ShouldBeNull();
        locator.ResolvePath(tempDir.GetPath("missing.exe")).ShouldBeNull();
    }

    [Fact]
    public async Task PostScriptGhostscriptRenderer_WhenLocatorResolvesDll_InvokesHostExeWithRenderPsFlagAndDecodesPage()
    {
        using var tempDir = new TempDirectoryScope("gs-renderer-bundled");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string bundledDll = await CreateDummyFileAsync(tempDir.GetPath("gsdll64.dll"), ct);
        string hostExe = await CreateDummyFileAsync(tempDir.GetPath("YesVirtualPrinter.App.exe"), ct);
        string rawPrnPath = tempDir.GetPath(Path.Combine("job", "raw.prn"));
        byte[] psPayload = PrintPayloadSamples.CreatePostScriptStandard();
        Directory.CreateDirectory(Path.GetDirectoryName(rawPrnPath)!);
        await File.WriteAllBytesAsync(rawPrnPath, psPayload, ct);

        var settingsStore = new JsonSettingsStore(tempDir.DirectoryPath);
        await settingsStore.SaveAsync(new AppSettings { GhostscriptPath = null, DefaultPostScriptDpi = 150 }, ct);

        var processRunner = new StubPngProcessRunner(pageCount: 1);
        var renderer = new PostScriptGhostscriptRenderer(
            new StubGhostscriptPathLocator(bundledDll),
            processRunner,
            settingsStore,
            logGuard.CreateLogger<PostScriptGhostscriptRenderer>(),
            executablePathProvider: () => hostExe);

        string pageOutputDir = tempDir.GetPath("pages");
        var job = new PrintJob
        {
            Id = Guid.NewGuid(),
            SequenceNumber = 1,
            ReceivedAtUtc = TestTimeBaseline.DefaultUtcNow,
            Protocol = DetectedProtocol.PostScript,
            Status = PrintJobStatus.Rendering,
            PayloadByteLength = psPayload.LongLength,
            RawPayloadPath = rawPrnPath,
            RenderParameters = new RenderParameters { Dpi = 150 },
        };

        RenderOutput result = await renderer.RenderAsync(job, psPayload, pageOutputDir, ct);

        result.Success.ShouldBeTrue();
        result.Pages.Count.ShouldBe(1);
        result.Pages[0].PixelWidth.ShouldBe(12);
        result.Pages[0].PixelHeight.ShouldBe(10);

        processRunner.RecordedRequests.Count.ShouldBe(1);
        ProcessRunRequest request = processRunner.RecordedRequests[0];
        request.FileName.ShouldBe(hostExe);
        request.Arguments[0].ShouldBe("--render-ps");
        request.Arguments.Skip(1).ShouldBe(
            GhostscriptCommandBuilder.BuildArguments(rawPrnPath, Path.Combine(pageOutputDir, "page_%04d.png"), 150));

        logGuard.AssertClean();
    }

    [Fact]
    public async Task PostScriptGhostscriptRenderer_WhenLocatorReturnsNull_ReturnsGsNotFoundWithoutBypassingLocator()
    {
        using var tempDir = new TempDirectoryScope("gs-renderer-null");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string hostExe = await CreateDummyFileAsync(tempDir.GetPath("YesVirtualPrinter.App.exe"), ct);
        var settingsStore = new JsonSettingsStore(tempDir.DirectoryPath);
        await settingsStore.SaveAsync(new AppSettings { GhostscriptPath = null }, ct);

        var processRunner = new StubPngProcessRunner(pageCount: 1);
        var renderer = new PostScriptGhostscriptRenderer(
            new StubGhostscriptPathLocator(null),
            processRunner,
            settingsStore,
            logGuard.CreateLogger<PostScriptGhostscriptRenderer>(),
            executablePathProvider: () => hostExe);

        byte[] psPayload = PrintPayloadSamples.CreatePostScriptStandard();
        var job = new PrintJob
        {
            Id = Guid.NewGuid(),
            SequenceNumber = 1,
            ReceivedAtUtc = TestTimeBaseline.DefaultUtcNow,
            Protocol = DetectedProtocol.PostScript,
            Status = PrintJobStatus.Rendering,
            PayloadByteLength = psPayload.LongLength,
            RenderParameters = new RenderParameters { Dpi = 150 },
        };

        RenderOutput result = await renderer.RenderAsync(job, psPayload, tempDir.GetPath("pages"), ct);

        result.Success.ShouldBeFalse();
        result.ErrorCode.ShouldBe("GS_NOT_FOUND");
        processRunner.RecordedRequests.ShouldBeEmpty();
        logGuard.AssertClean();
    }

    [Fact]
    public async Task PostScriptGhostscriptRenderer_WhenConfiguredPathIsExecutable_InvokesExecutableDirectlyWithoutRenderPsFlag()
    {
        using var tempDir = new TempDirectoryScope("gs-renderer-exe");
        using var logGuard = new FakeLogGuard();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string explicitExe = await CreateDummyFileAsync(tempDir.GetPath(Path.Combine("external", "gswin64c.exe")), ct);
        string bundledDll = await CreateDummyFileAsync(tempDir.GetPath("gsdll64.dll"), ct);
        string hostExe = await CreateDummyFileAsync(tempDir.GetPath("YesVirtualPrinter.App.exe"), ct);
        string rawPrnPath = tempDir.GetPath(Path.Combine("job", "raw.prn"));
        byte[] psPayload = PrintPayloadSamples.CreatePostScriptStandard();
        Directory.CreateDirectory(Path.GetDirectoryName(rawPrnPath)!);
        await File.WriteAllBytesAsync(rawPrnPath, psPayload, ct);

        var settingsStore = new JsonSettingsStore(tempDir.DirectoryPath);
        await settingsStore.SaveAsync(new AppSettings { GhostscriptPath = explicitExe }, ct);

        var processRunner = new StubPngProcessRunner(pageCount: 1);
        var renderer = new PostScriptGhostscriptRenderer(
            new StubGhostscriptPathLocator(bundledDll),
            processRunner,
            settingsStore,
            logGuard.CreateLogger<PostScriptGhostscriptRenderer>(),
            executablePathProvider: () => hostExe);

        string pageOutputDir = tempDir.GetPath("pages");
        var job = new PrintJob
        {
            Id = Guid.NewGuid(),
            SequenceNumber = 1,
            ReceivedAtUtc = TestTimeBaseline.DefaultUtcNow,
            Protocol = DetectedProtocol.PostScript,
            Status = PrintJobStatus.Rendering,
            PayloadByteLength = psPayload.LongLength,
            RawPayloadPath = rawPrnPath,
            RenderParameters = new RenderParameters { Dpi = 203 },
        };

        RenderOutput result = await renderer.RenderAsync(job, psPayload, pageOutputDir, ct);

        result.Success.ShouldBeTrue();
        processRunner.RecordedRequests.Count.ShouldBe(1);
        ProcessRunRequest request = processRunner.RecordedRequests[0];
        request.FileName.ShouldBe(Path.GetFullPath(explicitExe));
        request.Arguments.ShouldNotContain(a => string.Equals(a, "--render-ps", StringComparison.OrdinalIgnoreCase));
        request.Arguments.ShouldBe(
            GhostscriptCommandBuilder.BuildArguments(rawPrnPath, Path.Combine(pageOutputDir, "page_%04d.png"), 203));

        logGuard.AssertClean();
    }

    private static async Task<string> CreateDummyFileAsync(string path, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, [0x4D, 0x5A], ct).ConfigureAwait(false);
        return Path.GetFullPath(path);
    }

    private sealed class StubGhostscriptPathLocator(string? resolvedPath) : IGhostscriptPathLocator
    {
        public string? ResolvePath(string? configuredPath) => resolvedPath;
    }

    private sealed class StubPngProcessRunner(int pageCount) : IProcessRunner
    {
        public List<ProcessRunRequest> RecordedRequests { get; } = [];

        public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default)
        {
            RecordedRequests.Add(request);

            string outputPattern = request.Arguments
                .First(static arg => arg.StartsWith("-sOutputFile=", StringComparison.Ordinal))["-sOutputFile=".Length..];

            byte[] pngBytes = CreateSamplePngBytes();
            for (int i = 1; i <= pageCount; i++)
            {
                string pagePath = outputPattern.Replace("%04d", i.ToString("0000", CultureInfo.InvariantCulture), StringComparison.Ordinal);
                Directory.CreateDirectory(Path.GetDirectoryName(pagePath)!);
                await File.WriteAllBytesAsync(pagePath, pngBytes, cancellationToken).ConfigureAwait(false);
            }

            return new ProcessRunResult(
                ExitCode: 0,
                StandardOutput: string.Empty,
                StandardError: string.Empty,
                TimedOut: false,
                IsElevationCancelled: false,
                LaunchError: null);
        }

        private static byte[] CreateSamplePngBytes()
        {
            using var bitmap = new SKBitmap(12, 10);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.White);
            using SKImage image = SKImage.FromBitmap(bitmap);
            using SKData encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            return encoded.ToArray();
        }
    }
}
