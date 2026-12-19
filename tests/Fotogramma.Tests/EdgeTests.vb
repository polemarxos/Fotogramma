Option Strict On
Imports System.IO
Imports System.Threading
Imports Fotogramma.Core
Imports Xunit

''' <summary>Ακραίες θέσεις της κεφαλής (αρχή, τέλος, κοπή) για καρέ και ζωντανή ροή.</summary>
Public Class EdgeTests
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

    ''' <summary>Σαν βίντεο κινητού: HEVC 10-bit HLG, 60.03 fps.</summary>
    Private Function PhoneClip() As String
        Dim path = IO.Path.Combine(F.Dir, "phone.mp4")
        If Not File.Exists(path) Then
            Run(New List(Of String) From {"-y", "-f", "lavfi", "-i", "testsrc2=s=480x270:r=60.032:d=4", "-f", "lavfi", "-i", "sine=d=4",
                "-pix_fmt", "yuv420p10le", "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error",
                "-color_primaries", "bt2020", "-color_trc", "arib-std-b67", "-colorspace", "bt2020nc", "-c:a", "aac", "-shortest", path}, "phone")
        End If
        Return path
    End Function

    <Fact>
    Public Sub FramesAtEveryEdge()
        If Not F.Available Then Return
        Dim info = Probe(PhoneClip())
        Dim p = Project.CreateDefault()
        Dim v = TimelineOps.AddMedia(p, info, 0)
        TimelineOps.Split(p, 1.5, {v(0)})
        Assert.InRange(p.Fps, 60, 60.1)
        Dim total = p.Duration
        For Each at In {0.0, 1.5, 1.4999, total - 0.02, total - 0.001, total, total + 5}
            Dim err As String = Nothing
            Dim b = TimelineRenderer.Build(p, BuiltInPresets.QualityWithLowSize(), "", New String() {}, New RenderOptions With {.Preview = True, .FrameAt = at, .FrameToStdout = True, .TempDir = F.Dir, .PreviewSize = 640}, err)
            Assert.True(b IsNot Nothing, "frame at " & at.ToString() & ": " & err)
            Dim bytes = FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, b.Args, CancellationToken.None).GetAwaiter().GetResult()
            Assert.True(bytes.Length > 1000, "frame at " & at.ToString())
            Assert.Equal(AscW("B"c), CInt(bytes(0)))   ' BMP
            Assert.Equal(AscW("M"c), CInt(bytes(1)))
        Next
        ' Ζωντανή ροή από το τέλος και από λίγο πριν: χωρίς σφάλμα, με το πολύ 30 καρέ/δευτ.
        For Each at In {total - 0.5, total}
            Dim err As String = Nothing
            Dim b = TimelineRenderer.Build(p, BuiltInPresets.QualityWithLowSize(), "", New String() {}, New RenderOptions With {.Preview = True, .LiveStream = True, .LiveFrom = at, .TempDir = F.Dir}, err)
            Assert.NotNull(b)
            Dim ts = FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, b.Args, CancellationToken.None).GetAwaiter().GetResult()
            Assert.True(ts.Length > 1000)
            Dim tsPath = Path.Combine(F.Dir, "edge.ts")
            File.WriteAllBytes(tsPath, ts)
            Assert.InRange(Probe(tsPath).Fps, 1, 30.01)
        Next
    End Sub
End Class
