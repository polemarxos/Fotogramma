Option Strict On

Namespace Core

    Public Enum VideoCodecKind
        H264
        H265
        AV1
        VP9
        Copy
        None
    End Enum

    Public Enum AudioCodecKind
        AAC
        MP3
        Opus
        AC3
        FLAC
        Copy
        None
    End Enum

    Public Enum HardwareKind
        Auto
        Cpu
        Nvidia
        Amd
        Intel
    End Enum

    Public Enum DeinterlaceMode
        Off
        ''' <summary>Μόνο όπου το βίντεο είναι interlaced (σαν το decomb του HandBrake).</summary>
        Auto
        Always
    End Enum

    Public Enum TrackSelection
        None
        First
        All
    End Enum

    ''' <summary>
    ''' Ρυθμίσεις μετατροπής. Η ποιότητα (Quality) είναι σε κλίμακα "ισοδύναμη με CRF του x264/x265":
    ''' μικρότερο = καλύτερη ποιότητα/μεγαλύτερο αρχείο. Για κάθε encoder μεταφράζεται στη δική του κλίμακα.
    ''' </summary>
    Public Class Preset
        Public Property Name As String = ""
        Public Property BuiltIn As Boolean
        Public Property Description As String = ""

        Public Property Container As String = "mp4"           ' mp4, mkv, webm, mov, mp3, m4a, opus, flac
        Public Property VideoCodec As VideoCodecKind = VideoCodecKind.H264
        Public Property TenBit As Boolean
        Public Property Hardware As HardwareKind = HardwareKind.Auto
        ''' <summary>0 = σταθερή ποιότητα (Quality). Αλλιώς μέσος ρυθμός bit σε kbps.</summary>
        Public Property VideoBitrateKbps As Integer
        Public Property Quality As Integer = 22
        ''' <summary>1 = ταχύτερο ... 4 = medium ... 7 = πιο αργό/καλύτερο.</summary>
        Public Property Speed As Integer = 4
        Public Property MaxWidth As Integer
        Public Property MaxHeight As Integer
        Public Property AllowUpscale As Boolean
        ''' <summary>0 = ίδιο με την πηγή.</summary>
        Public Property Fps As Double
        Public Property ConstantFrameRate As Boolean
        Public Property Deinterlace As DeinterlaceMode = DeinterlaceMode.Off
        Public Property AutoCrop As Boolean
        Public Property Denoise As Boolean
        Public Property Sharpen As Boolean
        Public Property Grayscale As Boolean
        ''' <summary>Στόχος μεγέθους αρχείου σε MB (0 = όχι). Ο ρυθμός bit υπολογίζεται από τη διάρκεια.</summary>
        Public Property TargetSizeMB As Double

        Public Property AudioCodec As AudioCodecKind = AudioCodecKind.AAC
        Public Property AudioBitrateKbps As Integer = 160
        ''' <summary>0 = ίδια με την πηγή.</summary>
        Public Property AudioChannels As Integer = 2
        ''' <summary>Αν ο ήχος της πηγής είναι ήδη σε αυτόν τον codec, αντιγράφεται χωρίς re-encode.</summary>
        Public Property AudioCopyIfSame As Boolean
        Public Property AudioTracks As TrackSelection = TrackSelection.First
        Public Property SubtitleTracks As TrackSelection = TrackSelection.None

        Public Property KeepChapters As Boolean = True
        Public Property KeepMetadata As Boolean = True
        Public Property WebOptimized As Boolean = True
        ''' <summary>
        ''' Αν η πηγή έχει Dolby Vision, κράτα και τα μεταδεδομένα Dolby Vision. Γίνεται μόνο με τον x265 (CPU),
        ''' οπότε το βίντεο κωδικοποιείται με CPU. Το HDR (HDR10/HLG) κρατιέται πάντα, όποιος κι αν είναι ο encoder.
        ''' </summary>
        Public Property KeepDolbyVision As Boolean
        ''' <summary>
        ''' Κράτα το HDR όταν η πηγή είναι HDR (HDR10, HLG, Dolby Vision): 10-bit, BT.2020, και H.264 → H.265 αυτόματα.
        ''' False: μετατροπή σε SDR με tone mapping.
        ''' </summary>
        Public Property KeepHdr As Boolean = True

        Public ReadOnly Property IsAudioOnly As Boolean
            Get
                Return VideoCodec = VideoCodecKind.None
            End Get
        End Property

        Public Function Clone() As Preset
            Dim p = DirectCast(MemberwiseClone(), Preset)
            p.BuiltIn = False
            Return p
        End Function

        ''' <summary>Επιστρέφει κλειδιά μηνυμάτων (Loc) για ασυμβατότητες· κενή λίστα αν είναι εντάξει.</summary>
        Public Function Validate() As List(Of String)
            Dim errs As New List(Of String)
            Dim c = Container.ToLowerInvariant()
            If String.IsNullOrWhiteSpace(Name) Then errs.Add("err.preset.name")
            Select Case c
                Case "webm"
                    If VideoCodec <> VideoCodecKind.VP9 AndAlso VideoCodec <> VideoCodecKind.AV1 AndAlso VideoCodec <> VideoCodecKind.Copy Then errs.Add("err.webm.video")
                    If AudioCodec <> AudioCodecKind.Opus AndAlso AudioCodec <> AudioCodecKind.None AndAlso AudioCodec <> AudioCodecKind.Copy Then errs.Add("err.webm.audio")
                Case "mp3"
                    If Not IsAudioOnly OrElse (AudioCodec <> AudioCodecKind.MP3 AndAlso AudioCodec <> AudioCodecKind.Copy) Then errs.Add("err.mp3")
                Case "m4a"
                    If Not IsAudioOnly OrElse (AudioCodec <> AudioCodecKind.AAC AndAlso AudioCodec <> AudioCodecKind.Copy) Then errs.Add("err.m4a")
                Case "opus"
                    If Not IsAudioOnly OrElse AudioCodec <> AudioCodecKind.Opus Then errs.Add("err.opus")
                Case "flac"
                    If Not IsAudioOnly OrElse AudioCodec <> AudioCodecKind.FLAC Then errs.Add("err.flac")
                Case "mp4", "mov"
                    If VideoCodec = VideoCodecKind.VP9 AndAlso c = "mov" Then errs.Add("err.mov.vp9")
                    If AudioCodec = AudioCodecKind.FLAC AndAlso c = "mov" Then errs.Add("err.mov.flac")
                Case "mkv"
                Case Else
                    errs.Add("err.container")
            End Select
            If IsAudioOnly AndAlso AudioCodec = AudioCodecKind.None Then errs.Add("err.nothing")
            If VideoCodec = VideoCodecKind.VP9 AndAlso Hardware <> HardwareKind.Auto AndAlso Hardware <> HardwareKind.Cpu Then errs.Add("err.vp9.hw")
            If Quality < 0 OrElse Quality > 51 Then errs.Add("err.quality")
            If Speed < 1 OrElse Speed > 7 Then errs.Add("err.speed")
            Return errs
        End Function

        Public Overrides Function ToString() As String
            Return Name
        End Function
    End Class

End Namespace
