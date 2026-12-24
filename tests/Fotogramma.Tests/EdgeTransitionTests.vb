Option Strict On
Imports System.IO
Imports System.Threading
Imports Fotogramma.Core
Imports Xunit

''' <summary>Μεταβάσεις χωρίς κοπή (ένα μόνο βίντεο): είσοδος από μαύρο / έξοδος σε μαύρο ή λευκό, και FX σε HDR 10-bit.</summary>
Public Class EdgeTransitionTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    Private Function Run(args As List(Of String), what As String) As RunResult
        Dim res = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, args, 4, Nothing, CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(res.Success, what & Environment.NewLine & String.Join(" ", args) & Environment.NewLine & res.ErrorText)
        Return res
    End Function

    Private Function Source(name As String, hdr As Boolean) As MediaInfo
        Dim path = IO.Path.Combine(F.Dir, name)
        If Not File.Exists(path) Then
            Dim a As New List(Of String) From {"-y", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=6", "-f", "lavfi", "-i", "sine=d=6"}
            If hdr Then
                a.AddRange({"-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p10le", "-x265-params", "log-level=error",
                            "-color_primaries", "bt2020", "-color_trc", "arib-std-b67", "-colorspace", "bt2020nc"})
            Else
                a.AddRange({"-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p"})
            End If
            a.AddRange({"-c:a", "aac", "-shortest", path})
            Run(a, "make " & name)
        End If
        Return F.Tools.ProbeAsync(path, CancellationToken.None).GetAwaiter().GetResult()
    End Function

    ''' <summary>Μέση φωτεινότητα (0–255) ενός καρέ της απόδοσης στο t.</summary>
    Private Function Luma(p As Project, t As Double) As Double
        Dim png = Path.Combine(F.Dir, "edge_" & Guid.NewGuid().ToString("N") & ".png")
        Dim err As String = Nothing
        Dim b = TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), png, New String() {}, New RenderOptions With {.FrameAt = t, .TempDir = F.Dir}, err)
        Assert.True(b IsNot Nothing, err)
        Run(b.Args, "frame @" & t.ToString())
        Dim stats = png & ".txt"
        Run(New List(Of String) From {"-i", png, "-vf", "format=gray,signalstats,metadata=print:key=lavfi.signalstats.YAVG:file=" & stats.Replace("\", "/").Replace(":", "\:"), "-f", "null", "-"}, "stats")
        Dim line = File.ReadAllLines(stats).FirstOrDefault(Function(x) x.Contains("YAVG="))
        Assert.True(line IsNot Nothing, "no YAVG")
        Return Double.Parse(line.Substring(line.IndexOf("YAVG=") + 5).Trim(), Globalization.CultureInfo.InvariantCulture)
    End Function

    <Fact>
    Public Sub TransitionOnSingleClipGoesToEdges()
        If Not F.Available Then Return
        Dim p = Project.CreateDefault()
        TimelineOps.AddMedia(p, Source("one.mp4", False), 0)
        ' Κοντά στην αρχή: είσοδος από μαύρο.
        Dim fin = TimelineOps.AddEffect(p, "crossfade", 0.4)
        Assert.NotNull(fin)
        Assert.Equal(0.0, fin.Start, 3)
        Assert.True(TimelineOps.EdgeOf(p, fin).Value.IsIn)
        ' Κοντά στο τέλος: έξοδος σε λευκό.
        Dim fout = TimelineOps.AddEffect(p, "dipwhite", 5.8)
        Assert.NotNull(fout)
        Assert.Equal(6.0, fout.End, 2)
        Assert.False(TimelineOps.EdgeOf(p, fout).Value.IsIn)

        Dim mid = Luma(p, 3)
        Assert.True(Luma(p, 0.02) < mid * 0.25, "fade in from black")
        Assert.True(Luma(p, 5.97) > 200, "fade out to white")
        Assert.True(Math.Abs(Luma(p, 0.5) - mid) < mid, "half way")

        ' Ολόκληρη εξαγωγή: ίδια διάρκεια.
        Dim outPath = Path.Combine(F.Dir, "edge_full.mp4")
        Dim err As String = Nothing
        Run(TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), outPath, New String() {}, New RenderOptions With {.TempDir = F.Dir}, err).Args, "export")
        Dim info = F.Tools.ProbeAsync(outPath, CancellationToken.None).GetAwaiter().GetResult()
        Assert.InRange(info.Duration, 5.8, 6.3)

        ' Ζωντανή προεπισκόπηση από τη μέση της εισόδου.
        Dim live = TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), "", New String() {}, New RenderOptions With {.Preview = True, .LiveStream = True, .LiveFrom = 0.5, .TempDir = F.Dir}, err)
        Dim la = live.Args.ToList()
        la(la.Count - 1) = Path.Combine(F.Dir, "edge_live.ts")
        Run(la, "live")
    End Sub

    <Fact>
    Public Sub TransitionStillPrefersNearbyCut()
        If Not F.Available Then Return
        Dim p = Project.CreateDefault()
        Dim a = TimelineOps.AddMedia(p, Source("one.mp4", False), 0)
        TimelineOps.Split(p, 3, {a(0)})
        Dim fx = TimelineOps.AddEffect(p, "crossfade", 2.6)
        Assert.Equal(3.0, (fx.Start + fx.End) / 2, 2)
        Assert.Single(TimelineOps.Transitions(p))
    End Sub

    <Fact>
    Public Sub EffectsWorkOnHdrSource()
        If Not F.Available Then Return
        Dim p = Project.CreateDefault()
        TimelineOps.AddMedia(p, Source("hlg.mp4", True), 0)
        Dim plain = Luma(p, 2)
        TimelineOps.AddEffect(p, "vignette", 1, Nothing, 3).Amount = 1
        TimelineOps.AddEffect(p, "fadein_dummy", 0)   ' άγνωστο: αγνοείται
        Assert.True(Luma(p, 2) < plain - 3, "vignette darkens HDR frame")
        TimelineOps.AddEffect(p, "dipblack", 0.2)
        Assert.True(Luma(p, 0.02) < 25, "fade in on HDR")
    End Sub
