Option Strict On
Imports System.IO
Imports System.Threading
Imports Fotogramma.Core
Imports Xunit

''' <summary>HDR → SDR: τα χρώματα δεν πρέπει να βγαίνουν ξεθωριασμένα (το hable έχανε ~30% κορεσμό).</summary>
Public Class ToneMapTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    Private Function Run(args As List(Of String)) As Byte()
        Return FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, args, CancellationToken.None).GetAwaiter().GetResult()
    End Function

    ''' <summary>(μέση φωτεινότητα, μέσος «κορεσμός» max-min) ενός BMP bgr24.</summary>
    Private Shared Function Stats(bmp As Byte()) As (L As Double, S As Double)
        Dim off = BitConverter.ToInt32(bmp, 10)
        Dim l = 0.0, s = 0.0, n = 0
        For i = off To bmp.Length - 3 Step 3 * 7
            Dim b = CInt(bmp(i)), g = CInt(bmp(i + 1)), r = CInt(bmp(i + 2))
            l += 0.2126 * r + 0.7152 * g + 0.0722 * b
            s += Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))
            n += 1
        Next
        Return (l / n, s / n)
    End Function

    <Theory>
    <InlineData("smpte2084", 203)>
    <InlineData("arib-std-b67", 100)>
    Public Sub ToneMappedLooksLikeTheSdrOriginal(trc As String, white As Integer)
        If Not F.Available Then Return
        Dim hdr = Path.Combine(F.Dir, "tm_" & trc & ".mp4")
        Dim r = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, New List(Of String) From {
            "-y", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=25:d=2",
            "-vf", "format=yuv420p,setparams=color_primaries=bt709:color_trc=bt709:colorspace=bt709:range=tv,zscale=t=linear:npl=" & white &
                   ",format=gbrpf32le,zscale=p=bt2020:t=" & trc & ":m=bt2020nc:r=tv:npl=" & white & ",format=yuv420p10le",
            "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error",
            "-color_primaries", "bt2020", "-color_trc", trc, "-colorspace", "bt2020nc", hdr}, 2, Nothing, CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(r.Success, r.ErrorText)
        Dim info = F.Tools.ProbeAsync(hdr, CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(info.IsHdr)
        Dim mapped = Stats(Run(New List(Of String) From {"-ss", "1", "-i", hdr, "-frames:v", "1", "-vf", ConvertArgs.ToneMapFilter(info) & ",format=bgr24", "-c:v", "bmp", "-f", "image2pipe", "-"}))
        Dim orig = Stats(Run(New List(Of String) From {"-f", "lavfi", "-i", "testsrc2=s=640x360:r=25:d=2", "-ss", "1", "-frames:v", "1", "-vf", "format=bgr24", "-c:v", "bmp", "-f", "image2pipe", "-"}))
        Assert.True(mapped.S > orig.S * 0.8, "washed out: saturation " & mapped.S.ToString("0") & " vs " & orig.S.ToString("0"))
        Assert.True(mapped.L > orig.L * 0.85, "too dark: " & mapped.L.ToString("0") & " vs " & orig.L.ToString("0"))
    End Sub
End Class
