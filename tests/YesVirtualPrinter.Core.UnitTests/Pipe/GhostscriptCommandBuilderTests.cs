using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Commands;

namespace YesVirtualPrinter.Core.UnitTests.Pipe;

public sealed class GhostscriptCommandBuilderTests
{
    [Fact]
    public void MOD_PIPE_001_1_BuildArguments_IncludesSandboxFlagsDpiAndSingleEntrySpacedPaths()
    {
        const string inputPrnPath = @"C:\Users\Test User\Yes Virtual Printer\job 01\raw.prn";
        const string outputPattern = @"C:\Users\Test User\Yes Virtual Printer\job 01\page_%04d.png";

        IReadOnlyList<string> args = GhostscriptCommandBuilder.BuildArguments(inputPrnPath, outputPattern, 203);

        args.ShouldContain(a => string.Equals(a, "-dSAFER", StringComparison.Ordinal));
        args.ShouldContain(a => string.Equals(a, "-dBATCH", StringComparison.Ordinal));
        args.ShouldContain(a => string.Equals(a, "-dNOPAUSE", StringComparison.Ordinal));
        args.ShouldContain(a => string.Equals(a, "-dQUIET", StringComparison.Ordinal));
        args.ShouldContain(a => string.Equals(a, "-sDEVICE=png16m", StringComparison.Ordinal));
        args.ShouldContain(a => string.Equals(a, "-r203", StringComparison.Ordinal));
        args.ShouldContain(a => string.Equals(a, $"-sOutputFile={outputPattern}", StringComparison.Ordinal));
        args.ShouldContain(a => string.Equals(a, inputPrnPath, StringComparison.Ordinal));
        args.ShouldNotContain(arg => arg.StartsWith('"') || arg.EndsWith('"'));
    }

    [Theory]
    [InlineData(10, 72)]
    [InlineData(2400, 600)]
    public void MOD_PIPE_001_2_BuildArguments_ClampsDpiWithinSupportedRange(int requestedDpi, int expectedDpi)
    {
        IReadOnlyList<string> args = GhostscriptCommandBuilder.BuildArguments(
            @"C:\jobs\raw.prn",
            @"C:\jobs\page_%04d.png",
            requestedDpi);

        args.ShouldContain(a => string.Equals(a, $"-r{expectedDpi}", StringComparison.Ordinal));
        args.ShouldNotContain(a => string.Equals(a, $"-r{requestedDpi}", StringComparison.Ordinal));
    }

    [Fact]
    public void MOD_PIPE_001_3_SortOutputPageFiles_OrdersPagesNumerically()
    {
        string[] shuffledPadded =
        [
            @"C:\out\page_0012.png",
            @"C:\out\page_0002.png",
            @"C:\out\page_0010.png",
            @"C:\out\page_0001.png",
            @"C:\out\page_0011.png",
            @"C:\out\page_0003.png",
            @"C:\out\page_0009.png",
            @"C:\out\page_0004.png",
            @"C:\out\page_0008.png",
            @"C:\out\page_0005.png",
            @"C:\out\page_0007.png",
            @"C:\out\page_0006.png",
        ];

        IReadOnlyList<string> sortedPadded = GhostscriptCommandBuilder.SortOutputPageFiles(shuffledPadded);

        sortedPadded.ShouldBe(
        [
            @"C:\out\page_0001.png",
            @"C:\out\page_0002.png",
            @"C:\out\page_0003.png",
            @"C:\out\page_0004.png",
            @"C:\out\page_0005.png",
            @"C:\out\page_0006.png",
            @"C:\out\page_0007.png",
            @"C:\out\page_0008.png",
            @"C:\out\page_0009.png",
            @"C:\out\page_0010.png",
            @"C:\out\page_0011.png",
            @"C:\out\page_0012.png",
        ]);

        string[] shuffledUnpadded =
        [
            @"C:\out\page_10.png",
            @"C:\out\page_2.png",
            @"C:\out\page_12.png",
            @"C:\out\page_1.png",
        ];

        IReadOnlyList<string> sortedUnpadded = GhostscriptCommandBuilder.SortOutputPageFiles(shuffledUnpadded);

        sortedUnpadded.ShouldBe(
        [
            @"C:\out\page_1.png",
            @"C:\out\page_2.png",
            @"C:\out\page_10.png",
            @"C:\out\page_12.png",
        ]);
    }

