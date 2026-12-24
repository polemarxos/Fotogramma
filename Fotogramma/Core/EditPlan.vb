Option Strict On
Imports System.Globalization

Namespace Core

    Public Class EditClip
        Public Property Info As MediaInfo
        Public Property InPoint As Double
        ''' <summary>0 = μέχρι το τέλος.</summary>
        Public Property OutPoint As Double

        Public ReadOnly Property EffectiveOut As Double
            Get
                If OutPoint > 0 AndAlso (Info Is Nothing OrElse Info.Duration <= 0 OrElse OutPoint <= Info.Duration) Then Return OutPoint
                Return If(Info Is Nothing, 0, Info.Duration)
            End Get
        End Property

        Public ReadOnly Property Length As Double
            Get
                Return Math.Max(0, EffectiveOut - InPoint)
            End Get
        End Property

        Public ReadOnly Property IsTrimmed As Boolean
            Get
                Return InPoint > 0.001 OrElse (OutPoint > 0 AndAlso Info IsNot Nothing AndAlso OutPoint < Info.Duration - 0.001)
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return IO.Path.GetFileName(If(Info?.Path, "")) & "  [" & TimeUtil.ToDisplay(InPoint) & " – " & TimeUtil.ToDisplay(EffectiveOut) & "]"
        End Function
    End Class

    Public Class CropRect
        Public Property X As Integer
        Public Property Y As Integer
        Public Property Width As Integer
        Public Property Height As Integer

        Public ReadOnly Property IsSet As Boolean
            Get
                Return Width > 0 AndAlso Height > 0
            End Get
        End Property

        Public Function ToFilter() As String
            ' Ζυγές διαστάσεις για yuv420p
            Dim w = Width - (Width Mod 2), h = Height - (Height Mod 2)
            Return String.Format(CultureInfo.InvariantCulture, "crop={0}:{1}:{2}:{3}", w, h, X, Y)
        End Function
    End Class

    ''' <summary>Όλες οι επεξεργασίες του Editor για μία εξαγωγή.</summary>
    Public Class EditPlan
        Public Property Clips As New List(Of EditClip)
        ''' <summary>0, 90, 180, 270 (δεξιόστροφα).</summary>
        Public Property Rotate As Integer
        Public Property FlipH As Boolean
        Public Property FlipV As Boolean
        Public Property Crop As New CropRect
        Public Property Mute As Boolean
        ''' <summary>1.0 = ίδια ένταση.</summary>
        Public Property Volume As Double = 1.0
        Public Property ReplaceAudioPath As String = ""
        ''' <summary>Διαδρομή υποτίτλων έτοιμη για ffmpeg (από SubtitleUtil.PrepareForFfmpeg).</summary>
        Public Property SubtitlePath As String = ""
        Public Property BurnSubtitles As Boolean
        ''' <summary>0.25 έως 4.</summary>
        Public Property Speed As Double = 1.0

        Public ReadOnly Property HasVideoEdits As Boolean
            Get
                Return Rotate <> 0 OrElse FlipH OrElse FlipV OrElse Crop.IsSet OrElse Math.Abs(Speed - 1) > 0.001 OrElse
                       (BurnSubtitles AndAlso SubtitlePath <> "")
            End Get
        End Property

        Public ReadOnly Property HasAudioEdits As Boolean
            Get
                Return Math.Abs(Volume - 1) > 0.001 OrElse Math.Abs(Speed - 1) > 0.001 OrElse ReplaceAudioPath <> ""
            End Get
        End Property

        ''' <summary>Μπορεί να γίνει χωρίς re-encode (μόνο κόψιμο/σίγαση/soft υπότιτλοι, ένα κλιπ).</summary>
        Public ReadOnly Property CanStreamCopy As Boolean
            Get
                Return Clips.Count = 1 AndAlso Not HasVideoEdits AndAlso Not HasAudioEdits
            End Get
        End Property

        ''' <summary>Συνολική διάρκεια εξόδου (μετά την ταχύτητα).</summary>
        Public ReadOnly Property OutputDuration As Double
            Get
                Dim total = Clips.Sum(Function(c) c.Length)
                Return total / If(Speed > 0, Speed, 1)
            End Get
        End Property

        ''' <summary>
        ''' Χτίζει την εντολή εξαγωγής. Με streamCopy=True γίνεται γρήγορο κόψιμο (στο κοντινότερο keyframe).
        ''' Επιστρέφει Nothing στο errorKey αν όλα είναι εντάξει.
        ''' </summary>
        Public Function Build(p As Preset, outputPath As String, avail As ICollection(Of String), streamCopy As Boolean, ByRef errorKey As String) As BuildResult
            errorKey = Nothing
            If Clips.Count = 0 Then errorKey = "err.noclips" : Return Nothing
            If Clips.Any(Function(c) c.Length <= 0.05) Then errorKey = "err.cliplength" : Return Nothing
            If streamCopy Then
                If Not CanStreamCopy Then errorKey = "err.copy.edits" : Return Nothing
                Return BuildCopy(p, outputPath)
            End If
            If p.VideoCodec = VideoCodecKind.Copy Then errorKey = "err.copy.edits" : Return Nothing
            If Speed < 0.25 OrElse Speed > 4 Then errorKey = "err.speed.range" : Return Nothing
            If Clips.Count = 1 Then Return BuildSingle(p, outputPath, avail)
            Return BuildConcat(p, outputPath, avail)
        End Function

        Private Function BuildCopy(p As Preset, outputPath As String) As BuildResult
            Dim r As New BuildResult With {.Encoder = "copy"}
            Dim c = Clips(0)
            Dim a = r.Args
            a.AddRange(ConvertArgs.CommonPrefix())
            If c.InPoint > 0 Then a.AddRange({"-ss", TimeUtil.ToFfmpeg(c.InPoint)})
            a.AddRange({"-i", c.Info.Path})
            Dim subIdx = -1
            If SubtitlePath <> "" Then
                If c.InPoint > 0 Then a.AddRange({"-itsoffset", "-" & TimeUtil.ToFfmpeg(c.InPoint)})
                a.AddRange({"-i", SubtitlePath})
                subIdx = 1
            End If
            If c.IsTrimmed Then a.AddRange({"-t", TimeUtil.ToFfmpeg(c.Length)})
            a.AddRange({"-map", "0:v?"})
            If Not Mute Then a.AddRange({"-map", "0:a?"})
            If subIdx > 0 Then a.AddRange({"-map", "1:s:0"}) Else a.AddRange({"-map", "0:s?"})
            a.AddRange({"-c", "copy"})
            If subIdx > 0 OrElse c.Info.SubtitleCodecs.Any() Then
                Dim container = IO.Path.GetExtension(outputPath).TrimStart("."c).ToLowerInvariant()
                If container = "mp4" OrElse container = "mov" Then
                    If subIdx > 0 Then
                        a.AddRange({"-c:s", "mov_text"})
                    ElseIf c.Info.SubtitleCodecs.All(Function(s) s = "mov_text") Then
                        a.AddRange({"-c:s", "copy"})
                    Else
                        a.Add("-sn")
                        r.Notes.Add("note.subs.skipped")
                    End If
                ElseIf container <> "mkv" Then
                    ' Μόνο το MKV κρατά κάθε είδος υποτίτλων χωρίς μετατροπή.
                    a.Add("-sn")
                    If subIdx > 0 OrElse c.Info.SubtitleCodecs.Any() Then r.Notes.Add("note.subs.skipped")
                End If
            End If
            If Mute Then a.Add("-an")
            a.AddRange({"-avoid_negative_ts", "make_zero", "-map_chapters", "-1"})
            If p IsNot Nothing AndAlso p.KeepMetadata Then a.AddRange({"-map_metadata", "0"})
            r.Notes.Add("note.copy.keyframe")
            a.Add(outputPath)
            Return r
        End Function

        Private Function FirstVideoIndex(info As MediaInfo) As String
            Dim v = info.Streams.FirstOrDefault(Function(s) s.Kind = "video" AndAlso Not s.IsAttachedPicture)
            Return If(v IsNot Nothing, v.Index.ToString(CultureInfo.InvariantCulture), "v:0")
        End Function

        ''' <summary>Φίλτρα εικόνας του Editor (crop → περιστροφή/καθρέφτης), χωρίς υπότιτλους/ταχύτητα.</summary>
        Public Function GeometryFilters() As List(Of String)
            Dim f As New List(Of String)
            If Crop.IsSet Then f.Add(Crop.ToFilter())
            Select Case ((Rotate Mod 360) + 360) Mod 360
                Case 90 : f.Add("transpose=clock")
                Case 180 : f.Add("hflip") : f.Add("vflip")
                Case 270 : f.Add("transpose=cclock")
            End Select
            If FlipH Then f.Add("hflip")
            If FlipV Then f.Add("vflip")
            Return f
        End Function

        ''' <summary>Διαστάσεις μετά το crop/περιστροφή.</summary>
        Public Sub OutputSize(srcW As Integer, srcH As Integer, ByRef w As Integer, ByRef h As Integer)
            w = srcW : h = srcH
            If Crop.IsSet Then w = Crop.Width - (Crop.Width Mod 2) : h = Crop.Height - (Crop.Height Mod 2)
            Dim rot = ((Rotate Mod 360) + 360) Mod 360
            If rot = 90 OrElse rot = 270 Then
                Dim t = w : w = h : h = t
            End If
        End Sub

        Public Function AudioFilters() As List(Of String)
            Dim f As New List(Of String)
            If Math.Abs(Volume - 1) > 0.001 Then f.Add("volume=" & Volume.ToString("0.###", CultureInfo.InvariantCulture))
            f.AddRange(AtempoChain(Speed))
            Return f
        End Function

        ''' <summary>Το atempo δέχεται 0.5–2, οπότε για 0.25 ή 4 μπαίνουν δύο στη σειρά.</summary>
        Public Shared Function AtempoChain(speed As Double) As List(Of String)
            Dim f As New List(Of String)
            If Math.Abs(speed - 1) <= 0.001 OrElse speed <= 0 Then Return f
            Dim s = speed
            While s > 2.0
                f.Add("atempo=2.0") : s /= 2.0
            End While
            While s < 0.5
                f.Add("atempo=0.5") : s /= 0.5
            End While
            f.Add("atempo=" & s.ToString("0.####", CultureInfo.InvariantCulture))
            Return f
        End Function

        Private Function SpeedFilter() As String
            If Math.Abs(Speed - 1) <= 0.001 Then Return ""
            Return "setpts=PTS/" & Speed.ToString("0.####", CultureInfo.InvariantCulture)
        End Function

        Private Function PresetFilters(p As Preset, srcW As Integer, srcH As Integer) As List(Of String)
            Dim w, h As Integer
            OutputSize(srcW, srcH, w, h)
            Dim fake As New MediaInfo With {.Width = w, .Height = h}
            Dim q = p.Clone()
            q.Deinterlace = DeinterlaceMode.Off
            Return ConvertArgs.VideoFilters(fake, q, "")
        End Function

        Private Sub AddOutputOptions(r As BuildResult, p As Preset, outputPath As String, avail As ICollection(Of String), duration As Double, hasAudio As Boolean, subtitleInput As Integer, info As MediaInfo, audioFiltered As Boolean)
            Dim a = r.Args
            Dim container = p.Container.ToLowerInvariant()
            If Not p.IsAudioOnly Then
                Dim fellBack As Boolean
                Dim hw = Encoders.ResolveHardware(p.VideoCodec, p.Hardware, avail, fellBack)
                If fellBack Then r.Notes.Add("note.fallback")
                r.UsedHardware = hw
                r.Encoder = Encoders.EncoderName(p.VideoCodec, hw)
                Dim target = 0
                If p.TargetSizeMB > 0 Then
                    target = ConvertArgs.TargetVideoKbps(p.TargetSizeMB, duration, If(hasAudio, p.AudioBitrateKbps, 0))
                    If target <= ConvertArgs.MinTargetKbps Then r.Notes.Add("note.target.toolong")
                End If
                a.AddRange(Encoders.VideoArgs(p, hw, target))
                a.AddRange({"-fps_mode", If(p.ConstantFrameRate OrElse p.Fps > 0, "cfr", "passthrough")})
                If p.VideoCodec = VideoCodecKind.H265 AndAlso (container = "mp4" OrElse container = "mov") Then a.AddRange({"-tag:v", "hvc1"})
            End If
            If hasAudio Then
                Dim q = p
                If audioFiltered AndAlso (p.AudioCodec = AudioCodecKind.Copy OrElse p.AudioCopyIfSame) Then
                    q = p.Clone()
                    q.AudioCopyIfSame = False
                    If q.AudioCodec = AudioCodecKind.Copy Then q.AudioCodec = If(container = "webm", AudioCodecKind.Opus, AudioCodecKind.AAC)
                End If
                If q.AudioCodec = AudioCodecKind.None Then
                    a.Add("-an")
                Else
                    a.AddRange(ConvertArgs.AudioArgs(q, If(info, New MediaInfo)))
                End If
            Else
                a.Add("-an")
            End If
            If subtitleInput >= 0 AndAlso Not p.IsAudioOnly Then
                Select Case container
                    Case "mp4", "mov" : a.AddRange({"-c:s", "mov_text"})
                    Case "webm" : a.AddRange({"-c:s", "webvtt"})
                    Case Else : a.AddRange({"-c:s", "srt"})
                End Select
            Else
                a.Add("-sn")
            End If
            a.AddRange({"-map_chapters", "-1"})
            a.AddRange({"-map_metadata", If(p.KeepMetadata, "0", "-1")})
            If (container = "mp4" OrElse container = "mov" OrElse container = "m4a") AndAlso p.WebOptimized Then a.AddRange({"-movflags", "+faststart"})
            a.AddRange({"-max_muxing_queue_size", "4096"})
            a.Add(outputPath)
        End Sub

        Private Function BuildSingle(p As Preset, outputPath As String, avail As ICollection(Of String)) As BuildResult
            Dim r As New BuildResult
            Dim a = r.Args
            Dim c = Clips(0)
            Dim info = c.Info
            a.AddRange(ConvertArgs.CommonPrefix())
            If c.InPoint > 0 Then a.AddRange({"-ss", TimeUtil.ToFfmpeg(c.InPoint)})
            If c.IsTrimmed Then a.AddRange({"-t", TimeUtil.ToFfmpeg(c.Length)})
            a.AddRange({"-i", info.Path})
            Dim nextInput = 1
            Dim audioInput = -1
            If ReplaceAudioPath <> "" AndAlso Not Mute Then
                a.AddRange({"-i", ReplaceAudioPath})
                audioInput = nextInput : nextInput += 1
            End If
            Dim subInput = -1
            If SubtitlePath <> "" AndAlso Not BurnSubtitles Then
                If c.InPoint > 0 Then a.AddRange({"-itsoffset", "-" & TimeUtil.ToFfmpeg(c.InPoint)})
                a.AddRange({"-i", SubtitlePath})
                subInput = nextInput : nextInput += 1
            End If

            Dim audioOnly = p.IsAudioOnly OrElse Not info.HasVideo
            If Not audioOnly Then
                Dim vf As New List(Of String)
                Select Case p.Deinterlace
                    Case DeinterlaceMode.Auto : vf.Add("bwdif=mode=send_frame:parity=auto:deint=interlaced")
                    Case DeinterlaceMode.Always : vf.Add("bwdif=mode=send_frame:parity=auto:deint=all")
                End Select
                vf.AddRange(GeometryFilters())
                If BurnSubtitles AndAlso SubtitlePath <> "" Then
                    ' Με -ss πριν το -i ο χρόνος ξεκινά από 0· οι υπότιτλοι όμως είναι στον χρόνο του αρχικού αρχείου.
                    If c.InPoint > 0 Then vf.Add("setpts=PTS+" & TimeUtil.ToFfmpeg(c.InPoint) & "/TB")
                    vf.Add("subtitles=filename=" & SubtitleUtil.EscapeForFilter(SubtitlePath))
                    If c.InPoint > 0 Then vf.Add("setpts=PTS-STARTPTS")
                End If
                vf.AddRange(PresetFilters(p, info.DisplayWidth, info.DisplayHeight))
                Dim sp = SpeedFilter()
                If sp <> "" Then vf.Add(sp)
                a.AddRange({"-map", "0:" & FirstVideoIndex(info)})
                If vf.Count > 0 Then a.AddRange({"-vf", String.Join(",", vf)})
            Else
                a.Add("-vn")
            End If

            Dim hasAudio = Not Mute AndAlso (audioInput > 0 OrElse info.HasAudio) AndAlso p.AudioCodec <> AudioCodecKind.None
            Dim af = AudioFilters()
            If hasAudio Then
                a.AddRange({"-map", If(audioInput > 0, audioInput.ToString(CultureInfo.InvariantCulture) & ":a:0", "0:a:0")})
                If af.Count > 0 Then a.AddRange({"-af", String.Join(",", af)})
                If audioInput > 0 Then a.AddRange({"-t", TimeUtil.ToFfmpeg(OutputDuration)}) ' όχι -shortest: θα έκοβε και στους υπότιτλους
            End If
            If subInput > 0 AndAlso Not audioOnly Then a.AddRange({"-map", subInput.ToString(CultureInfo.InvariantCulture) & ":s:0"})

            Dim srcInfo = info
            If audioInput > 0 Then srcInfo = New MediaInfo With {.Streams = New List(Of StreamInfo) From {New StreamInfo With {.Kind = "audio", .Codec = "?"}}}
            AddOutputOptions(r, p, outputPath, avail, OutputDuration, hasAudio, If(audioOnly, -1, subInput), srcInfo, af.Count > 0 OrElse audioInput > 0)
            Return r
        End Function

        Private Function BuildConcat(p As Preset, outputPath As String, avail As ICollection(Of String)) As BuildResult
            Dim r As New BuildResult
            Dim a = r.Args
            a.AddRange(ConvertArgs.CommonPrefix())
            Dim first = Clips(0).Info
            Dim w = If(first.DisplayWidth > 0, first.DisplayWidth, 1280)
            Dim h = If(first.DisplayHeight > 0, first.DisplayHeight, 720)
            w -= w Mod 2 : h -= h Mod 2
            Dim fps = If(first.Fps > 1 AndAlso first.Fps < 121, first.Fps, 30)
            Dim audioOnly = p.IsAudioOnly OrElse Clips.All(Function(c) Not c.Info.HasVideo)
            Dim withAudio = Not Mute AndAlso ReplaceAudioPath = "" AndAlso p.AudioCodec <> AudioCodecKind.None

            For Each c In Clips
                If c.InPoint > 0 Then a.AddRange({"-ss", TimeUtil.ToFfmpeg(c.InPoint)})
                a.AddRange({"-t", TimeUtil.ToFfmpeg(c.Length)})
                a.AddRange({"-i", c.Info.Path})
            Next
            Dim nextInput = Clips.Count
            Dim silenceInput As New Dictionary(Of Integer, Integer)
            If withAudio Then
                For i = 0 To Clips.Count - 1
                    If Not Clips(i).Info.HasAudio Then
                        a.AddRange({"-f", "lavfi", "-t", TimeUtil.ToFfmpeg(Clips(i).Length), "-i", "anullsrc=r=48000:cl=stereo"})
                        silenceInput(i) = nextInput : nextInput += 1
                    End If
                Next
            End If
            Dim audioInput = -1
            If ReplaceAudioPath <> "" AndAlso Not Mute Then
                a.AddRange({"-i", ReplaceAudioPath})
                audioInput = nextInput : nextInput += 1
            End If
            Dim subInput = -1
            If SubtitlePath <> "" AndAlso Not BurnSubtitles AndAlso Not audioOnly Then
                a.AddRange({"-i", SubtitlePath})
                subInput = nextInput : nextInput += 1
            End If

            Dim fc As New List(Of String)
            Dim concatIn As New Text.StringBuilder()
            Dim fpsText = fps.ToString("0.###", CultureInfo.InvariantCulture)
            For i = 0 To Clips.Count - 1
                Dim inf = Clips(i).Info
                If Not audioOnly Then
                    If inf.HasVideo Then
                        fc.Add(String.Format(CultureInfo.InvariantCulture,
                            "[{0}:{1}]scale={2}:{3}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={2}:{3}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps={4},format=yuv420p[v{0}]",
                            i, FirstVideoIndex(inf), w, h, fpsText))
                    Else
                        fc.Add(String.Format(CultureInfo.InvariantCulture,
                            "color=c=black:s={1}x{2}:r={3}:d={4}[v{0}]", i, w, h, fpsText, TimeUtil.ToFfmpeg(Clips(i).Length)))
                    End If
                    concatIn.Append("[v" & i.ToString(CultureInfo.InvariantCulture) & "]")
                End If
                If withAudio Then
                    Dim src = If(silenceInput.ContainsKey(i), silenceInput(i).ToString(CultureInfo.InvariantCulture) & ":a:0", i.ToString(CultureInfo.InvariantCulture) & ":a:0")
                    fc.Add("[" & src & "]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo[a" & i.ToString(CultureInfo.InvariantCulture) & "]")
                    concatIn.Append("[a" & i.ToString(CultureInfo.InvariantCulture) & "]")
                End If
            Next
            Dim vOut = If(audioOnly, "", "[cv]")
            Dim aOut = If(withAudio, "[ca]", "")
            fc.Add(concatIn.ToString() & String.Format(CultureInfo.InvariantCulture, "concat=n={0}:v={1}:a={2}", Clips.Count, If(audioOnly, 0, 1), If(withAudio, 1, 0)) & vOut & aOut)

            If Not audioOnly Then
                Dim vf As New List(Of String)
                vf.AddRange(GeometryFilters())
                If BurnSubtitles AndAlso SubtitlePath <> "" Then vf.Add("subtitles=filename=" & SubtitleUtil.EscapeForFilter(SubtitlePath))
                vf.AddRange(PresetFilters(p, w, h))
                Dim sp = SpeedFilter()
                If sp <> "" Then vf.Add(sp)
                If vf.Count > 0 Then
                    fc.Add("[cv]" & String.Join(",", vf) & "[vout]")
                    vOut = "[vout]"
                End If
            End If
            Dim af = AudioFilters()
            If withAudio AndAlso af.Count > 0 Then
                fc.Add("[ca]" & String.Join(",", af) & "[aout]")
                aOut = "[aout]"
            End If
            a.AddRange({"-filter_complex", String.Join(";", fc)})
            If Not audioOnly Then a.AddRange({"-map", vOut}) Else a.Add("-vn")
            Dim hasAudio = withAudio
            If withAudio Then a.AddRange({"-map", aOut})
            If audioInput > 0 Then
                a.AddRange({"-map", audioInput.ToString(CultureInfo.InvariantCulture) & ":a:0"})
                Dim raf = AudioFilters()
                If raf.Count > 0 Then a.AddRange({"-af", String.Join(",", raf)})
                a.AddRange({"-t", TimeUtil.ToFfmpeg(OutputDuration)})
                hasAudio = p.AudioCodec <> AudioCodecKind.None
            End If
            If subInput > 0 Then a.AddRange({"-map", subInput.ToString(CultureInfo.InvariantCulture) & ":s:0"})

            Dim fakeInfo As New MediaInfo With {.Streams = New List(Of StreamInfo) From {New StreamInfo With {.Kind = "audio", .Codec = "pcm"}}}
            AddOutputOptions(r, p, outputPath, avail, OutputDuration, hasAudio, subInput, fakeInfo, True)
            Return r
        End Function

    End Class

    ''' <summary>Γρήγορα εργαλεία του Editor.</summary>
    Public Module EditorTools

        Public Function FrameArgs(path As String, atSec As Double, outPng As String) As List(Of String)
            Dim a = ConvertArgs.CommonPrefix()
            a.AddRange({"-ss", TimeUtil.ToFfmpeg(atSec), "-i", path, "-frames:v", "1", "-update", "1", outPng})
            Return a
        End Function

        Public Function GifArgs(path As String, startSec As Double, lengthSec As Double, width As Integer, fps As Integer, outGif As String, Optional geometry As List(Of String) = Nothing) As List(Of String)
            Dim a = ConvertArgs.CommonPrefix()
            a.AddRange({"-ss", TimeUtil.ToFfmpeg(startSec), "-t", TimeUtil.ToFfmpeg(lengthSec), "-i", path})
            Dim pre = If(geometry IsNot Nothing AndAlso geometry.Count > 0, String.Join(",", geometry) & ",", "")
            Dim vf = String.Format(CultureInfo.InvariantCulture,
                "{0}fps={1},scale={2}:-2:flags=lanczos,split[s0][s1];[s0]palettegen=stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=4", pre, fps, width)
            a.AddRange({"-filter_complex", vf, "-loop", "0", outGif})
            Return a
        End Function

        Public Function ExtractAudioArgs(path As String, startSec As Double, lengthSec As Double, outMp3 As String) As List(Of String)
            Dim a = ConvertArgs.CommonPrefix()
            If startSec > 0 Then a.AddRange({"-ss", TimeUtil.ToFfmpeg(startSec)})
            If lengthSec > 0 Then a.AddRange({"-t", TimeUtil.ToFfmpeg(lengthSec)})
            a.AddRange({"-i", path, "-vn", "-map", "0:a:0", "-c:a", "libmp3lame", "-q:a", "2", "-map_metadata", "0", outMp3})
            Return a
        End Function

    End Module

End Namespace
