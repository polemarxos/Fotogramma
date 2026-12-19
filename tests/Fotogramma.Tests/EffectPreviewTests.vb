Option Strict On
Imports System.IO
Imports System.Threading
Imports Fotogramma.Core
Imports Xunit

Public Class EffectPreviewTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    ''' <summary>Κάθε εφέ βγάζει δείγμα: BMP με Frames καρέ σε σειρά, και τα καρέ δεν είναι όλα ίδια (κίνηση/μετάβαση).</summary>
    <Fact>
    Public Sub EveryEffectHasPreviewStrip()
        If Not F.Available Then Return
        Dim a = Path.Combine(F.Dir, "pa.png"), b = Path.Combine(F.Dir, "pb.png")
        For Each x In {(a, "testsrc2=s=320x180"), (b, "smptebars=s=320x180")}
            If Not File.Exists(x.Item1) Then
                Dim r = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, New List(Of String) From {"-y", "-f", "lavfi", "-i", x.Item2, "-frames:v", "1", x.Item1}, 1, Nothing, CancellationToken.None).GetAwaiter().GetResult()
                Assert.True(r.Success, r.ErrorText)
            End If
        Next
        Const w = 128, h = 72
        For Each d In Effects.All
            Dim args = EffectPreview.Args(d.Id, a, b, w, h)
            Dim bytes = FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, args, CancellationToken.None).GetAwaiter().GetResult()
            Assert.True(bytes IsNot Nothing AndAlso bytes.Length > 54, d.Id & ": " & String.Join(" ", args))
            Assert.Equal(CByte(AscW("B"c)), bytes(0))
            Dim dump = Environment.GetEnvironmentVariable("FX_DUMP")
            If Not String.IsNullOrEmpty(dump) Then File.WriteAllBytes(Path.Combine(dump, d.Id & ".bmp"), bytes)
            Dim bw = BitConverter.ToInt32(bytes, 18), bh = Math.Abs(BitConverter.ToInt32(bytes, 22))
            Assert.Equal(w * EffectPreview.Frames, bw)
            Assert.Equal(h, bh)
            If d.IsTransition OrElse d.Id = "reverse" OrElse d.Id = "shake" Then
                ' Πρώτο και τελευταίο καρέ διαφέρουν.
                Dim off = BitConverter.ToInt32(bytes, 10), stride = ((bw * 3 + 3) \ 4) * 4
                Dim diff = 0L
                For y = 0 To bh - 1 Step 4
                    For x = 0 To w - 1 Step 4
                        Dim p1 = off + y * stride + x * 3, p2 = off + y * stride + ((EffectPreview.Frames - 1) * w + x) * 3
                        diff += Math.Abs(CInt(bytes(p1)) - CInt(bytes(p2)))
                    Next
                Next
                Assert.True(diff > 1000, d.Id & " frames identical")
            End If
        Next
    End Sub
End Class
