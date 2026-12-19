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
        If Not String.IsNullOrEmpty(Environment.GetEnvironmentVariable("FX_A")) Then a = Environment.GetEnvironmentVariable("FX_A") : b = Environment.GetEnvironmentVariable("FX_B")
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

Public Class EffectColourTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    ''' <summary>Σε γκρι εικόνα, τα εφέ που δεν είναι «χρωματικά» δεν πρέπει να βάφουν την εικόνα (π.χ. το Λάμψη έβγαινε μωβ).</summary>
    <Fact>
    Public Sub NonColourEffectsKeepGreyNeutral()
        If Not F.Available Then Return
        Dim g = Path.Combine(F.Dir, "grey.png")
        If Not File.Exists(g) Then
            Dim r = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, New List(Of String) From {"-y", "-f", "lavfi", "-i", "color=c=gray:s=320x180,drawbox=x=120:y=50:w=80:h=80:color=white:t=fill", "-frames:v", "1", g}, 1, Nothing, CancellationToken.None).GetAwaiter().GetResult()
            Assert.True(r.Success, r.ErrorText)
        End If
        Dim tinted = {"sepia", "temperature", "vintage", "oldfilm", "rgbsplit", "glitch", "lut"}
        For Each d In Effects.All.Where(Function(x) Not tinted.Contains(x.Id))
            Dim bytes = FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, EffectPreview.Args(d.Id, g, g, 128, 72), CancellationToken.None).GetAwaiter().GetResult()
            Dim off = BitConverter.ToInt32(bytes, 10), bw = BitConverter.ToInt32(bytes, 18), bh = Math.Abs(BitConverter.ToInt32(bytes, 22))
            Dim stride = ((bw * 3 + 3) \ 4) * 4
            Dim sum = 0L, n = 0L
            For y = 0 To bh - 1 Step 2
                For x = 0 To bw - 1 Step 2
                    Dim p = off + y * stride + x * 3
                    Dim b0 = CInt(bytes(p)), g0 = CInt(bytes(p + 1)), r0 = CInt(bytes(p + 2))
                    sum += Math.Abs(r0 - g0) + Math.Abs(g0 - b0)
                    n += 1
                Next
            Next
            Assert.True(sum / n < 12, d.Id & " tints a grey picture (" & (sum / n).ToString("0.0") & ")")
        Next
    End Sub
End Class
