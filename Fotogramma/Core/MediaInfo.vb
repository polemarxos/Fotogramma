Option Strict On
Imports System.Globalization
Imports System.Text.Json

Namespace Core

    Public Class StreamInfo
        Public Property Index As Integer
        Public Property Kind As String = ""          ' video / audio / subtitle
        Public Property Codec As String = ""
        Public Property Language As String = ""
        Public Property Channels As Integer
        Public Property IsAttachedPicture As Boolean
        Public Property Title As String = ""
        Public Property IsDefault As Boolean
        Public Property IsForced As Boolean
        ''' <summary>Εξωτερικό αρχείο υποτίτλων (όχι ροή μέσα στο βίντεο).</summary>
        Public Property IsExternal As Boolean
        ''' <summary>Αύξων αριθμός μέσα στο ίδιο είδος (0:s:N για υπότιτλους).</summary>
        Public Property KindIndex As Integer

        ''' <summary>Υπότιτλοι-εικόνα (Blu-ray PGS, DVD, DVB): δεν γίνονται κείμενο, καίγονται μόνο με overlay.</summary>
        Public ReadOnly Property IsImageSubtitle As Boolean
            Get
                Return Kind = "subtitle" AndAlso (Codec = "hdmv_pgs_subtitle" OrElse Codec = "dvd_subtitle" OrElse Codec = "dvb_subtitle" OrElse Codec = "xsub")
            End Get
        End Property

        ''' <summary>Κωδικοί «βιβλιογραφικοί» (ISO 639-2/B) που διαφέρουν από αυτούς των Windows (639-2/T).</summary>
        Private Shared ReadOnly BibToTerm As New Dictionary(Of String, String) From {
            {"gre", "ell"}, {"ger", "deu"}, {"fre", "fra"}, {"chi", "zho"}, {"dut", "nld"}, {"cze", "ces"}, {"rum", "ron"}, {"slo", "slk"},
            {"per", "fas"}, {"alb", "sqi"}, {"arm", "hye"}, {"baq", "eus"}, {"bur", "mya"}, {"geo", "kat"}, {"ice", "isl"}, {"mac", "mkd"},
            {"mao", "mri"}, {"may", "msa"}, {"tib", "bod"}, {"wel", "cym"}}

        ''' <summary>Όνομα γλώσσας από κωδικό τριών γραμμάτων (π.χ. gre/ell → Ελληνικά, eng → English). "" αν είναι άγνωστος.</summary>
        Public Shared Function LanguageName(code As String) As String
            If String.IsNullOrEmpty(code) Then Return ""
            Dim c = code.ToLowerInvariant()
            Dim t As String = Nothing
            If BibToTerm.TryGetValue(c, t) Then c = t
            Try
                Dim ci = CultureInfo.GetCultures(CultureTypes.NeutralCultures).FirstOrDefault(Function(x) x.ThreeLetterISOLanguageName = c)
                If ci Is Nothing OrElse ci.NativeName = "" Then Return ""
                Return Char.ToUpper(ci.NativeName(0), CultureInfo.InvariantCulture) & ci.NativeName.Substring(1)
            Catch
                Return ""
            End Try
        End Function

        ''' <summary>Σύντομη περιγραφή: "ell · Ελληνικά (SDH) · subrip · προεπιλογή".</summary>
        Public Function Describe() As String
            Dim parts As New List(Of String)
            parts.Add("#" & (KindIndex + 1).ToString(CultureInfo.InvariantCulture))
            If Language <> "" AndAlso Language <> "und" Then
                Dim n = LanguageName(Language)
                parts.Add(If(n <> "", n & " (" & Language & ")", Language))
            End If
            If Title <> "" Then parts.Add(Title)
            parts.Add(Codec)
            Return String.Join(" · ", parts)
        End Function
    End Class

    ''' <summary>Πληροφορίες αρχείου από το ffprobe (-print_format json -show_format -show_streams).</summary>
    Public Class MediaInfo
        Public Property Path As String = ""
        Public Property Duration As Double
        Public Property Width As Integer
        Public Property Height As Integer
        Public Property Fps As Double
        Public Property VideoCodec As String = ""
        Public Property AudioCodec As String = ""
        Public Property Interlaced As Boolean
        Public Property Rotation As Integer
        Public Property PixFmt As String = ""
        Public Property ColorPrimaries As String = ""
        Public Property ColorTransfer As String = ""
        Public Property ColorSpace As String = ""
        ''' <summary>Προφίλ Dolby Vision (π.χ. 8 για τα «DOLBY» βίντεο κινητών). 0 = όχι.</summary>
        Public Property DolbyVisionProfile As Integer
        Public Property DolbyVisionCompat As Integer

        ''' <summary>HDR (HDR10/PQ, HLG ή Dolby Vision).</summary>
        Public ReadOnly Property IsHdr As Boolean
            Get
                Return ColorTransfer = "smpte2084" OrElse ColorTransfer = "arib-std-b67" OrElse DolbyVisionProfile > 0
            End Get
        End Property

        ''' <summary>Σύντομη περιγραφή για το UI: "HDR10", "HLG", "Dolby Vision 8.4"…</summary>
        Public ReadOnly Property HdrLabel As String
            Get
                If DolbyVisionProfile > 0 Then Return "Dolby Vision " & DolbyVisionProfile.ToString(CultureInfo.InvariantCulture) & If(DolbyVisionCompat > 0, "." & DolbyVisionCompat.ToString(CultureInfo.InvariantCulture), "")
                If ColorTransfer = "smpte2084" Then Return "HDR10"
                If ColorTransfer = "arib-std-b67" Then Return "HLG"
                Return ""
            End Get
        End Property
        Public Property Streams As New List(Of StreamInfo)

        ''' <summary>Στατική εικόνα (PNG, JPG…): χωρίς διάρκεια, μπαίνει στη γραμμή χρόνου όσο θέλουμε.</summary>
        Public ReadOnly Property IsImage As Boolean
            Get
                Return OutputNaming.IsImageFile(Path) AndAlso HasVideo
            End Get
        End Property

        Public ReadOnly Property HasVideo As Boolean
            Get
                Return Streams.Any(Function(s) s.Kind = "video" AndAlso Not s.IsAttachedPicture)
            End Get
        End Property

        Public ReadOnly Property HasAudio As Boolean
            Get
                Return Streams.Any(Function(s) s.Kind = "audio")
            End Get
        End Property

        Public ReadOnly Property AudioStreams As List(Of StreamInfo)
            Get
                Return Streams.Where(Function(s) s.Kind = "audio").ToList()
            End Get
        End Property

        Public ReadOnly Property Subtitles As List(Of StreamInfo)
            Get
                Return Streams.Where(Function(s) s.Kind = "subtitle").ToList()
            End Get
        End Property

        Public ReadOnly Property SubtitleCodecs As IEnumerable(Of String)
            Get
                Return Streams.Where(Function(s) s.Kind = "subtitle").Select(Function(s) s.Codec)
            End Get
        End Property

        ''' <summary>Πλάτος/ύψος όπως εμφανίζεται (λαμβάνει υπόψη την περιστροφή κινητού).</summary>
        Public ReadOnly Property DisplayWidth As Integer
            Get
                Return If(Math.Abs(Rotation) Mod 180 = 90, Height, Width)
            End Get
        End Property

        Public ReadOnly Property DisplayHeight As Integer
            Get
                Return If(Math.Abs(Rotation) Mod 180 = 90, Width, Height)
            End Get
        End Property

        Public Shared Function ParseFfprobeJson(json As String, Optional path As String = "") As MediaInfo
            Dim info As New MediaInfo With {.Path = path}
            Using doc = JsonDocument.Parse(json)
                Dim root = doc.RootElement
                Dim fmt As JsonElement
                If root.TryGetProperty("format", fmt) Then
                    info.Duration = GetDouble(fmt, "duration")
                End If
                Dim streams As JsonElement
                If root.TryGetProperty("streams", streams) AndAlso streams.ValueKind = JsonValueKind.Array Then
                    For Each s In streams.EnumerateArray()
                        Dim si As New StreamInfo With {
                            .Index = CInt(GetDouble(s, "index")),
                            .Kind = GetString(s, "codec_type"),
                            .Codec = GetString(s, "codec_name"),
                            .Channels = CInt(GetDouble(s, "channels"))
                        }
                        Dim tags As JsonElement
                        If s.TryGetProperty("tags", tags) AndAlso tags.ValueKind = JsonValueKind.Object Then
                            si.Language = GetString(tags, "language")
                            si.Title = GetString(tags, "title")
                            If si.Kind = "video" AndAlso info.Rotation = 0 Then
                                Dim r = GetString(tags, "rotate")
                                Dim rv As Integer
                                If Integer.TryParse(r, rv) Then info.Rotation = rv
                            End If
                        End If
                        Dim disp As JsonElement
                        If s.TryGetProperty("disposition", disp) AndAlso disp.ValueKind = JsonValueKind.Object Then
                            si.IsAttachedPicture = GetDouble(disp, "attached_pic") = 1
                            si.IsDefault = GetDouble(disp, "default") = 1
                            si.IsForced = GetDouble(disp, "forced") = 1
                        End If
                        si.KindIndex = info.Streams.Where(Function(x) x.Kind = si.Kind).Count()
                        info.Streams.Add(si)

                        If si.Kind = "video" AndAlso Not si.IsAttachedPicture AndAlso info.VideoCodec = "" Then
                            info.VideoCodec = si.Codec
                            info.Width = CInt(GetDouble(s, "width"))
                            info.Height = CInt(GetDouble(s, "height"))
                            info.Fps = ParseRate(GetString(s, "avg_frame_rate"))
                            If info.Fps <= 0 Then info.Fps = ParseRate(GetString(s, "r_frame_rate"))
                            Dim fo = GetString(s, "field_order")
                            info.Interlaced = fo <> "" AndAlso fo <> "progressive" AndAlso fo <> "unknown"
                            info.PixFmt = GetString(s, "pix_fmt")
                            info.ColorPrimaries = GetString(s, "color_primaries")
                            info.ColorTransfer = GetString(s, "color_transfer")
                            info.ColorSpace = GetString(s, "color_space")
                            If info.Duration <= 0 Then info.Duration = GetDouble(s, "duration")
                            Dim sdl As JsonElement
                            If s.TryGetProperty("side_data_list", sdl) AndAlso sdl.ValueKind = JsonValueKind.Array Then
                                For Each sd In sdl.EnumerateArray()
                                    Dim rot As JsonElement
                                    If sd.TryGetProperty("rotation", rot) AndAlso rot.ValueKind = JsonValueKind.Number Then
                                        info.Rotation = CInt(rot.GetDouble())
                                    End If
                                    Dim dv As JsonElement
                                    If sd.TryGetProperty("dv_profile", dv) AndAlso dv.ValueKind = JsonValueKind.Number Then
                                        info.DolbyVisionProfile = CInt(dv.GetDouble())
                                        info.DolbyVisionCompat = CInt(GetDouble(sd, "dv_bl_signal_compatibility_id"))
                                    End If
                                Next
                            End If
                        ElseIf si.Kind = "audio" AndAlso info.AudioCodec = "" Then
                            info.AudioCodec = si.Codec
                            If info.Duration <= 0 Then info.Duration = GetDouble(s, "duration")
                        End If
                    Next
                End If
            End Using
            Return info
        End Function

        Public Shared Function ParseRate(rate As String) As Double
            If String.IsNullOrEmpty(rate) Then Return 0
            Dim p = rate.Split("/"c)
            Dim a, b As Double
            If p.Length = 2 AndAlso Double.TryParse(p(0), NumberStyles.Float, CultureInfo.InvariantCulture, a) AndAlso
               Double.TryParse(p(1), NumberStyles.Float, CultureInfo.InvariantCulture, b) AndAlso b <> 0 Then
                Return a / b
            End If
            Dim v As Double
            If Double.TryParse(rate, NumberStyles.Float, CultureInfo.InvariantCulture, v) Then Return v
            Return 0
        End Function

        Private Shared Function GetString(e As JsonElement, name As String) As String
            Dim v As JsonElement
            If e.TryGetProperty(name, v) Then
                If v.ValueKind = JsonValueKind.String Then Return v.GetString()
                If v.ValueKind = JsonValueKind.Number Then Return v.GetRawText()
            End If
            Return ""
        End Function

        Private Shared Function GetDouble(e As JsonElement, name As String) As Double
            Dim v As JsonElement
            If Not e.TryGetProperty(name, v) Then Return 0
            If v.ValueKind = JsonValueKind.Number Then Return v.GetDouble()
            If v.ValueKind = JsonValueKind.String Then
                Dim d As Double
                If Double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, d) Then Return d
            End If
            Return 0
        End Function
    End Class

End Namespace
