using WakeDashboard.Core.Services;
using Xunit;

namespace WakeDashboard.Tests;

public sealed class MagicPacketBuilderTests
{
    [Theory]
    [InlineData("AA-BB-CC-DD-EE-FF")]
    [InlineData("aa:bb:cc:dd:ee:ff")]
    [InlineData("AABBCCDDEEFF")]
    [InlineData("AABB.CCDD.EEFF")]
    public void Build_ValidMacFormats_CreatesStandard102ByteMagicPacket(string mac)
    {
        var packet = MagicPacketBuilder.Build(mac);

        Assert.Equal(102, packet.Length);
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(0xFF, packet[i]);
        }

        byte[] expectedMac = [0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF];
        for (var rep = 0; rep < 16; rep++)
        {
            var offset = 6 + (rep * 6);
            Assert.Equal(expectedMac, packet[offset..(offset + 6)]);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("AA-BB-CC-DD-EE")]
    [InlineData("AA-BB-CC-DD-EE-FF-01")]
    [InlineData("GG-BB-CC-DD-EE-FF")]
    public void Build_InvalidMac_ThrowsFormatException(string mac)
    {
        Assert.Throws<FormatException>(() => MagicPacketBuilder.Build(mac));
    }

    [Fact]
    public void NormalizeMacAddress_FormatsUpperCaseWithHyphens()
    {
        Assert.Equal("AA-BB-CC-DD-EE-FF", MagicPacketBuilder.NormalizeMacAddress("aa:bb:cc:dd:ee:ff"));
    }
}
