using Fx3uPlcMonitor.Communication;
using Xunit;

namespace Fx3uPlcMonitor.Tests;

public class Fx3uProtocolTests
{
    [Fact]
    public void BuildReadY0ToY17Command_MatchesSpecExactBytes()
    {
        byte[] actual = Fx3uProtocol.BuildReadY0ToY17Command();
        Assert.Equal("02 30 30 30 41 30 30 32 03 36 36", Fx3uProtocol.FormatHex(actual));
    }

    [Fact]
    public void BuildReadX0ToX17Command_MatchesSpecExactBytes()
    {
        byte[] actual = Fx3uProtocol.BuildReadX0ToX17Command();
        Assert.Equal("02 30 30 30 38 30 30 32 03 35 44", Fx3uProtocol.FormatHex(actual));
    }

    [Theory]
    [InlineData(0, true, "02 37 30 30 30 35 03 46 46")]   // Y0 ON
    [InlineData(0, false, "02 38 30 30 30 35 03 30 30")]  // Y0 OFF
    [InlineData(1, true, "02 37 30 31 30 35 03 30 30")]   // Y1 ON
    [InlineData(1, false, "02 38 30 31 30 35 03 30 31")]  // Y1 OFF
    [InlineData(2, true, "02 37 30 32 30 35 03 30 31")]   // Y2 ON
    [InlineData(2, false, "02 38 30 32 30 35 03 30 32")]  // Y2 OFF
    [InlineData(3, true, "02 37 30 33 30 35 03 30 32")]   // Y3 ON
    [InlineData(3, false, "02 38 30 33 30 35 03 30 33")]  // Y3 OFF
    [InlineData(4, true, "02 37 30 34 30 35 03 30 33")]   // Y4 ON
    [InlineData(4, false, "02 38 30 34 30 35 03 30 34")]  // Y4 OFF
    [InlineData(5, true, "02 37 30 35 30 35 03 30 34")]   // Y5 ON
    [InlineData(5, false, "02 38 30 35 30 35 03 30 35")]  // Y5 OFF
    [InlineData(6, true, "02 37 30 36 30 35 03 30 35")]   // Y6 ON
    [InlineData(6, false, "02 38 30 36 30 35 03 30 36")]  // Y6 OFF
    [InlineData(7, true, "02 37 30 37 30 35 03 30 36")]   // Y7 ON
    [InlineData(7, false, "02 38 30 37 30 35 03 30 37")]  // Y7 OFF
    [InlineData(8, true, "02 37 30 38 30 35 03 30 37")]   // Y10 ON
    [InlineData(8, false, "02 38 30 38 30 35 03 30 38")]  // Y10 OFF
    [InlineData(9, true, "02 37 30 39 30 35 03 30 38")]   // Y11 ON
    [InlineData(9, false, "02 38 30 39 30 35 03 30 39")]  // Y11 OFF
    [InlineData(10, true, "02 37 30 41 30 35 03 31 30")]  // Y12 ON
    [InlineData(10, false, "02 38 30 41 30 35 03 31 31")] // Y12 OFF
    [InlineData(11, true, "02 37 30 42 30 35 03 31 31")]  // Y13 ON
    [InlineData(11, false, "02 38 30 42 30 35 03 31 32")] // Y13 OFF
    [InlineData(12, true, "02 37 30 43 30 35 03 31 32")]  // Y14 ON
    [InlineData(12, false, "02 38 30 43 30 35 03 31 33")] // Y14 OFF
    [InlineData(13, true, "02 37 30 44 30 35 03 31 33")]  // Y15 ON
    [InlineData(13, false, "02 38 30 44 30 35 03 31 34")] // Y15 OFF
    [InlineData(14, true, "02 37 30 45 30 35 03 31 34")]  // Y16 ON
    [InlineData(14, false, "02 38 30 45 30 35 03 31 35")] // Y16 OFF
    [InlineData(15, true, "02 37 30 46 30 35 03 31 35")]  // Y17 ON
    [InlineData(15, false, "02 38 30 46 30 35 03 31 36")] // Y17 OFF
    public void BuildForceYCommand_All32SpecCommands_MatchExactBytes(int pointIndex, bool turnOn, string expectedHex)
    {
        byte[] actual = Fx3uProtocol.BuildForceYCommand(pointIndex, turnOn);
        Assert.Equal(expectedHex, Fx3uProtocol.FormatHex(actual));
    }

    [Fact]
    public void ParseBitStatesResponse_5584Frame_DecodesCorrectOctalPoints()
    {
        // 02 '5' '5' '8' '4' 03 'D' '9'
        byte[] frame = [0x02, 0x35, 0x35, 0x38, 0x34, 0x03, 0x44, 0x39];

        bool[] states = Fx3uProtocol.ParseBitStatesResponse(frame, verifyChecksum: true);

        Assert.Equal(16, states.Length);
        // ON 的接點：0(Y0), 2(Y2), 4(Y4), 6(Y6), 10(Y12), 15(Y17)
        int[] expectedOn = [0, 2, 4, 6, 10, 15];
        for (int i = 0; i < 16; i++)
        {
            bool shouldBeOn = expectedOn.Contains(i);
            Assert.Equal(shouldBeOn, states[i]);
        }
    }

    [Fact]
    public void ParseBitStatesResponse_InvalidChecksum_ThrowsWhenStrict()
    {
        // 需求範例中誤植的 C3 校驗碼應在嚴格模式被攔截，關閉驗證時則可解析
        byte[] frameWithSpecTypoChecksum = [0x02, 0x35, 0x35, 0x38, 0x34, 0x03, 0x43, 0x33];

        Assert.Throws<InvalidDataException>(() =>
            Fx3uProtocol.ParseBitStatesResponse(frameWithSpecTypoChecksum, verifyChecksum: true));

        bool[] parsedWithoutChecksum = Fx3uProtocol.ParseBitStatesResponse(frameWithSpecTypoChecksum, verifyChecksum: false);
        Assert.True(parsedWithoutChecksum[0]);  // Y0/X0
        Assert.True(parsedWithoutChecksum[15]); // Y17/X17
    }

    [Fact]
    public void GetPointName_MapsOctalAddressesCorrectly()
    {
        string[] expectedY =
        [
            "Y0", "Y1", "Y2", "Y3", "Y4", "Y5", "Y6", "Y7",
            "Y10", "Y11", "Y12", "Y13", "Y14", "Y15", "Y16", "Y17"
        ];

        for (int i = 0; i < 16; i++)
        {
            Assert.Equal(expectedY[i], Fx3uProtocol.GetPointName("Y", i));
        }
    }

    [Fact]
    public void ToggleY_InSimulatedClient_FlipsBasedOnCurrentReadState()
    {
        using var sim = new Fx3uSimulatedClient();
        sim.Connect("SIM");

        bool[] initialY = sim.ReadY0ToY17();
        Assert.False(initialY[0]); // Y0 初始為 OFF

        // 目前為 OFF -> Toggle 應送出 ON
        bool afterFirstToggle = sim.ToggleY(0, initialY[0]);
        Assert.True(afterFirstToggle);
        Assert.True(sim.ReadY0ToY17()[0]);

        // 目前為 ON -> Toggle 應送出 OFF
        bool afterSecondToggle = sim.ToggleY(0, afterFirstToggle);
        Assert.False(afterSecondToggle);
        Assert.False(sim.ReadY0ToY17()[0]);
    }
}