    [Fact]
    public void MOD_PIPE_001_4_BuildBundledProcessArguments_PrependsRenderPsFlagBeforeBuildArguments()
    {
        const string inputPrnPath = @"C:\Users\Test User\Yes Virtual Printer\job 01\raw.prn";
        const string outputPattern = @"C:\Users\Test User\Yes Virtual Printer\job 01\page_%04d.png";

        IReadOnlyList<string> baseArgs = GhostscriptCommandBuilder.BuildArguments(inputPrnPath, outputPattern, 2400);
        IReadOnlyList<string> bundledArgs = GhostscriptCommandBuilder.BuildBundledProcessArguments(inputPrnPath, outputPattern, 2400);

        bundledArgs.Count.ShouldBe(baseArgs.Count + 1);
        bundledArgs[0].ShouldBe("--render-ps");
        bundledArgs.Skip(1).ShouldBe(baseArgs);
        bundledArgs.ShouldContain(a => string.Equals(a, "-dSAFER", StringComparison.Ordinal));
        bundledArgs.ShouldContain(a => string.Equals(a, "-dBATCH", StringComparison.Ordinal));
        bundledArgs.ShouldContain(a => string.Equals(a, "-dNOPAUSE", StringComparison.Ordinal));
        bundledArgs.ShouldContain(a => string.Equals(a, "-dQUIET", StringComparison.Ordinal));
        bundledArgs.ShouldContain(a => string.Equals(a, "-sDEVICE=png16m", StringComparison.Ordinal));
        bundledArgs.ShouldContain(a => string.Equals(a, "-r600", StringComparison.Ordinal));
        bundledArgs.ShouldContain(a => string.Equals(a, $"-sOutputFile={outputPattern}", StringComparison.Ordinal));
        bundledArgs.ShouldContain(a => string.Equals(a, inputPrnPath, StringComparison.Ordinal));
    }

