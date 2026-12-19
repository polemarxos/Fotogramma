Option Strict On
Imports System.Globalization

Namespace Core

    ''' <summary>
    ''' Μικρό δείγμα κάθε εφέ για τη λίστα FX: Frames καρέ (w×h) δίπλα-δίπλα σε μία εικόνα BMP (stdout).
    ''' Η εικόνα-πηγή «κινείται» λίγο, ώστε να φαίνονται και τα εφέ κίνησης/χρόνου. Οι μεταβάσεις πάνε από την A στη B.
    ''' </summary>
    Public Module EffectPreview

        Public Const Frames As Integer = 10
        Private Const Len As Double = 2.0

        Private Function F(v As Double) As String
            Return v.ToString("0.###", CultureInfo.InvariantCulture)
        End Function

        Public Function Args(effectId As String, imageA As String, imageB As String, w As Integer, h As Integer) As List(Of String)
            Dim def = Effects.Find(effectId)
            If def Is Nothing Then Return Nothing
            Dim fps = Frames / Len
            Dim a As New List(Of String) From {"-hide_banner", "-nostdin", "-loglevel", "error",
                                               "-loop", "1", "-t", F(Len), "-i", imageA}
            If def.IsTransition Then a.AddRange({"-loop", "1", "-t", F(Len), "-i", imageB})
            Dim padW = w + w \ 4, padH = h + h \ 4
            ' Αργή μετακίνηση (pan) της εικόνας: ζωντανεύει το δείγμα.
            Dim baseOf = Function(idx As Integer, lbl As String) String.Format(CultureInfo.InvariantCulture,
                "[{0}:v]scale={1}:{2},crop={3}:{4}:x='min({5},t*{6})':y={7},fps=25,format=yuv420p,setsar=1{8}",
                idx, padW, padH, w, h, padW - w, F((padW - w) / Len), (padH - h) \ 2, lbl)
            Dim fc As New List(Of String)
            fc.Add(baseOf(0, "[a]"))
            If def.IsTransition Then
                fc.Add(baseOf(1, "[b]"))
                Dim c As New TimelineClip With {.Kind = TrackKind.Effect, .Effect = def.Id, .Direction = "left"}
                fc.Add("[a][b]xfade=transition=" & Effects.XfadeName(c) & ":duration=" & F(Len * 0.6) & ":offset=" & F(Len * 0.2) &
                       ",trim=end=" & F(Len) & ",setpts=PTS-STARTPTS[e]")
            Else
                Dim c As New TimelineClip With {.Kind = TrackKind.Effect, .Effect = def.Id, .Amount = If(def.DefaultAmount > 0, def.DefaultAmount, 0.8),
                                               .SourceIn = 0, .SourceOut = Len, .Start = 0}
                Dim src = "[a]"
                Select Case def.Id
                    Case "freeze"
                        fc.Add("[a]trim=end=" & F(Len * 0.3) & ",tpad=stop_mode=clone:stop_duration=" & F(Len) & ",trim=end=" & F(Len) & "[a2]")
                        src = "[a2]"
                    Case "reverse"
                        fc.Add("[a]reverse[a2]")
                        src = "[a2]"
                End Select
                If def.HasRegion Then
                    Dim rg = Effects.RegionPixels(c, w, h)
                    fc.Add(src & "split=2[m][r0]")
                    fc.Add(String.Format(CultureInfo.InvariantCulture, "[r0]crop={0}:{1}:{2}:{3}[r]", rg.Width, rg.Height, rg.X, rg.Y))
                    fc.AddRange(Effects.Build(c, "[r]", "[rf]", "p", rg.Width, rg.Height, 25, 0, Len, h / 1080.0, ""))
                    fc.Add(String.Format(CultureInfo.InvariantCulture, "[m][rf]overlay={0}:{1}[e]", rg.X, rg.Y))
                Else
                    fc.AddRange(Effects.Build(c, src, "[e]", "p", w, h, 25, 0, Len, h / 1080.0, ""))
                End If
            End If
            fc.Add("[e]fps=" & F(fps) & ",scale=" & w & ":" & h & ",setsar=1,format=bgr24,tile=" & Frames & "x1[out]")
            a.AddRange({"-filter_complex", String.Join(";", fc), "-map", "[out]", "-frames:v", "1", "-c:v", "bmp", "-f", "image2pipe", "-"})
            Return a
        End Function
    End Module

End Namespace
