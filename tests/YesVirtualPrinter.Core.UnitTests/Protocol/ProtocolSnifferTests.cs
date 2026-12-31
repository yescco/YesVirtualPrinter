using Shouldly;
using Xunit;
using YesVirtualPrinter.Core.Models;
using YesVirtualPrinter.Core.Protocol;
using YesVirtualPrinter.TestSupport.TestData;

namespace YesVirtualPrinter.Core.UnitTests.Protocol;

public sealed class ProtocolSnifferTests
{
    public static TheoryData<string, byte[], DetectedProtocol> ProtocolEquivalenceCases => new()
    {
        { "MOD_CORE_001_1: Standard PostScript", PrintPayloadSamples.CreatePostScriptStandard(), DetectedProtocol.PostScript },
        { "MOD_CORE_001_2: PostScript with BOM and CTRL-D", PrintPayloadSamples.CreatePostScriptWithBomAndCtrlD(), DetectedProtocol.PostScript },
        { "MOD_CORE_001_3: PostScript with UEL and PJL", PrintPayloadSamples.CreatePostScriptWithUelAndPjl(), DetectedProtocol.PostScript },
        { "MOD_CORE_001_4: Standard ZPL", PrintPayloadSamples.CreateZplStandard(), DetectedProtocol.Zpl },
        { "MOD_CORE_001_5: ZPL with BOM, PJL, ~DG, lowercase", PrintPayloadSamples.CreateZplWithPjlAndLowercase(), DetectedProtocol.Zpl },
        { "MOD_CORE_001_6: Valid CPCL 5-integer header", PrintPayloadSamples.CreateCpclStandard(), DetectedProtocol.Cpcl },
        { "MOD_CORE_001_7: Valid ESC/POS command stream", PrintPayloadSamples.CreateEscPosStandard(), DetectedProtocol.EscPos },
        { "MOD_CORE_001_8: Invalid ! header falls back to PlainText", PrintPayloadSamples.CreateMalformedBangText(), DetectedProtocol.PlainText },
        { "MOD_CORE_001_9: Isolated 1B FF without ESC/POS falls back to PlainText", PrintPayloadSamples.CreateIsolatedUnknownEscape(), DetectedProtocol.PlainText },
        { "MOD_CORE_001_10: Plain text falls back to PlainText", PrintPayloadSamples.CreatePlainTextSample(), DetectedProtocol.PlainText },
    };

    [Theory]
    [MemberData(nameof(ProtocolEquivalenceCases))]
    public void MOD_CORE_001_Sniff_EquivalenceClasses_ReturnsExpectedProtocol(
        string scenario,
        byte[] payload,
        DetectedProtocol expected)
    {
        DetectedProtocol actual = ProtocolSniffer.Sniff(payload);

        actual.ShouldBe(expected, scenario);
    }

    [Fact]
    public void MOD_CORE_001_11_Sniff_WhenPayloadEmpty_ThrowsArgumentException()
    {
        Should.Throw<ArgumentException>(() => ProtocolSniffer.Sniff(ReadOnlySpan<byte>.Empty));
    }
}
