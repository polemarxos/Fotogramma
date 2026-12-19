Option Strict On
Imports Fotogramma.Core
Imports Xunit

Public Class PresetIoTests
    <Fact>
    Public Sub ExportImportRoundTrip()
        Dim a = BuiltInPresets.QualityWithLowSizeDv(True)
        Dim b = BuiltInPresets.All(False)(1)
        b.Name = "Δικό μου"
        b.KeepHdr = False
        Dim json = PresetStore.ExportJson({a, b})
        Assert.Contains("fotogramma-presets", json)
        Dim back = PresetStore.ImportJson(json)
        Assert.Equal(2, back.Count)
        Assert.All(back, Sub(x) Assert.False(x.BuiltIn))
        Assert.Equal(a.Name, back(0).Name)
        Assert.True(back(0).KeepDolbyVision)
        Assert.False(back(1).KeepHdr)
        ' Ένα preset μόνο του ή λίστα
        Assert.Single(PresetStore.ImportJson(PresetStore.ToJson(b)))
        Assert.False(PresetStore.IsHandBrakeJson(json))
        Assert.True(PresetStore.IsHandBrakeJson("{""PresetList"":[]}"))
        Assert.Empty(PresetStore.ImportJson("[]"))
    End Sub

    <Fact>
    Public Sub SizesAndSummary()
        Assert.Equal((1920, 1080), ConvertArgs.OutputSize(3840, 2160, 1920, 1080, False).ToTuple().ToValueTuple())
        Assert.Equal((1080, 1920), ConvertArgs.OutputSize(2160, 3840, 1920, 1080, False).ToTuple().ToValueTuple())
        Assert.Equal((1280, 720), ConvertArgs.OutputSize(1280, 720, 1920, 1080, False).ToTuple().ToValueTuple())
        Assert.Equal((1920, 1080), ConvertArgs.OutputSize(1920, 1080, 0, 0, False).ToTuple().ToValueTuple())
        Dim p = Project.CreateDefault()
        p.Width = 1920 : p.Height = 1080 : p.Fps = 60
        Dim vi As New MediaInfo With {.Path = "x.mp4", .Duration = 10, .Width = 1920, .Height = 1080, .Fps = 60, .ColorTransfer = "arib-std-b67", .ColorPrimaries = "bt2020", .PixFmt = "yuv420p10le", .DolbyVisionProfile = 8, .DolbyVisionCompat = 4}
        vi.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video", .Codec = "hevc"})
        TimelineOps.AddMedia(p, vi, 0)
        Dim s = TimelineRenderer.ExportSummary(p, BuiltInPresets.QualityWithLowSize(), {"hevc_nvenc"})
        Assert.Contains("1920×1080", s)
        Assert.Contains("60 fps", s)
        Assert.Contains("hevc_nvenc", s)
        Assert.Contains("HDR (HLG)", s)
        Dim h264 = BuiltInPresets.All(False)(1)
        Assert.Contains("H.265 10-bit", TimelineRenderer.ExportSummary(p, h264, New String() {}))
        h264.KeepHdr = False
        Assert.Contains("SDR", TimelineRenderer.ExportSummary(p, h264, New String() {}))
    End Sub

    <Fact>
    Public Sub LogKeepsCommands()
        AppLog.Clear()
        AppLog.Write("run: " & AppLog.CommandLine("C:\x\ffmpeg.exe", {"-i", "a b.mp4", "-vf", "scale=1:2"}))
        Dim snap = AppLog.Snapshot()
        Assert.Contains("ffmpeg.exe -i ""a b.mp4"" -vf scale=1:2", snap)
        For i = 1 To 3000
            AppLog.Write("x" & i.ToString())
        Next
        Assert.True(AppLog.Snapshot().Split(ChrW(10)).Length <= 1500)
    End Sub
End Class
