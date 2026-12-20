using System.IO;
using System.Text.Json;
using RegionLightOverlay.Models;
using RegionLightOverlay.Native;

namespace RegionLightOverlay.Tests;

public sealed class TargetStoreTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "rlo-tests-" + Guid.NewGuid().ToString("N"));

    private string ConfigPath => Path.Combine(_directory, "targets.json");

    private TargetStore Store => new(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch
        {
            // 临时目录清理失败不影响测试结论
        }
    }

    [Fact]
    public void SaveAndLoad_RoundTripsTargetsAndSettings()
    {
        var settings = new AppSettings { PanelTopmost = false, CloseHintShown = true };
        var target = new LightTarget
        {
            Kind = TargetKind.Region,
            Name = "区域 1",
            Brightness = 137,
            Left = 10,
            Top = 20,
            Width = 300,
            Height = 200,
            ScreenWidth = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
            ScreenHeight = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN)
        };

        Store.Save(new[] { target }, settings);
        var loaded = Store.Load();

        Assert.Null(loaded.Warning);
        Assert.False(loaded.Settings.PanelTopmost);
        Assert.True(loaded.Settings.CloseHintShown);
        var restored = Assert.Single(loaded.Targets);
        Assert.Equal(TargetKind.Region, restored.Kind);
        Assert.Equal(137, restored.Brightness, 3);
        Assert.Equal(new[] { 10, 20, 300, 200 }, new[] { restored.Left, restored.Top, restored.Width, restored.Height });
    }

    [Fact]
    public void Save_DoesNotPersistWindowHandle()
    {
        var target = new LightTarget
        {
            Kind = TargetKind.Window,
            Name = "记事本",
            ProcessName = "notepad.exe",
            WindowTitle = "无标题 - 记事本",
            WindowClassName = "Notepad",
            WindowHandle = 123456
        };

        Store.Save(new[] { target }, new AppSettings());

        Assert.DoesNotContain("WindowHandle", File.ReadAllText(ConfigPath));
    }

    [Fact]
    public void Load_LegacyArrayFormat_IsAccepted()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(ConfigPath, """
            [
              { "Id": "a", "Kind": "FullScreen", "Name": "全屏", "Brightness": 143 }
            ]
            """);

        var loaded = Store.Load();

        Assert.Null(loaded.Warning);
        Assert.Equal(TargetKind.FullScreen, Assert.Single(loaded.Targets).Kind);
    }

    [Fact]
    public void Load_CorruptFile_IsQuarantinedAndNotOverwritten()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(ConfigPath, "{ \"Version\": 1, \"Targets\": [ { \"Kind\": ");

        var loaded = Store.Load();

        Assert.NotNull(loaded.Warning);
        Assert.Empty(loaded.Targets);
        Assert.Single(Directory.GetFiles(_directory, "targets.corrupt-*.json"));
    }

    [Fact]
    public void Load_DropsDuplicateFullScreenTargets()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new
        {
            Version = 1,
            Targets = new object[]
            {
                new { Id = "1", Kind = "FullScreen", Name = "全屏", Brightness = 120 },
                new { Id = "2", Kind = "FullScreen", Name = "全屏副本", Brightness = 150 }
            }
        }, new JsonSerializerOptions { WriteIndented = true }));

        var loaded = Store.Load();

        var single = Assert.Single(loaded.Targets);
        Assert.Equal(120, single.Brightness, 3);
    }

    [Fact]
    public void Load_DropsRegionWithInvalidSize()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new
        {
            Version = 1,
            Targets = new object[]
            {
                new { Id = "bad", Kind = "Region", Width = -40, Height = -40 },
                new
                {
                    Id = "good", Kind = "Region", Width = 200, Height = 150,
                    ScreenWidth = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
                    ScreenHeight = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN)
                }
            }
        }, new JsonSerializerOptions { WriteIndented = true }));

        var loaded = Store.Load();

        Assert.Equal("good", Assert.Single(loaded.Targets).Id);
    }

    [Fact]
    public void Load_ScalesRegionSavedOnDifferentScreen()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new
        {
            Version = 1,
            Targets = new object[]
            {
                new
                {
                    Id = "scaled", Kind = "Region", Left = 100, Top = 100, Width = 200, Height = 200,
                    ScreenWidth = 1000, ScreenHeight = 1000
                }
            }
        }, new JsonSerializerOptions { WriteIndented = true }));

        var loaded = Store.Load();
        var region = Assert.Single(loaded.Targets);

        var screenWidth = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        var screenHeight = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
        var expectedLeft = (int)Math.Round(100 * (screenWidth / 1000.0));
        var expectedTop = (int)Math.Round(100 * (screenHeight / 1000.0));

        Assert.InRange(region.Left, expectedLeft - 2, expectedLeft + 2);
        Assert.InRange(region.Top, expectedTop - 2, expectedTop + 2);
        Assert.InRange(region.Width, 2 * expectedLeft - 2, 2 * expectedLeft + 2);
    }

    [Fact]
    public void Load_ClampsBrightness()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new
        {
            Version = 1,
            Targets = new object[]
            {
                new
                {
                    Id = "bright", Kind = "Region", Brightness = 350, Width = 100, Height = 100,
                    ScreenWidth = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
                    ScreenHeight = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN)
                }
            }
        }, new JsonSerializerOptions { WriteIndented = true }));

        var loaded = Store.Load();

        Assert.Equal(200, Assert.Single(loaded.Targets).Brightness, 3);
    }

    [Fact]
    public void Load_FutureVersion_IsRejectedWithoutTouchingFile()
    {
        Directory.CreateDirectory(_directory);
        var content = "{ \"Version\": 99, \"Targets\": [] }";
        File.WriteAllText(ConfigPath, content);

        var loaded = Store.Load();

        Assert.NotNull(loaded.Warning);
        Assert.Empty(loaded.Targets);
        Assert.Equal(content, File.ReadAllText(ConfigPath));
    }
}
