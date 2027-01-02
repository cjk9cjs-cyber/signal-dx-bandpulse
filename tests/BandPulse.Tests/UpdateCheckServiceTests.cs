using System.Security.Cryptography;
using System.Text;
using BandPulse.Services;
using Xunit;

namespace BandPulse.Tests;

public sealed class UpdateCheckServiceTests
{
    [Theory]
    [InlineData("v1.2.0", 1, 2, 0)]
    [InlineData("0.5.0", 0, 5, 0)]
    [InlineData("v0.5", 0, 5, 0)]
    [InlineData("v0.8", 0, 8, 0)]
    [InlineData("0.8.0", 0, 8, 0)]
    [InlineData("v1.2.0-rc1+abc123", 1, 2, 0)]
    [InlineData("1.3", 1, 3, 0)]
    public void TryParseVersion_ParsesValidTags(string raw, int major, int minor, int build)
    {
        Assert.True(UpdateCheckService.TryParseVersion(raw, out var ver));
        Assert.Equal(new Version(major, minor, build), ver);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("latest")]
    [InlineData("v")]
    public void TryParseVersion_RejectsInvalid(string raw)
    {
        Assert.False(UpdateCheckService.TryParseVersion(raw, out _));
    }

    [Fact]
    public void ParseReleaseJson_DetectsNewerVersionAndSetupAsset()
    {
        const string json = """
        {
          "tag_name": "v1.2.0",
          "name": "Signal DX BandPulse v1.2.0",
          "body": "Highlights:\n- Cool new feature",
          "html_url": "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/tag/v1.2.0",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "name": "BandPulse-HOWTO.pdf",
              "browser_download_url": "https://example.invalid/BandPulse-HOWTO.pdf",
              "size": 12345
            },
            {
              "name": "BandPulse-1.2.0-win-x64.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.2.0-win-x64.exe",
              "size": 1000,
              "digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            },
            {
              "name": "BandPulse-1.2.0-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.2.0-Setup.exe",
              "size": 52428800,
              "digest": "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"
            },
            {
              "name": "SHA256SUMS.txt",
              "browser_download_url": "https://example.invalid/SHA256SUMS.txt",
              "size": 200
            }
          ]
        }
        """;

        var result = UpdateCheckService.ParseReleaseJson(json, new Version(1, 1, 0));

        Assert.True(result.Ok);
        Assert.True(result.UpdateAvailable);
        Assert.NotNull(result.Release);
        Assert.Equal(new Version(1, 2, 0), result.Release!.Version);
        Assert.Equal("BandPulse-1.2.0-Setup.exe", result.Release.InstallerFileName);
        Assert.Equal("https://example.invalid/BandPulse-1.2.0-Setup.exe", result.Release.InstallerUrl);
        Assert.Equal(52428800, result.Release.InstallerSizeBytes);
        Assert.Equal("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", result.Release.InstallerSha256);
        Assert.Equal("https://example.invalid/SHA256SUMS.txt", result.Release.ChecksumsUrl);
        Assert.Equal("BandPulse-1.2.0-Setup.exe", UpdateCheckService.ExpectedSetupFileName(result.Release.Version));
    }

    [Fact]
    public void ParseReleaseJson_PrefersSetupExeOverOtherExe()
    {
        const string json = """
        {
          "tag_name": "v1.1.0",
          "html_url": "https://example.invalid/release",
          "draft": false,
          "assets": [
            {
              "name": "BandPulse-1.1.0-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.1.0-Setup.exe",
              "size": 10,
              "digest": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
            },
            {
              "name": "portable.exe",
              "browser_download_url": "https://example.invalid/portable.exe",
              "size": 9,
              "digest": "sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc"
            }
          ]
        }
        """;

        var result = UpdateCheckService.ParseReleaseJson(json, new Version(1, 0, 0));
        Assert.Equal("BandPulse-1.1.0-Setup.exe", result.Release!.InstallerFileName);
        Assert.True(UpdateCheckService.IsPreferredInstaller("BandPulse-1.1.0-Setup.exe"));
        Assert.False(UpdateCheckService.IsPreferredInstaller("portable.exe"));
    }

    [Fact]
    public void ParseReleaseJson_ReportsUpToDateWhenSameOrOlder()
    {
        const string json = """
        {
          "tag_name": "v1.0.0",
          "name": "Signal DX BandPulse v1.0.0",
          "body": "",
          "html_url": "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/tag/v1.0.0",
          "draft": false,
          "assets": []
        }
        """;

        var same = UpdateCheckService.ParseReleaseJson(json, new Version(1, 0, 0));
        Assert.True(same.Ok);
        Assert.False(same.UpdateAvailable);

        var older = UpdateCheckService.ParseReleaseJson(json, new Version(1, 0, 1));
        Assert.True(older.Ok);
        Assert.False(older.UpdateAvailable);
    }