End Class

''' <summary>Περικοπή με αναλογία που δίνει περιττό πλάτος στο τελικό μέγεθος (π.χ. 1336×822 → 1463×900) σε HDR: έσπαγε το zscale.</summary>
Public Class OddCropTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    <Theory>
    <InlineData(True)>
    <InlineData(False)>
    Public Sub OddFitAfterCropRenders(hdr As Boolean)
        If Not F.Available Then Return
        Dim path = IO.Path.Combine(F.Dir, If(hdr, "odd_hlg.mp4", "odd_sdr.mp4"))
        If Not IO.File.Exists(path) Then
            Dim a As New List(Of String) From {"-y", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=3"}
            If hdr Then
                a.AddRange({"-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p10le", "-x265-params", "log-level=error",
                            "-color_primaries", "bt2020", "-color_trc", "smpte2084", "-colorspace", "bt2020nc"})
            Else
                a.AddRange({"-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p"})
            End If
            a.Add(path)
            Dim r = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, a, 3, Nothing, Threading.CancellationToken.None).GetAwaiter().GetResult()
            Assert.True(r.Success, r.ErrorText)
        End If
        Dim info = F.Tools.ProbeAsync(path, Threading.CancellationToken.None).GetAwaiter().GetResult()
        Dim p = Project.CreateDefault()
        Dim clip = TimelineOps.AddMedia(p, info, 0)(0)
        clip.Crop = New CropRect With {.X = 270, .Y = 177, .Width = 668, .Height = 411}   ' 668/411 × 900 = 1462.8
        Dim png = IO.Path.Combine(F.Dir, "odd_" & hdr.ToString() & ".png")
        Dim err As String = Nothing
        For Each opt In {New RenderOptions With {.FrameAt = 1, .TempDir = F.Dir}, New RenderOptions With {.FrameAt = 1, .Preview = True, .PreviewSize = 900, .TempDir = F.Dir}}
            Dim b = TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), png, New String() {}, opt, err)
            Assert.True(b IsNot Nothing, err)
            Dim r = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, b.Args, 1, Nothing, Threading.CancellationToken.None).GetAwaiter().GetResult()
            Assert.True(r.Success, String.Join(" ", b.Args) & vbLf & r.ErrorText)
        Next
    End Sub
End Class
