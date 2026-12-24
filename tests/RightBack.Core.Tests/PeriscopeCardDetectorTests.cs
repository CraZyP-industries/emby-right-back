using RightBack.Core.Filler;

namespace RightBack.Core.Tests;

/// <summary>Periscope Film card fingerprints: stored hashes, distances, and synthetic rejects.</summary>
public sealed class PeriscopeCardDetectorTests
{
    private const int W = PeriscopeCardDetector.FrameWidth;
    private const int H = PeriscopeCardDetector.FrameHeight;

    [Fact]
    public void StoredFingerprints_Are256BitHex_AndDifferBetweenOpenAndEnd()
    {
        foreach (var hash in new[]
        {
            PeriscopeCardDetector.OpenDHash,
            PeriscopeCardDetector.OpenAHash,
            PeriscopeCardDetector.EndDHash,
            PeriscopeCardDetector.EndAHash
        })
        {
            Assert.Equal(PeriscopeCardDetector.HashBits / 4, hash.Length);
            Assert.Matches("^[0-9a-f]{64}$", hash);
        }

        Assert.Equal(0, PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.OpenDHash, PeriscopeCardDetector.OpenDHash));
        Assert.Equal(0, PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.EndAHash, PeriscopeCardDetector.EndAHash));
        Assert.True(PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.OpenDHash, PeriscopeCardDetector.EndDHash) > PeriscopeCardDetector.MaxDHashDistance);
        Assert.True(PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.OpenAHash, PeriscopeCardDetector.EndAHash) > PeriscopeCardDetector.MaxAHashDistance);
        Assert.Equal(1.0 - PeriscopeCardDetector.MaxDHashDistance / (double)PeriscopeCardDetector.HashBits, PeriscopeCardDetector.MatchScore);
        Assert.Equal("PeriscopeFilmCard", PeriscopeCardDetector.Tag);
        Assert.Equal("card-2", PeriscopeCardDetector.Rules);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(40, true)]
    [InlineData(72, true)]
    [InlineData(73, false)]
    [InlineData(128, false)]
    [InlineData(256, false)]
    public void HashDistance_AgreesWithTheMatchThreshold(int flipped, bool withinDHash)
    {
        var mutatedD = FlipBits(PeriscopeCardDetector.OpenDHash, flipped);
        var mutatedA = FlipBits(PeriscopeCardDetector.OpenAHash, flipped);
        Assert.Equal(flipped, PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.OpenDHash, mutatedD));
        Assert.Equal(flipped, PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.OpenAHash, mutatedA));
        Assert.Equal(withinDHash, PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.OpenDHash, mutatedD) <= PeriscopeCardDetector.MaxDHashDistance);
        Assert.Equal(flipped <= PeriscopeCardDetector.MaxAHashDistance,
            PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.OpenAHash, mutatedA) <= PeriscopeCardDetector.MaxAHashDistance);
    }

    [Fact]
    public void RandomFingerprints_AreFartherThanTheMatchThreshold()
    {
        var rng = new Random(21);
        for (int i = 0; i < 32; i++)
        {
            var random = RandomHash(rng);
            Assert.True(PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.OpenDHash, random) > PeriscopeCardDetector.MaxDHashDistance);
            Assert.True(PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.EndDHash, random) > PeriscopeCardDetector.MaxDHashDistance);
            Assert.True(PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.OpenAHash, random) > PeriscopeCardDetector.MaxAHashDistance);
            Assert.True(PeriscopeCardDetector.HammingDistance(PeriscopeCardDetector.EndAHash, random) > PeriscopeCardDetector.MaxAHashDistance);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(120)]
    [InlineData(200)]
    [InlineData(255)]
    public void SolidFrames_AreNotTheCard(byte value)
    {
        var frame = Enumerable.Repeat(value, W * H).ToArray();
        Assert.True(PeriscopeCardDetector.Score(frame, 0, W, H) < PeriscopeCardDetector.MatchScore);
        Assert.False(PeriscopeCardDetector.ContainsCard(frame.Concat(frame).Concat(frame).ToArray()));
    }

    [Fact]
    public void BlankRandomGradientBarsAndUnrelatedFrames_AreNotTheCard()
    {
        AssertRejected("black", Solid(0));
        AssertRejected("white", Solid(255));
        AssertRejected("gray", Solid(120));
        AssertRejected("random", RandomFrame(7));
        AssertRejected("random-2", RandomFrame(99));
        AssertRejected("hgrad", HorizontalGradient());
        AssertRejected("vgrad", VerticalGradient());
        AssertRejected("vbars", VerticalBars());
        AssertRejected("hbars", HorizontalBars());
        AssertRejected("checker", Checker());
        AssertRejected("title-like", TitleLikeLookAlike());
        AssertRejected("noise-on-gray", Grain(Solid(180), 18, 5));
    }

    [Fact]
    public void ConsecutiveUnrelatedFrames_NeverCountAsACard()
    {
        var frames = Solid(90).Concat(RandomFrame(1)).Concat(HorizontalGradient()).Concat(VerticalBars()).Concat(TitleLikeLookAlike()).ToArray();
        Assert.False(PeriscopeCardDetector.ContainsCard(frames));
        Assert.False(PeriscopeCardDetector.ContainsCard(RandomFrame(4).Concat(RandomFrame(4)).ToArray()));
    }

    private static void AssertRejected(string name, byte[] frame)
    {
        double score = PeriscopeCardDetector.Score(frame, 0, W, H);
        Assert.True(score < PeriscopeCardDetector.MatchScore, name + " scored " + score);
        Assert.False(PeriscopeCardDetector.ContainsCard(frame.Concat(frame).ToArray()), name);
    }

    private static byte[] Solid(byte value) => Enumerable.Repeat(value, W * H).ToArray();

    private static byte[] RandomFrame(int seed)
    {
        var frame = new byte[W * H];
        new Random(seed).NextBytes(frame);
        return frame;
    }

    private static byte[] HorizontalGradient()
    {
        var frame = new byte[W * H];
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                frame[y * W + x] = (byte)(x * 255 / (W - 1));
            }
        }
        return frame;
    }

    private static byte[] VerticalGradient()
    {
        var frame = new byte[W * H];
        for (int y = 0; y < H; y++)
        {
            byte v = (byte)(y * 255 / (H - 1));
            for (int x = 0; x < W; x++)
            {
                frame[y * W + x] = v;
            }
        }
        return frame;
    }

    private static byte[] VerticalBars()
    {
        var frame = new byte[W * H];
        byte[] colors = { 255, 220, 180, 140, 100, 60, 30, 0 };
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                frame[y * W + x] = colors[x * colors.Length / W];
            }
        }
        return frame;
    }

    private static byte[] HorizontalBars()
    {
        var frame = new byte[W * H];
        for (int y = 0; y < H; y++)
        {
            byte v = (byte)((y / 16) % 2 == 0 ? 210 : 40);
            for (int x = 0; x < W; x++)
            {
                frame[y * W + x] = v;
            }
        }
        return frame;
    }

    private static byte[] Checker()
    {
        var frame = new byte[W * H];
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                frame[y * W + x] = (byte)(((x / 12) + (y / 12)) % 2 == 0 ? 230 : 25);
            }
        }
        return frame;
    }

    private static byte[] TitleLikeLookAlike()
    {
        var frame = Solid(208);
        Fill(frame, 40, 90, 240, 36, 40);
        Fill(frame, 70, 140, 180, 12, 20);
        Fill(frame, 90, 160, 140, 12, 20);
        return frame;
    }

    private static byte[] Grain(byte[] frame, int amplitude, int seed)
    {
        var rng = new Random(seed);
        var copy = (byte[])frame.Clone();
        for (int i = 0; i < copy.Length; i++)
        {
            int v = copy[i] + rng.Next(-amplitude, amplitude + 1);
            copy[i] = (byte)Math.Clamp(v, 0, 255);
        }
        return copy;
    }

    private static void Fill(byte[] frame, int x0, int y0, int width, int height, byte value)
    {
        for (int y = y0; y < y0 + height && y < H; y++)
        {
            for (int x = x0; x < x0 + width && x < W; x++)
            {
                frame[y * W + x] = value;
            }
        }
    }

    private static string FlipBits(string hex, int count)
    {
        var bits = new char[hex.Length * 4];
        for (int i = 0; i < hex.Length; i++)
        {
            int nibble = Convert.ToInt32(hex[i].ToString(), 16);
            for (int b = 0; b < 4; b++)
            {
                bits[i * 4 + b] = ((nibble >> (3 - b)) & 1) == 1 ? '1' : '0';
            }
        }
        for (int i = 0; i < count; i++)
        {
            bits[i] = bits[i] == '1' ? '0' : '1';
        }
        var chars = new char[hex.Length];
        for (int i = 0; i < chars.Length; i++)
        {
            int nibble = 0;
            for (int b = 0; b < 4; b++)
            {
                nibble = (nibble << 1) | (bits[i * 4 + b] == '1' ? 1 : 0);
            }
            chars[i] = "0123456789abcdef"[nibble];
        }
        return new string(chars);
    }

    private static string RandomHash(Random rng)
    {
        var chars = new char[64];
        for (int i = 0; i < chars.Length; i++)
        {
            chars[i] = "0123456789abcdef"[rng.Next(16)];
        }
        return new string(chars);
    }
}
