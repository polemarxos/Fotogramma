Imports Fotogramma.Core
Imports Xunit

''' <summary>Η εξαγωγή HDR από τον editor πρέπει να κρατά τα HDR10 μεταδεδομένα (mastering display, MaxCLL) της πηγής.</summary>
Public Class HdrMetadataTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    Private Function Probe(path As String, what As String) As String
        Dim r = FfmpegRunner.CaptureAsync(F.Tools.FfprobePath, {"-v", "error", "-select_streams", "v:0", "-show_entries", what, "-of", "compact", path},
                                          Threading.CancellationToken.None).GetAwaiter().GetResult()
        Return r.StdOut
    End Function

    <Fact>
    Public Sub EditorHdrExportKeepsMasteringMetadata()
        If Not F.Available Then Return
        Dim src = IO.Path.Combine(F.Dir, "hdr10_meta.mp4")
        If Not IO.File.Exists(src) Then
            Dim a As New List(Of String) From {"-y", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=3",
                "-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p10le",
                "-x265-params", "log-level=error:hdr10=1:master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,1):max-cll=1000,400",
                "-color_primaries", "bt2020", "-color_trc", "smpte2084", "-colorspace", "bt2020nc", src}
            Dim r0 = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, a, 3, Nothing, Threading.CancellationToken.None).GetAwaiter().GetResult()
            Assert.True(r0.Success, r0.ErrorText)
        End If
        ' Παλιές εκδόσεις του ffmpeg (6.x) δεν περνούν τα μεταδεδομένα των καρέ στο αρχείο ούτε σε απλή μετατροπή.
        Dim plain = IO.Path.Combine(F.Dir, "hdr10_plain.mp4")
        Dim rp = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, {"-y", "-i", src, "-t", "0.5", "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error", plain}, 1, Nothing, Threading.CancellationToken.None).GetAwaiter().GetResult()
        If Not rp.Success OrElse Not Probe(plain, "stream_side_data").Contains("max_content") Then Return
        Dim info = F.Tools.ProbeAsync(src, Threading.CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(info.IsHdr)
        Dim p = Project.CreateDefault()
        TimelineOps.AddMedia(p, info, 0)
        Dim preset = BuiltInPresets.All(True)(0).Clone()
        preset.VideoCodec = VideoCodecKind.H265
        preset.Hardware = HardwareKind.Cpu
        preset.KeepHdr = True
        preset.TargetSizeMB = 0
        preset.MaxWidth = 960 : preset.MaxHeight = 540
        preset.Container = "mp4"
        Dim outPath = IO.Path.Combine(F.Dir, "hdr10_meta_out.mp4")
        Dim err As String = Nothing
        Dim b = TimelineRenderer.Build(p, preset, outPath, New String() {}, New RenderOptions With {.TempDir = F.Dir}, err)
        Assert.True(b IsNot Nothing, err)
        Dim r = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, b.Args, 3, Nothing, Threading.CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(r.Success, String.Join(" ", b.Args) & vbLf & r.ErrorText)

        Dim sd = Probe(outPath, "stream_side_data")
        Assert.Contains("max_luminance=10000000/10000", sd)
        Assert.Contains("max_content=1000", sd)
        Dim st = Probe(outPath, "stream=color_transfer,nb_frames")
        Assert.Contains("smpte2084", st)
        Dim m = Text.RegularExpressions.Regex.Match(st, "nb_frames=(\d+)")
        Assert.True(m.Success AndAlso Math.Abs(CInt(m.Groups(1).Value) - 90) <= 2, st)

        ' Η εικόνα είναι της πηγής και όχι το καρέ που κρατά τα μεταδεδομένα.
        Dim sig = Function(path As String) As String
                      Dim x = FfmpegRunner.CaptureAsync(F.Tools.FfmpegPath, {"-v", "error", "-ss", "2.5", "-i", path, "-frames:v", "1",
                                "-vf", "scale=64:36,signalstats,metadata=print:file=-", "-f", "null", "-"}, Threading.CancellationToken.None).GetAwaiter().GetResult()
                      Return Text.RegularExpressions.Regex.Match(x.StdOut, "YAVG=([\d.]+)").Groups(1).Value
                  End Function
        Dim ys = Double.Parse(sig(src), Globalization.CultureInfo.InvariantCulture)
        Dim yo = Double.Parse(sig(outPath), Globalization.CultureInfo.InvariantCulture)
        Assert.True(Math.Abs(ys - yo) < 4, ys & " vs " & yo)
    End Sub
End Class
