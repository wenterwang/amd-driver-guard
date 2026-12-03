using AmdDriverGuard.Fix;
using Xunit;

namespace AmdDriverGuard.Tests;

/// <summary>驱动下载与缓存路径的纯逻辑测试（不联网、不写系统目录）。</summary>
public class DriverInstallerTests
{
    [Fact]
    public void DownloadProgress_Percent_IsCalculatedAndClamped()
    {
        Assert.Equal(50, new DriverDownloadProgress(50, 100).Percent);
        Assert.Equal(0, new DriverDownloadProgress(50, null).Percent);
        Assert.Equal(0, new DriverDownloadProgress(50, 0).Percent);
        Assert.Equal(100, new DriverDownloadProgress(200, 100).Percent);
    }

    [Fact]
    public void CacheDirectory_IsOutsideProgramFolder()
    {
        // 发布包不能再附带驱动：缓存必须落在用户目录，而不是 exe 同级
        Assert.NotEqual(AppContext.BaseDirectory.TrimEnd('\\', '/'),
            DriverInstaller.DriverCacheDirectory.TrimEnd('\\', '/'));
        Assert.Contains("AMD-Driver-Guard", DriverInstaller.DriverCacheDirectory);
        Assert.EndsWith(".exe", DriverInstaller.CachedInstallerPath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VerifySha256_ReturnsFalseForMissingFile()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"amd-driver-guard-missing-{Guid.NewGuid():N}.exe");
        Assert.False(await DriverInstaller.VerifySha256Async(missing));
    }

    [Fact]
    public void ExpectedSha256_IsValidSha256Hex()
    {
        Assert.Equal(64, DriverInstaller.ExpectedSha256.Length);
        Assert.All(DriverInstaller.ExpectedSha256, c =>
            Assert.True(Uri.IsHexDigit(c), $"非法十六进制字符: {c}"));
    }
}
