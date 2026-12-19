Option Strict On
Imports System.IO
Imports System.Threading
Imports Fotogramma.Core
Imports Xunit

Public Class TimelineOpsTests

    Friend Shared Function Info(path As String, dur As Double, Optional video As Boolean = True, Optional audio As Boolean = True) As MediaInfo
        Dim m As New MediaInfo With {.Path = path, .Duration = dur, .Width = 1280, .Height = 720, .Fps = 25}
        If video Then m.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video", .Codec = "h264"})
        If audio Then m.Streams.Add(New StreamInfo With {.Index = If(video, 1, 0), .Kind = "audio", .Codec = "aac"})
        Return m
    End Function

    <Fact>
    Public Sub AddMediaCreatesLinkedPairAndSetsFormat()
        Dim p = Project.CreateDefault()
        Dim added = TimelineOps.AddMedia(p, Info("a.mp4", 10), 0)
        Assert.Equal(2, added.Count)
        Assert.Equal(added(0).LinkId, added(1).LinkId)
        Assert.NotEqual("", added(0).LinkId)
        Assert.Equal(1280, p.Width)
        Assert.Equal(25.0, p.Fps)
        Assert.Equal(10.0, p.Duration, 3)
        Dim music = TimelineOps.AddMedia(p, Info("m.mp3", 30, False, True), 0, Nothing, p.TracksOf(TrackKind.Audio)(1))
        Assert.Single(music)
        Assert.Equal("", music(0).LinkId)
        Assert.Equal(1280, p.Width)   ' δεν αλλάζει από το δεύτερο αρχείο
    End Sub

    <Fact>
    Public Sub SplitKeepsSourceTimesAndLinks()
        Dim p = Project.CreateDefault()
        Dim added = TimelineOps.AddMedia(p, Info("a.mp4", 10), 2)
        Dim right = TimelineOps.Split(p, 6, {added(0)})
        Assert.Equal(2, right.Count)                       ' βίντεο + ο ήχος του
        Dim v = added(0)
        Assert.Equal(4.0, v.SourceOut, 3)
        Assert.Equal(6.0, v.End, 3)
        Dim rv = right.First(Function(c) c.Kind = TrackKind.Video)
        Assert.Equal(4.0, rv.SourceIn, 3)
        Assert.Equal(6.0, rv.Start, 3)
        Assert.Equal(12.0, rv.End, 3)
        Assert.Equal(right(0).LinkId, right(1).LinkId)
        Assert.NotEqual(v.LinkId, rv.LinkId)
    End Sub

    <Fact>
    Public Sub SplitWithSpeed()
        Dim p = Project.CreateDefault()
        Dim v = TimelineOps.AddMedia(p, Info("a.mp4", 10, True, False), 0)(0)
        v.Speed = 2                                      ' 10s πηγής = 5s στη γραμμή
        Assert.Equal(5.0, v.Duration, 3)
        Dim r = TimelineOps.Split(p, 2)(0)
        Assert.Equal(4.0, r.SourceIn, 3)
        Assert.Equal(2.0, v.End, 3)
    End Sub

    <Fact>
    Public Sub TrimStartAndEndToPlayhead()
        Dim p = Project.CreateDefault()
        Dim added = TimelineOps.AddMedia(p, Info("a.mp4", 10), 0)
        Assert.True(TimelineOps.TrimStartTo(p, added(0), 3))
        Assert.All(added, Sub(c)
                              Assert.Equal(3.0, c.Start, 3)
                              Assert.Equal(3.0, c.SourceIn, 3)
                          End Sub)
        Assert.True(TimelineOps.TrimEndTo(p, added(1), 8))
        Assert.All(added, Sub(c) Assert.Equal(8.0, c.End, 3))
        Assert.False(TimelineOps.TrimEndTo(p, added(0), 20))
    End Sub

    <Fact>
    Public Sub UnlinkLetsAudioMoveAlone()
        Dim p = Project.CreateDefault()
        Dim added = TimelineOps.AddMedia(p, Info("a.mp4", 10), 0)
        TimelineOps.MoveBy(p, {added(1)}, 2)
        Assert.Equal(2.0, added(0).Start, 3)              ' συνδεδεμένα: κινήθηκαν μαζί
        TimelineOps.Unlink(p, {added(0)})
        TimelineOps.MoveBy(p, {added(1)}, 3)
        Assert.Equal(2.0, added(0).Start, 3)
        Assert.Equal(5.0, added(1).Start, 3)
        Assert.True(TimelineOps.Link(p, added))
        TimelineOps.MoveBy(p, {added(0)}, -10)
        Assert.Equal(0.0, added(0).Start, 3)              ' όχι πριν από το 0
        Assert.Equal(3.0, added(1).Start, 3)
    End Sub

    <Fact>
    Public Sub EdgeTrimRespectsSource()
        Dim p = Project.CreateDefault()
        Dim v = TimelineOps.AddMedia(p, Info("a.mp4", 10, True, False), 5)(0)
        Assert.Equal(0.0, TimelineOps.TrimLeftEdge(v, -3), 3)   ' η πηγή ξεκινά ήδη από το 0
        Assert.Equal(2.0, TimelineOps.TrimLeftEdge(v, 2), 3)
        Assert.Equal(7.0, v.Start, 3)
        Assert.Equal(-1.0, TimelineOps.TrimLeftEdge(v, -1), 3)
        Assert.Equal(0.0, TimelineOps.TrimRightEdge(v, 5), 3)    ' ήδη στο τέλος της πηγής
        Assert.Equal(-4.0, TimelineOps.TrimRightEdge(v, -4), 3)
    End Sub

    <Fact>
    Public Sub RippleDeleteClosesGap()
        Dim p = Project.CreateDefault()
        Dim a = TimelineOps.AddMedia(p, Info("a.mp4", 4), 0)
        Dim b = TimelineOps.AddMedia(p, Info("b.mp4", 5), 4)
        Dim c = TimelineOps.AddMedia(p, Info("c.mp4", 3), 9)
        TimelineOps.Delete(p, {b(0)}, True)
        Assert.Equal(4.0, c(0).Start, 3)
        Assert.Equal(4.0, c(1).Start, 3)
        Assert.Equal(7.0, p.Duration, 3)
        TimelineOps.Delete(p, {a(0)}, False)
        Assert.Equal(4.0, c(0).Start, 3)
        Assert.Equal(2, p.AllClips.Count())
    End Sub

    <Fact>
    Public Sub CrossfadeOverlapsNextClip()
        Dim p = Project.CreateDefault()
        Dim a = TimelineOps.AddMedia(p, Info("a.mp4", 4), 0)
        Dim b = TimelineOps.AddMedia(p, Info("b.mp4", 5), 4)
        Assert.True(TimelineOps.Crossfade(p, p.TracksOf(TrackKind.Video)(0), 4, 1))
        Assert.Equal(3.0, b(0).Start, 3)
        Assert.Equal(1.0, b(0).FadeIn, 3)
        Assert.Equal(3.0, b(1).Start, 3)
        Assert.Equal(1.0, b(1).FadeIn, 3)
        Assert.Equal(1.0, a(1).FadeOut, 3)
        Assert.Equal(8.0, p.Duration, 3)
        Assert.False(TimelineOps.Crossfade(p, p.TracksOf(TrackKind.Video)(0), 1.5, 1))
    End Sub

    <Fact>
    Public Sub SnapToEdgesAndPlayhead()
        Dim p = Project.CreateDefault()
        TimelineOps.AddMedia(p, Info("a.mp4", 4), 0)
        Assert.Equal(4.0, TimelineOps.Snap(p, 4.1, 0.2, 10), 3)
        Assert.Equal(10.0, TimelineOps.Snap(p, 9.95, 0.2, 10), 3)
        Assert.Equal(7.0, TimelineOps.Snap(p, 7.0, 0.2, 10), 3)
    End Sub

    <Fact>
    Public Sub UndoRedoAndSaveLoad()
        Dim p = Project.CreateDefault()
        Dim h As New EditHistory
        h.Push(p)
        TimelineOps.AddMedia(p, Info("a.mp4", 4), 0)
        h.Push(p)
        TimelineOps.AddText(p, 1, "Γεια σου" & vbLf & "κόσμε")
        Assert.Equal(3, p.AllClips.Count())
        p = h.Undo(p)
        Assert.Equal(2, p.AllClips.Count())
        Assert.NotNull(p.AllClips.First().Info)            ' τα MediaInfo κρατιούνται στο undo
        p = h.Redo(p)
        Assert.Equal(3, p.AllClips.Count())
        Dim back = Project.FromJson(p.ToJson())
        Assert.Equal("Γεια σου" & vbLf & "κόσμε", back.AllClips.First(Function(c) c.Kind = TrackKind.Text).Text)
        Assert.Equal(p.Duration, back.Duration, 3)
        Assert.Equal(5, back.Tracks.Count)
    End Sub

    <Fact>
    Public Sub TrackLimits()
        Dim p = Project.CreateDefault()
        Assert.NotNull(p.AddTrack(TrackKind.Video))
        Assert.NotNull(p.AddTrack(TrackKind.Video))
        Assert.Null(p.AddTrack(TrackKind.Video))
        Assert.NotNull(p.AddTrack(TrackKind.Audio))
        Assert.Null(p.AddTrack(TrackKind.Audio))
        Assert.Null(p.AddTrack(TrackKind.Text))
        Assert.Equal("V3", p.TrackName(p.TracksOf(TrackKind.Video)(2)))
    End Sub

    <Fact>
    Public Sub FastExportOnlyWhenUntouched()
        Dim p = Project.CreateDefault()
        Dim a = TimelineOps.AddMedia(p, Info("a.mp4", 10), 0)
        Assert.True(TimelineRenderer.CanFastExport(p))
        TimelineOps.TrimEndTo(p, a(0), 6)
        Assert.True(TimelineRenderer.CanFastExport(p))
        a(1).Volume = 0.5
        Assert.False(TimelineRenderer.CanFastExport(p))
    End Sub

    <Fact>
    Public Sub RenderArgsShape()
        Dim p = Project.CreateDefault()
        Dim a = TimelineOps.AddMedia(p, Info("a.mp4", 4), 0)
        TimelineOps.AddMedia(p, Info("m.mp3", 10, False, True), 1, Nothing, p.TracksOf(TrackKind.Audio)(1))
        a(0).FadeIn = 0.5
        TimelineOps.AddText(p, 1, "Τίτλος").FadeIn = 0.5
        Dim err As String = Nothing
        Dim r = TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), "o.mp4", New String() {}, New RenderOptions With {.TempDir = Path.GetTempPath()}, err)
        Assert.Null(err)
        Dim s = String.Join(" ", r.Args)
        Assert.Contains("color=c=black:s=1280x720", s)
        Assert.Contains("fade=t=in:st=0:d=0.5:alpha=1", s)
        Assert.Contains("overlay=eof_action=pass", s)
        Assert.Contains("adelay=delays=1000:all=1", s)
        Assert.Contains("amix=inputs=3", s)
        Assert.Contains("drawtext=", s)
        Assert.Contains("-t 10", s)
        Dim empty As String = Nothing
        Assert.Null(TimelineRenderer.Build(Project.CreateDefault(), BuiltInPresets.All(True)(1), "o.mp4", New String() {}, New RenderOptions, empty))
        Assert.Equal("err.emptytimeline", empty)
    End Sub
