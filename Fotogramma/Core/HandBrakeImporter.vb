Option Strict On
Imports System.Globalization
Imports System.Text.Json

Namespace Core

    Public Class ImportResult
        Public Property Preset As Preset
        ''' <summary>Ρυθμίσεις που δεν μεταφέρθηκαν ακριβώς (κλειδιά Loc ή ονόματα ρυθμίσεων).</summary>
        Public Property Warnings As New List(Of String)
    End Class

    ''' <summary>Μετατρέπει presets του HandBrake (Presets → Export, .json) σε presets του Fotogramma.</summary>
    Public Module HandBrakeImporter

        Public Function Import(json As String) As List(Of ImportResult)
            Dim results As New List(Of ImportResult)
            Using doc = JsonDocument.Parse(json, New JsonDocumentOptions With {.AllowTrailingCommas = True, .CommentHandling = JsonCommentHandling.Skip})
                Dim root = doc.RootElement
                Dim list As JsonElement
                If root.ValueKind = JsonValueKind.Object AndAlso root.TryGetProperty("PresetList", list) Then
                    Walk(list, results)
                ElseIf root.ValueKind = JsonValueKind.Array Then
                    Walk(root, results)
                ElseIf root.ValueKind = JsonValueKind.Object AndAlso root.TryGetProperty("PresetName", Nothing) Then
                    results.Add(ImportOne(root))
                End If
            End Using
            Return results
        End Function

        Private Sub Walk(arr As JsonElement, results As List(Of ImportResult))
            If arr.ValueKind <> JsonValueKind.Array Then Return
            For Each item In arr.EnumerateArray()
                If item.ValueKind <> JsonValueKind.Object Then Continue For
                If GetBool(item, "Folder") Then
                    Dim children As JsonElement
                    If item.TryGetProperty("ChildrenArray", children) Then Walk(children, results)
                Else
                    results.Add(ImportOne(item))
                End If
            Next
        End Sub

        Public Function ImportOne(e As JsonElement) As ImportResult
            Dim r As New ImportResult
            Dim w = r.Warnings
            Dim p As New Preset With {.BuiltIn = False}
            r.Preset = p
            p.Name = GetStr(e, "PresetName", "HandBrake")
            p.Description = "HandBrake: " & GetStr(e, "PresetDescription", "")

            ' Container
            Select Case GetStr(e, "FileFormat", "av_mp4")
                Case "av_mkv" : p.Container = "mkv"
                Case "av_webm" : p.Container = "webm"
                Case Else : p.Container = "mp4"
            End Select
            p.WebOptimized = GetBool(e, "Optimize")

            ' Video encoder
            Dim enc = GetStr(e, "VideoEncoder", "x264").ToLowerInvariant()
            p.TenBit = enc.Contains("10bit") OrElse enc.Contains("12bit")
            If enc.Contains("12bit") Then w.Add("warn.hb.12bit")
            If enc.StartsWith("nvenc") Then
                p.Hardware = HardwareKind.Nvidia
            ElseIf enc.StartsWith("vce") OrElse enc.StartsWith("amf") Then
                p.Hardware = HardwareKind.Amd
            ElseIf enc.StartsWith("qsv") Then
                p.Hardware = HardwareKind.Intel
            ElseIf enc.StartsWith("mf_") Then
                p.Hardware = HardwareKind.Auto
                w.Add("warn.hb.mf")
            Else
                p.Hardware = HardwareKind.Cpu
            End If
            If enc.Contains("h265") OrElse enc.Contains("x265") OrElse enc.Contains("hevc") Then
                p.VideoCodec = VideoCodecKind.H265
            ElseIf enc.Contains("av1") Then
                p.VideoCodec = VideoCodecKind.AV1
            ElseIf enc.Contains("vp9") Then
                p.VideoCodec = VideoCodecKind.VP9
                p.Hardware = HardwareKind.Cpu
            ElseIf enc.Contains("h264") OrElse enc.Contains("x264") Then
                p.VideoCodec = VideoCodecKind.H264
            Else
                p.VideoCodec = VideoCodecKind.H264
                w.Add("warn.hb.encoder:" & enc)
            End If

            ' Ποιότητα: 2 = σταθερή ποιότητα, 1 = μέσος ρυθμός bit
            Dim qType = CInt(GetNum(e, "VideoQualityType", 2))
            If qType = 1 Then
                p.VideoBitrateKbps = CInt(GetNum(e, "VideoAvgBitrate", 0))
                If p.VideoBitrateKbps <= 0 Then p.VideoBitrateKbps = 2500
            Else
                Dim native = GetNum(e, "VideoQualitySlider", 22)
                p.Quality = CInt(Math.Round(native)) - Encoders.QualityOffset(p.VideoCodec, If(p.Hardware = HardwareKind.Auto, HardwareKind.Cpu, p.Hardware))
                p.Quality = Math.Max(0, Math.Min(51, p.Quality))
            End If
            If GetBool(e, "VideoMultiPass") Then w.Add("warn.hb.multipass")
            If GetStr(e, "VideoOptionExtra", "") <> "" Then w.Add("warn.hb.extraopts")
            p.Speed = SpeedFromName(GetStr(e, "VideoPreset", "medium"))

            ' Εικόνα
            If GetBool(e, "PictureUseMaximumSize", True) OrElse GetNum(e, "PictureWidth", 0) > 0 Then
                p.MaxWidth = CInt(GetNum(e, "PictureWidth", 0))
                p.MaxHeight = CInt(GetNum(e, "PictureHeight", 0))
            End If
            Dim fw = CInt(GetNum(e, "PictureForceWidth", 0)), fh = CInt(GetNum(e, "PictureForceHeight", 0))
            If fw > 0 Then p.MaxWidth = fw
            If fh > 0 Then p.MaxHeight = fh
            p.AllowUpscale = GetBool(e, "PictureAllowUpscaling")
            ' PictureCropMode: 0 αυτόματο, 1 συντηρητικό, 2 κανένα, 3 προσαρμοσμένο
            Select Case CInt(GetNum(e, "PictureCropMode", 2))
                Case 0, 1 : p.AutoCrop = True
                Case 3
                    If GetNum(e, "PictureTopCrop", 0) + GetNum(e, "PictureBottomCrop", 0) + GetNum(e, "PictureLeftCrop", 0) + GetNum(e, "PictureRightCrop", 0) > 0 Then
                        w.Add("warn.hb.customcrop")
                    End If
            End Select
            If GetStr(e, "PicturePadMode", "none") <> "none" Then w.Add("warn.hb.pad")

            Select Case GetStr(e, "PictureDeinterlaceFilter", "off")
                Case "decomb"
                    p.Deinterlace = DeinterlaceMode.Auto
                Case "yadif", "bwdif"
                    p.Deinterlace = If(GetStr(e, "PictureDeinterlacePreset", "default") = "bob" OrElse GetStr(e, "PictureCombDetectPreset", "off") <> "off", DeinterlaceMode.Auto, DeinterlaceMode.Always)
                Case Else
                    p.Deinterlace = DeinterlaceMode.Off
            End Select
            If GetStr(e, "PictureDetelecine", "off") <> "off" Then w.Add("warn.hb.detelecine")
            If GetStr(e, "PictureDenoiseFilter", "off") <> "off" Then
                p.Denoise = True
                w.Add("warn.hb.denoise")
            End If
            If GetStr(e, "PictureSharpenFilter", "off") <> "off" Then
                p.Sharpen = True
                w.Add("warn.hb.sharpen")
            End If
            If GetStr(e, "PictureDeblockPreset", "off") <> "off" Then w.Add("warn.hb.deblock")
            If GetStr(e, "PictureChromaSmoothPreset", "off") <> "off" Then w.Add("warn.hb.chromasmooth")
            If GetStr(e, "PictureColorspacePreset", "off") <> "off" Then w.Add("warn.hb.colorspace")
            p.Grayscale = GetBool(e, "VideoGrayScale")

            ' Ρυθμός καρέ
            Dim fr = GetStr(e, "VideoFramerate", "auto")
            Dim frv As Double
            If fr <> "auto" AndAlso Double.TryParse(fr, NumberStyles.Float, CultureInfo.InvariantCulture, frv) AndAlso frv > 0 Then
                p.Fps = frv
            End If
            Dim mode = GetStr(e, "VideoFramerateMode", "vfr")
            p.ConstantFrameRate = mode = "cfr"
            If mode = "pfr" Then w.Add("warn.hb.pfr")

            ' Ήχος
            Dim audioList As JsonElement
            Dim first As JsonElement = Nothing
            Dim hasAudio = e.TryGetProperty("AudioList", audioList) AndAlso audioList.ValueKind = JsonValueKind.Array AndAlso audioList.GetArrayLength() > 0
            If hasAudio Then
                first = audioList(0)
                If audioList.GetArrayLength() > 1 Then w.Add("warn.hb.multiaudio")
                Dim aenc = GetStr(first, "AudioEncoder", "av_aac").ToLowerInvariant()
                p.AudioCodec = AudioFromName(aenc, p, w, e)
                p.AudioBitrateKbps = CInt(GetNum(first, "AudioBitrate", 160))
                If p.AudioBitrateKbps <= 0 Then p.AudioBitrateKbps = 160
                Select Case GetStr(first, "AudioMixdown", "stereo").ToLowerInvariant()
                    Case "mono", "left_only", "right_only" : p.AudioChannels = 1
                    Case "stereo", "dpl1", "dpl2" : p.AudioChannels = 2
                    Case "5point1", "5_2_lfe" : p.AudioChannels = 6
                    Case "6point1" : p.AudioChannels = 7
                    Case "7point1" : p.AudioChannels = 8
                    Case Else : p.AudioChannels = 0
                End Select
                If GetNum(first, "AudioTrackGainSlider", 0) <> 0 Then w.Add("warn.hb.gain")
            Else
                p.AudioCodec = AudioCodecKind.None
            End If
            Select Case GetStr(e, "AudioTrackSelectionBehavior", "first")
                Case "none" : p.AudioTracks = TrackSelection.None
                Case "all" : p.AudioTracks = TrackSelection.All
                Case Else : p.AudioTracks = TrackSelection.First
            End Select
            If p.AudioTracks = TrackSelection.None Then p.AudioCodec = AudioCodecKind.None

            ' Υπότιτλοι
            Select Case GetStr(e, "SubtitleTrackSelectionBehavior", "none")
                Case "first" : p.SubtitleTracks = TrackSelection.First
                Case "all" : p.SubtitleTracks = TrackSelection.All
                Case Else : p.SubtitleTracks = TrackSelection.None
            End Select
            If GetStr(e, "SubtitleBurnBehavior", "none") <> "none" AndAlso p.SubtitleTracks <> TrackSelection.None Then w.Add("warn.hb.burn")

            ' Dolby Vision passthru: μόνο με x265 (CPU). Με NVENC κρατιέται το HDR χωρίς τα μεταδεδομένα Dolby Vision.
            Dim dyn = GetStr(e, "VideoPasshtruHDRDynamicMetadata", GetStr(e, "VideoPassthruHDRDynamicMetadata", "")).ToLowerInvariant()
            If (dyn.Contains("all") OrElse dyn.Contains("dovi") OrElse dyn.Contains("dolby")) AndAlso p.Hardware = HardwareKind.Cpu AndAlso p.VideoCodec = VideoCodecKind.H265 Then
                p.KeepDolbyVision = True
            End If
            p.KeepChapters = GetBool(e, "ChapterMarkers", True)
            p.KeepMetadata = GetBool(e, "MetadataPassthru", True)

            If p.Container = "webm" AndAlso p.AudioCodec <> AudioCodecKind.Opus AndAlso p.AudioCodec <> AudioCodecKind.None Then p.AudioCodec = AudioCodecKind.Opus
            Return r
        End Function

        Private Function AudioFromName(aenc As String, p As Preset, w As List(Of String), e As JsonElement) As AudioCodecKind
            If aenc.StartsWith("copy") Then
                ' "copy" = auto passthru, "copy:aac" = αντιγραφή συγκεκριμένου
                If aenc.Contains(":") Then
                    p.AudioCopyIfSame = True
                    Dim fb = GetStr(e, "AudioEncoderFallback", "av_aac").ToLowerInvariant()
                    Dim target = aenc.Substring(aenc.IndexOf(":"c) + 1)
                    Dim k = AudioFromName(target, p, w, e)
                    If k = AudioCodecKind.Copy Then k = AudioFromName(fb, p, w, e)
                    Return k
                End If
                Return AudioCodecKind.Copy
            End If
            If aenc.Contains("aac") Then Return AudioCodecKind.AAC
            If aenc.Contains("mp3") Then Return AudioCodecKind.MP3
            If aenc.Contains("opus") Then Return AudioCodecKind.Opus
            If aenc.Contains("eac3") OrElse aenc.Contains("ac3") Then Return AudioCodecKind.AC3
            If aenc.Contains("flac") Then Return AudioCodecKind.FLAC
            If aenc.Contains("vorbis") Then
                w.Add("warn.hb.vorbis")
                Return AudioCodecKind.Opus
            End If
            w.Add("warn.hb.audio:" & aenc)
            Return AudioCodecKind.AAC
        End Function

        Public Function SpeedFromName(name As String) As Integer
            Dim n = If(name, "").Trim().ToLowerInvariant()
            Select Case n
                Case "ultrafast", "superfast", "fastest", "speed", "p1" : Return 1
                Case "veryfast", "faster", "p2" : Return 2
                Case "fast", "p3" : Return 3
                Case "medium", "balanced", "p4", "" : Return 4
                Case "slow", "quality", "p5" : Return 5
                Case "slower", "p6" : Return 6
                Case "veryslow", "slowest", "placebo", "p7" : Return 7
            End Select
            ' SVT-AV1: αριθμός 0..13 (0 = πιο αργό)
            Dim v As Integer
            If Integer.TryParse(n, v) Then
                If v >= 12 Then Return 1
                If v >= 10 Then Return 2
                If v = 9 Then Return 3
                If v >= 7 Then Return 4
                If v = 6 Then Return 5
                If v = 5 Then Return 6
                Return 7
            End If
            Return 4
        End Function

        Private Function GetStr(e As JsonElement, name As String, def As String) As String
            Dim v As JsonElement
            If e.TryGetProperty(name, v) Then
                If v.ValueKind = JsonValueKind.String Then Return v.GetString()
                If v.ValueKind = JsonValueKind.Number Then Return v.GetRawText()
            End If
            Return def
        End Function

        Private Function GetNum(e As JsonElement, name As String, def As Double) As Double
            Dim v As JsonElement
            If e.TryGetProperty(name, v) Then
                If v.ValueKind = JsonValueKind.Number Then Return v.GetDouble()
                Dim d As Double
                If v.ValueKind = JsonValueKind.String AndAlso Double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, d) Then Return d
            End If
            Return def
        End Function

        Private Function GetBool(e As JsonElement, name As String, Optional def As Boolean = False) As Boolean
            Dim v As JsonElement
            If e.TryGetProperty(name, v) Then
                If v.ValueKind = JsonValueKind.True Then Return True
                If v.ValueKind = JsonValueKind.False Then Return False
                If v.ValueKind = JsonValueKind.Number Then Return v.GetDouble() <> 0
            End If
            Return def
        End Function

    End Module

End Namespace
