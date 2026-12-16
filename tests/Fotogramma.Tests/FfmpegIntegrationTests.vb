Option Strict On
Imports System.IO
Imports System.Threading
Imports Fotogramma.Core
Imports Xunit

''' <summary>
''' Τρέχει τις πραγματικές εντολές του ffmpeg που φτιάχνει η εφαρμογή σε μικρά δοκιμαστικά αρχεία.
''' Αν δεν υπάρχει ffmpeg στο σύστημα (π.χ. στο CI), τα tests απλώς περνούν.
''' </summary>
Public Class FfmpegFixture
    Implements IDisposable

    Public ReadOnly Tools As New FfmpegTools
    Public ReadOnly Available As Boolean
    Public ReadOnly Dir As String = Path.Combine(Path.GetTempPath(), "fg_it_" & Guid.NewGuid().ToString("N").Substring(0, 8))
    Public Property Sample As String = ""
    Public Property SampleNoAudio As String = ""
    Public Property Srt As String = ""
    Public Property Mp3 As String = ""

    Public Sub New()
        Available = Tools.Locate("")
        If Not Available Then Return
        Directory.CreateDirectory(Dir)
        Srt = Path.Combine(Dir, "subs.srt")
        File.WriteAllText(Srt, "1" & vbLf & "00:00:00,500 --> 00:00:02,500" & vbLf & "Γεια σου κόσμε" & vbLf & vbLf)
        Sample = Path.Combine(Dir, "sample.mkv")
        ' 320x240 με μαύρες λωρίδες πάνω-κάτω (320x320), ήχος και υπότιτλοι.
        Run({"-y", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=25:d=4", "-f", "lavfi", "-i", "sine=f=440:d=4", "-i", Srt,
             "-vf", "pad=320:320:0:40:black", "-map", "0:v", "-map", "1:a", "-map", "2:s",
             "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-c:s", "srt", Sample})
        SampleNoAudio = Path.Combine(Dir, "noaudio.mp4")
        Run({"-y", "-f", "lavfi", "-i", "testsrc=s=640x360:r=30:d=2", "-c:v", "libx264", "-preset", "ultrafast", SampleNoAudio})
        Mp3 = Path.Combine(Dir, "music.mp3")
        Run({"-y", "-f", "lavfi", "-i", "sine=f=220:d=6", "-c:a", "libmp3lame", Mp3})
    End Sub

    Private Sub Run(args As String())
        Dim r = FfmpegRunner.CaptureAsync(Tools.FfmpegPath, args, CancellationToken.None).GetAwaiter().GetResult()
        If r.ExitCode <> 0 Then Throw New Exception(r.StdErr)
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        Try
            If Directory.Exists(Dir) Then Directory.Delete(Dir, True)
        Catch
        End Try
    End Sub
End Class