End Class

Public Class TimelineRenderIntegrationTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    Private Function Probe(path As String) As MediaInfo
        Return F.Tools.ProbeAsync(path, CancellationToken.None).GetAwaiter().GetResult()
    End Function

    Private Sub Run(r As BuildResult, dur As Double)
        Dim res = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, r.Args, dur, Nothing, CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(res.Success, String.Join(" ", r.Args) & Environment.NewLine & res.ErrorText)
    End Sub

    <Fact>
    Public Sub FullTimelineRenders()
        If Not F.Available Then Return
        Dim p = Project.CreateDefault()
        Dim a = TimelineOps.AddMedia(p, Probe(F.Sample), 0)          ' 320x320, 4s
        Dim b = TimelineOps.AddMedia(p, Probe(F.SampleNoAudio), a(0).End)   ' 640x360, 2s χωρίς ήχο
        TimelineOps.Split(p, 2, {a(0)})
        TimelineOps.Delete(p, p.AllClips.Where(Function(c) Math.Abs(c.Start - 2) < 0.01).ToList(), True)   ' σβήνει 2–4, κλείνει το κενό
        Assert.Equal(2.0 + b(0).Duration, p.Duration, 3)
        Assert.True(TimelineOps.Crossfade(p, p.TracksOf(TrackKind.Video)(0), 2, 0.5))
        TimelineOps.AddMedia(p, Probe(F.Mp3), 0.5, Nothing, p.TracksOf(TrackKind.Audio)(1))(0).Volume = 0.3
        Dim v2 = p.AddTrack(TrackKind.Video)
        Dim top = TimelineOps.AddMedia(p, Probe(F.SampleNoAudio), 1, v2)(0)
        top.SourceOut = 1 : top.Rotate = 90 : top.FlipH = True
        top.FadeOut = 0.3
        Dim t = TimelineOps.AddText(p, 0.5, "Γεια σου κόσμε" & vbLf & "δεύτερη γραμμή")
        t.FadeIn = 0.3 : t.FadeOut = 0.3 : t.Position = TextPosition.Top
        p.SubtitlePath = SubtitleUtil.PrepareForFfmpeg(F.Srt, F.Dir)

        Dim err As String = Nothing
        Dim outPath = Path.Combine(F.Dir, "timeline.mp4")
        Dim opt As New RenderOptions With {.TempDir = F.Dir}
        Dim r = TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), outPath, New String() {}, opt, err)
        Assert.Null(err)
        Run(r, p.Duration)
        Dim o = Probe(outPath)
        Assert.Equal(320, o.Width)
        Assert.Equal(320, o.Height)
        Assert.InRange(o.Duration, p.Duration - 0.15, p.Duration + 0.15)
        Assert.True(o.HasAudio)

        ' Προεπισκόπηση, εύρος, καρέ, μόνο ήχος, soft υπότιτλοι, MKV AV1
        Dim prev = Path.Combine(F.Dir, "preview.mp4")
        Run(TimelineRenderer.Build(p, BuiltInPresets.All(True)(0), prev, New String() {}, New RenderOptions With {.Preview = True, .TempDir = F.Dir}, err), p.Duration)
        Assert.True(Probe(prev).HasVideo)

        p.RangeIn = 1 : p.RangeOut = 2.5
        Dim ranged = Path.Combine(F.Dir, "range.mkv")
        p.BurnSubtitles = False
        Dim mkv = BuiltInPresets.All(True).First(Function(x) x.Container = "mkv" AndAlso x.VideoCodec = VideoCodecKind.AV1)
        Run(TimelineRenderer.Build(p, mkv, ranged, New String() {}, opt, err), 1.5)
        Dim ro = Probe(ranged)
        Assert.InRange(ro.Duration, 1.4, 2.1)   ' το MKV μετρά και τη διάρκεια εμφάνισης του τελευταίου υπότιτλου
        Assert.NotEmpty(ro.SubtitleCodecs)

        Dim png = Path.Combine(F.Dir, "frame.png")
        Run(TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), png, New String() {}, New RenderOptions With {.FrameAt = 1.2, .TempDir = F.Dir}, err), 0)
        Assert.Equal(320, Probe(png).Width)

        p.RangeIn = 0 : p.RangeOut = 0
        Dim mp3 = Path.Combine(F.Dir, "mix.mp3")
        Run(TimelineRenderer.Build(p, BuiltInPresets.All(True).First(Function(x) x.Container = "mp3"), mp3, New String() {}, opt, err), p.Duration)
        Dim m = Probe(mp3)
        Assert.False(m.HasVideo)
        Assert.InRange(m.Duration, p.Duration - 0.15, p.Duration + 0.15)
    End Sub

    <Fact>
    Public Sub HandBrakePresetAndFastCopy()
        If Not F.Available Then Return
        Dim p = Project.CreateDefault()
        Dim a = TimelineOps.AddMedia(p, Probe(F.Sample), 0)
        TimelineOps.TrimEndTo(p, a(0), 3)
        Assert.True(TimelineRenderer.CanFastExport(p))
        Dim fast = Path.Combine(F.Dir, "fast.mkv")
        Run(TimelineRenderer.BuildFastCopy(p, fast), 3)
        Assert.True(Probe(fast).HasAudio)
        Dim err As String = Nothing
        Dim hb = Path.Combine(F.Dir, "tl_hb.mp4")
        Dim r = TimelineRenderer.Build(p, BuiltInPresets.QualityWithLowSize(), hb, New String() {}, New RenderOptions With {.TempDir = F.Dir}, err)
        Assert.Contains("note.fallback", r.Notes)
        Run(r, 3)
        Assert.Equal("hevc", Probe(hb).VideoCodec)
    End Sub
