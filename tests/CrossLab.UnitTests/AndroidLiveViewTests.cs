using CrossLab.Contracts.Sessions;
using CrossLab.NodeAgent.Android;

namespace CrossLab.UnitTests;

public sealed class AndroidLiveViewTests
{
    private static readonly byte[] Sps = [0, 0, 0, 1, 0x67, 0x42, 0xC0, 0x29];
    private static readonly byte[] Pps = [0, 0, 0, 1, 0x68, 0xCE, 0x01];
    private static readonly byte[] Idr = [0, 0, 0, 1, 0x65, 0xB8, 0x00, 0x04, 0x11];
    private static readonly byte[] P1 = [0, 0, 0, 1, 0x41, 0x9A, 0x01, 0x02];
    private static readonly byte[] P2 = [0, 0, 0, 1, 0x41, 0x9A, 0x03];
    private static readonly byte[] SecondSlice = [0, 0, 1, 0x41, 0x40, 0x05];

    [Fact]
    public void Pictures_are_cut_where_the_next_one_starts()
    {
        var reader = new H264AccessUnitReader();
        byte[] stream = [.. Sps, .. Pps, .. Idr, .. P1, .. SecondSlice, .. P2];
        var units = new List<H264AccessUnit>();

        // ADB delivers arbitrary pieces.
        foreach (var piece in stream.Chunk(3))
        {
            units.AddRange(reader.Append(piece));
        }

        units.Add(reader.Flush()!.Value);
        Assert.Equal(3, units.Count);
        Assert.Equal([.. Sps, .. Pps, .. Idr], units[0].Data);
        Assert.True(units[0].IsKey);
        Assert.Equal([.. P1, .. SecondSlice], units[1].Data);
        Assert.False(units[1].IsKey);
        Assert.Equal(P2, units[2].Data);
        Assert.Null(reader.Flush());
        Assert.False(reader.IsBroken);
    }

    [Fact]
    public void A_pause_completes_a_picture_and_a_cut_inside_one_is_detected()
    {
        var reader = new H264AccessUnitReader();
        Assert.Empty(reader.Append([.. Sps, .. Pps, .. Idr]));
        Assert.Equal(Sps.Length + Pps.Length + Idr.Length, reader.Flush()!.Value.Data.Length);

        // Bytes that continue a picture after it was flushed mean the pause was misjudged.
        reader.Append([0x12, 0x34]);
        Assert.True(reader.IsBroken);
    }

    [Fact]
    public void Garbage_without_pictures_never_grows_without_limit()
    {
        var reader = new H264AccessUnitReader();
        reader.Append(new byte[H264AccessUnitReader.MaxUnitBytes + 1]);
        Assert.True(reader.IsBroken);
    }