    [Fact]
    public void MOD_PIPE_001_5_ValidateAndNormalizeRenderPsArguments_ReturnsNormalizedPathsAndRequiredSafetySwitches()
    {
        const string inputPrnPath = @"C:\jobs\job 01\raw.prn";
        const string outputPattern = @"C:\jobs\job 01\page_%04d.png";

        RenderPsArguments parsed = GhostscriptCommandBuilder.ValidateAndNormalizeRenderPsArguments(
        [
            "-r150",
            $"-sOutputFile={outputPattern}",
            inputPrnPath,
        ]);

        parsed.InputPrnPath.ShouldBe(Path.GetFullPath(inputPrnPath));
        parsed.OutputPattern.ShouldBe(outputPattern);
        parsed.GhostscriptSwitches.ShouldContain(a => string.Equals(a, "-dSAFER", StringComparison.Ordinal));
        parsed.GhostscriptSwitches.ShouldContain(a => string.Equals(a, "-dBATCH", StringComparison.Ordinal));
        parsed.GhostscriptSwitches.ShouldContain(a => string.Equals(a, "-dNOPAUSE", StringComparison.Ordinal));
        parsed.GhostscriptSwitches.ShouldContain(a => string.Equals(a, "-sDEVICE=png16m", StringComparison.Ordinal));
        parsed.GhostscriptSwitches.ShouldContain(a => string.Equals(a, "-r150", StringComparison.Ordinal));
        parsed.GhostscriptSwitches.ShouldContain(a => string.Equals(a, $"-sOutputFile={outputPattern}", StringComparison.Ordinal));
        parsed.GhostscriptSwitches.ShouldContain(a => string.Equals(a, Path.GetFullPath(inputPrnPath), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("-dNOSAFER")]
    [InlineData("-dnosafeR")]
    [InlineData("-dNOSAFER=true")]
    [InlineData("-dDELAYSAFER")]
    [InlineData("-dDELAYSAFER=1")]
    [InlineData("-dSAFER=false")]
    [InlineData("-dSAFER=0")]
    [InlineData("--permit-file-all=*")]
    [InlineData("--permit-file-read=*")]
    [InlineData("--permit-file-write=*")]
    [InlineData("-c")]
    [InlineData("-P")]
    [InlineData("-I")]
    [InlineData("-dBATCH=false")]
    [InlineData("-sDEVICE=pdfwrite")]
    [InlineData("-r71")]
    [InlineData("-r601")]
    [InlineData("-r9999")]
    [InlineData("-rabc")]
    public void MOD_PIPE_001_6_ValidateAndNormalizeRenderPsArguments_WhenUnsafeSwitchProvided_ThrowsArgumentException(string unsafeSwitch)
    {
        string[] args =
        [
            unsafeSwitch,
            "-dBATCH",
            "-dNOPAUSE",
            "-sDEVICE=png16m",
            @"-sOutputFile=C:\jobs\page_%04d.png",
            @"C:\jobs\raw.prn",
        ];

        Should.Throw<ArgumentException>(() => GhostscriptCommandBuilder.ValidateAndNormalizeRenderPsArguments(args));
    }

    [Theory]
    [InlineData("-sOutputFile=%pipe%cmd")]
    [InlineData("-sOutputFile=%stdout%")]
    [InlineData("-sOutputFile=%stderr%")]
    [InlineData(@"-sOutputFile=\\server\share\page_%04d.png")]
    [InlineData(@"-sOutputFile=C:\jobs\..\evil\page_%04d.png")]
    [InlineData(@"-sOutputFile=C:\jobs\page_%04d.txt")]
    [InlineData(@"-sOutputFile=C:\jobs\page_%s.png")]
    [InlineData("-sOutputFile=C:\\jobs\\page_\n%04d.png")]
    public void MOD_PIPE_001_6b_ValidateAndNormalizeRenderPsArguments_WhenOutputFileUnsafeOrInvalid_ThrowsArgumentException(string outputSwitch)
    {
        string[] args =
        [
            "-dSAFER",
            "-dBATCH",
            "-dNOPAUSE",
            "-sDEVICE=png16m",
            outputSwitch,
            @"C:\jobs\raw.prn",
        ];

        Should.Throw<ArgumentException>(() => GhostscriptCommandBuilder.ValidateAndNormalizeRenderPsArguments(args));
    }

    [Theory]
    [InlineData("%pipe%cmd")]
    [InlineData("  %stdin%")]
    [InlineData("C:\\jobs\\raw\n.prn")]
    public void MOD_PIPE_001_6c_ValidateAndNormalizeRenderPsArguments_WhenInputPathUnsafe_ThrowsArgumentException(string inputPath)
    {
        string[] args =
        [
            "-dSAFER",
            "-dBATCH",
            "-dNOPAUSE",
            "-sDEVICE=png16m",
            @"-sOutputFile=C:\jobs\page_%04d.png",
            inputPath,
        ];

        Should.Throw<ArgumentException>(() => GhostscriptCommandBuilder.ValidateAndNormalizeRenderPsArguments(args));
    }

    [Fact]
    public void MOD_PIPE_001_6d_ValidateAndNormalizeRenderPsArguments_DeduplicatesAllowedSwitchesAndRejectsDuplicateDpi()
    {
        RenderPsArguments parsed = GhostscriptCommandBuilder.ValidateAndNormalizeRenderPsArguments(
        [
            "-dSAFER",
            "-dSAFER",
            "-dQUIET",
            "-dQUIET",
            "-r0150",
            @"-sOutputFile=C:\jobs\page_%04d.PNG",
            @"C:\jobs\raw.prn",
        ]);

        parsed.GhostscriptSwitches.Count(static s => string.Equals(s, "-dSAFER", StringComparison.Ordinal)).ShouldBe(1);
        parsed.GhostscriptSwitches.Count(static s => string.Equals(s, "-dQUIET", StringComparison.Ordinal)).ShouldBe(1);
        parsed.GhostscriptSwitches.ShouldContain(static s => string.Equals(s, "-r150", StringComparison.Ordinal));

        Should.Throw<ArgumentException>(() => GhostscriptCommandBuilder.ValidateAndNormalizeRenderPsArguments(
        [
            "-r150",
            "-r300",
            @"-sOutputFile=C:\jobs\page_%04d.png",
            @"C:\jobs\raw.prn",
        ]));
    }

    [Theory]
    [InlineData("-dSAFER", @"C:\jobs\raw.prn", null)]
    [InlineData("-dSAFER", "-sOutputFile=", @"C:\jobs\raw.prn")]
    [InlineData("-dSAFER", "-sOutputFile=   ", @"C:\jobs\raw.prn")]
    [InlineData("-dSAFER", @"-sOutputFile=C:\jobs\page_%04d.png", null)]
    [InlineData("-dSAFER", @"-sOutputFile=C:\jobs\page_%04d.png", "   ")]
    public void MOD_PIPE_001_7_ValidateAndNormalizeRenderPsArguments_WhenOutputFileOrInputPathMissing_ThrowsArgumentException(
        string firstArg,
        string secondArg,
        string? thirdArg)
    {
        string[] args = thirdArg is null
            ? [firstArg, secondArg]
            : [firstArg, secondArg, thirdArg];

        Should.Throw<ArgumentException>(() => GhostscriptCommandBuilder.ValidateAndNormalizeRenderPsArguments(args));
    }

    [Fact]
    public void MOD_PIPE_001_8_BuildInProcessProcessorArguments_PrependsDummyProgramTokenBeforeSaferSwitch()
    {
        IReadOnlyList<string> validatedSwitches =
        [
            "-dSAFER",
            "-dBATCH",
            "-dNOPAUSE",
            "-dQUIET",
            "-sDEVICE=png16m",
            "-r150",
            @"-sOutputFile=C:\jobs\page_%04d.png",
            @"C:\jobs\raw.prn",
        ];

        IReadOnlyList<string> processorArgs = GhostscriptCommandBuilder.BuildInProcessProcessorArguments(validatedSwitches);

        processorArgs.Count.ShouldBe(validatedSwitches.Count + 1);
        processorArgs[0].ShouldBe("-gs");
        processorArgs[1].ShouldBe("-dSAFER");
        processorArgs.Skip(1).ShouldBe(validatedSwitches);
    }
}
