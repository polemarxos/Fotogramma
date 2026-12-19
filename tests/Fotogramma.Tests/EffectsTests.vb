Option Strict On
Imports System.IO
Imports System.Threading
Imports Fotogramma.Core
Imports Xunit

Public Class EffectsTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    Private Function Probe(path As String) As MediaInfo
        Return F.Tools.ProbeAsync(path, CancellationToken.None).GetAwaiter().GetResult()
    End Function

    Private Sub Run(args As List(Of String), what As String)
        Dim res = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, args, 2, Nothing, CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(res.Success, what & Environment.NewLine & String.Join(" ", args) & Environment.NewLine & res.ErrorText)
    End Sub

    Private Function Clip(name As String, src As String) As String
        Dim path = IO.Path.Combine(F.Dir, name)
        If Not File.Exists(path) Then
            Run(New List(Of String) From {"-y", "-f", "lavfi", "-i", src, "-f", "lavfi", "-i", "sine=d=3", "-c:v", "libx264", "-preset", "ultrafast",
                "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", path}, "make " & name)
        End If
        Return path
    End Function

    Private Function Image() As String
        Dim path = IO.Path.Combine(F.Dir, "photo.png")
        If Not File.Exists(path) Then Run(New List(Of String) From {"-y", "-f", "lavfi", "-i", "testsrc2=s=400x300", "-frames:v", "1", path}, "png")
        Return path
    End Function

    ''' <summary>Δύο κλιπ των 3″ με κοπή στο 3″ (A: testsrc2, B: χρώματα).</summary>
    Private Function TwoClips() As Project
        Dim p = Project.CreateDefault()
        TimelineOps.AddMedia(p, Probe(Clip("a.mp4", "testsrc2=s=320x180:r=25:d=3")), 0)
        TimelineOps.AddMedia(p, Probe(Clip("b.mp4", "smptebars=s=320x180:r=25:d=3")), 3)
        Return p
    End Function

    <Fact>
    Public Sub CatalogHasNamesAndModel()
        Assert.True(Effects.All.Count >= 30)
        For Each d In Effects.All
            Assert.True(Loc.Has("fx." & d.Id), "missing name for " & d.Id)
        Next
        For Each cat In [Enum].GetValues(Of EffectCategory)()
            Assert.True(Loc.Has("fxcat." & cat.ToString()), cat.ToString())
        Next
        For Each a In [Enum].GetValues(Of TextAnimation)()
            Assert.True(Loc.Has("ins.anim." & a.ToString().ToLowerInvariant()), a.ToString())
        Next
        For Each d In {"left", "right", "up", "down"}
            Assert.True(Loc.Has("ins.dir." & d))
        Next
        Dim p = Project.CreateDefault()
        Assert.Single(p.TracksOf(TrackKind.Effect))
        Assert.Equal("FX1", p.TrackName(p.TracksOf(TrackKind.Effect)(0)))
        ' Χωρίς βίντεο δεν μπαίνει εφέ
        Assert.Null(TimelineOps.AddEffect(p, "bw", 0))
        Dim vi As New MediaInfo With {.Path = "x.mp4", .Duration = 10, .Width = 1920, .Height = 1080, .Fps = 30}
        vi.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video", .Codec = "h264"})
        TimelineOps.AddMedia(p, vi, 0)
        ' Με την κεφαλή στο τέλος (ή μετά) το εφέ μπαίνει μέσα στο βίντεο
        Dim late = TimelineOps.AddEffect(p, "sepia", 10)
        Assert.Equal(7, late.Start, 3)
        Assert.Equal(10, late.End, 3)
        p.TracksOf(TrackKind.Effect)(0).Clips.Clear()
        ' Εφέ στην ίδια θέση πάνε σε νέο κανάλι FX (έως 3)
        TimelineOps.AddEffect(p, "bw", 0)
        TimelineOps.AddEffect(p, "grain", 1)
        TimelineOps.AddEffect(p, "vignette", 2)
        Assert.Equal(3, p.TracksOf(TrackKind.Effect).Count)
        Assert.Equal("FX3", p.TrackName(p.TracksOf(TrackKind.Effect)(2)))
        ' Μετάβαση χωρίς σημείο κοπής: πάει στην αρχή του βίντεο (είσοδος από μαύρο)
        Dim edgeFx = TimelineOps.AddEffect(p, "crossfade", 1)
        Assert.Equal(0, edgeFx.Start, 3)
        Assert.True(TimelineOps.EdgeOf(p, edgeFx).Value.IsIn)
        ' Παλιά έργα χωρίς FX αποκτούν FX1
        Dim json = p.ToJson().Replace("""Effect""", """Text""")
        Assert.NotEmpty(Project.FromJson(json).TracksOf(TrackKind.Effect))
    End Sub

    <Fact>
    Public Sub TransitionsRenderAndKeepLength()
        If Not F.Available Then Return
        For Each id In Effects.All.Where(Function(x) x.IsTransition).Select(Function(x) x.Id)
            Dim p = TwoClips()
            Dim fx = TimelineOps.AddEffect(p, id, 2.9)
            Assert.NotNull(fx)
            Assert.Equal(2.5, fx.Start, 3)
            Assert.Equal(3.5, fx.End, 3)
            Assert.Single(TimelineOps.Transitions(p))
            fx.Direction = "up"
            Dim err As String = Nothing
            Dim outPath = Path.Combine(F.Dir, "tr_" & id & ".mp4")
            Dim b = TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), outPath, New String() {}, New RenderOptions With {.TempDir = F.Dir}, err)
            Assert.Contains("xfade=transition=" & Effects.XfadeName(fx), String.Join(" ", b.Args))
            Run(b.Args, id)
            Assert.InRange(Probe(outPath).Duration, 5.9, 6.1)
            ' Καρέ μέσα στη μετάβαση και μετά από αυτήν
            For Each at In {2.6, 3.2, 4.5}
                Run(TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), Path.Combine(F.Dir, "trf.png"), New String() {}, New RenderOptions With {.FrameAt = at, .TempDir = F.Dir}, err).Args, id & " @" & at.ToString())
            Next
        Next
    End Sub

    <Fact>
    Public Sub EveryEffectRenders()
        If Not F.Available Then Return
        Dim lut = Path.Combine(F.Dir, "test.cube")
        File.WriteAllText(lut, "LUT_3D_SIZE 2" & vbLf & "0 0 0" & vbLf & "1 0 0" & vbLf & "0 1 0" & vbLf & "1 1 0" & vbLf & "0 0 1" & vbLf & "1 0 1" & vbLf & "0 1 1" & vbLf & "1 1 1" & vbLf)
        For Each d In Effects.All.Where(Function(x) Not x.IsTransition)
            Dim p = TwoClips()
            Dim fx = TimelineOps.AddEffect(p, d.Id, 0.5, Nothing, 2)
            fx.FadeIn = 0.4 : fx.FadeOut = 0.4 : fx.LutPath = lut
            If d.AmountIsOpacity Then fx.Amount = 0.7
            Dim err As String = Nothing
            Dim outPath = Path.Combine(F.Dir, "fx_" & d.Id & ".mp4")
            Run(TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), outPath, New String() {}, New RenderOptions With {.TempDir = F.Dir}, err).Args, d.Id)
            Assert.InRange(Probe(outPath).Duration, 5.9, 6.1)
            ' Καρέ μέσα στο fade-in (απόδοση που αρχίζει μέσα στο εφέ) και ζωντανή ροή από τη μέση του
            Run(TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), Path.Combine(F.Dir, "fxf.png"), New String() {}, New RenderOptions With {.FrameAt = 0.7, .TempDir = F.Dir}, err).Args, d.Id & " frame")
            Dim live = TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), "", New String() {}, New RenderOptions With {.Preview = True, .LiveStream = True, .LiveFrom = 1.5, .TempDir = F.Dir}, err)
            Dim ts = FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, live.Args, CancellationToken.None).GetAwaiter().GetResult()
            Assert.True(ts.Length > 5000, d.Id & " live")
        Next
    End Sub

    <Fact>
    Public Sub ImagesTransformsAndTextAnimations()
        If Not F.Available Then Return
        Dim p = TwoClips()
        Dim img = Probe(Image())
        Assert.True(img.IsImage)
        Dim v2 = p.AddTrack(TrackKind.Video)
        Dim pic = TimelineOps.AddMedia(p, img, 1, v2)
        Assert.Single(pic)
        Assert.Equal(TimelineOps.ImageDuration, pic(0).Duration, 3)
        pic(0).Scale = 0.4 : pic(0).PosX = 0.8 : pic(0).PosY = 0.25 : pic(0).Angle = 15
        ' Κλιπ μισό έξω από τον καμβά και ένα εντελώς έξω
        Dim v3 = p.AddTrack(TrackKind.Video)
        Dim pip = TimelineOps.AddMedia(p, Probe(Clip("a.mp4", "")), 0.5, v3)(0)
        pip.Scale = 0.5 : pip.PosX = 0.05 : pip.PosY = 0.9
        TimelineOps.TrimRightEdge(pic(0), 2)
        Assert.Equal(7, pic(0).Duration, 3)
        Dim t1 = TimelineOps.AddText(p, 0.2, "Γραφομηχανή", 3)
        t1.Animation = TextAnimation.Typewriter
        Dim t2 = TimelineOps.AddText(p, 2, "Slide", 2)
        t2.Animation = TextAnimation.SlideIn : t2.Position = TextPosition.Custom : t2.PosX = 0.3 : t2.PosY = 0.3
        Dim t3 = TimelineOps.AddText(p, 4, "Pop!", 1.5)
        t3.Animation = TextAnimation.Pop : t3.Angle = -20 : t3.PosX = 0.6 : t3.PosY = 0.4
        p.TracksOf(TrackKind.Text)(0).Clips.Remove(t3)
        p.TracksOf(TrackKind.Text)(0).Clips.Add(t3)
        Dim err As String = Nothing
        Dim outPath = Path.Combine(F.Dir, "pip.mp4")
        Run(TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), outPath, New String() {}, New RenderOptions With {.TempDir = F.Dir}, err).Args, "pip")
        Assert.InRange(Probe(outPath).Duration, 7.9, 8.1)
        ' Χωρίς τα επιλεγμένα κλιπ (για το σύρσιμο στην προεπισκόπηση)
        Dim ex = TimelineRenderer.Build(p, BuiltInPresets.All(True)(1), Path.Combine(F.Dir, "ex.png"), New String() {},
                                        New RenderOptions With {.FrameAt = 2.5, .TempDir = F.Dir, .Exclude = New HashSet(Of String) From {pic(0).Id, t2.Id}}, err)
        Assert.DoesNotContain(img.Path, String.Join(" ", ex.Args))
        Run(ex.Args, "exclude")
        ' Εικόνα στη γραμμή χρόνου: η κλίμακα ακολουθεί το μέγεθος του καμβά
        Dim box = TimelineOps.VideoBox(pic(0), 320, 180)
        Assert.Equal(96, box.W)
        Assert.Equal(72, box.H)
        Assert.False(TimelineRenderer.CanFastExport(p))
    End Sub
End Class