    [Theory]
    [InlineData(1080, 2400, 1280, 576, 1280)]
    [InlineData(2400, 1080, 1280, 1280, 576)]
    [InlineData(1920, 1080, 1280, 1280, 720)]
    [InlineData(720, 1280, 1920, 720, 1280)]
    [InlineData(1081, 2401, 1280, 576, 1280)]
    public void Video_fits_the_size_limit_in_multiples_of_eight(int width, int height, int max, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), AndroidStreamService.VideoSize(width, height, max));

    [Theory]
    [InlineData("""{"type":"tap","x":0.5,"y":0.25}""", "input tap 540 600")]
    [InlineData("""{"type":"tap","x":1,"y":1}""", "input tap 1079 2399")]
    [InlineData("""{"type":"down","x":0,"y":0}""", "input motionevent DOWN 0 0")]
    [InlineData("""{"type":"move","x":0.1,"y":0.9}""", "input motionevent MOVE 108 2160")]
    [InlineData("""{"type":"swipe","x":0.5,"y":0.8,"x2":0.5,"y2":0.2,"durationMs":300}""", "input swipe 540 1920 540 480 300")]
    [InlineData("""{"type":"key","key":"back"}""", "input keyevent 4")]
    [InlineData("""{"type":"rotate","rotation":1}""", "settings put system accelerometer_rotation 0; settings put system user_rotation 1")]
    [InlineData("""{"type":"text","text":"it's 50% off"}""", "input text 'it'\\''s%s50%%soff'")]
    [InlineData("""{"type":"text","text":"a%sb"}""", "input text 'a%'; input text 'sb'")]
    public void Input_becomes_fixed_commands(string message, string expected) =>
        Assert.Equal((expected, null), AndroidInput.ToCommand(AndroidInput.Parse(System.Text.Encoding.UTF8.GetBytes(message)), 1080, 2400));

    [Theory]
    [InlineData("""{"type":"tap","x":1.5,"y":0.2}""")]
    [InlineData("""{"type":"tap","x":-0.1,"y":0.2}""")]
    [InlineData("""{"type":"key","key":"reboot"}""")]
    [InlineData("""{"type":"key","key":"3; reboot"}""")]
    [InlineData("""{"type":"shell","text":"reboot"}""")]
    [InlineData("""{"type":"text","text":"Grüße"}""")]
    [InlineData("""{"type":"text","text":"line\nbreak"}""")]
    [InlineData("""{"type":"text","text":""}""")]
    [InlineData("""{"type":"swipe","x":0,"y":0,"x2":1,"y2":1,"durationMs":60000}""")]
    [InlineData("""{"type":"rotate","rotation":4}""")]
    [InlineData("""not json""")]
    public void Anything_else_is_refused(string message)
    {
        var (command, error) = AndroidInput.ToCommand(AndroidInput.Parse(System.Text.Encoding.UTF8.GetBytes(message)), 1080, 2400);
        Assert.Null(command);
        Assert.NotNull(error);
    }

    [Fact]
    public void Text_is_one_quoted_argument_whatever_it_contains()
    {
        var (command, _) = AndroidInput.ToCommand(new AndroidInputMessage("text", Text: "'; rm -rf / #$(id)`id`\\"), 100, 100);
        Assert.Equal("input text ''\\'';%srm%s-rf%s/%s#$(id)`id`\\'", command);
    }

    [Fact]
    public void Device_state_is_read_from_the_shell_report()
    {
        var info = AndroidDeviceControl.ParseInfo("""
            model=sdk_gphone64_x86_64
            version=16
            api=36
            abi=x86_64
            traits=emulator,tv
            zone=Europe/Berlin
            locale=
            defaultLocale=en-US
            density=Physical density: 420
            airplane=1
            battery=  level: 100
            focus=  topResumedActivity=ActivityRecord{1 u0 com.crosslab.demo/.MainActivity t6}
            display=cur=2400x1080
            rotation=ROTATION_90
            package:org.example.b
            package:com.crosslab.demo
            """);
        Assert.Equal(new AndroidDeviceInfoDto(
            "sdk_gphone64_x86_64", "16", "36", "x86_64", 2400, 1080, 420, 1, true, true, "Europe/Berlin", "en-US", 100,
            "com.crosslab.demo/.MainActivity", info.InstalledApps), info);
        Assert.Equal(["com.crosslab.demo", "org.example.b"], info.InstalledApps);
    }

    [Theory]
    [InlineData(null, null, null, null, null, null, null, false)]
    [InlineData(1, null, null, null, null, null, null, true)]
    [InlineData(4, null, null, null, null, null, null, false)]
    [InlineData(null, "slow-3g", null, null, null, null, null, true)]
    [InlineData(null, "none", null, null, null, null, null, true)]
    [InlineData(null, "warp", null, null, null, null, null, false)]
    [InlineData(null, null, 52.52, 13.405, null, null, null, true)]
    [InlineData(null, null, 52.52, null, null, null, null, false)]
    [InlineData(null, null, 91.0, 0.0, null, null, null, false)]
    [InlineData(null, null, null, null, "America/Argentina/Buenos_Aires", null, null, true)]
    [InlineData(null, null, null, null, "Etc/GMT+5", null, null, true)]
    [InlineData(null, null, null, null, "UTC; reboot", null, null, false)]
    [InlineData(null, null, null, null, null, "de-DE", "com.crosslab.demo", true)]
    [InlineData(null, null, null, null, null, "de-DE", null, false)]
    [InlineData(null, null, null, null, null, "de DE", "com.crosslab.demo", false)]
    public void Device_settings_are_checked(
        int? rotation, string? network, double? latitude, double? longitude, string? zone, string? locale, string? package, bool valid) =>
        Assert.Equal(valid, AndroidDeviceSettings.Validate(
            new AndroidDeviceSettingsRequest(rotation, network, latitude, longitude, zone, locale, package)) is null);
}
