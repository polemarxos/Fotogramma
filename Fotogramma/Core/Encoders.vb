Option Strict On
Imports System.Globalization

Namespace Core

    ''' <summary>Αντιστοίχιση codec + hardware σε encoder του ffmpeg και στις παραμέτρους του.</summary>
    Public Module Encoders

        Public Function EncoderName(codec As VideoCodecKind, hw As HardwareKind) As String
            Select Case codec
                Case VideoCodecKind.H264
                    Select Case hw
                        Case HardwareKind.Nvidia : Return "h264_nvenc"
                        Case HardwareKind.Amd : Return "h264_amf"
                        Case HardwareKind.Intel : Return "h264_qsv"
                        Case Else : Return "libx264"
                    End Select
                Case VideoCodecKind.H265
                    Select Case hw
                        Case HardwareKind.Nvidia : Return "hevc_nvenc"
                        Case HardwareKind.Amd : Return "hevc_amf"
                        Case HardwareKind.Intel : Return "hevc_qsv"
                        Case Else : Return "libx265"
                    End Select
                Case VideoCodecKind.AV1
                    Select Case hw
                        Case HardwareKind.Nvidia : Return "av1_nvenc"
                        Case HardwareKind.Amd : Return "av1_amf"
                        Case HardwareKind.Intel : Return "av1_qsv"
                        Case Else : Return "libsvtav1"
                    End Select
                Case VideoCodecKind.VP9
                    Return "libvpx-vp9"
                Case VideoCodecKind.Copy
                    Return "copy"
            End Select
            Return ""
        End Function

        ''' <summary>
        ''' Διαφορά της κλίμακας ποιότητας του encoder από την εσωτερική (CRF x264/x265).
        ''' Π.χ. NVENC CQ 32 ≈ CRF 28 του x265.
        ''' </summary>
        Public Function QualityOffset(codec As VideoCodecKind, hw As HardwareKind) As Integer
            Select Case hw
                Case HardwareKind.Nvidia : Return 4
                Case HardwareKind.Amd, HardwareKind.Intel : Return 2
            End Select
            If codec = VideoCodecKind.AV1 OrElse codec = VideoCodecKind.VP9 Then Return 6
            Return 0
        End Function

        Public Function NativeQuality(p As Preset, hw As HardwareKind) As Integer
            Dim q = p.Quality + QualityOffset(p.VideoCodec, hw)
            Dim max = If(hw = HardwareKind.Cpu AndAlso (p.VideoCodec = VideoCodecKind.AV1 OrElse p.VideoCodec = VideoCodecKind.VP9), 63, 51)
            Return Math.Max(0, Math.Min(max, q))
        End Function

        Private ReadOnly X26xSpeeds As String() = {"ultrafast", "veryfast", "faster", "medium", "slow", "slower", "veryslow"}
        Private ReadOnly QsvSpeeds As String() = {"veryfast", "veryfast", "faster", "medium", "slow", "slower", "veryslow"}
        Private ReadOnly SvtSpeeds As Integer() = {12, 10, 9, 8, 6, 5, 4}
        Private ReadOnly VpxCpuUsed As Integer() = {5, 4, 3, 2, 2, 1, 0}

        ''' <summary>Τα ορίσματα του encoder (χωρίς φίλτρα/ήχο).</summary>
        Public Function VideoArgs(p As Preset, hw As HardwareKind, targetKbps As Integer) As List(Of String)
            Dim a As New List(Of String)
            Dim enc = EncoderName(p.VideoCodec, hw)
            a.AddRange({"-c:v", enc})
            If enc = "copy" Then Return a
            Dim s = Math.Max(1, Math.Min(7, p.Speed)) - 1
            Dim q = NativeQuality(p, hw).ToString(CultureInfo.InvariantCulture)
            Dim kbps = If(targetKbps > 0, targetKbps, p.VideoBitrateKbps)
            Dim tenBit = p.TenBit AndAlso (p.VideoCodec <> VideoCodecKind.H264 OrElse hw = HardwareKind.Cpu)
            Dim br = kbps.ToString(CultureInfo.InvariantCulture) & "k"

            Select Case hw
                Case HardwareKind.Nvidia
                    a.AddRange({"-preset", "p" & (s + 1).ToString(CultureInfo.InvariantCulture)})
                    If kbps > 0 Then
                        a.AddRange({"-rc", "vbr", "-b:v", br, "-maxrate", (kbps * 3 \ 2).ToString(CultureInfo.InvariantCulture) & "k", "-bufsize", (kbps * 2).ToString(CultureInfo.InvariantCulture) & "k"})
                    Else
                        a.AddRange({"-rc", "vbr", "-cq", q, "-b:v", "0"})
                    End If
                    If tenBit Then
                        If p.VideoCodec = VideoCodecKind.H265 Then a.AddRange({"-profile:v", "main10"})
                        a.AddRange({"-pix_fmt", "p010le"})
                    Else
                        a.AddRange({"-pix_fmt", "yuv420p"})
                    End If
                Case HardwareKind.Amd
                    a.AddRange({"-quality", If(s <= 2, "speed", If(s = 3, "balanced", "quality"))})
                    If kbps > 0 Then
                        a.AddRange({"-rc", "vbr_peak", "-b:v", br})
                    Else
                        a.AddRange({"-rc", "cqp", "-qp_i", q, "-qp_p", q})
                        If p.VideoCodec <> VideoCodecKind.AV1 Then a.AddRange({"-qp_b", q})
                    End If
                    If tenBit Then
                        If p.VideoCodec = VideoCodecKind.H265 Then a.AddRange({"-profile:v", "main10"})
                        a.AddRange({"-pix_fmt", "p010le"})
                    Else
                        a.AddRange({"-pix_fmt", "yuv420p"})
                    End If
                Case HardwareKind.Intel
                    a.AddRange({"-preset", QsvSpeeds(s)})
                    If kbps > 0 Then
                        a.AddRange({"-b:v", br})
                    Else
                        a.AddRange({"-global_quality", q})
                    End If
                    If tenBit Then
                        If p.VideoCodec = VideoCodecKind.H265 Then a.AddRange({"-profile:v", "main10"})
                        a.AddRange({"-pix_fmt", "p010le"})
                    Else
                        a.AddRange({"-pix_fmt", "nv12"})
                    End If
                Case Else
                    Select Case p.VideoCodec
                        Case VideoCodecKind.H264, VideoCodecKind.H265
                            a.AddRange({"-preset", X26xSpeeds(s)})
                            If kbps > 0 Then a.AddRange({"-b:v", br}) Else a.AddRange({"-crf", q})
                            If p.VideoCodec = VideoCodecKind.H265 Then a.AddRange({"-x265-params", "log-level=error"})
                        Case VideoCodecKind.AV1
                            a.AddRange({"-preset", SvtSpeeds(s).ToString(CultureInfo.InvariantCulture)})
                            If kbps > 0 Then a.AddRange({"-b:v", br}) Else a.AddRange({"-crf", q})
                        Case VideoCodecKind.VP9
                            a.AddRange({"-deadline", "good", "-cpu-used", VpxCpuUsed(s).ToString(CultureInfo.InvariantCulture), "-row-mt", "1"})
                            If kbps > 0 Then a.AddRange({"-b:v", br}) Else a.AddRange({"-crf", q, "-b:v", "0"})
                    End Select
                    a.AddRange({"-pix_fmt", If(tenBit, "yuv420p10le", "yuv420p")})
            End Select
            Return a
        End Function

        ''' <summary>
        ''' Επιλέγει hardware για το preset με βάση τους διαθέσιμους encoders.
        ''' Αν το ζητούμενο δεν υπάρχει, πέφτει σε CPU (και δηλώνει fellBack).
        ''' </summary>
        Public Function ResolveHardware(codec As VideoCodecKind, wanted As HardwareKind, available As ICollection(Of String), ByRef fellBack As Boolean) As HardwareKind
            fellBack = False
            If codec = VideoCodecKind.VP9 OrElse codec = VideoCodecKind.Copy OrElse codec = VideoCodecKind.None Then Return HardwareKind.Cpu
            If wanted = HardwareKind.Cpu Then Return HardwareKind.Cpu
            If wanted = HardwareKind.Auto Then
                For Each hw In {HardwareKind.Nvidia, HardwareKind.Amd, HardwareKind.Intel}
                    If available IsNot Nothing AndAlso available.Contains(EncoderName(codec, hw)) Then Return hw
                Next
                Return HardwareKind.Cpu
            End If
            If available IsNot Nothing AndAlso available.Contains(EncoderName(codec, wanted)) Then Return wanted
            fellBack = True
            Return HardwareKind.Cpu
        End Function

        ''' <summary>Encoders που δοκιμάζονται για ύπαρξη GPU.</summary>
        Public ReadOnly HardwareEncoders As String() = {
            "h264_nvenc", "hevc_nvenc", "av1_nvenc",
            "h264_amf", "hevc_amf", "av1_amf",
            "h264_qsv", "hevc_qsv", "av1_qsv"}

    End Module

End Namespace
