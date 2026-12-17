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
            If v.Count <> 1 OrElse a.Count > 1 OrElse clips.Any(Function(c) c.Kind = TrackKind.Text) Then Return False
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
            If opt.FrameAt >= 0 Then
                rs = Math.Min(opt.FrameAt, Math.Max(0, total - 0.01))
                re = Math.Min(total, rs + 2 / Math.Max(1, p.Fps))
            ElseIf opt.LiveStream Then
                rs = Math.Max(0, Math.Min(opt.LiveFrom, total - 0.05))
            ElseIf opt.UseRange AndAlso p.HasRange Then
                rs = Math.Max(0, p.RangeIn) : re = Math.Min(total, p.RangeOut)
            End If
            If re - rs < 0.01 Then errorKey = "err.emptyrange" : Return Nothing

            Dim W = Math.Max(16, p.Width - (p.Width Mod 2)), H = Math.Max(16, p.Height - (p.Height Mod 2))
            Dim fps = If(p.Fps > 0, p.Fps, 30)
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
            Dim hdrOut = hdrClip IsNot Nothing AndAlso Not opt.Preview AndAlso Not frameMode AndAlso Not preset.IsAudioOnly AndAlso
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
            ' Τοποθέτηση ενός κλιπ στη γραμμή (σχετικά με το rs): κόβει ό,τι πέφτει πριν από το rs.
            Dim place = Function(c As TimelineClip, skip As Double, audio As Boolean) As List(Of String)
                            Dim res As New List(Of String)
                            Dim startAt = c.Start + skip - rs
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
            If wantVideo Then
                fc.Add(String.Format(CultureInfo.InvariantCulture, "color=c=black:s={0}x{1}:r={2}:d={3},format={4}[b0]", W, H, F(fps), F(re - rs + 0.1), alphaFmt))
                Dim cur = "[b0]"
                Dim n = 0
                For Each t In p.TracksOf(TrackKind.Video).Where(Function(x) Not x.Hidden)
                    For Each c In t.Clips.Where(inRange).OrderBy(Function(x) x.Start)
                        Dim skip = skipFor(c)
                        Dim k = addInput(c, skip)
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
                        If Math.Abs(c.Speed - 1) > 0.001 Then chain.Add("setpts=PTS/" & F(c.Speed))
                        chain.Add("fps=" & F(fps))
                        chain.Add(String.Format(CultureInfo.InvariantCulture, "scale={0}:{1}:force_original_aspect_ratio=decrease", W, H))
                        chain.Add("setsar=1")
                        ' Κλιπ HDR σε έξοδο SDR (προεπισκόπηση, H.264, εικόνα): tone mapping για σωστά χρώματα.
                        If c.Info IsNot Nothing AndAlso c.Info.IsHdr AndAlso Not hdrOut Then chain.Add(ConvertArgs.ToneMapFilter(c.Info))
                        chain.Add("format=" & alphaFmt)
                        chain.Add(String.Format(CultureInfo.InvariantCulture, "pad={0}:{1}:(ow-iw)/2:(oh-ih)/2:color=black@0", W, H))
                        If c.FadeIn > 0.001 AndAlso skip <= 0 Then chain.Add("fade=t=in:st=0:d=" & F(c.FadeIn) & ":alpha=1")
                        If c.FadeOut > 0.001 Then chain.Add("fade=t=out:st=" & F(Math.Max(0, c.Duration - c.FadeOut - skip)) & ":d=" & F(c.FadeOut) & ":alpha=1")
                        chain.AddRange(place(c, skip, False))
                        Dim src = "[" & k.ToString(CultureInfo.InvariantCulture) & ":" & If(c.StreamIndex >= 0, c.StreamIndex.ToString(CultureInfo.InvariantCulture), "v:0") & "]"
                        Dim lbl = "[c" & n.ToString(CultureInfo.InvariantCulture) & "]"
                        fc.Add(src & String.Join(",", chain) & lbl)
                        Dim nextLbl = "[b" & (n + 1).ToString(CultureInfo.InvariantCulture) & "]"
                        fc.Add(cur & lbl & "overlay=eof_action=pass:format=auto" & nextLbl)
                        cur = nextLbl
                        n += 1
                    Next
                Next

                Dim post As New List(Of String)
                ' Κείμενα
                Dim textTrack = p.TracksOf(TrackKind.Text).FirstOrDefault()
                If textTrack IsNot Nothing AndAlso Not textTrack.Hidden Then
                    Dim font = If(opt.FontFile <> "", opt.FontFile, DefaultFont())
                    For Each c In textTrack.Clips.Where(inRange).Where(Function(x) Not String.IsNullOrWhiteSpace(x.Text)).OrderBy(Function(x) x.Start)
                        Dim dir = If(opt.TempDir <> "", opt.TempDir, Path.GetTempPath())
                        Directory.CreateDirectory(dir)
                        Dim tf = Path.Combine(dir, "text_" & c.Id & ".txt")
                        File.WriteAllText(tf, c.Text.Replace(vbCrLf, vbLf), New UTF8Encoding(False))
                        post.Add(DrawText(c, font, tf, scaleText, rs))
                    Next
                End If
                If p.SubtitlePath <> "" AndAlso p.BurnSubtitles Then
                    ' Οι υπότιτλοι έχουν τους χρόνους της γραμμής: προσωρινή μετατόπιση κατά rs.
                    If rs > 0 Then post.Add("setpts=PTS+" & F(rs) & "/TB")
                    post.Add("subtitles=filename=" & FilterPath(p.SubtitlePath))
                    If rs > 0 Then post.Add("setpts=PTS-" & F(rs) & "/TB")
                End If
                post.Add(If(hdrOut, "format=yuv420p10le", "format=yuv420p"))
                If Not opt.Preview AndAlso Not frameMode Then
                    Dim q = preset.Clone()
                    q.Deinterlace = DeinterlaceMode.Off
                    q.Fps = 0
                    post.AddRange(ConvertArgs.VideoFilters(New MediaInfo With {.Width = W, .Height = H}, q, ""))
                End If
                post.Add("trim=start=0:end=" & F(re - rs))
                post.Add("setpts=PTS-STARTPTS")
                fc.Add(cur & String.Join(",", post) & "[vout]")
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
                    chain.AddRange(place(c, skip, True))
                    Dim src = "[" & k.ToString(CultureInfo.InvariantCulture) & ":" & If(c.StreamIndex >= 0, c.StreamIndex.ToString(CultureInfo.InvariantCulture), "a:0") & "]"
                    Dim lbl = "[a" & n.ToString(CultureInfo.InvariantCulture) & "]"
                    fc.Add(src & String.Join(",", chain) & lbl)
                    mixIn.Append(lbl)
                    n += 1
                Next
                fc.Add(mixIn.ToString() & "amix=inputs=" & (n + 1).ToString(CultureInfo.InvariantCulture) & ":duration=first:dropout_transition=0:normalize=0," &
                       "atrim=start=0:end=" & F(re - rs) & ",asetpts=PTS-STARTPTS[aout]")
                aOut = "[aout]"
            End If

            ' Υπότιτλοι ως ξεχωριστό track
            Dim subInput = -1
            If wantVideo AndAlso Not frameMode AndAlso Not opt.Preview AndAlso p.SubtitlePath <> "" AndAlso Not p.BurnSubtitles Then
                If rs > 0 Then a.AddRange({"-itsoffset", "-" & F(rs)})
                a.AddRange({"-i", p.SubtitlePath})
                subInput = inputIndex : inputIndex += 1
            End If

            a.AddRange({"-filter_complex", String.Join(";", fc)})
            If vOut <> "" Then a.AddRange({"-map", vOut}) Else a.Add("-vn")
            If aOut <> "" Then a.AddRange({"-map", aOut})
            If subInput >= 0 Then a.AddRange({"-map", subInput.ToString(CultureInfo.InvariantCulture) & ":s:0"})

            If frameMode Then
                If opt.FrameToStdout Then
                    a.AddRange({"-frames:v", "1", "-c:v", "mjpeg", "-q:v", "3", "-f", "image2pipe", "-"})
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
                        target = ConvertArgs.TargetVideoKbps(preset.TargetSizeMB, re - rs, If(wantAudio, preset.AudioBitrateKbps, 0))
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
                        If hdrClip IsNot Nothing AndAlso preset.VideoCodec = VideoCodecKind.H264 Then r.Notes.Add("note.hdr.sdr")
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
            a.AddRange({"-t", F(re - rs), "-map_chapters", "-1", "-map_metadata", "-1"})
            If (container = "mp4" OrElse container = "mov" OrElse container = "m4a") AndAlso (opt.Preview OrElse preset.WebOptimized) Then a.AddRange({"-movflags", "+faststart"})
            a.AddRange({"-max_muxing_queue_size", "4096", outputPath})
            Return r
        End Function

        Private Function DrawText(c As TimelineClip, font As String, textFile As String, scale As Double, origin As Double) As String
            Dim size = Math.Max(8, CInt(Math.Round(c.FontSize * scale)))
            Dim y As String
            Select Case c.Position
                Case TextPosition.Top : y = "h*0.07"
                Case TextPosition.Center : y = "(h-text_h)/2"
                Case Else : y = "h-text_h-h*0.08"
            End Select
            Dim s = F(c.Start - origin), e = F(c.End - origin)
            ' Διαφάνεια για fade-in/out: min(1, (t-αρχή)/fadeIn, (τέλος-t)/fadeOut)
            Dim fi = F(Math.Max(0.001, c.FadeIn)), fo = F(Math.Max(0.001, c.FadeOut))
            Dim alpha = "max(0,min(1,min((t-" & s & ")/" & fi & ",(" & e & "-t)/" & fo & ")))"
            Dim color = If(String.IsNullOrWhiteSpace(c.Color), "white", c.Color.Replace("#", "0x"))
            Dim parts As New List(Of String)
            If font <> "" Then parts.Add("fontfile=" & FilterPath(font))
            parts.Add("textfile=" & FilterPath(textFile))
            parts.Add("fontsize=" & size.ToString(CultureInfo.InvariantCulture))
            parts.Add("fontcolor=" & color)
            parts.Add("line_spacing=" & CInt(size * 0.2).ToString(CultureInfo.InvariantCulture))
            parts.Add("x=(w-text_w)/2")
            parts.Add("y=" & y)
            If c.Box Then
                parts.Add("box=1")
                parts.Add("boxcolor=black@0.55")
                parts.Add("boxborderw=" & CInt(size * 0.35).ToString(CultureInfo.InvariantCulture))
            End If
            parts.Add("shadowcolor=black@0.6")
            parts.Add("shadowx=2")
            parts.Add("shadowy=2")
            parts.Add("enable='between(t," & s & "," & e & ")'")
            parts.Add("alpha='" & alpha & "'")
            Return "drawtext=" & String.Join(":", parts)
        End Function

    End Module

End Namespace