End Class

Public Class HdrTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    Private Function Probe(path As String) As MediaInfo
        Return F.Tools.ProbeAsync(path, CancellationToken.None).GetAwaiter().GetResult()
    End Function

    Private Sub Run(args As List(Of String))
        Dim res = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, args, 2, Nothing, CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(res.Success, String.Join(" ", args) & Environment.NewLine & res.ErrorText)
    End Sub

    ''' <summary>Δοκιμαστικό HLG 10-bit (όπως τα «DOLBY» βίντεο κινητών, χωρίς το RPU).</summary>
    Private Function MakeHlg() As String
        Dim path = IO.Path.Combine(F.Dir, "hlg.mp4")
        If File.Exists(path) Then Return path
        Run(New List(Of String) From {"-y", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=25:d=2", "-f", "lavfi", "-i", "sine=d=2",
            "-pix_fmt", "yuv420p10le", "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error",
            "-color_primaries", "bt2020", "-color_trc", "arib-std-b67", "-colorspace", "bt2020nc", "-c:a", "aac", "-shortest", path})
        Return path
    End Function

    <Fact>
    Public Sub ParsesHdrAndDolbyVision()
        Dim json = "{""streams"":[{""index"":0,""codec_type"":""video"",""codec_name"":""hevc"",""width"":3840,""height"":2160,""pix_fmt"":""yuv420p10le""," &
                   """color_primaries"":""bt2020"",""color_transfer"":""arib-std-b67"",""color_space"":""bt2020nc""," &
                   """side_data_list"":[{""side_data_type"":""DOVI configuration record"",""dv_profile"":8,""dv_bl_signal_compatibility_id"":4}]}],""format"":{""duration"":""5""}}"
        Dim m = MediaInfo.ParseFfprobeJson(json, "dv.mp4")
        Assert.True(m.IsHdr)
        Assert.Equal("Dolby Vision 8.4", m.HdrLabel)
        Dim r As New BuildResult
        Dim hb = BuiltInPresets.QualityWithLowSize()
        Dim h = ConvertArgs.Hdr(m, hb, HardwareKind.Nvidia, r)
        Assert.True(h.Preset.TenBit)
        Assert.Equal({"-color_primaries", "bt2020", "-color_trc", "arib-std-b67", "-colorspace", "bt2020nc"}, h.Args.ToArray())
        Assert.Contains("note.dv.base", r.Notes)
        Assert.False(h.Cpu)
        ' Με «κράτα Dolby Vision» πάει σε x265 (CPU)
        hb.KeepDolbyVision = True
        Dim r2 As New BuildResult
        Dim h2 = ConvertArgs.Hdr(m, hb, HardwareKind.Nvidia, r2)
        Assert.True(h2.Cpu)
        Assert.Contains("-dolbyvision", h2.Args)
        Assert.Contains("note.dv.kept", r2.Notes)
        ' H.264 με «Κράτα HDR»: γίνεται H.265 10-bit
        Dim r3 As New BuildResult
        Dim adapted = ConvertArgs.AdaptForHdr(m, BuiltInPresets.All(True)(1), r3)
        Assert.Equal(VideoCodecKind.H265, adapted.VideoCodec)
        Assert.True(adapted.TenBit)
        Assert.Contains("note.hdr.h265", r3.Notes)
        ' Dolby Vision κρατιέται: χωρίς αλλαγή μεγέθους/περικοπής
        Dim dvp = BuiltInPresets.QualityWithLowSizeDv(True)
        Assert.Equal("Καλύτερη ποιότητα με μικρό μέγεθος (Dolby Vision)", dvp.Name)
        Dim r4 As New BuildResult
        Dim dvArgs = String.Join(" ", ConvertArgs.Build(m, dvp, "o.mp4", {"hevc_nvenc"}).Args)
        Assert.Contains("-c:v libx265", dvArgs)
        Assert.Contains("-dolbyvision 1", dvArgs)
        Assert.DoesNotContain("scale=", dvArgs)
        Assert.DoesNotContain("crop", dvArgs)
        ' Χωρίς «Κράτα HDR»: SDR με tone mapping
        Dim sdr = BuiltInPresets.QualityWithLowSize()
        sdr.KeepHdr = False
        Dim sdrB = ConvertArgs.Build(m, sdr, "o.mp4", {"hevc_nvenc"})
        Assert.Contains("note.hdr.tosdr", sdrB.Notes)
        Assert.Contains("tonemap", String.Join(" ", sdrB.Args))
        Assert.DoesNotContain("-color_trc", String.Join(" ", sdrB.Args))
        Dim full = ConvertArgs.Build(m, BuiltInPresets.QualityWithLowSize(), "o.mp4", {"hevc_nvenc"})
        Dim s = String.Join(" ", full.Args)
        Assert.Contains("-c:v hevc_nvenc", s)
        Assert.Contains("-pix_fmt p010le", s)
        Assert.Contains("-color_trc arib-std-b67", s)
    End Sub

    <Fact>
    Public Sub BatchKeepsHlg()
        If Not F.Available Then Return
        Dim info = Probe(MakeHlg())
        Assert.Equal("HLG", info.HdrLabel)
        Dim outPath = IO.Path.Combine(F.Dir, "hlg_out.mp4")
        Dim b = ConvertArgs.Build(info, BuiltInPresets.QualityWithLowSize(), outPath, New String() {})
        Run(b.Args)
        Dim o = Probe(outPath)
        Assert.Equal("arib-std-b67", o.ColorTransfer)
        Assert.Equal("bt2020", o.ColorPrimaries)
        Assert.Equal("yuv420p10le", o.PixFmt)
        ' H.264 χωρίς «Κράτα HDR»: tone mapping σε SDR BT.709
        Dim sdrPath = IO.Path.Combine(F.Dir, "hlg_sdr.mp4")
        Dim h264 = BuiltInPresets.All(True)(1)
        h264.KeepHdr = False
        Dim b2 = ConvertArgs.Build(info, h264, sdrPath, New String() {})
        Assert.Contains("note.hdr.tosdr", b2.Notes)
        Run(b2.Args)
        Assert.Equal("yuv420p", Probe(sdrPath).PixFmt)
        ' H.264 με «Κράτα HDR» (προεπιλογή): βγαίνει HDR H.265
        Dim keepPath = IO.Path.Combine(F.Dir, "hlg_keep.mp4")
        Dim b3 = ConvertArgs.Build(info, BuiltInPresets.All(True)(1), keepPath, New String() {})
        Run(b3.Args)
        Dim kp = Probe(keepPath)
        Assert.Equal("hevc", kp.VideoCodec)
        Assert.Equal("arib-std-b67", kp.ColorTransfer)
    End Sub

    <Fact>
    Public Sub TimelineKeepsHlgAndPreviewModesRun()
        If Not F.Available Then Return
        Dim p = Project.CreateDefault()
        TimelineOps.AddMedia(p, Probe(MakeHlg()), 0)
        TimelineOps.AddMedia(p, Probe(F.Sample), 2)
        TimelineOps.AddText(p, 0.5, "HDR τίτλος").FadeIn = 0.3
        Dim err As String = Nothing
        Dim outPath = IO.Path.Combine(F.Dir, "tl_hlg.mkv")
        Dim h265 = BuiltInPresets.All(True)(2)
        Run(TimelineRenderer.Build(p, h265, outPath, New String() {}, New RenderOptions With {.TempDir = F.Dir}, err).Args)
        Dim o = Probe(outPath)
        Assert.Equal("arib-std-b67", o.ColorTransfer)
        Assert.Equal("yuv420p10le", o.PixFmt)

        ' Καρέ στο stdout (BMP) για τη στατική προεπισκόπηση
        Dim frame = TimelineRenderer.Build(p, h265, "", New String() {}, New RenderOptions With {.Preview = True, .FrameAt = 1, .FrameToStdout = True, .TempDir = F.Dir, .HwDecode = True}, err)
        Dim cap = FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, frame.Args, CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(cap.Length > 1000)
        Assert.Equal(AscW("B"c), CInt(cap(0)))
        Assert.Equal(AscW("M"c), CInt(cap(1)))

        ' Ζωντανή ροή MPEG-TS από τη θέση 1"
        Dim live = TimelineRenderer.Build(p, h265, "", New String() {}, New RenderOptions With {.Preview = True, .LiveStream = True, .LiveFrom = 1, .TempDir = F.Dir, .HwDecode = True}, err)
        Assert.Null(err)
        Dim ts = FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, live.Args, CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(ts.Length > 10000)
        Assert.Equal(&H47, ts(0))     ' MPEG-TS sync byte
        Dim tsPath = IO.Path.Combine(F.Dir, "live.ts")
        File.WriteAllBytes(tsPath, ts)
        Assert.InRange(Probe(tsPath).Duration, p.Duration - 1 - 0.3, p.Duration - 1 + 0.3)
    End Sub
End Class

Public Class SeekRenderTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    Private Sub Run(args As List(Of String))
        Dim res = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, args, 2, Nothing, CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(res.Success, String.Join(" ", args) & Environment.NewLine & res.ErrorText)
    End Sub

    Private Function Psnr(a As String, b As String) As Double
        Dim psi As New Diagnostics.ProcessStartInfo(F.Tools.FfmpegPath) With {.RedirectStandardError = True, .UseShellExecute = False}
        For Each x In {"-hide_banner", "-i", a, "-i", b, "-lavfi", "psnr", "-f", "null", "-"}
            psi.ArgumentList.Add(x)
        Next
        Using p = Diagnostics.Process.Start(psi)
            Dim err = p.StandardError.ReadToEnd()
            p.WaitForExit()
            Dim m = Text.RegularExpressions.Regex.Match(err, "average:(inf|[0-9.]+)")
            Assert.True(m.Success, err)
            Return If(m.Groups(1).Value = "inf", 100, Double.Parse(m.Groups(1).Value, Globalization.CultureInfo.InvariantCulture))
        End Using
    End Function

    ''' <summary>Ένα καρέ στη μέση (με παράλειψη της αρχής του κλιπ) πρέπει να είναι ίδιο με το καρέ της πλήρους απόδοσης.</summary>
    <Fact>
    Public Sub FrameInsideClipMatchesFullRender()
        If Not F.Available Then Return
        Dim src = IO.Path.Combine(F.Dir, "counter.mp4")
        If Not File.Exists(src) Then
            Run(New List(Of String) From {"-y", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=25:d=12", "-f", "lavfi", "-i", "sine=d=12",
                "-c:v", "libx264", "-preset", "ultrafast", "-g", "50", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", src})
        End If
        Dim info = F.Tools.ProbeAsync(src, CancellationToken.None).GetAwaiter().GetResult()
        Dim p = Project.CreateDefault()
        Dim clips = TimelineOps.AddMedia(p, info, 1)
        clips(0).FadeOut = 1
        Dim t = TimelineOps.AddText(p, 4, "Τίτλος", 4)
        t.FadeIn = 1
        Dim err As String = Nothing
        Dim preset = BuiltInPresets.All(True)(1)
        Dim full = IO.Path.Combine(F.Dir, "seek_full.mp4")
        Run(TimelineRenderer.Build(p, preset, full, New String() {}, New RenderOptions With {.TempDir = F.Dir}, err).Args)
        For Each at In {7.52, 12.6}
            Dim fa = IO.Path.Combine(F.Dir, "seek_a.png"), fb = IO.Path.Combine(F.Dir, "seek_b.png")
            Run(TimelineRenderer.Build(p, preset, fa, New String() {}, New RenderOptions With {.FrameAt = at, .TempDir = F.Dir}, err).Args)
            Run(New List(Of String) From {"-y", "-ss", at.ToString(Globalization.CultureInfo.InvariantCulture), "-i", full, "-frames:v", "1", fb})
            Assert.True(Psnr(fa, fb) > 25, "frame at " & at.ToString())
        Next
        ' Εξαγωγή διαστήματος που αρχίζει μέσα στο κλιπ: σωστή διάρκεια με ήχο
        p.RangeIn = 6 : p.RangeOut = 10
        Dim part = IO.Path.Combine(F.Dir, "seek_part.mp4")
        Run(TimelineRenderer.Build(p, preset, part, New String() {}, New RenderOptions With {.TempDir = F.Dir, .UseRange = True}, err).Args)
        Dim pi = F.Tools.ProbeAsync(part, CancellationToken.None).GetAwaiter().GetResult()
        Assert.InRange(pi.Duration, 3.8, 4.2)
        Assert.True(pi.HasAudio)
        Dim fc = IO.Path.Combine(F.Dir, "seek_c.png"), fd = IO.Path.Combine(F.Dir, "seek_d.png")
        Run(New List(Of String) From {"-y", "-ss", "1.52", "-i", part, "-frames:v", "1", fc})
        Run(New List(Of String) From {"-y", "-ss", "7.52", "-i", full, "-frames:v", "1", fd})
        Assert.True(Psnr(fc, fd) > 25)
    End Sub
End Class