Public Class FfmpegIntegrationTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    Private Function Probe(path As String) As MediaInfo
        Return F.Tools.ProbeAsync(path, CancellationToken.None).GetAwaiter().GetResult()
    End Function

    Private Sub RunOk(args As List(Of String), duration As Double)
        Dim fractions As New List(Of Double)
        Dim r = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, args, duration, Sub(p) fractions.Add(p.Fraction), CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(r.Success, String.Join(" ", args) & Environment.NewLine & r.ErrorText)
    End Sub

    <Fact>
    Public Sub ProbesSample()
        If Not F.Available Then Return
        Dim m = Probe(F.Sample)
        Assert.InRange(m.Duration, 3.9, 4.2)
        Assert.Equal(320, m.Width)
        Assert.Equal(320, m.Height)
        Assert.True(m.HasAudio)
        Assert.Equal({"subrip"}, m.SubtitleCodecs.ToArray())
    End Sub

    <Fact>
    Public Sub DetectsBlackBars()
        If Not F.Available Then Return
        Dim crop = F.Tools.DetectCropAsync(Probe(F.Sample), CancellationToken.None).GetAwaiter().GetResult()
        Assert.Equal("320:240:0:40", crop)
    End Sub

    <Fact>
    Public Sub EveryBuiltInPresetConverts()
        If Not F.Available Then Return
        Dim info = Probe(F.Sample)
        Dim noGpu = New String() {}
        For Each p In BuiltInPresets.All(True)
            Dim outPath = Path.Combine(F.Dir, "preset_" & BuiltInPresets.All(True).IndexOf(BuiltInPresets.All(True).First(Function(x) x.Name = p.Name)).ToString() & "." & p.Container)
            Dim crop = If(p.AutoCrop, F.Tools.DetectCropAsync(info, CancellationToken.None).GetAwaiter().GetResult(), "")
            Dim b = ConvertArgs.Build(info, p, outPath, noGpu, crop)
            RunOk(b.Args, info.Duration)
            Dim o = Probe(outPath)
            Assert.True(o.Duration > 3, p.Name)
            If p.IsAudioOnly Then
                Assert.False(o.HasVideo, p.Name)
                Assert.True(o.HasAudio, p.Name)
            Else
                Assert.True(o.HasVideo, p.Name)
            End If
            If p.Name = BuiltInPresets.HandBrakeDefaultName Then
                Assert.Equal("hevc", o.VideoCodec)
                Assert.Equal(320, o.Width)
                Assert.Equal(240, o.Height)               ' οι μαύρες λωρίδες κόπηκαν
                Assert.Equal("aac", o.AudioCodec)
                Assert.Empty(o.SubtitleCodecs)
            End If
            If p.Container = "mkv" AndAlso p.SubtitleTracks = TrackSelection.All Then Assert.NotEmpty(o.SubtitleCodecs)
        Next
    End Sub

    <Fact>
    Public Sub UsersHandBrakePresetImportedAndConverts()
        If Not F.Available Then Return
        Dim json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "Best_Quality_with_Low_Size.json"))
        Dim p = HandBrakeImporter.Import(json)(0).Preset
        Dim info = Probe(F.Sample)
        Dim outPath = Path.Combine(F.Dir, "hb.mp4")
        Dim b = ConvertArgs.Build(info, p, outPath, New String() {"hevc_nvenc"}.Where(Function(x) False).ToList())
        Assert.Contains("note.fallback", b.Notes)
        RunOk(b.Args, info.Duration)
        Assert.Equal("hevc", Probe(outPath).VideoCodec)
    End Sub

    <Fact>
    Public Sub EditorSingleClipWithEverything()
        If Not F.Available Then Return
        Dim c As New EditClip With {.Info = Probe(F.Sample), .InPoint = 0.5, .OutPoint = 3.5}
        Dim plan As New EditPlan With {.Rotate = 90, .FlipV = True, .Speed = 1.5, .Volume = 0.8, .BurnSubtitles = True,
                                       .SubtitlePath = SubtitleUtil.PrepareForFfmpeg(F.Srt, F.Dir),
                                       .Crop = New CropRect With {.X = 0, .Y = 40, .Width = 320, .Height = 240}}
        plan.Clips.Add(c)
        Dim outPath = Path.Combine(F.Dir, "edit1.mp4")
        Dim err As String = Nothing
        Dim b = plan.Build(BuiltInPresets.All(True)(1), outPath, New String() {}, False, err)
        Assert.Null(err)
        RunOk(b.Args, plan.OutputDuration)
        Dim o = Probe(outPath)
        Assert.Equal(240, o.Width)    ' περιστροφή 90°
        Assert.Equal(320, o.Height)
        Assert.InRange(o.Duration, 1.8, 2.2)   ' 3 δευτ. με 1.5×
        Assert.True(o.HasAudio)
    End Sub

    <Fact>
    Public Sub EditorSoftSubsReplaceAudioAndFastCut()
        If Not F.Available Then Return
        Dim info = Probe(F.Sample)
        Dim plan As New EditPlan With {.ReplaceAudioPath = F.Mp3, .SubtitlePath = SubtitleUtil.PrepareForFfmpeg(F.Srt, F.Dir), .BurnSubtitles = False}
        plan.Clips.Add(New EditClip With {.Info = info, .InPoint = 1})
        Dim err As String = Nothing
        Dim o1 = Path.Combine(F.Dir, "soft.mp4")
        RunOk(plan.Build(BuiltInPresets.All(True)(1), o1, New String() {}, False, err).Args, plan.OutputDuration)
        Dim p1 = Probe(o1)
        Assert.Equal({"mov_text"}, p1.SubtitleCodecs.ToArray())
        Assert.InRange(p1.Duration, 2.8, 3.3)

        Dim fast As New EditPlan With {.Mute = True}
        fast.Clips.Add(New EditClip With {.Info = info, .InPoint = 1, .OutPoint = 3})
        Dim o2 = Path.Combine(F.Dir, "fast.mkv")
        RunOk(fast.Build(Nothing, o2, New String() {}, True, err).Args, 2)
        Dim p2 = Probe(o2)
        Assert.False(p2.HasAudio)
        Assert.True(p2.HasVideo)
    End Sub

    <Fact>
    Public Sub EditorConcatDifferentSizesAndMissingAudio()
        If Not F.Available Then Return
        Dim plan As New EditPlan With {.Volume = 1.2}
        plan.Clips.Add(New EditClip With {.Info = Probe(F.Sample), .InPoint = 0, .OutPoint = 2})
        plan.Clips.Add(New EditClip With {.Info = Probe(F.SampleNoAudio)})
        Dim err As String = Nothing
        Dim outPath = Path.Combine(F.Dir, "concat.mkv")
        Dim p = BuiltInPresets.All(True).First(Function(x) x.Container = "mkv" AndAlso x.VideoCodec = VideoCodecKind.AV1)
        RunOk(plan.Build(p, outPath, New String() {}, False, err).Args, plan.OutputDuration)
        Dim o = Probe(outPath)
        Assert.InRange(o.Duration, 3.8, 4.3)
        Assert.Equal(320, o.Width)
        Assert.True(o.HasAudio)
    End Sub

    <Fact>
    Public Sub EditorQuickTools()
        If Not F.Available Then Return
        Dim png = Path.Combine(F.Dir, "frame.png")
        RunOk(EditorTools.FrameArgs(F.Sample, 1.2, png), 0)
        Assert.True(File.Exists(png))
        Dim gif = Path.Combine(F.Dir, "clip.gif")
        RunOk(EditorTools.GifArgs(F.Sample, 0.5, 1.5, 160, 10, gif, New List(Of String) From {"crop=320:240:0:40"}), 1.5)
        Assert.Equal(160, Probe(gif).Width)
        Dim mp3 = Path.Combine(F.Dir, "out.mp3")
        RunOk(EditorTools.ExtractAudioArgs(F.Sample, 1, 2, mp3), 2)
        Assert.InRange(Probe(mp3).Duration, 1.9, 2.2)
    End Sub

    <Fact>
    Public Sub CancelStopsFfmpeg()
        If Not F.Available Then Return
        Dim outPath = Path.Combine(F.Dir, "long.mp4")
        Dim args = ConvertArgs.CommonPrefix()
        args.AddRange({"-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=600", "-c:v", "libx264", "-preset", "veryslow", outPath})
        Using cts As New CancellationTokenSource(1500)
            Dim r = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, args, 600, Nothing, cts.Token).GetAwaiter().GetResult()
            Assert.True(r.Cancelled)
        End Using
    End Sub
End Class
