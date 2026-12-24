Option Strict On
Imports System.Globalization

Namespace Core

    Public Class BuildResult
        Public Property Args As New List(Of String)
        ''' <summary>Σημειώσεις για τον χρήστη (κλειδιά Loc, π.χ. "note.fallback").</summary>
        Public Property Notes As New List(Of String)
        Public Property UsedHardware As HardwareKind = HardwareKind.Cpu
        Public Property Encoder As String = ""
    End Class

    ''' <summary>
    ''' Επιλογή υποτίτλων για ένα αρχείο της μαζικής μετατροπής (αντί του κανόνα του preset):
    ''' ποιοι μένουν ως κανονικοί υπότιτλοι και ποιος (αν υπάρχει) «καίγεται» μέσα στην εικόνα.
    ''' </summary>
    ''' <summary>Εξωτερικό αρχείο υποτίτλων (.srt/.ass/.vtt) που προστέθηκε σε αρχείο της μαζικής μετατροπής.</summary>
    Public Class ExternalSubtitle
        Public Property Path As String = ""
        ''' <summary>Γλώσσα (ISO 639-2, π.χ. "ell") από το όνομα του αρχείου (ταινία.el.srt) ή κενό.</summary>
        Public Property Language As String = ""
        ''' <summary>Αντίγραφο UTF-8 για το ffmpeg (φτιάχνεται πριν τη μετατροπή).</summary>
        Public Property PreparedPath As String = ""
    End Class

    Public Class SubtitleChoice
        ''' <summary>Αναγνωριστικά των εξωτερικών υποτίτλων στο Keep/BurnIn: ExternalBase + θέση στη λίστα External.</summary>
        Public Const ExternalBase As Integer = 1000

        ''' <summary>Δείκτες ροών (stream index) των υποτίτλων που μένουν (και ExternalBase+i για τα εξωτερικά).</summary>
        Public Property Keep As New List(Of Integer)
        ''' <summary>Εξωτερικά αρχεία υποτίτλων του αρχείου.</summary>
        Public Property External As New List(Of ExternalSubtitle)

        ''' <summary>Δείκτης ροής του υπότιτλου που καίγεται, -1 = κανένας.</summary>
        Public Property BurnIn As Integer = -1
        ''' <summary>Υπότιτλος-κείμενο που καίγεται: εξαγμένος σε προσωρινό αρχείο (.ass/.srt) πριν τη μετατροπή.</summary>
        Public Property BurnFile As String = ""

        Public Function Clone() As SubtitleChoice
            Return New SubtitleChoice With {.Keep = New List(Of Integer)(Keep), .BurnIn = BurnIn, .BurnFile = BurnFile,
                                            .External = External.Select(Function(x) New ExternalSubtitle With {.Path = x.Path, .Language = x.Language, .PreparedPath = x.PreparedPath}).ToList()}
        End Function

        ''' <summary>Το εξωτερικό αρχείο για ένα αναγνωριστικό (ExternalBase+i), ή Nothing.</summary>
        Public Function ExternalFor(id As Integer) As ExternalSubtitle
            Dim i = id - ExternalBase
            Return If(i >= 0 AndAlso i < External.Count, External(i), Nothing)
        End Function

        ''' <summary>«Ροή» για εξωτερικό αρχείο, ώστε το UI και η μετατροπή να το χειρίζονται όπως τα ενσωματωμένα.</summary>
        Public Function ExternalStream(i As Integer) As StreamInfo
            Dim x = External(i)
            Dim ext = IO.Path.GetExtension(x.Path).ToLowerInvariant()
            Return New StreamInfo With {.Index = ExternalBase + i, .Kind = "subtitle", .Language = x.Language, .Title = IO.Path.GetFileName(x.Path),
                                        .Codec = If(ext = ".ass" OrElse ext = ".ssa", "ass", If(ext = ".vtt", "webvtt", "subrip")), .KindIndex = i, .IsExternal = True}
        End Function

        ''' <summary>Αρχεία υποτίτλων δίπλα στο βίντεο με το ίδιο όνομα: ταινία.srt, ταινία.el.srt, ταινία.eng.forced.srt…</summary>
        Public Shared Function FindSidecars(videoPath As String) As List(Of ExternalSubtitle)
            Dim list As New List(Of ExternalSubtitle)
            Try
                Dim dir = IO.Path.GetDirectoryName(videoPath)
                Dim stem = IO.Path.GetFileNameWithoutExtension(videoPath)
                If String.IsNullOrEmpty(dir) OrElse Not IO.Directory.Exists(dir) Then Return list
                For Each f In IO.Directory.EnumerateFiles(dir).OrderBy(Function(x) x, StringComparer.OrdinalIgnoreCase)
                    If Not OutputNaming.IsSubtitleFile(f) Then Continue For
                    Dim name = IO.Path.GetFileNameWithoutExtension(f)
                    If Not (name.Equals(stem, StringComparison.OrdinalIgnoreCase) OrElse name.StartsWith(stem & ".", StringComparison.OrdinalIgnoreCase)) Then Continue For
                    list.Add(New ExternalSubtitle With {.Path = f, .Language = LanguageFromFileName(f, stem)})
                Next
            Catch
            End Try
            Return list
        End Function

        ''' <summary>"ταινία.el.srt" → "ell", "ταινία.eng.forced.srt" → "eng"· αλλιώς "".</summary>
        Public Shared Function LanguageFromFileName(path As String, Optional stem As String = "") As String
            Dim name = IO.Path.GetFileNameWithoutExtension(path)
            If stem <> "" AndAlso name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) Then name = name.Substring(stem.Length)
            For Each part In name.Split({"."c, "_"c, "-"c, " "c}, StringSplitOptions.RemoveEmptyEntries).Reverse()
                Dim t = part.Trim().ToLowerInvariant()
                If t.Length <> 2 AndAlso t.Length <> 3 Then Continue For
                Try
                    Dim ci = CultureInfo.GetCultures(CultureTypes.NeutralCultures).
                             FirstOrDefault(Function(c) c.Name.Length = 2 AndAlso (c.TwoLetterISOLanguageName = t OrElse c.ThreeLetterISOLanguageName = t))
                    If ci IsNot Nothing Then Return ci.ThreeLetterISOLanguageName
                Catch
                End Try
                If t.Length = 3 AndAlso StreamInfo.LanguageName(t) <> "" Then Return t
            Next
            Return ""

        End Function

        ''' <summary>Η προεπιλογή του preset για ένα αρχείο (κανένας / πρώτος / όλοι, χωρίς κάψιμο).</summary>
        Public Shared Function FromPreset(info As MediaInfo, p As Preset) As SubtitleChoice
            Dim c As New SubtitleChoice
            Dim subs = info.Subtitles
            If p.SubtitleTracks = TrackSelection.All Then
                c.Keep.AddRange(subs.Select(Function(x) x.Index))
            ElseIf p.SubtitleTracks = TrackSelection.First AndAlso subs.Count > 0 Then
                c.Keep.Add(subs(0).Index)
            End If
            Return c
        End Function

            ''' <summary>
            ''' Μεταφέρει την επιλογή σε άλλο αρχείο (π.χ. επόμενο επεισόδιο): ίδια γλώσσα και ίδια σειρά μέσα στη γλώσσα,
            ''' ή ίδια θέση όταν δεν υπάρχει γλώσσα.
            ''' </summary>
            Public Shared Function MapTo(src As MediaInfo, c As SubtitleChoice, dst As MediaInfo) As SubtitleChoice
                Dim find = Function(index As Integer) As Integer
                               Dim s = src.Subtitles.FirstOrDefault(Function(x) x.Index = index)
                               If s Is Nothing Then Return -1
                               Dim lang = s.Language
                               If lang <> "" AndAlso lang <> "und" Then
                                   Dim nth = src.Subtitles.Where(Function(x) x.Language = lang).ToList().IndexOf(s)
                                   Dim same = dst.Subtitles.Where(Function(x) x.Language = lang).ToList()
                                   If same.Count > 0 Then Return same(Math.Min(nth, same.Count - 1)).Index
                                   Return -1
                               End If
                               Dim d = dst.Subtitles.FirstOrDefault(Function(x) x.KindIndex = s.KindIndex)
                               Return If(d Is Nothing, -1, d.Index)
                           End Function
                Dim r As New SubtitleChoice With {.BurnIn = find(c.BurnIn)}
                For Each k In c.Keep
                    Dim m = find(k)
                    If m >= 0 AndAlso Not r.Keep.Contains(m) Then r.Keep.Add(m)
                Next
                Return r
            End Function
    End Class

    ''' <summary>Επιλογή ήχου για ένα αρχείο της μαζικής μετατροπής: ποια κανάλια ήχου (γλώσσες) μένουν, με τη σειρά τους.</summary>
    Public Class AudioChoice
        ''' <summary>Δείκτες ροών ήχου που μένουν· ο πρώτος γίνεται ο προεπιλεγμένος στο νέο αρχείο.</summary>
        Public Property Keep As New List(Of Integer)

        Public Function Clone() As AudioChoice
            Return New AudioChoice With {.Keep = New List(Of Integer)(Keep)}
        End Function

        Public Shared Function FromPreset(info As MediaInfo, p As Preset) As AudioChoice
            Dim c As New AudioChoice
            If p.AudioCodec = AudioCodecKind.None OrElse p.AudioTracks = TrackSelection.None Then Return c
            Dim a = info.AudioStreams
            ' Ο «πρώτος» = ο προεπιλεγμένος του αρχείου, αλλιώς ο πρώτος στη σειρά.
            Dim first = If(a.FirstOrDefault(Function(x) x.IsDefault), a.FirstOrDefault())
            If p.AudioTracks = TrackSelection.All Then
                c.Keep.AddRange(a.Select(Function(x) x.Index))
            ElseIf first IsNot Nothing Then
                c.Keep.Add(first.Index)
            End If
            Return c
        End Function

        ''' <summary>Ίδια επιλογή σε άλλο αρχείο, ταιριάζοντας γλώσσα (και σειρά μέσα στη γλώσσα) ή θέση.</summary>
        Public Shared Function MapTo(src As MediaInfo, c As AudioChoice, dst As MediaInfo) As AudioChoice
            Dim r As New AudioChoice
            For Each k In c.Keep
                Dim m = MapStream(src.AudioStreams, k, dst.AudioStreams)
                If m >= 0 AndAlso Not r.Keep.Contains(m) Then r.Keep.Add(m)
            Next
            Return r
        End Function

        Friend Shared Function MapStream(srcList As List(Of StreamInfo), index As Integer, dstList As List(Of StreamInfo)) As Integer
            Dim s = srcList.FirstOrDefault(Function(x) x.Index = index)
            If s Is Nothing Then Return -1
            Dim lang = s.Language
            If lang <> "" AndAlso lang <> "und" Then
                Dim nth = srcList.Where(Function(x) x.Language = lang).ToList().IndexOf(s)
                Dim same = dstList.Where(Function(x) x.Language = lang).ToList()
                If same.Count > 0 Then Return same(Math.Min(nth, same.Count - 1)).Index
                Return -1
            End If
            Dim d = dstList.FirstOrDefault(Function(x) x.KindIndex = s.KindIndex)
            Return If(d Is Nothing, -1, d.Index)
        End Function
    End Class

    ''' <summary>Χτίζει τα ορίσματα του ffmpeg για μετατροπή αρχείου με ένα preset.</summary>
    Public Module ConvertArgs

        Private ReadOnly TextSubCodecs As String() = {"subrip", "srt", "ass", "ssa", "mov_text", "webvtt", "text"}

        Public Function CommonPrefix() As List(Of String)
            Return New List(Of String) From {"-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-progress", "pipe:1", "-nostats"}
        End Function

        Public Function Build(info As MediaInfo, p As Preset, outputPath As String, availableEncoders As ICollection(Of String),
                              Optional cropValue As String = "", Optional subs As SubtitleChoice = Nothing,
                              Optional audio As AudioChoice = Nothing) As BuildResult
            Dim r As New BuildResult
            p = AdaptForHdr(info, p, r)
            Dim a = r.Args
            a.AddRange(CommonPrefix())
            a.AddRange({"-i", info.Path})
            ' Εξωτερικοί υπότιτλοι που μένουν ως track: επιπλέον είσοδοι (1, 2, …).
            Dim extInputs As New List(Of (Input As Integer, [Sub] As StreamInfo))
            If subs IsNot Nothing AndAlso Not p.IsAudioOnly AndAlso info.HasVideo Then
                For i = 0 To subs.External.Count - 1
                    If Not subs.Keep.Contains(SubtitleChoice.ExternalBase + i) Then Continue For
                    Dim x = subs.External(i)
                    a.AddRange({"-i", If(x.PreparedPath <> "", x.PreparedPath, x.Path)})
                    extInputs.Add((extInputs.Count + 1, subs.ExternalStream(i)))
                Next
            End If


            Dim container = p.Container.ToLowerInvariant()
            Dim isMp4Like = container = "mp4" OrElse container = "mov" OrElse container = "m4a"
            Dim audioOnly = p.IsAudioOnly OrElse Not info.HasVideo

            ' --- υπότιτλοι: ποιοι μένουν, ποιος καίγεται ---
            If subs Is Nothing Then subs = SubtitleChoice.FromPreset(info, p)
            Dim burn = If(subs.BurnIn >= 0 AndAlso Not audioOnly, info.Streams.FirstOrDefault(Function(x) x.Index = subs.BurnIn AndAlso x.Kind = "subtitle"), Nothing)
            If burn Is Nothing AndAlso Not audioOnly AndAlso subs.ExternalFor(subs.BurnIn) IsNot Nothing Then burn = subs.ExternalStream(subs.BurnIn - SubtitleChoice.ExternalBase)
            If burn IsNot Nothing AndAlso p.VideoCodec = VideoCodecKind.Copy Then
                r.Notes.Add("note.subs.burn.copy")
                burn = Nothing
            End If
            If burn IsNot Nothing AndAlso Not burn.IsImageSubtitle AndAlso String.IsNullOrEmpty(subs.BurnFile) Then burn = Nothing
            Dim burnImage = burn IsNot Nothing AndAlso burn.IsImageSubtitle

            ' --- αντιστοίχιση ροών ---
            Dim vIdx = ""
            If Not audioOnly Then
                Dim v = info.Streams.FirstOrDefault(Function(s) s.Kind = "video" AndAlso Not s.IsAttachedPicture)
                vIdx = "0:" & If(v IsNot Nothing, v.Index.ToString(CultureInfo.InvariantCulture), "v:0")
                ' Με κάψιμο υπότιτλου-εικόνας η εικόνα βγαίνει από filter_complex ([vout]).
                a.AddRange({"-map", If(burnImage, "[vout]", vIdx)})
            End If
            Dim keptAudio As List(Of StreamInfo)
            If audio Is Nothing Then
                Dim wantAny = p.AudioCodec <> AudioCodecKind.None AndAlso p.AudioTracks <> TrackSelection.None AndAlso info.HasAudio
                keptAudio = If(wantAny, If(p.AudioTracks = TrackSelection.All, info.AudioStreams, info.AudioStreams.Take(1).ToList()), New List(Of StreamInfo)())
            Else
                keptAudio = audio.Keep.Select(Function(i) info.AudioStreams.FirstOrDefault(Function(x) x.Index = i)).Where(Function(x) x IsNot Nothing).ToList()
                If p.AudioCodec = AudioCodecKind.None Then keptAudio.Clear()
            End If
            Dim wantAudio = keptAudio.Count > 0
            For Each s In keptAudio
                a.AddRange({"-map", "0:" & s.Index.ToString(CultureInfo.InvariantCulture)})
            Next
            Dim subCodec = ""
            Dim subLang As New List(Of (String, String))
            Dim keep = If(audioOnly, New List(Of StreamInfo)(), info.Subtitles.Where(Function(x) subs.Keep.Contains(x.Index)).ToList())
            keep.AddRange(extInputs.Select(Function(x) x.Sub))
            If keep.Count > 0 Then
                If container = "mkv" Then
                    subCodec = "copy"
                Else
                    ' mp4/mov/webm δέχονται μόνο υπότιτλους-κείμενο: οι υπότιτλοι-εικόνα παραλείπονται (μπορούν να καούν).
                    Dim text = keep.Where(Function(x) TextSubCodecs.Contains(x.Codec)).ToList()
                    If text.Count < keep.Count Then r.Notes.Add("note.subs.skipped")
                    keep = text
                    If keep.Count > 0 Then subCodec = If(container = "webm", "webvtt", If(container = "mp4" OrElse container = "mov", "mov_text", ""))
                    If subCodec = "" AndAlso keep.Count > 0 Then
                        r.Notes.Add("note.subs.skipped")
                        keep.Clear()
                    End If
                End If
                Dim outN = 0
                For Each sItem In keep
                    If sItem.IsExternal Then
                        Dim inp = extInputs.First(Function(x) x.Sub.Index = sItem.Index).Input
                        a.AddRange({"-map", inp.ToString(CultureInfo.InvariantCulture) & ":0"})
                        If sItem.Language <> "" Then subLang.Add(("-metadata:s:s:" & outN.ToString(CultureInfo.InvariantCulture), "language=" & sItem.Language))
                    Else
                        a.AddRange({"-map", "0:" & sItem.Index.ToString(CultureInfo.InvariantCulture)})
                    End If
                    outN += 1
                Next

            End If

            ' --- βίντεο ---
            If audioOnly Then
                a.Add("-vn")
            Else
                Dim fellBack As Boolean
                Dim hw = Encoders.ResolveHardware(p.VideoCodec, p.Hardware, availableEncoders, fellBack)
                If fellBack Then r.Notes.Add("note.fallback")
                r.UsedHardware = hw
                r.Encoder = Encoders.EncoderName(p.VideoCodec, hw)

                Dim targetKbps = 0
                If p.TargetSizeMB > 0 AndAlso p.VideoCodec <> VideoCodecKind.Copy Then
                    targetKbps = TargetVideoKbps(p.TargetSizeMB, info.Duration, If(wantAudio, p.AudioBitrateKbps, 0))
                    If targetKbps <= MinTargetKbps Then r.Notes.Add("note.target.toolong")
                End If

                If p.VideoCodec <> VideoCodecKind.Copy Then
                    Dim vf = VideoFilters(info, p, cropValue)
                    ' HDR σε H.264 (SDR): tone mapping ώστε τα χρώματα να μη βγουν ξεθωριασμένα.
                    If info.IsHdr AndAlso Not p.KeepHdr Then vf.Add(ToneMapFilter(info))
                    If burn IsNot Nothing AndAlso Not burnImage Then
                        ' Υπότιτλος-κείμενο: στο τελικό μέγεθος (πιο καθαρά γράμματα), πριν την αλλαγή fps.
                        Dim at = vf.FindIndex(Function(x) x.StartsWith("fps=", StringComparison.Ordinal))
                        Dim f = "subtitles=filename=" & SubtitleUtil.EscapeForFilter(subs.BurnFile)
                        If at >= 0 Then vf.Insert(at, f) Else vf.Add(f)
                    End If
                    If burnImage Then
                        ' Υπότιτλος-εικόνα (PGS/DVD): πάνω στην αρχική εικόνα, πριν το crop/scale.
                        Dim chain = "[" & vIdx & "][0:" & burn.Index.ToString(CultureInfo.InvariantCulture) & "]overlay=eof_action=pass:format=auto"
                        If vf.Count > 0 Then chain &= "," & String.Join(",", vf)
                        a.AddRange({"-filter_complex", chain & "[vout]"})
                    ElseIf vf.Count > 0 Then
                        a.AddRange({"-vf", String.Join(",", vf)})
                    End If
                    If burn IsNot Nothing Then r.Notes.Add("note.subs.burned")
                End If
                Dim hx = Hdr(info, p, hw, r)
                If hx.Cpu Then
                    hw = HardwareKind.Cpu
                    r.UsedHardware = hw
                    r.Encoder = Encoders.EncoderName(p.VideoCodec, hw)
                End If
                a.AddRange(Encoders.VideoArgs(hx.Preset, hw, targetKbps))
                a.AddRange(hx.Args)
                If p.VideoCodec <> VideoCodecKind.Copy Then
                    a.AddRange({"-fps_mode", If(p.ConstantFrameRate OrElse p.Fps > 0, "cfr", "passthrough")})
                End If
                If p.VideoCodec = VideoCodecKind.H265 AndAlso (container = "mp4" OrElse container = "mov") Then a.AddRange({"-tag:v", "hvc1"})
            End If

            ' --- ήχος ---
            If wantAudio Then
                a.AddRange(AudioArgs(p, info, keptAudio))
                ' Ο πρώτος ήχος είναι ο προεπιλεγμένος (αυτόν παίζουν οι συσκευές)· οι άλλοι όχι.
                If keptAudio.Count > 1 OrElse audio IsNot Nothing Then
                    For i = 0 To keptAudio.Count - 1
                        a.AddRange({"-disposition:a:" & i.ToString(CultureInfo.InvariantCulture), If(i = 0, "default", "0")})
                    Next
                End If
            Else
                a.Add("-an")
            End If

            ' --- υπότιτλοι ---
            If subCodec <> "" Then a.AddRange({"-c:s", subCodec}) Else a.Add("-sn")
            For Each m In subLang
                a.AddRange({m.Item1, m.Item2})
            Next

            a.AddRange({"-map_chapters", If(p.KeepChapters AndAlso Not audioOnly, "0", "-1")})
            a.AddRange({"-map_metadata", If(p.KeepMetadata, "0", "-1")})
            If isMp4Like AndAlso p.WebOptimized Then a.AddRange({"-movflags", "+faststart"})
            a.AddRange({"-max_muxing_queue_size", "4096"})
            a.Add(outputPath)
            Return r
        End Function

        ''' <summary>
        ''' HDR: 10-bit και σωστά χρώματα (BT.2020, PQ ή HLG) ώστε το αποτέλεσμα να παίζει ως HDR.
        ''' Dolby Vision: μόνο με τον x265 (-dolbyvision), αν το ζητά το preset· αλλιώς κρατιέται η βάση HDR.
        ''' </summary>
        ''' <summary>
        ''' Αυτόματη προσαρμογή για πηγές HDR: με «Κράτα HDR» το H.264 γίνεται H.265 (το H.264 δεν κρατά HDR) και,
        ''' όταν κρατιέται το Dolby Vision, η εικόνα δεν αλλάζει μέγεθος/κάδρο. Χωρίς «Κράτα HDR»: SDR με tone mapping.
        ''' </summary>
        Public Function AdaptForHdr(info As MediaInfo, p As Preset, r As BuildResult) As Preset
            If info Is Nothing OrElse Not info.IsHdr OrElse p.VideoCodec = VideoCodecKind.Copy OrElse p.VideoCodec = VideoCodecKind.None OrElse p.IsAudioOnly Then Return p
            If Not p.KeepHdr Then
                r.Notes.Add("note.hdr.tosdr")
                Return p
            End If
            Dim q = p.Clone()
            q.Name = p.Name
            q.BuiltIn = p.BuiltIn
            If q.VideoCodec = VideoCodecKind.H264 Then
                q.VideoCodec = VideoCodecKind.H265
                q.TenBit = True
                If q.Container = "webm" Then q.Container = "mkv"
                r.Notes.Add("note.hdr.h265")
            End If
            If info.DolbyVisionProfile > 0 AndAlso q.KeepDolbyVision AndAlso q.VideoCodec = VideoCodecKind.H265 Then
                If q.AutoCrop OrElse q.MaxWidth > 0 OrElse q.MaxHeight > 0 Then r.Notes.Add("note.dv.nosize")
                q.AutoCrop = False
                q.MaxWidth = 0 : q.MaxHeight = 0
            End If
            Return q
        End Function

        Public Function Hdr(info As MediaInfo, p As Preset, hw As HardwareKind, r As BuildResult) As (Preset As Preset, Args As List(Of String), Cpu As Boolean)
            Dim args As New List(Of String)
            If info Is Nothing OrElse Not info.IsHdr OrElse p.VideoCodec = VideoCodecKind.Copy OrElse p.VideoCodec = VideoCodecKind.None Then Return (p, args, False)
            If Not p.KeepHdr OrElse p.VideoCodec = VideoCodecKind.H264 Then Return (p, args, False)
            Dim q = p.Clone()
            q.Name = p.Name
            q.TenBit = True
            Dim keepDv = info.DolbyVisionProfile > 0 AndAlso p.KeepDolbyVision AndAlso p.VideoCodec = VideoCodecKind.H265
            Dim useHw = If(keepDv, HardwareKind.Cpu, hw)
            args.AddRange(ColorArgs(info))
            If useHw = HardwareKind.Cpu AndAlso p.VideoCodec = VideoCodecKind.H265 Then
                args.AddRange({"-x265-params", "log-level=error:repeat-headers=1" & If(info.ColorTransfer = "smpte2084", ":hdr10-opt=1", "")})
            End If
            If keepDv Then
                args.AddRange({"-dolbyvision", "1", "-strict", "unofficial"})
                r.Notes.Add("note.dv.kept")
            ElseIf info.DolbyVisionProfile > 0 Then
                r.Notes.Add("note.dv.base")
            End If
            Return (q, args, keepDv AndAlso hw <> HardwareKind.Cpu)
        End Function

        ''' <summary>Μετατροπή HDR (PQ/HLG, BT.2020) σε SDR BT.709 με tone mapping (zscale + tonemap).</summary>
        ' Mobius: τα μεσαία φωτεινά μένουν όπως είναι (σωστά χρώματα) και συμπιέζονται μόνο τα πολύ φωτεινά (μέχρι 1000 nits = peak 10).
        ' Το hable που υπήρχε πριν έβγαζε όλη την εικόνα ξεθωριασμένη και σκοτεινή.
        Public Function ToneMapFilter(info As MediaInfo) As String
            Dim c = ColorArgs(info)
            Dim tin = c(3)
            Dim pin = If(c(1) = "bt2020", "bt2020", "bt709")
            Return "zscale=tin=" & tin & ":pin=" & pin & ":min=bt2020nc:t=linear:npl=100,format=gbrpf32le,zscale=p=bt709," &
                   "tonemap=tonemap=mobius:param=0.6:desat=0:peak=10,zscale=t=bt709:m=bt709:r=tv,format=yuv420p"
        End Function

        ''' <summary>Χρωματικές ετικέτες HDR της πηγής (με λογικές τιμές αν λείπουν).</summary>
        Public Function ColorArgs(info As MediaInfo) As List(Of String)
            Dim prim = If(info.ColorPrimaries <> "" AndAlso info.ColorPrimaries <> "unknown", info.ColorPrimaries, "bt2020")
            Dim trc = info.ColorTransfer
            If trc = "" OrElse trc = "unknown" Then trc = If(info.DolbyVisionCompat = 4, "arib-std-b67", "smpte2084")
            Dim space = If(info.ColorSpace <> "" AndAlso info.ColorSpace <> "unknown", info.ColorSpace, "bt2020nc")
            Return New List(Of String) From {"-color_primaries", prim, "-color_trc", trc, "-colorspace", space}
        End Function

        Public Function AudioArgs(p As Preset, info As MediaInfo, Optional kept As List(Of StreamInfo) = Nothing) As List(Of String)
            Dim a As New List(Of String)
            Dim srcCodecs As List(Of String)
            If kept IsNot Nothing Then
                srcCodecs = kept.Select(Function(s) s.Codec).Distinct().ToList()
            Else
                srcCodecs = info.Streams.Where(Function(s) s.Kind = "audio").Select(Function(s) s.Codec).Distinct().ToList()
                If p.AudioTracks = TrackSelection.First Then srcCodecs = srcCodecs.Take(1).ToList()
            End If
            Dim wanted = AudioCodecName(p.AudioCodec)
            If p.AudioCodec = AudioCodecKind.Copy OrElse
               (p.AudioCopyIfSame AndAlso srcCodecs.Count = 1 AndAlso SameAudioCodec(srcCodecs(0), p.AudioCodec)) Then
                a.AddRange({"-c:a", "copy"})
                Return a
            End If
            a.AddRange({"-c:a", wanted})
            If p.AudioCodec <> AudioCodecKind.FLAC AndAlso p.AudioBitrateKbps > 0 Then
                Dim br = p.AudioBitrateKbps
                If p.AudioCodec = AudioCodecKind.AC3 Then br = Math.Min(640, br)
                If p.AudioCodec = AudioCodecKind.MP3 Then br = Math.Min(320, br)
                a.AddRange({"-b:a", br.ToString(CultureInfo.InvariantCulture) & "k"})
            End If
            If p.AudioChannels > 0 Then
                Dim ch = p.AudioChannels
                If p.AudioCodec = AudioCodecKind.MP3 Then ch = Math.Min(2, ch)
                If p.AudioCodec = AudioCodecKind.AC3 Then ch = Math.Min(6, ch)
                a.AddRange({"-ac", ch.ToString(CultureInfo.InvariantCulture)})
            End If
            Return a
        End Function

        Public Function AudioCodecName(k As AudioCodecKind) As String
            Select Case k
                Case AudioCodecKind.AAC : Return "aac"
                Case AudioCodecKind.MP3 : Return "libmp3lame"
                Case AudioCodecKind.Opus : Return "libopus"
                Case AudioCodecKind.AC3 : Return "ac3"
                Case AudioCodecKind.FLAC : Return "flac"
                Case AudioCodecKind.Copy : Return "copy"
            End Select
            Return ""
        End Function

        Private Function SameAudioCodec(src As String, k As AudioCodecKind) As Boolean
            Select Case k
                Case AudioCodecKind.AAC : Return src = "aac"
                Case AudioCodecKind.MP3 : Return src = "mp3"
                Case AudioCodecKind.Opus : Return src = "opus"
                Case AudioCodecKind.AC3 : Return src = "ac3"
                Case AudioCodecKind.FLAC : Return src = "flac"
            End Select
            Return False
        End Function

        Public Function VideoFilters(info As MediaInfo, p As Preset, cropValue As String) As List(Of String)
            Dim vf As New List(Of String)
            Select Case p.Deinterlace
                Case DeinterlaceMode.Auto : vf.Add("bwdif=mode=send_frame:parity=auto:deint=interlaced")
                Case DeinterlaceMode.Always : vf.Add("bwdif=mode=send_frame:parity=auto:deint=all")
            End Select

            Dim w = info.DisplayWidth, h = info.DisplayHeight
            If Not String.IsNullOrEmpty(cropValue) Then
                vf.Add("crop=" & cropValue)
                Dim parts = cropValue.Split(":"c)
                Dim cw, ch As Integer
                If parts.Length >= 2 AndAlso Integer.TryParse(parts(0), cw) AndAlso Integer.TryParse(parts(1), ch) Then
                    w = cw : h = ch
                End If
            End If
            If p.Denoise Then vf.Add("hqdn3d=2:1:2:3")

            Dim scale = ScaleFilter(w, h, p.MaxWidth, p.MaxHeight, p.AllowUpscale)
            If scale <> "" Then
                vf.Add(scale)
            ElseIf (w Mod 2 = 1 OrElse h Mod 2 = 1) AndAlso w > 0 Then
                vf.Add("scale=trunc(iw/2)*2:trunc(ih/2)*2")
            End If
            If p.Sharpen Then vf.Add("unsharp=5:5:0.6:5:5:0")
            If p.Grayscale Then vf.Add("hue=s=0")
            If p.Fps > 0 Then vf.Add("fps=" & p.Fps.ToString("0.###", CultureInfo.InvariantCulture))
            Return vf
        End Function

        ''' <summary>Φίλτρο scale ώστε η εικόνα να χωρά στο maxW×maxH (0 = χωρίς όριο). "" αν δεν χρειάζεται.</summary>
        Public Function ScaleFilter(srcW As Integer, srcH As Integer, maxW As Integer, maxH As Integer, allowUpscale As Boolean) As String
            If maxW <= 0 AndAlso maxH <= 0 Then Return ""
            Dim known = srcW > 0 AndAlso srcH > 0
            ' Κάθετο βίντεο (κινητό): το όριο "1080p" αφορά τη μικρή πλευρά, οπότε αντιστρέφουμε το κουτί.
            If known AndAlso maxW > 0 AndAlso maxH > 0 AndAlso srcH > srcW AndAlso maxW > maxH Then
                Dim t = maxW : maxW = maxH : maxH = t
            End If
            If known Then
                Dim tooBig = (maxW > 0 AndAlso srcW > maxW) OrElse (maxH > 0 AndAlso srcH > maxH)
                If Not tooBig AndAlso Not allowUpscale Then Return ""
                If Not tooBig AndAlso allowUpscale Then
                    Dim fitsExactly = (maxW > 0 AndAlso srcW = maxW) OrElse (maxH > 0 AndAlso srcH = maxH)
                    If fitsExactly Then Return ""
                End If
            End If
            If maxW > 0 AndAlso maxH > 0 Then
                Return String.Format(CultureInfo.InvariantCulture, "scale=w={0}:h={1}:force_original_aspect_ratio=decrease:force_divisible_by=2", maxW, maxH)
            ElseIf maxW > 0 Then
                Return String.Format(CultureInfo.InvariantCulture, "scale=w={0}:h=-2", maxW)
            Else
                Return String.Format(CultureInfo.InvariantCulture, "scale=w=-2:h={0}", maxH)
            End If
        End Function

        ''' <summary>Η τελική ανάλυση (ίδια λογική με το ScaleFilter).</summary>
        Public Function OutputSize(srcW As Integer, srcH As Integer, maxW As Integer, maxH As Integer, allowUpscale As Boolean) As (W As Integer, H As Integer)
            If srcW <= 0 OrElse srcH <= 0 Then Return (srcW, srcH)
            If ScaleFilter(srcW, srcH, maxW, maxH, allowUpscale) = "" Then Return (srcW, srcH)
            If maxW > 0 AndAlso maxH > 0 AndAlso srcH > srcW AndAlso maxW > maxH Then
                Dim t = maxW : maxW = maxH : maxH = t
            End If
            Dim k As Double
            If maxW > 0 AndAlso maxH > 0 Then
                k = Math.Min(maxW / CDbl(srcW), maxH / CDbl(srcH))
            ElseIf maxW > 0 Then
                k = maxW / CDbl(srcW)
            Else
                k = maxH / CDbl(srcH)
            End If
            Return (Math.Max(2, CInt(Math.Floor(srcW * k / 2)) * 2), Math.Max(2, CInt(Math.Floor(srcH * k / 2)) * 2))
        End Function

        Public Const MinTargetKbps As Integer = 150

        ''' <summary>Ρυθμός bit βίντεο (kbps) ώστε το αρχείο να είναι περίπου sizeMB.</summary>
        Public Function TargetVideoKbps(sizeMB As Double, durationSec As Double, audioKbps As Integer) As Integer
            If durationSec <= 0 Then Return 1500
            Dim totalKbits = sizeMB * 8192.0 * 0.96
            Dim v = totalKbits / durationSec - audioKbps
            Return CInt(Math.Max(MinTargetKbps, Math.Floor(v)))
        End Function

        ''' <summary>Ορίσματα για ανίχνευση μαύρων λωρίδων (cropdetect) σε ένα τμήμα του αρχείου.</summary>
        Public Function CropDetectArgs(path As String, startSec As Double, lengthSec As Double) As List(Of String)
            Return New List(Of String) From {
                "-hide_banner", "-nostdin", "-ss", TimeUtil.ToFfmpeg(startSec), "-i", path, "-t", TimeUtil.ToFfmpeg(lengthSec),
                "-vf", "cropdetect=limit=24:round=2:reset=0", "-an", "-sn", "-f", "null", "-"}
        End Function

        ''' <summary>Βρίσκει την τελευταία τιμή crop=w:h:x:y στην έξοδο του cropdetect. "" αν δεν χρειάζεται crop.</summary>
        Public Function ParseCropDetect(stderr As String, srcW As Integer, srcH As Integer) As String
            If String.IsNullOrEmpty(stderr) Then Return ""
            Dim idx = stderr.LastIndexOf("crop=", StringComparison.Ordinal)
            If idx < 0 Then Return ""
            Dim tail = stderr.Substring(idx + 5)
            Dim endIdx = 0
            While endIdx < tail.Length AndAlso (Char.IsDigit(tail(endIdx)) OrElse tail(endIdx) = ":"c OrElse tail(endIdx) = "-"c)
                endIdx += 1
            End While
            Dim v = tail.Substring(0, endIdx)
            Dim parts = v.Split(":"c)
            If parts.Length <> 4 Then Return ""
            Dim w, h, x, y As Integer
            If Not (Integer.TryParse(parts(0), w) AndAlso Integer.TryParse(parts(1), h) AndAlso Integer.TryParse(parts(2), x) AndAlso Integer.TryParse(parts(3), y)) Then Return ""
            If w <= 0 OrElse h <= 0 OrElse x < 0 OrElse y < 0 Then Return ""
            ' Αγνοούμε μικρές διαφορές και αποτελέσματα που κόβουν υπερβολικά (π.χ. σκοτεινή σκηνή).
            If srcW > 0 AndAlso srcH > 0 Then
                If srcW - w < 8 AndAlso srcH - h < 8 Then Return ""
                If w < srcW \ 2 OrElse h < srcH \ 2 Then Return ""
            End If
            Return v
        End Function

    End Module

End Namespace
