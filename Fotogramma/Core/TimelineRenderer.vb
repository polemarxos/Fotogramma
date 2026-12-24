Option Strict On
Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Core

    Public Class RenderOptions
        ''' <summary>Γρήγορη προεπισκόπηση σε μικρή ανάλυση (Render preview).</summary>
        Public Property Preview As Boolean
        ''' <summary>Μόνο το εύρος του έργου (RangeIn–RangeOut), αν έχει οριστεί.</summary>
        Public Property UseRange As Boolean = True
        ''' <summary>Αν &gt;= 0: εξάγεται ένα καρέ (PNG) σε αυτόν τον χρόνο.</summary>
        Public Property FrameAt As Double = -1
        ''' <summary>Γραμματοσειρά για τα κείμενα.</summary>
        Public Property FontFile As String = ""
        ''' <summary>Φάκελος για προσωρινά αρχεία (κείμενα των τίτλων).</summary>
        Public Property TempDir As String = ""
        ''' <summary>Αποκωδικοποίηση με την κάρτα γραφικών (για την ταχύτητα της προεπισκόπησης).</summary>
        Public Property HwDecode As Boolean
        ''' <summary>Ζωντανή προεπισκόπηση: MPEG-TS στην έξοδο (stdout), από τη θέση LiveFrom ως το τέλος.</summary>
        Public Property LiveStream As Boolean
        Public Property LiveFrom As Double
        ''' <summary>Μέγιστη διάσταση της προεπισκόπησης (pixels).</summary>
        Public Property PreviewSize As Integer = 640
        ''' <summary>Καρέ ως JPEG στην έξοδο (stdout) αντί για αρχείο PNG.</summary>
        Public Property FrameToStdout As Boolean
        ''' <summary>Κλιπ που δεν αποδίδονται (π.χ. αυτό που σέρνεται στην προεπισκόπηση).</summary>
        Public Property Exclude As HashSet(Of String)
    End Class

    ''' <summary>Μετατρέπει όλη τη γραμμή χρόνου σε μία εντολή ffmpeg (filter_complex).</summary>
    Public Module TimelineRenderer

        Private Function F(v As Double) As String
            Return v.ToString("0.###", CultureInfo.InvariantCulture)
        End Function

        ''' <summary>Γραμματοσειρά συστήματος για τα κείμενα.</summary>
        Public Function DefaultFont() As String
            Dim candidates As New List(Of String)
            If OperatingSystem.IsWindows() Then
                Dim fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts)
                candidates.AddRange({Path.Combine(fonts, "segoeuib.ttf"), Path.Combine(fonts, "segoeui.ttf"), Path.Combine(fonts, "arialbd.ttf"), Path.Combine(fonts, "arial.ttf")})
            Else
                candidates.AddRange({"/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
                                     "/usr/share/fonts/TTF/DejaVuSans.ttf", "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf"})
            End If
            Return If(candidates.FirstOrDefault(Function(c) File.Exists(c)), "")
        End Function

        ''' <summary>Τιμή επιλογής φίλτρου σε εισαγωγικά, με διαφυγή της άνω-κάτω τελείας (C\:/...).</summary>
        Public Function FilterPath(path As String) As String
            Return "'" & path.Replace("\", "/").Replace("'", "").Replace(":", "\:") & "'"
        End Function

        ''' <summary>Μπορεί να γίνει γρήγορη εξαγωγή χωρίς re-encode (ένα κλιπ, χωρίς αλλαγές);</summary>
        Public Function CanFastExport(p As Project) As Boolean
            Dim clips = p.AllClips.ToList()
            Dim v = clips.Where(Function(c) c.Kind = TrackKind.Video).ToList()
            Dim a = clips.Where(Function(c) c.Kind = TrackKind.Audio).ToList()
            If v.Count <> 1 OrElse a.Count > 1 OrElse clips.Any(Function(c) c.Kind = TrackKind.Text OrElse c.Kind = TrackKind.Effect) Then Return False
            If IsImage(v(0)) Then Return False
            If p.SubtitlePath <> "" AndAlso p.BurnSubtitles Then Return False
            Dim vc = v(0)
            If p.TrackOf(vc).Hidden OrElse vc.HasGeometry() OrElse Math.Abs(vc.Speed - 1) > 0.001 OrElse vc.FadeIn > 0 OrElse vc.FadeOut > 0 Then Return False
            If a.Count = 1 Then
                Dim ac = a(0)
                If ac.SourcePath <> vc.SourcePath OrElse Math.Abs(ac.SourceIn - vc.SourceIn) > 0.001 OrElse Math.Abs(ac.SourceOut - vc.SourceOut) > 0.001 OrElse
                   Math.Abs(ac.Start - vc.Start) > 0.001 OrElse Math.Abs(ac.Speed - 1) > 0.001 OrElse Math.Abs(ac.Volume - 1) > 0.001 OrElse
                   ac.FadeIn > 0 OrElse ac.FadeOut > 0 OrElse p.TrackOf(ac).Muted Then Return False
            End If
            Return vc.Start < 0.001
        End Function

        Public Function BuildFastCopy(p As Project, outputPath As String) As BuildResult
            Dim r As New BuildResult With {.Encoder = "copy"}
            Dim vc = p.AllClips.First(Function(c) c.Kind = TrackKind.Video)
            Dim hasAudio = p.AllClips.Any(Function(c) c.Kind = TrackKind.Audio)
            Dim a = r.Args
            a.AddRange(ConvertArgs.CommonPrefix())
            Dim rs = vc.SourceIn, re = vc.SourceOut
            If p.HasRange Then
                rs = Math.Max(rs, vc.SourceIn + p.RangeIn)
                re = Math.Min(re, vc.SourceIn + p.RangeOut)
            End If
            If rs > 0 Then a.AddRange({"-ss", F(rs)})
            a.AddRange({"-i", vc.SourcePath, "-t", F(re - rs), "-map", "0:" & If(vc.StreamIndex >= 0, vc.StreamIndex.ToString(CultureInfo.InvariantCulture), "v:0")})
            If hasAudio Then a.AddRange({"-map", "0:a:0?"}) Else a.Add("-an")
            a.AddRange({"-c", "copy", "-sn", "-avoid_negative_ts", "make_zero", "-map_chapters", "-1", "-map_metadata", "0", outputPath})
            r.Notes.Add("note.copy.keyframe")
            Return r
        End Function

        ''' <summary>
        ''' Χτίζει την εντολή για όλη τη γραμμή χρόνου. errorKey = Nothing αν όλα είναι εντάξει.
        ''' </summary>
        Public Function Build(p As Project, preset As Preset, outputPath As String, avail As ICollection(Of String), opt As RenderOptions, ByRef errorKey As String) As BuildResult
            errorKey = Nothing
            Dim total = p.Duration
            If total <= 0.01 Then errorKey = "err.emptytimeline" : Return Nothing
            Dim rs = 0.0, re = total
            Dim oneFrame = 1 / Math.Max(1, If(p.Fps > 0, p.Fps, 30))
            If opt.FrameAt >= 0 Then
                ' Στο τέλος της γραμμής δεν υπάρχει καρέ: το τελευταίο είναι 1–2 καρέ πριν.
                rs = Math.Max(0, Math.Min(opt.FrameAt, total - 2 * oneFrame))
                re = Math.Min(total, rs + 2 * oneFrame)
            ElseIf opt.LiveStream Then
                rs = Math.Max(0, Math.Min(opt.LiveFrom, total - 0.25))
            ElseIf opt.UseRange AndAlso p.HasRange Then
                rs = Math.Max(0, p.RangeIn) : re = Math.Min(total, p.RangeOut)
            End If
            If re - rs < 0.01 Then errorKey = "err.emptyrange" : Return Nothing
            ' Το πάγωμα καρέ και το «ανάποδα» χρειάζονται καρέ πριν (ή μετά) από το ζητούμενο διάστημα:
            ' η απόδοση αρχίζει νωρίτερα και η έξοδος κόβεται στο outStart–outEnd.
            Dim outStart = rs, outEnd = re
            For Each fx In p.TracksOf(TrackKind.Effect).Where(Function(x) Not x.Hidden).SelectMany(Function(x) x.Clips).
                           Where(Function(c) (c.Effect = "freeze" OrElse c.Effect = "reverse") AndAlso c.Start < outEnd AndAlso c.End > outStart)
                rs = Math.Min(rs, fx.Start)
                If fx.Effect = "reverse" Then re = Math.Min(total, Math.Max(re, Math.Min(fx.End, fx.Start + Effects.MaxReverseSeconds)))
            Next
            Dim lead = outStart - rs

            Dim W = Math.Max(16, p.Width - (p.Width Mod 2)), H = Math.Max(16, p.Height - (p.Height Mod 2))
            Dim fps = If(p.Fps > 0, p.Fps, 30)
            ' Η προεπισκόπηση αποδίδεται το πολύ στα 30 καρέ/δευτ., για να προλαβαίνει (π.χ. βίντεο κινητού 60 fps με HDR).
            If opt.Preview AndAlso fps > 30.5 Then fps = fps / Math.Ceiling(fps / 30)
            Dim scaleText = H / 1080.0
            If opt.Preview Then
                Dim k = Math.Min(1.0, Math.Max(160, opt.PreviewSize) / CDbl(Math.Max(W, H)))
                W = CInt(Math.Round(W * k / 2) * 2) : H = CInt(Math.Round(H * k / 2) * 2)
                fps = Math.Min(fps, 30)
                scaleText = H / 1080.0
            End If
            Dim frameMode = opt.FrameAt >= 0
            Dim wantVideo = frameMode OrElse Not preset.IsAudioOnly
            Dim wantAudio = Not frameMode AndAlso (opt.Preview OrElse preset.AudioCodec <> AudioCodecKind.None)

            Dim r As New BuildResult
            Dim a = r.Args
            If opt.LiveStream OrElse (opt.FrameAt >= 0 AndAlso opt.FrameToStdout) Then
                ' Η έξοδος (stdout) είναι η εικόνα/ροή, άρα χωρίς -progress pipe:1
                a.AddRange({"-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-nostats"})
            Else
                a.AddRange(ConvertArgs.CommonPrefix())
            End If
            Dim fc As New List(Of String)
            Dim inputIndex = 0
            Dim inRange = Function(c As TimelineClip) c.End > rs + 0.0005 AndAlso c.Start < re - 0.0005

            ' HDR: αν υπάρχει βίντεο HDR και η έξοδος μπορεί (H.265/AV1/VP9, όχι προεπισκόπηση), όλη η επεξεργασία γίνεται σε 10-bit.
            Dim hdrClip = p.TracksOf(TrackKind.Video).Where(Function(x) Not x.Hidden).SelectMany(Function(x) x.Clips).
                          FirstOrDefault(Function(c) c.Info IsNot Nothing AndAlso c.Info.IsHdr AndAlso c.End > rs AndAlso c.Start < re)
            ' Κράτα HDR: το H.264 δεν κρατά HDR, άρα H.265 (όπως στη μαζική μετατροπή).
            If hdrClip IsNot Nothing AndAlso Not opt.Preview AndAlso Not frameMode AndAlso preset.KeepHdr AndAlso preset.VideoCodec = VideoCodecKind.H264 Then
                Dim q = preset.Clone()
                q.Name = preset.Name
                q.VideoCodec = VideoCodecKind.H265
                q.TenBit = True
                If q.Container = "webm" Then q.Container = "mkv"
                preset = q
                r.Notes.Add("note.hdr.h265")
            End If
            Dim hdrOut = hdrClip IsNot Nothing AndAlso Not opt.Preview AndAlso Not frameMode AndAlso Not preset.IsAudioOnly AndAlso preset.KeepHdr AndAlso
                         preset.VideoCodec <> VideoCodecKind.H264 AndAlso preset.VideoCodec <> VideoCodecKind.Copy
            Dim alphaFmt = If(hdrOut, "yuva420p10le", "yuva420p")
            ' Όλα αποδίδονται με αρχή το rs (0 = rs), και κάθε κλιπ που αρχίζει πριν από το rs διαβάζεται από τη θέση που χρειάζεται.
            ' Έτσι ένα καρέ ή η ζωντανή προεπισκόπηση στο 10ο λεπτό δεν αποκωδικοποιεί τα προηγούμενα 10 λεπτά.
            Dim skipFor = Function(c As TimelineClip) As Double
                              Dim raw = rs - c.Start
                              If raw <= 0 Then Return 0
                              Dim sk = raw
                              If c.FadeOut > 0.001 Then sk = Math.Min(sk, Math.Max(0, c.Duration - c.FadeOut))
                              If c.FadeIn > 0.001 AndAlso sk < c.FadeIn Then sk = 0
                              Return sk
                          End Function
            Dim addInput = Function(c As TimelineClip, skip As Double) As Integer
                               If opt.HwDecode AndAlso c.Kind = TrackKind.Video Then a.AddRange({"-hwaccel", "auto"})
                               Dim srcSkip = skip * c.Speed
                               a.AddRange({"-ss", F(c.SourceIn + srcSkip), "-t", F(Math.Max(0.01, c.SourceOut - c.SourceIn - srcSkip)), "-i", c.SourcePath})
                               inputIndex += 1
                               Return inputIndex - 1
                           End Function
            Dim excluded = Function(c As TimelineClip) opt.Exclude IsNot Nothing AndAlso opt.Exclude.Contains(c.Id)
            Dim lastPad As (PadIn As Double, PadOut As Double) = (0.0, 0.0)
            ' Είσοδος βίντεο/εικόνας, με επέκταση eIn/eOut για τις μεταβάσεις (όσο δεν φτάνει η πηγή: πάγωμα καρέ με tpad).
            Dim addVideoInput = Function(c As TimelineClip, eIn As Double, eOut As Double, sk As Double) As Integer
                                    If IsImage(c) Then
                                        a.AddRange({"-loop", "1", "-framerate", F(fps), "-t", F(Math.Max(0.05, c.Duration + eIn + eOut - sk)), "-i", c.SourcePath})
                                        lastPad = (0.0, 0.0)
                                    Else
                                        If opt.HwDecode Then a.AddRange({"-hwaccel", "auto"})
                                        Dim wantIn = c.SourceIn + (sk - eIn) * c.Speed
                                        Dim realIn = Math.Max(0, wantIn)
                                        Dim wantOut = c.SourceOut + eOut * c.Speed
                                        Dim limit = If(c.Info IsNot Nothing AndAlso c.Info.Duration > 0, Math.Max(c.SourceOut, c.Info.Duration), wantOut)
                                        Dim realOut = Math.Min(wantOut, limit)
                                        lastPad = ((realIn - wantIn) / c.Speed, (wantOut - realOut) / c.Speed)
                                        a.AddRange({"-ss", F(realIn), "-t", F(Math.Max(0.01, realOut - realIn)), "-i", c.SourcePath})
                                    End If
                                    inputIndex += 1
                                    Return inputIndex - 1
                                End Function
            ' Τοποθέτηση στη γραμμή (σχετικά με το rs) ενός stream που αρχίζει στο startAbs: κόβει ό,τι πέφτει πριν από το rs.
            Dim place = Function(startAbs As Double, audio As Boolean) As List(Of String)
                            Dim res As New List(Of String)
                            Dim startAt = startAbs - rs
                            If startAt < -0.0005 Then
                                res.Add(If(audio, "atrim=start=", "trim=start=") & F(-startAt))
                                res.Add(If(audio, "asetpts=PTS-STARTPTS", "setpts=PTS-STARTPTS"))
                                startAt = 0
                            End If
                            If audio Then
                                Dim ms = CLng(Math.Round(startAt * 1000))
                                If ms > 0 Then res.Add("adelay=delays=" & ms.ToString(CultureInfo.InvariantCulture) & ":all=1")
                            Else
                                res.Add("setpts=PTS+" & F(startAt) & "/TB")
                            End If
                            Return res
                        End Function

            ' ---------------- Βίντεο ----------------
            Dim vOut = ""
            Dim uidN = 0
            Dim nextUid = Function() As String
                              uidN += 1
                              Return uidN.ToString(CultureInfo.InvariantCulture)
                          End Function
            If wantVideo Then
                fc.Add(String.Format(CultureInfo.InvariantCulture, "color=c=black:s={0}x{1}:r={2}:d={3},format={4}[b0]", W, H, F(fps), F(re - rs + 0.1), alphaFmt))
                Dim cur = "[b0]"
                Dim overlayOnto = Sub(lbl As String)
                                      Dim nextLbl = "[b" & nextUid() & "]"
                                      fc.Add(cur & lbl & "overlay=eof_action=pass:format=auto" & nextLbl)
                                      cur = nextLbl
                                  End Sub
                Dim trans = TimelineOps.Transitions(p)
                Dim usedFx As New HashSet(Of TimelineClip)(trans.Values.Select(Function(x) x.Fx))
                Dim outgoing As New Dictionary(Of TimelineClip, TimelineOps.TransitionInfo)
                For Each kv In trans
                    If Not outgoing.ContainsKey(kv.Value.A) Then outgoing(kv.Value.A) = kv.Value
                Next
                For Each t In p.TracksOf(TrackKind.Video).Where(Function(x) Not x.Hidden)
                    ' Επέκταση των κλιπ για τις μεταβάσεις: το A συνεχίζει ως το τέλος της, το B αρχίζει από την αρχή της.
                    Dim extIn = Function(c As TimelineClip) As Double
                                    Dim ti As TimelineOps.TransitionInfo = Nothing
                                    If trans.TryGetValue(c, ti) Then Return Math.Max(0, ti.Cut - ti.Fx.Start)
                                    Return 0
                                End Function
                    Dim extOut = Function(c As TimelineClip) As Double
                                     Dim ti As TimelineOps.TransitionInfo = Nothing
                                     If outgoing.TryGetValue(c, ti) Then Return Math.Max(0, ti.Fx.End - ti.Cut)
                                     Return 0
                                 End Function
                    Dim clips = t.Clips.Where(Function(c) Not excluded(c) AndAlso c.End + extOut(c) > rs + 0.0005 AndAlso c.Start - extIn(c) < re - 0.0005).
                                OrderBy(Function(x) x.Start).ToList()
                    ' Ομάδες κλιπ που ενώνονται με μεταβάσεις
                    Dim groups As New List(Of List(Of TimelineClip))
                    For Each c In clips
                        Dim ti As TimelineOps.TransitionInfo = Nothing
                        If groups.Count > 0 AndAlso trans.TryGetValue(c, ti) AndAlso groups.Last().Last() Is ti.A Then
                            groups.Last().Add(c)
                        Else
                            groups.Add(New List(Of TimelineClip) From {c})
                        End If
                    Next
                    For Each grp In groups
                        Dim first = grp(0)
                        ' Η μετάβαση προς το πρώτο κλιπ δεν αποδίδεται αν το προηγούμενο δεν είναι στην ομάδα.
                        Dim firstIn = 0.0
                        Dim lbls As New List(Of String)
                        Dim groupStart = 0.0
                        For i = 0 To grp.Count - 1
                            Dim c = grp(i)
                            Dim eIn = If(i = 0, firstIn, extIn(c))
                            Dim eOut = If(i < grp.Count - 1, extOut(c), 0.0)
                            Dim effStart = c.Start - eIn
                            ' Παράλειψη αρχής μόνο για το πρώτο κλιπ, όχι μέσα σε fade ή πριν από την πρώτη μετάβαση.
                            Dim sk = 0.0
                            If i = 0 Then
                                Dim raw = rs - effStart
                                If raw > 0 Then
                                    sk = raw
                                    If c.FadeOut > 0.001 Then sk = Math.Min(sk, eIn + c.Duration - c.FadeOut)
                                    If c.FadeIn > 0.001 AndAlso sk < eIn + c.FadeIn Then sk = 0
                                    If grp.Count > 1 Then sk = Math.Min(sk, trans(grp(1)).Fx.Start - effStart - 1 / fps)
                                    sk = Math.Max(0, sk)
                                End If
                                groupStart = effStart + sk
                            End If
                            Dim k = addVideoInput(c, eIn, eOut, sk)
                            Dim chain As New List(Of String)
                            If c.Crop.IsSet Then chain.Add(c.Crop.ToFilter())
                            Select Case ((c.Rotate Mod 360) + 360) Mod 360
                                Case 90 : chain.Add("transpose=clock")
                                Case 180 : chain.Add("hflip") : chain.Add("vflip")
                                Case 270 : chain.Add("transpose=cclock")
                            End Select
                            If c.FlipH Then chain.Add("hflip")
                            If c.FlipV Then chain.Add("vflip")
                            chain.Add("setpts=PTS-STARTPTS")
                            If Math.Abs(c.Speed - 1) > 0.001 AndAlso Not IsImage(c) Then chain.Add("setpts=PTS/" & F(c.Speed))
                            chain.Add("fps=" & F(fps))
                            Dim padIn = lastPad.PadIn, padOut = lastPad.PadOut
                            If padIn > 0.001 OrElse padOut > 0.001 Then
                                chain.Add("tpad=start_mode=clone:start_duration=" & F(padIn) & ":stop_mode=clone:stop_duration=" & F(padOut))
                            End If
                            If Not c.HasTransform() Then
                                chain.Add(String.Format(CultureInfo.InvariantCulture, "scale={0}:{1}:force_original_aspect_ratio=decrease:force_divisible_by=2", W, H))   ' ζυγές διαστάσεις: αλλιώς το zscale (HDR) και το yuv420p αποτυγχάνουν
                                chain.Add("setsar=1")
                                If c.Info IsNot Nothing AndAlso c.Info.IsHdr AndAlso Not hdrOut Then chain.Add(ConvertArgs.ToneMapFilter(c.Info))
                                chain.Add("format=" & alphaFmt)
                                chain.Add(String.Format(CultureInfo.InvariantCulture, "pad={0}:{1}:(ow-iw)/2:(oh-ih)/2:color=black@0", W, H))
                            Else
                                Dim tf = TransformChain(c, W, H)
                                chain.Add(tf.Scale)
                                chain.Add("setsar=1")
                                If c.Info IsNot Nothing AndAlso c.Info.IsHdr AndAlso Not hdrOut Then chain.Add(ConvertArgs.ToneMapFilter(c.Info))
                                chain.Add("format=" & alphaFmt)
                                chain.AddRange(tf.Others)
                            End If
                            If c.FadeIn > 0.001 AndAlso sk <= 0 Then chain.Add("fade=t=in:st=" & F(eIn) & ":d=" & F(c.FadeIn) & ":alpha=1")
                            If c.FadeOut > 0.001 Then chain.Add("fade=t=out:st=" & F(Math.Max(0, eIn + c.Duration - c.FadeOut - sk)) & ":d=" & F(c.FadeOut) & ":alpha=1")
                            Dim src = "[" & k.ToString(CultureInfo.InvariantCulture) & ":" & If(c.StreamIndex >= 0 AndAlso Not IsImage(c), c.StreamIndex.ToString(CultureInfo.InvariantCulture), "v:0") & "]"
                            Dim lbl = "[c" & nextUid() & "]"
                            fc.Add(src & String.Join(",", chain) & lbl)
                            lbls.Add(lbl)
                        Next
                        If lbls.Count = 0 Then Continue For
                        ' Μεταβάσεις (xfade) μέσα στην ομάδα
                        Dim acc = lbls(0)
                        For i = 1 To lbls.Count - 1
                            Dim ti = trans(grp(i))
                            Dim lbl = "[x" & nextUid() & "]"
                            fc.Add(acc & lbls(i) & "xfade=transition=" & Effects.XfadeName(ti.Fx) & ":duration=" & F(Math.Max(0.04, ti.Fx.End - ti.Fx.Start)) &
                                   ":offset=" & F(Math.Max(0, ti.Fx.Start - groupStart)) & lbl)
                            acc = lbl
                        Next
                        Dim placed = "[g" & nextUid() & "]"
                        fc.Add(acc & String.Join(",", place(groupStart, False)) & placed)
                        overlayOnto(placed)
                    Next
                Next

                ' ---------------- Εφέ (FX1, FX2, FX3) ----------------
                For Each ft In p.TracksOf(TrackKind.Effect).Where(Function(x) Not x.Hidden)
                    For Each c In ft.Clips.Where(inRange).Where(Function(x) Not excluded(x)).OrderBy(Function(x) x.Start)
                        Dim def = Effects.Find(c.Effect)
                        If def Is Nothing Then Continue For
                        Dim s0 = Math.Max(0, c.Start - rs), e0 = Math.Min(re - rs + 0.1, c.End - rs)
                        If def.IsTransition Then
                            ' Μετάβαση χωρίς κοπή: είσοδος από / έξοδος σε μαύρο (λευκό για «Βύθιση σε λευκό») στο άκρο του βίντεο.
                            If usedFx.Contains(c) Then Continue For
                            Dim edge = TimelineOps.EdgeOf(p, c)
                            If edge Is Nothing OrElse e0 - s0 < 0.01 Then Continue For
                            Dim ue = nextUid()
                            Dim full = c.End - c.Start
                            Dim name = If(c.Effect = "crossfade" OrElse c.Effect = "dipblack" OrElse c.Effect = "dipwhite", "fade", Effects.XfadeName(c))
                            Dim col = If(c.Effect = "dipwhite", "white", "black")
                            Dim pix = If(hdrOut, "yuv420p10le", "yuv420p")
                            ' Όλη η μετάβαση (ακόμη κι αν η απόδοση αρχίζει στη μέση της) και μετά κόβουμε το κομμάτι που χρειάζεται.
                            Dim cs = c.Start - rs
                            fc.Add(cur & "split=2[em" & ue & "][ex" & ue & "]")
                            fc.Add("[ex" & ue & "]trim=start=" & F(Math.Max(0, cs)) & ":end=" & F(c.End - rs) & ",setpts=PTS-STARTPTS," &
                                   If(cs < 0, "tpad=start_mode=clone:start_duration=" & F(-cs) & ",", "") & "format=" & pix & "[ey" & ue & "]")
                            fc.Add(String.Format(CultureInfo.InvariantCulture, "color=c={0}:s={1}x{2}:r={3}:d={4},format={5}[ek{6}]", col, W, H, F(fps), F(full), pix, ue))
                            Dim pair = If(edge.Value.IsIn, "[ek" & ue & "][ey" & ue & "]", "[ey" & ue & "][ek" & ue & "]")
                            fc.Add(pair & "xfade=transition=" & name & ":duration=" & F(Math.Max(0.04, full - 0.001)) & ":offset=0," &
                                   "trim=start=" & F(Math.Max(0, -cs)) & ",setpts=PTS-STARTPTS+" & F(Math.Max(0, cs)) & "/TB,format=" & alphaFmt & "[ea" & ue & "]")
                            Dim nl = "[b" & nextUid() & "]"
                            fc.Add("[em" & ue & "][ea" & ue & "]overlay=eof_action=pass:format=auto" & nl)
                            cur = nl
                            Continue For
                        End If
                        If c.Effect = "reverse" Then e0 = Math.Min(e0, s0 + Effects.MaxReverseSeconds)
                        If e0 - s0 < 0.01 Then Continue For
                        Dim u = nextUid()
                        fc.Add(cur & "split=2[fm" & u & "][fx" & u & "]")
                        Dim rx = 0, ry = 0, fw = W, fh = H
                        Dim pre As New List(Of String)
                        Select Case c.Effect
                            Case "freeze"
                                pre.Add("trim=start=" & F(s0) & ":end=" & F(s0 + 1.5 / fps))
                                pre.Add("tpad=stop_mode=clone:stop_duration=" & F(e0 - s0))
                                pre.Add("trim=end=" & F(e0))
                            Case "reverse"
                                pre.Add("trim=start=" & F(s0) & ":end=" & F(e0))
                                pre.Add("setpts=PTS-STARTPTS")
                                pre.Add("reverse")
                                pre.Add("setpts=PTS+" & F(s0) & "/TB")
                            Case Else
                                pre.Add("trim=start=" & F(s0) & ":end=" & F(e0))
                        End Select
                        If def.HasRegion Then
                            Dim rg = Effects.RegionPixels(c, W, H)
                            rx = rg.X : ry = rg.Y : fw = rg.Width : fh = rg.Height
                            pre.Add(String.Format(CultureInfo.InvariantCulture, "crop={0}:{1}:{2}:{3}", fw, fh, rx, ry))
                        End If
                        ' Τα φίλτρα χρώματος δουλεύουν χωρίς κανάλι διαφάνειας.
                        pre.Add(If(hdrOut, "format=yuv420p10le", "format=yuv420p"))
                        fc.Add("[fx" & u & "]" & String.Join(",", pre) & "[fp" & u & "]")
                        fc.AddRange(Effects.Build(c, "[fp" & u & "]", "[fe" & u & "]", u, fw, fh, fps, s0, e0 - s0, H / 1080.0, c.LutPath))
                        Dim post As New List(Of String) From {"format=" & alphaFmt}
                        If def.AmountIsOpacity AndAlso c.Amount < 0.999 Then post.Add("lutyuv=a='val*" & F(Math.Max(0, c.Amount)) & "'")
                        Dim fiSt = c.Start - rs, foSt = c.End - c.FadeOut - rs
                        Dim needIn = c.FadeIn > 0.001, needOut = c.FadeOut > 0.001
                        If (Not needIn OrElse fiSt >= 0) AndAlso (Not needOut OrElse foSt >= 0) Then
                            If needIn Then post.Add("fade=t=in:st=" & F(fiSt) & ":d=" & F(c.FadeIn) & ":alpha=1")
                            If needOut Then post.Add("fade=t=out:st=" & F(foSt) & ":d=" & F(c.FadeOut) & ":alpha=1")
                        Else
                            ' Η απόδοση αρχίζει μέσα σε fade: διαφάνεια με έκφραση χρόνου.
                            Dim ramp = "clip(min((T-(" & F(fiSt) & "))/" & F(Math.Max(0.001, c.FadeIn)) & ",(" & F(c.End - rs) & "-T)/" & F(Math.Max(0.001, c.FadeOut)) & "),0,1)"
                            post.Add("geq=lum='lum(X,Y)':cb='cb(X,Y)':cr='cr(X,Y)':a='alpha(X,Y)*" & ramp & "'")
                        End If
                        fc.Add("[fe" & u & "]" & String.Join(",", post) & "[fa" & u & "]")
                        Dim nextLbl = "[b" & nextUid() & "]"
                        fc.Add(String.Format(CultureInfo.InvariantCulture, "[fm{0}][fa{0}]overlay=x={1}:y={2}:eof_action=pass:format=auto{3}", u, rx, ry, nextLbl))
                        cur = nextLbl
                    Next
                Next

                ' ---------------- Κείμενα ----------------
                Dim textTrack = p.TracksOf(TrackKind.Text).FirstOrDefault()
                If textTrack IsNot Nothing AndAlso Not textTrack.Hidden Then
                    Dim font = If(opt.FontFile <> "", opt.FontFile, DefaultFont())
                    Dim dir = If(opt.TempDir <> "", opt.TempDir, Path.GetTempPath())
                    For Each c In textTrack.Clips.Where(inRange).Where(Function(x) Not excluded(x) AndAlso Not String.IsNullOrWhiteSpace(x.Text)).OrderBy(Function(x) x.Start)
                        Directory.CreateDirectory(dir)
                        Dim pieces = TextPieces(c, dir)
                        Dim rotated = Math.Abs(c.Angle) > 0.01
                        Dim draws = pieces.Select(Function(pc) DrawText(c, font, pc.File, scaleText, rs, pc.From, pc.Until, rotated)).ToList()
                        Dim nextLbl = "[b" & nextUid() & "]"
                        If Not rotated Then
                            fc.Add(cur & String.Join(",", draws) & nextLbl)
                        Else
                            ' Περιστροφή: το κείμενο σε διάφανο καμβά, περιστροφή και τοποθέτηση.
                            Dim u = nextUid()
                            fc.Add(String.Format(CultureInfo.InvariantCulture, "color=c=black@0:s={0}x{1}:r={2}:d={3},format=yuva420p,", W, H, F(fps), F(re - rs + 0.1)) &
                                   String.Join(",", draws) & ",rotate=" & F(c.Angle * Math.PI / 180) & ":c=none[tl" & u & "]")
                            Dim ox = CInt(Math.Round(c.PosX * W - W / 2.0)), oy = CInt(Math.Round(c.PosY * H - H / 2.0))
                            fc.Add(String.Format(CultureInfo.InvariantCulture, "{0}[tl{1}]overlay=x={2}:y={3}:eof_action=pass:format=auto{4}", cur, u, ox, oy, nextLbl))
                        End If
                        cur = nextLbl
                    Next
                End If

                If hdrOut Then
                    ' Τα HDR10 μεταδεδομένα (mastering display, MaxCLL) ζουν πάνω στα καρέ και το overlay κρατά μόνο του
                    ' κύριου (εδώ ο μαύρος καμβάς που δεν έχει). Χωρίς αυτά οι player δείχνουν το HDR ξεθωριασμένο.
                    ' Ένα καρέ της HDR πηγής επαναλαμβάνεται ως κύριο και η εικόνα της γραμμής το καλύπτει πλήρως.
                    a.AddRange({"-ss", F(hdrClip.SourceIn), "-t", "0.5", "-i", hdrClip.SourcePath})
                    Dim mk = inputIndex : inputIndex += 1
                    Dim msrc = "[" & mk.ToString(CultureInfo.InvariantCulture) & ":" & If(hdrClip.StreamIndex >= 0, hdrClip.StreamIndex.ToString(CultureInfo.InvariantCulture), "v:0") & "]"
                    fc.Add(String.Format(CultureInfo.InvariantCulture,
                        "{0}trim=end_frame=1,scale={1}:{2},setsar=1,format=yuv420p10le,loop=loop=-1:size=1,setpts=N/({3}*TB)[hm]", msrc, W, H, F(fps)))
                    Dim nextLbl = "[b" & nextUid() & "]"
                    fc.Add("[hm]" & cur & "overlay=shortest=1:format=auto" & nextLbl)
                    cur = nextLbl
                End If

                Dim post2 As New List(Of String)
                ' Στην προεπισκόπηση φαίνονται πάντα (και όταν θα μπουν ως ξεχωριστό track), για να τους βλέπει ο χρήστης.
                If p.SubtitlePath <> "" AndAlso (p.BurnSubtitles OrElse opt.Preview OrElse frameMode) AndAlso IO.File.Exists(p.SubtitlePath) Then
                    ' Οι υπότιτλοι έχουν τους χρόνους της γραμμής: προσωρινή μετατόπιση κατά rs.
                    If rs > 0 Then post2.Add("setpts=PTS+" & F(rs) & "/TB")
                    post2.Add("subtitles=filename=" & FilterPath(p.SubtitlePath))
                    If rs > 0 Then post2.Add("setpts=PTS-" & F(rs) & "/TB")
                End If
                post2.Add(If(hdrOut, "format=yuv420p10le", "format=yuv420p"))
                If Not opt.Preview AndAlso Not frameMode Then
                    Dim q = preset.Clone()
                    q.Deinterlace = DeinterlaceMode.Off
                    q.Fps = 0
                    post2.AddRange(ConvertArgs.VideoFilters(New MediaInfo With {.Width = W, .Height = H}, q, ""))
                End If
                post2.Add("trim=start=" & F(lead) & ":end=" & F(outEnd - rs))
                post2.Add("setpts=PTS-STARTPTS")
                fc.Add(cur & String.Join(",", post2) & "[vout]")
                vOut = "[vout]"
            End If

            ' ---------------- Ήχος ----------------
            Dim aOut = ""
            If wantAudio Then
                Dim tracks = p.TracksOf(TrackKind.Audio).Where(Function(x) Not x.Muted).ToList()
                Dim clips = tracks.SelectMany(Function(t) t.Clips.Where(inRange)).OrderBy(Function(x) x.Start).ToList()
                fc.Add("anullsrc=r=48000:cl=stereo,atrim=0:" & F(re - rs + 0.1) & "[s0]")
                Dim mixIn As New StringBuilder("[s0]")
                Dim n = 0
                For Each c In clips
                    Dim skip = skipFor(c)
                    Dim k = addInput(c, skip)
                    Dim chain As New List(Of String) From {"asetpts=PTS-STARTPTS"}
                    chain.AddRange(EditPlan.AtempoChain(c.Speed))
                    If Math.Abs(c.Volume - 1) > 0.001 Then chain.Add("volume=" & F(c.Volume))
                    chain.Add("aformat=sample_fmts=fltp:sample_rates=48000:channel_layouts=stereo")
                    If c.FadeIn > 0.001 AndAlso skip <= 0 Then chain.Add("afade=t=in:st=0:d=" & F(c.FadeIn))
                    If c.FadeOut > 0.001 Then chain.Add("afade=t=out:st=" & F(Math.Max(0, c.Duration - c.FadeOut - skip)) & ":d=" & F(c.FadeOut))
                    chain.AddRange(place(c.Start + skip, True))
                    Dim src = "[" & k.ToString(CultureInfo.InvariantCulture) & ":" & If(c.StreamIndex >= 0, c.StreamIndex.ToString(CultureInfo.InvariantCulture), "a:0") & "]"
                    Dim lbl = "[a" & n.ToString(CultureInfo.InvariantCulture) & "]"
                    fc.Add(src & String.Join(",", chain) & lbl)
                    mixIn.Append(lbl)
                    n += 1
                Next
                fc.Add(mixIn.ToString() & "amix=inputs=" & (n + 1).ToString(CultureInfo.InvariantCulture) & ":duration=first:dropout_transition=0:normalize=0," &
                       "atrim=start=" & F(lead) & ":end=" & F(outEnd - rs) & ",asetpts=PTS-STARTPTS[aout]")
                aOut = "[aout]"
            End If

            ' Υπότιτλοι ως ξεχωριστό track
            Dim subInput = -1
            If wantVideo AndAlso Not frameMode AndAlso Not opt.Preview AndAlso p.SubtitlePath <> "" AndAlso Not p.BurnSubtitles Then
                If outStart > 0 Then a.AddRange({"-itsoffset", "-" & F(outStart)})
                a.AddRange({"-i", p.SubtitlePath})
                subInput = inputIndex : inputIndex += 1
            End If

            a.AddRange({"-filter_complex", String.Join(";", fc)})
            If vOut <> "" Then a.AddRange({"-map", vOut}) Else a.Add("-vn")
            If aOut <> "" Then a.AddRange({"-map", aOut})
            If subInput >= 0 Then a.AddRange({"-map", subInput.ToString(CultureInfo.InvariantCulture) & ":s:0"})

            If frameMode Then
                If opt.FrameToStdout Then
                    ' BMP: γρήγορο, χωρίς τους περιορισμούς του mjpeg (εύρος χρωμάτων) στις νέες εκδόσεις του ffmpeg.
                    a.AddRange({"-frames:v", "1", "-c:v", "bmp", "-pix_fmt", "bgr24", "-f", "image2pipe", "-"})
                Else
                    a.AddRange({"-frames:v", "1", "-update", "1", outputPath})
                End If
                Return r
            End If
            If opt.LiveStream Then
                a.AddRange({"-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-crf", "26", "-pix_fmt", "yuv420p",
                            "-g", F(Math.Round(fps)), "-c:a", "aac", "-b:a", "128k", "-f", "mpegts", "-"})
                r.Encoder = "libx264" : r.UsedHardware = HardwareKind.Cpu
                Return r
            End If

            Dim container = If(opt.Preview, "mp4", preset.Container.ToLowerInvariant())
            If opt.Preview Then
                a.AddRange({"-c:v", "libx264", "-preset", "ultrafast", "-crf", "28", "-pix_fmt", "yuv420p", "-g", F(Math.Round(fps)), "-c:a", "aac", "-b:a", "128k"})
                r.Encoder = "libx264" : r.UsedHardware = HardwareKind.Cpu
            Else
                If wantVideo Then
                    Dim fellBack As Boolean
                    Dim hw = Encoders.ResolveHardware(preset.VideoCodec, preset.Hardware, avail, fellBack)
                    If preset.VideoCodec = VideoCodecKind.Copy Then errorKey = "err.copy.timeline" : Return Nothing
                    If fellBack Then r.Notes.Add("note.fallback")
                    r.UsedHardware = hw
                    r.Encoder = Encoders.EncoderName(preset.VideoCodec, hw)
                    Dim target = 0
                    If preset.TargetSizeMB > 0 Then
                        target = ConvertArgs.TargetVideoKbps(preset.TargetSizeMB, outEnd - outStart, If(wantAudio, preset.AudioBitrateKbps, 0))
                        If target <= ConvertArgs.MinTargetKbps Then r.Notes.Add("note.target.toolong")
                    End If
                    If hdrOut Then
                        Dim hp = preset.Clone()
                        hp.TenBit = True
                        a.AddRange(Encoders.VideoArgs(hp, hw, target))
                        a.AddRange(ConvertArgs.ColorArgs(hdrClip.Info))
                        If hdrClip.Info.DolbyVisionProfile > 0 Then r.Notes.Add("note.dv.timeline")
                    Else
                        a.AddRange(Encoders.VideoArgs(preset, hw, target))
                        If hdrClip IsNot Nothing AndAlso Not preset.KeepHdr Then r.Notes.Add("note.hdr.tosdr")
                    End If
                    If preset.VideoCodec = VideoCodecKind.H265 AndAlso (container = "mp4" OrElse container = "mov") Then a.AddRange({"-tag:v", "hvc1"})
                End If
                If wantAudio Then
                    Dim q = preset.Clone()
                    q.AudioCopyIfSame = False
                    If q.AudioCodec = AudioCodecKind.Copy Then q.AudioCodec = If(container = "webm", AudioCodecKind.Opus, AudioCodecKind.AAC)
                    If q.AudioChannels > 2 Then q.AudioChannels = 2
                    a.AddRange(ConvertArgs.AudioArgs(q, New MediaInfo))
                End If
                If subInput >= 0 Then
                    Select Case container
                        Case "mp4", "mov" : a.AddRange({"-c:s", "mov_text"})
                        Case "webm" : a.AddRange({"-c:s", "webvtt"})
                        Case Else : a.AddRange({"-c:s", "srt"})
                    End Select
                End If
            End If
            If Not wantAudio Then a.Add("-an")
            a.AddRange({"-t", F(outEnd - outStart), "-map_chapters", "-1", "-map_metadata", "-1"})
            If (container = "mp4" OrElse container = "mov" OrElse container = "m4a") AndAlso (opt.Preview OrElse preset.WebOptimized) Then a.AddRange({"-movflags", "+faststart"})
            a.AddRange({"-max_muxing_queue_size", "4096", outputPath})
            Return r
        End Function

        ''' <summary>
        ''' Τι θα βγει στην εξαγωγή, με πραγματικές τιμές: ανάλυση, fps, κωδικοποιητής, HDR/SDR, ήχος.
        ''' </summary>
        Public Function ExportSummary(p As Project, preset As Preset, avail As ICollection(Of String)) As String
            If p Is Nothing OrElse preset Is Nothing Then Return ""
            Dim parts As New List(Of String)
            Dim hdrClip = p.TracksOf(TrackKind.Video).Where(Function(t) Not t.Hidden).SelectMany(Function(t) t.Clips).
                          FirstOrDefault(Function(c) c.Info IsNot Nothing AndAlso c.Info.IsHdr)
            If preset.IsAudioOnly Then
                parts.Add(Loc.L("sum.audioonly"))
            Else
                Dim sz = ConvertArgs.OutputSize(p.Width, p.Height, preset.MaxWidth, preset.MaxHeight, preset.AllowUpscale)
                parts.Add(sz.W.ToString(CultureInfo.InvariantCulture) & "×" & sz.H.ToString(CultureInfo.InvariantCulture))
                Dim fps = If(preset.Fps > 0, preset.Fps, p.Fps)
                parts.Add(fps.ToString("0.##", CultureInfo.InvariantCulture) & " fps")
                Dim codec = preset.VideoCodec
                Dim keepHdr = hdrClip IsNot Nothing AndAlso preset.KeepHdr
                If keepHdr AndAlso codec = VideoCodecKind.H264 Then codec = VideoCodecKind.H265
                Dim fb As Boolean
                Dim hw = Encoders.ResolveHardware(codec, preset.Hardware, avail, fb)
                Dim tenBit = keepHdr OrElse (preset.TenBit AndAlso (codec <> VideoCodecKind.H264 OrElse hw = HardwareKind.Cpu))
                parts.Add(codec.ToString().Replace("H264", "H.264").Replace("H265", "H.265") & If(tenBit, " 10-bit", "") & " (" & Encoders.EncoderName(codec, hw) & ")")
                If hdrClip IsNot Nothing Then parts.Add(If(keepHdr, If(hdrClip.Info.ColorTransfer = "arib-std-b67", "HDR (HLG)", "HDR10"), "SDR"))
            End If
            Select Case preset.AudioCodec
                Case AudioCodecKind.None
                Case AudioCodecKind.Copy, AudioCodecKind.FLAC : parts.Add(preset.AudioCodec.ToString().ToUpperInvariant())
                Case Else : parts.Add(preset.AudioCodec.ToString().ToUpperInvariant().Replace("OPUS", "Opus") & " " & preset.AudioBitrateKbps.ToString(CultureInfo.InvariantCulture) & "k")
            End Select
            Return String.Join(" · ", parts)
        End Function

        Private Function IsImage(c As TimelineClip) As Boolean
            Return c.Info IsNot Nothing AndAlso c.Info.IsImage
        End Function

        Private Function Even(v As Double) As Integer
            Return CInt(Math.Round(v / 2)) * 2
        End Function

        ''' <summary>Μέγεθος, περιστροφή και θέση ενός κλιπ με αλλαγμένη θέση/μέγεθος, ως εικόνα όλου του καμβά.</summary>
        Private Function TransformChain(c As TimelineClip, w As Integer, h As Integer) As (Scale As String, Others As List(Of String))
            Dim box = TimelineOps.VideoBox(c, w, h)
            Dim scale = String.Format(CultureInfo.InvariantCulture, "scale={0}:{1}", box.W, box.H)
            Dim rest As New List(Of String)
            Dim bw = box.W, bh = box.H
            If Math.Abs(box.Angle) > 0.01 Then
                Dim rad = box.Angle * Math.PI / 180
                bw = Math.Max(2, Even(Math.Abs(box.W * Math.Cos(rad)) + Math.Abs(box.H * Math.Sin(rad)) + 1))
                bh = Math.Max(2, Even(Math.Abs(box.W * Math.Sin(rad)) + Math.Abs(box.H * Math.Cos(rad)) + 1))
                rest.Add(String.Format(CultureInfo.InvariantCulture, "rotate={0}:ow={1}:oh={2}:c=none", F(rad), bw, bh))
            End If
            Dim left = Even(box.CX - bw / 2.0), top = Even(box.CY - bh / 2.0)
            Dim cl = Math.Max(0, -left), ct = Math.Max(0, -top)
            Dim cr = Math.Max(0, left + bw - w), cb = Math.Max(0, top + bh - h)
            Dim vw = bw - cl - cr, vh = bh - ct - cb
            vw -= vw Mod 2 : vh -= vh Mod 2
            If vw < 2 OrElse vh < 2 Then
                ' Εντελώς έξω από τον καμβά: διάφανο.
                rest.Add("crop=2:2:0:0")
                rest.Add("lutyuv=a=0")
                rest.Add(String.Format(CultureInfo.InvariantCulture, "pad={0}:{1}:0:0:color=black@0", w, h))
                Return (scale, rest)
            End If
            If cl > 0 OrElse ct > 0 OrElse vw < bw OrElse vh < bh Then rest.Add(String.Format(CultureInfo.InvariantCulture, "crop={0}:{1}:{2}:{3}", vw, vh, cl, ct))
            rest.Add(String.Format(CultureInfo.InvariantCulture, "pad={0}:{1}:{2}:{3}:color=black@0", w, h, Math.Max(0, left), Math.Max(0, top)))
            Return (scale, rest)
        End Function

        ''' <summary>Τα αρχεία κειμένου ενός τίτλου. Για τη γραφομηχανή: ένα ανά βήμα, με το διάστημα που φαίνεται.</summary>
        Private Function TextPieces(c As TimelineClip, dir As String) As List(Of (File As String, From As Double, Until As Double))
            Dim full = c.Text.Replace(vbCrLf, vbLf)
            Dim list As New List(Of (File As String, From As Double, Until As Double))
            If c.Animation <> TextAnimation.Typewriter OrElse full.Length < 2 Then
                Dim tf = Path.Combine(dir, "text_" & c.Id & ".txt")
                File.WriteAllText(tf, full, New UTF8Encoding(False))
                list.Add((tf, -1, -1))
                Return list
            End If
            Dim chars = full.Length
            Dim reveal = Math.Min(c.Duration * 0.6, Math.Max(0.3, chars * 0.06))
            Dim steps = Math.Min(chars, 40)
            For i = 1 To steps
                Dim n = CInt(Math.Ceiling(chars * i / CDbl(steps)))
                If n < chars AndAlso Char.IsHighSurrogate(full(n - 1)) Then n += 1
                Dim part = full.Substring(0, n)
                Dim tf = Path.Combine(dir, "text_" & c.Id & "_" & i.ToString(CultureInfo.InvariantCulture) & ".txt")
                File.WriteAllText(tf, part, New UTF8Encoding(False))
                list.Add((tf, c.Start + reveal * (i - 1) / steps, If(i = steps, c.End, c.Start + reveal * i / steps)))
            Next
            Return list
        End Function

        Private Function DrawText(c As TimelineClip, font As String, textFile As String, scale As Double, origin As Double,
                                  fromT As Double, untilT As Double, layer As Boolean) As String
            Dim size = Math.Max(8, CInt(Math.Round(c.FontSize * scale)))
            Dim x = "(w-text_w)/2"
            Dim y As String
            If layer Then
                y = "(h-text_h)/2"
            Else
                Select Case c.Position
                    Case TextPosition.Top : y = "h*0.07"
                    Case TextPosition.Center : y = "(h-text_h)/2"
                    Case TextPosition.Custom
                        x = "w*" & F(c.PosX) & "-text_w/2"
                        y = "h*" & F(c.PosY) & "-text_h/2"
                    Case Else : y = "h-text_h-h*0.08"
                End Select
            End If
            Dim s = F(c.Start - origin), e = F(c.End - origin)
            Dim ps = If(fromT >= 0, F(fromT - origin), s), pe = If(untilT >= 0, F(untilT - origin), e)
            ' Διαφάνεια για fade-in/out: min(1, (t-αρχή)/fadeIn, (τέλος-t)/fadeOut)
            Dim fi = F(Math.Max(0.001, c.FadeIn)), fo = F(Math.Max(0.001, c.FadeOut))
            Dim alpha = "min((t-" & s & ")/" & fi & ",(" & e & "-t)/" & fo & ")"
            Select Case c.Animation
                Case TextAnimation.SlideIn
                    x = "(" & x & ")-w*0.35*pow(1-min(1,(t-" & s & ")/0.6),3)"
                    alpha = "min(" & alpha & ",(t-" & s & ")/0.35)"
                Case TextAnimation.Pop
                    y = "(" & y & ")-h*0.05*exp(-6*(t-" & s & "))*cos(15*(t-" & s & "))"
                    alpha = "min(" & alpha & ",(t-" & s & ")/0.12)"
            End Select
            alpha = "max(0,min(1," & alpha & "))"
            Dim color = If(String.IsNullOrWhiteSpace(c.Color), "white", c.Color.Replace("#", "0x"))
            Dim parts As New List(Of String)
            If font <> "" Then parts.Add("fontfile=" & FilterPath(font))
            parts.Add("textfile=" & FilterPath(textFile))
            parts.Add("fontsize=" & size.ToString(CultureInfo.InvariantCulture))
            parts.Add("fontcolor=" & color)
            parts.Add("line_spacing=" & CInt(size * 0.2).ToString(CultureInfo.InvariantCulture))
            parts.Add("x='" & x & "'")
            parts.Add("y='" & y & "'")
            If c.Box Then
                parts.Add("box=1")
                parts.Add("boxcolor=black@0.55")
                parts.Add("boxborderw=" & CInt(size * 0.35).ToString(CultureInfo.InvariantCulture))
            End If
            parts.Add("shadowcolor=black@0.6")
            parts.Add("shadowx=2")
            parts.Add("shadowy=2")
            parts.Add("enable='between(t," & ps & "," & pe & ")'")
            parts.Add("alpha='" & alpha & "'")
            Return "drawtext=" & String.Join(":", parts)
        End Function

    End Module

End Namespace