    [Fact]
    public void Tag_v0_8_is_the_same_release_as_0_8_0()
    {
        Assert.True(UpdateCheckService.TryParseVersion("v0.8", out var tag));
        Assert.True(UpdateCheckService.TryParseVersion("0.8.0", out var stored));
        Assert.Equal(stored, tag);
        Assert.Equal("0.8.0", UpdateCheckService.FormatVersion(tag));
        Assert.Equal("BandPulse-0.8.0-Setup.exe", UpdateCheckService.ExpectedSetupFileName(tag));

        const string json = """
        {
          "tag_name": "v0.8",
          "name": "Signal DX BandPulse v0.8",
          "body": "",
          "html_url": "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/tag/v0.8",
          "draft": false,
          "assets": [
            {
              "name": "BandPulse-0.8.0-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-0.8.0-Setup.exe",
              "size": 10,
              "digest": "sha256:dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd"
            }
          ]
        }
        """;

        var same = UpdateCheckService.ParseReleaseJson(json, stored);
        Assert.True(same.Ok);
        Assert.False(same.UpdateAvailable);
        Assert.Equal("BandPulse-0.8.0-Setup.exe", same.Release!.InstallerFileName);
    }

    [Fact]
    public void Version_0_8_0_sees_v0_8_1_and_selects_setup()
    {
        const string json = """
        {
          "tag_name": "v0.8.1",
          "name": "Signal DX BandPulse v0.8.1",
          "body": "",
          "html_url": "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/tag/v0.8.1",
          "draft": false,
          "assets": [
            {
              "name": "BandPulse.exe",
              "browser_download_url": "https://example.invalid/BandPulse.exe",
              "size": 20,
              "digest": "sha256:eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee"
            },
            {
              "name": "BandPulse-0.8.1.exe",
              "browser_download_url": "https://example.invalid/BandPulse-0.8.1.exe",
              "size": 20,
              "digest": "sha256:ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
            },
            {
              "name": "BandPulse-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-Setup.exe",
              "size": 10,
              "digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            },
            {
              "name": "BandPulse-0.8.1-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-0.8.1-Setup.exe",
              "size": 10,
              "digest": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
            }
          ]
        }
        """;

        var result = UpdateCheckService.ParseReleaseJson(json, new Version(0, 8, 0));
        Assert.True(result.Ok);
        Assert.True(result.UpdateAvailable);
        Assert.Equal(new Version(0, 8, 1), result.Release!.Version);
        Assert.Contains("Setup", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BandPulse.exe", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Version_0_8_1_sees_v1_0_0_and_selects_setup()
    {
        const string json = """
        {
          "tag_name": "v1.0.0",
          "name": "Signal DX BandPulse v1.0.0",
          "body": "",
          "html_url": "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/tag/v1.0.0",
          "draft": false,
          "assets": [
            {
              "name": "BandPulse.exe",
              "browser_download_url": "https://example.invalid/BandPulse.exe",
              "size": 20,
              "digest": "sha256:eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee"
            },
            {
              "name": "BandPulse-1.0.0.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.0.0.exe",
              "size": 20,
              "digest": "sha256:ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
            },
            {
              "name": "BandPulse-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-Setup.exe",
              "size": 10,
              "digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            },
            {
              "name": "BandPulse-1.0.0-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.0.0-Setup.exe",
              "size": 10,
              "digest": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
            }
          ]
        }
        """;

        var result = UpdateCheckService.ParseReleaseJson(json, new Version(0, 8, 1));
        Assert.True(result.Ok);
        Assert.True(result.UpdateAvailable);
        Assert.Equal(new Version(1, 0, 0), result.Release!.Version);
        Assert.Contains("Setup", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BandPulse.exe", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Version_1_0_0_sees_v1_0_1_and_selects_setup()
    {
        const string json = """
        {
          "tag_name": "v1.0.1",
          "name": "Signal DX BandPulse v1.0.1",
          "body": "",
          "html_url": "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/tag/v1.0.1",
          "draft": false,
          "assets": [
            {
              "name": "BandPulse.exe",
              "browser_download_url": "https://example.invalid/BandPulse.exe",
              "size": 20,
              "digest": "sha256:eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee"
            },
            {
              "name": "BandPulse-1.0.1.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.0.1.exe",
              "size": 20,
              "digest": "sha256:ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
            },
            {
              "name": "BandPulse-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-Setup.exe",
              "size": 10,
              "digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            },
            {
              "name": "BandPulse-1.0.1-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.0.1-Setup.exe",
              "size": 10,
              "digest": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
            }
          ]
        }
        """;

        var result = UpdateCheckService.ParseReleaseJson(json, new Version(1, 0, 0));
        Assert.True(result.Ok);
        Assert.True(result.UpdateAvailable);
        Assert.Equal(new Version(1, 0, 1), result.Release!.Version);
        Assert.Contains("Setup", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BandPulse.exe", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Version_1_0_1_sees_v1_0_2_and_selects_setup()
    {
        const string json = """
        {
          "tag_name": "v1.0.2",
          "name": "Signal DX BandPulse v1.0.2",
          "body": "",
          "html_url": "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/tag/v1.0.2",
          "draft": false,
          "assets": [
            {
              "name": "BandPulse.exe",
              "browser_download_url": "https://example.invalid/BandPulse.exe",
              "size": 20,
              "digest": "sha256:eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee"
            },
            {
              "name": "BandPulse-1.0.2.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.0.2.exe",
              "size": 20,
              "digest": "sha256:ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
            },
            {
              "name": "BandPulse-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-Setup.exe",
              "size": 10,
              "digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            },
            {
              "name": "BandPulse-1.0.2-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.0.2-Setup.exe",
              "size": 10,
              "digest": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
            }
          ]
        }
        """;

        var result = UpdateCheckService.ParseReleaseJson(json, new Version(1, 0, 1));
        Assert.True(result.Ok);
        Assert.True(result.UpdateAvailable);
        Assert.Equal(new Version(1, 0, 2), result.Release!.Version);
        Assert.Contains("Setup", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BandPulse.exe", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Version_1_0_2_sees_v1_0_3_and_selects_setup()
    {
        const string json = """
        {
          "tag_name": "v1.0.3",
          "name": "Signal DX BandPulse v1.0.3",
          "body": "",
          "html_url": "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/tag/v1.0.3",
          "draft": false,
          "assets": [
            {
              "name": "BandPulse.exe",
              "browser_download_url": "https://example.invalid/BandPulse.exe",
              "size": 20,
              "digest": "sha256:eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee"
            },
            {
              "name": "BandPulse-1.0.3.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.0.3.exe",
              "size": 20,
              "digest": "sha256:ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
            },
            {
              "name": "BandPulse-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-Setup.exe",
              "size": 10,
              "digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            },
            {
              "name": "BandPulse-1.0.3-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.0.3-Setup.exe",
              "size": 10,
              "digest": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
            }
          ]
        }
        """;

        var result = UpdateCheckService.ParseReleaseJson(json, new Version(1, 0, 2));
        Assert.True(result.Ok);
        Assert.True(result.UpdateAvailable);
        Assert.Equal(new Version(1, 0, 3), result.Release!.Version);
        Assert.Contains("Setup", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BandPulse.exe", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Version_1_0_3_sees_v1_0_4_and_selects_setup()
    {
        const string json = """
        {
          "tag_name": "v1.0.4",
          "name": "Signal DX BandPulse v1.0.4",
          "body": "",
          "html_url": "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/tag/v1.0.4",
          "draft": false,
          "assets": [
            {
              "name": "BandPulse.exe",
              "browser_download_url": "https://example.invalid/BandPulse.exe",
              "size": 20,
              "digest": "sha256:eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee"
            },
            {
              "name": "BandPulse-1.0.4.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.0.4.exe",
              "size": 20,
              "digest": "sha256:ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
            },
            {
              "name": "BandPulse-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-Setup.exe",
              "size": 10,
              "digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
            },
            {
              "name": "BandPulse-1.0.4-Setup.exe",
              "browser_download_url": "https://example.invalid/BandPulse-1.0.4-Setup.exe",
              "size": 10,
              "digest": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
            }
          ]
        }
        """;

        var result = UpdateCheckService.ParseReleaseJson(json, new Version(1, 0, 3));
        Assert.True(result.Ok);
        Assert.True(result.UpdateAvailable);
        Assert.Equal(new Version(1, 0, 4), result.Release!.Version);
        Assert.Contains("Setup", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BandPulse.exe", result.Release.InstallerFileName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ParseReleaseJson_IgnoresDraftRelease()
    {
        const string json = """
        {
          "tag_name": "v9.9.9",
          "draft": true,
          "assets": []
        }
        """;

        var result = UpdateCheckService.ParseReleaseJson(json, new Version(1, 0, 0));
        Assert.True(result.Ok);
        Assert.False(result.UpdateAvailable);
    }

    [Fact]
    public void ParseSha256Sums_ReadsGnuAndPrefixedLines()
    {
        const string sums = """
            # BandPulse checksums
            aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  BandPulse-1.2.0-linux-x64.tar.gz
            0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  BandPulse-1.2.0-Setup.exe
            sha256:ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff *other.exe
            """;

        Assert.Equal(
            "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            UpdateCheckService.ParseSha256Sums(sums, "BandPulse-1.2.0-Setup.exe"));
        Assert.Equal(
            "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff",
            UpdateCheckService.ParseSha256Sums(sums, "other.exe"));
        Assert.Null(UpdateCheckService.ParseSha256Sums(sums, "missing.exe"));
    }

    [Fact]
    public void VerifySha256_MatchesAndDetectsMismatch()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"bandpulse-sha-test-{Guid.NewGuid():N}.bin");
        try
        {
            byte[] payload = Encoding.UTF8.GetBytes("BandPulse installer test payload");
            File.WriteAllBytes(tempFile, payload);
            string expectedHex = Convert.ToHexString(SHA256.HashData(payload));

            Assert.True(UpdateCheckService.VerifySha256(tempFile, expectedHex.ToLowerInvariant()));
            Assert.True(UpdateCheckService.VerifySha256(tempFile, expectedHex.ToUpperInvariant()));
            Assert.True(UpdateCheckService.VerifySha256(tempFile, "sha256:" + expectedHex));
            Assert.False(UpdateCheckService.VerifySha256(tempFile, new string('0', 64)));
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
