Option Strict On

Namespace Core

    Public Module BuiltInPresets

        Public Const HandBrakeDefaultName As String = "Best Quality with low size"
        ''' <summary>Το παλιό όνομα (έως 2.2): μετατρέπεται στο νέο.</summary>
        Public Const LegacyName As String = "Quality with low size"

        Public Function BestName(greek As Boolean) As String
            Return If(greek, "Καλύτερη ποιότητα με μικρό μέγεθος", HandBrakeDefaultName)
        End Function

        Public Function BestDvName(greek As Boolean) As String
            Return BestName(greek) & " (Dolby Vision)"
        End Function

        ''' <summary>Το preset HandBrake του χρήστη "Quality with low size", μεταφρασμένο σε ffmpeg.</summary>
        Public Function QualityWithLowSize(Optional greek As Boolean = False) As Preset
            Return New Preset With {
                .Name = BestName(greek), .BuiltIn = True,
                .Description = "HandBrake: H.265 10-bit NVENC, CQ 32, ≤1080p",
                .Container = "mp4", .VideoCodec = VideoCodecKind.H265, .TenBit = True, .Hardware = HardwareKind.Nvidia,
                .Quality = 28, .Speed = 4, .MaxWidth = 1920, .MaxHeight = 1080, .AllowUpscale = False,
                .Deinterlace = DeinterlaceMode.Auto, .AutoCrop = True,
                .AudioCodec = AudioCodecKind.AAC, .AudioBitrateKbps = 160, .AudioChannels = 2, .AudioCopyIfSame = False,
                .AudioTracks = TrackSelection.First, .SubtitleTracks = TrackSelection.None,
                .KeepChapters = True, .KeepMetadata = True, .WebOptimized = False
            }
        End Function

        ''' <summary>Το ίδιο με Dolby Vision: x265 στον επεξεργαστή (η κάρτα γραφικών δεν γράφει Dolby Vision).</summary>
        Public Function QualityWithLowSizeDv(Optional greek As Boolean = False) As Preset
            Dim p = QualityWithLowSize(greek)
            p.Name = BestDvName(greek)
            p.Description = "H.265 10-bit x265 (CPU) + Dolby Vision, ≤1080p"
            p.Hardware = HardwareKind.Cpu
            p.KeepDolbyVision = True
            ' Το Dolby Vision θέλει την εικόνα χωρίς αλλαγές μεγέθους/περικοπής.
            p.AutoCrop = False
            p.MaxWidth = 0 : p.MaxHeight = 0
            Return p
        End Function

        ''' <summary>
        ''' Το όνομα ενός ενσωματωμένου preset στη γλώσσα που ζητείται, από όνομα σε οποιαδήποτε γλώσσα (ή το παλιό όνομα).
        ''' Nothing αν δεν είναι ενσωματωμένο.
        ''' </summary>
        Public Function CanonicalName(name As String, greek As Boolean) As String
            If String.IsNullOrWhiteSpace(name) Then Return Nothing
            Dim n = name.Trim()
            If String.Equals(n, LegacyName, StringComparison.OrdinalIgnoreCase) Then Return BestName(greek)
            If String.Equals(n, LegacyName & " (Dolby Vision)", StringComparison.OrdinalIgnoreCase) Then Return BestDvName(greek)
            Dim el = All(True), en = All(False), cur = All(greek)
            For i = 0 To el.Count - 1
                If String.Equals(n, el(i).Name, StringComparison.OrdinalIgnoreCase) OrElse String.Equals(n, en(i).Name, StringComparison.OrdinalIgnoreCase) Then Return cur(i).Name
            Next
            Return Nothing
        End Function

        Public Function All(greek As Boolean) As List(Of Preset)
            Dim T = Function(el As String, en As String) If(greek, el, en)
            Dim list As New List(Of Preset) From {
                QualityWithLowSize(greek),
                New Preset With {.Name = T("MP4 H.264 (συμβατό παντού)", "MP4 H.264 (plays everywhere)"), .BuiltIn = True,
                    .Container = "mp4", .VideoCodec = VideoCodecKind.H264, .Quality = 21, .Speed = 4,
                    .AudioCodec = AudioCodecKind.AAC, .AudioBitrateKbps = 160, .AudioCopyIfSame = True, .AudioTracks = TrackSelection.All},
                New Preset With {.Name = T("MP4 H.265/HEVC (μικρό αρχείο)", "MP4 H.265/HEVC (small file)"), .BuiltIn = True,
                    .Container = "mp4", .VideoCodec = VideoCodecKind.H265, .Quality = 26, .Speed = 4,
                    .AudioCodec = AudioCodecKind.AAC, .AudioBitrateKbps = 160, .AudioCopyIfSame = True, .AudioTracks = TrackSelection.All},
                New Preset With {.Name = T("MKV AV1 (το μικρότερο αρχείο)", "MKV AV1 (smallest file)"), .BuiltIn = True,
                    .Container = "mkv", .VideoCodec = VideoCodecKind.AV1, .TenBit = True, .Quality = 28, .Speed = 4,
                    .AudioCodec = AudioCodecKind.Opus, .AudioBitrateKbps = 128, .AudioCopyIfSame = True,
                    .AudioTracks = TrackSelection.All, .SubtitleTracks = TrackSelection.All},
                New Preset With {.Name = "WebM VP9", .BuiltIn = True,
                    .Container = "webm", .VideoCodec = VideoCodecKind.VP9, .Hardware = HardwareKind.Cpu, .Quality = 26, .Speed = 4,
                    .AudioCodec = AudioCodecKind.Opus, .AudioBitrateKbps = 128, .AudioCopyIfSame = True},
                New Preset With {.Name = T("Για κινητό (720p)", "For phones (720p)"), .BuiltIn = True,
                    .Container = "mp4", .VideoCodec = VideoCodecKind.H264, .Quality = 23, .Speed = 4,
                    .MaxWidth = 1280, .MaxHeight = 720, .AudioCodec = AudioCodecKind.AAC, .AudioBitrateKbps = 128},
                New Preset With {.Name = T("Για WhatsApp (<16MB)", "For WhatsApp (<16MB)"), .BuiltIn = True,
                    .Container = "mp4", .VideoCodec = VideoCodecKind.H264, .Quality = 23, .Speed = 4,
                    .MaxWidth = 1280, .MaxHeight = 720, .TargetSizeMB = 15.5,
                    .AudioCodec = AudioCodecKind.AAC, .AudioBitrateKbps = 96},
                New Preset With {.Name = T("Μόνο ήχος MP3", "Audio only MP3"), .BuiltIn = True,
                    .Container = "mp3", .VideoCodec = VideoCodecKind.None, .AudioCodec = AudioCodecKind.MP3, .AudioBitrateKbps = 192,
                    .AudioChannels = 0, .KeepChapters = False, .WebOptimized = False},
                New Preset With {.Name = T("Μόνο ήχος AAC (M4A)", "Audio only AAC (M4A)"), .BuiltIn = True,
                    .Container = "m4a", .VideoCodec = VideoCodecKind.None, .AudioCodec = AudioCodecKind.AAC, .AudioBitrateKbps = 192,
                    .AudioChannels = 0, .AudioCopyIfSame = True, .KeepChapters = False},
                New Preset With {.Name = T("Αλλαγή σε MP4 (χωρίς re-encode)", "Remux to MP4 (no re-encode)"), .BuiltIn = True,
                    .Container = "mp4", .VideoCodec = VideoCodecKind.Copy, .AudioCodec = AudioCodecKind.Copy,
                    .AudioTracks = TrackSelection.All, .AudioChannels = 0},
                New Preset With {.Name = T("Αλλαγή σε MKV (χωρίς re-encode)", "Remux to MKV (no re-encode)"), .BuiltIn = True,
                    .Container = "mkv", .VideoCodec = VideoCodecKind.Copy, .AudioCodec = AudioCodecKind.Copy,
                    .AudioTracks = TrackSelection.All, .SubtitleTracks = TrackSelection.All, .AudioChannels = 0, .WebOptimized = False}
            }
            list.Add(QualityWithLowSizeDv(greek))
            Return list
        End Function

    End Module

End Namespace
