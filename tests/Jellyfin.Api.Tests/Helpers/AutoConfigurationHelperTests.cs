using System.Linq;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.AutoConfigurationDtos;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class AutoConfigurationHelperTests
{
    private static SystemProfileDto Linux(int cores = 8, long memoryMb = 16384, bool nvidia = false, string? node = null, params string[] hwaccels)
        => new() { OperatingSystem = "Linux", CpuCores = cores, MemoryMb = memoryMb, NvidiaDevice = nvidia, RenderNode = node, FfmpegHwaccels = hwaccels };

    [Fact]
    public void DetectHardware_PrefersNvidiaThenVaapi_AndNeedsFfmpegSupport()
    {
        Assert.Equal(HardwareAccelerationType.nvenc, AutoConfigurationHelper.DetectHardware(Linux(nvidia: true, node: "/dev/dri/renderD128", hwaccels: ["cuda", "vaapi"])).Type);
        Assert.Equal(HardwareAccelerationType.vaapi, AutoConfigurationHelper.DetectHardware(Linux(node: "/dev/dri/renderD128", hwaccels: ["vaapi"])).Type);
        Assert.Equal(HardwareAccelerationType.none, AutoConfigurationHelper.DetectHardware(Linux(node: "/dev/dri/renderD128")).Type);
    }

    [Fact]
    public void Recommend_NeverReplacesAHardwareChoiceTheAdministratorMade()
    {
        var encoding = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.qsv };

        var profile = Linux(node: "/dev/dri/renderD128", hwaccels: ["vaapi"]);
        profile.IntelDevice = true;

        var recommendations = AutoConfigurationHelper.Recommend(profile, new ServerConfiguration(), encoding);

        Assert.DoesNotContain(recommendations, r => r.Id == "hwaccel");
    }

    [Fact]
    public void Apply_ReplacesQuickSyncWhenThereIsNoIntelGraphics()
    {
        var encoding = new EncodingOptions { HardwareAccelerationType = HardwareAccelerationType.qsv };

        AutoConfigurationHelper.Apply(["hwaccel"], Linux(nvidia: true, hwaccels: ["cuda", "qsv"]), new ServerConfiguration(), encoding);

        Assert.Equal(HardwareAccelerationType.nvenc, encoding.HardwareAccelerationType);
    }

    [Fact]
    public void Recommend_KeepsWorkSequentialOnLittleMemory()
    {
        var recommendations = AutoConfigurationHelper.Recommend(Linux(cores: 16, memoryMb: 1024), new ServerConfiguration(), new EncodingOptions());

        Assert.Equal("1", recommendations.Single(r => r.Id == "scanConcurrency").Recommended);
    }

    [Fact]
    public void Apply_ChangesOnlyWhatWasChosen_AndSetsTheVaapiDevice()
    {
        var config = new ServerConfiguration();
        var encoding = new EncodingOptions();

        var applied = AutoConfigurationHelper.Apply(["hwaccel"], Linux(node: "/dev/dri/renderD129", hwaccels: ["vaapi"]), config, encoding);

        Assert.Equal(["hwaccel"], applied);
        Assert.Equal(HardwareAccelerationType.vaapi, encoding.HardwareAccelerationType);
        Assert.Equal("/dev/dri/renderD129", encoding.VaapiDevice);
        Assert.Equal(0, config.LibraryScanFanoutConcurrency);
    }

    [Fact]
    public void Recommend_IsEmptyOnceTheSettingsSuitTheMachine()
    {
        var profile = Linux();
        var config = new ServerConfiguration();
        var encoding = new EncodingOptions();
        AutoConfigurationHelper.Apply(null, profile, config, encoding);

        Assert.Empty(AutoConfigurationHelper.Recommend(profile, config, encoding));
    }
}
