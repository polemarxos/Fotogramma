Option Strict On
Imports System.IO
Imports System.Text
Imports Fotogramma.Core
Imports Xunit

Public Class TimeUtilTests

    <Theory>
    <InlineData("1:02:03.5", 3723.5)>
    <InlineData("02:03", 123.0)>
    <InlineData("123,5", 123.5)>
    <InlineData("0", 0.0)>
    Public Sub Parses(text As String, expected As Double)
        Dim v As Double
        Assert.True(TimeUtil.TryParse(text, v))
        Assert.Equal(expected, v, 3)
    End Sub

    <Theory>
    <InlineData("")>
    <InlineData("abc")>
    <InlineData("1:75")>
    <InlineData("1.5:20")>
    <InlineData("-3")>
    Public Sub RejectsBadInput(text As String)
        Dim v As Double
        Assert.False(TimeUtil.TryParse(text, v))
    End Sub

    <Fact>
    Public Sub Displays()
        Assert.Equal("01:05.2", TimeUtil.ToDisplay(65.25))
        Assert.Equal("1:00:00.0", TimeUtil.ToDisplay(3600))
        Assert.Equal("00:00", TimeUtil.ToDisplay(Double.NaN, False))
        Assert.Equal("1.5", TimeUtil.ToFfmpeg(1.5))
    End Sub
End Class

Public Class MediaInfoTests

    Private Const Json As String = "{""streams"":[" &
        "{""index"":0,""codec_type"":""video"",""codec_name"":""mjpeg"",""width"":300,""height"":300,""disposition"":{""attached_pic"":1}}," &
        "{""index"":1,""codec_type"":""video"",""codec_name"":""h264"",""width"":1920,""height"":1080,""avg_frame_rate"":""30000/1001"",""field_order"":""tt""," &
        """side_data_list"":[{""rotation"":-90}]}," &
        "{""index"":2,""codec_type"":""audio"",""codec_name"":""aac"",""channels"":2,""tags"":{""language"":""ell""}}," &
        "{""index"":3,""codec_type"":""subtitle"",""codec_name"":""hdmv_pgs_subtitle""}]," &
        """format"":{""duration"":""12.5""}}"

    <Fact>
    Public Sub ParsesFfprobe()
        Dim m = MediaInfo.ParseFfprobeJson(Json, "a.mp4")
        Assert.Equal(12.5, m.Duration, 3)
        Assert.Equal("h264", m.VideoCodec)
        Assert.Equal(1920, m.Width)
        Assert.Equal(1080, m.DisplayWidth)
        Assert.Equal(1920, m.DisplayHeight)
        Assert.Equal(29.97, m.Fps, 2)
        Assert.True(m.Interlaced)
        Assert.True(m.HasVideo)
        Assert.True(m.HasAudio)
        Assert.Equal("aac", m.AudioCodec)
        Assert.Equal("ell", m.Streams(2).Language)
        Assert.Equal({"hdmv_pgs_subtitle"}, m.SubtitleCodecs.ToArray())
    End Sub
End Class

Public Class HandBrakeTests

    Private Shared Function UserPresetJson() As String
        Return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "Best_Quality_with_Low_Size.json"))
    End Function

    <Fact>
    Public Sub ImportsUsersPreset()
        Dim r = HandBrakeImporter.Import(UserPresetJson())
        Assert.Single(r)
        Dim p = r(0).Preset
        Assert.Equal("Quality with low size", p.Name)
        Assert.Equal("mp4", p.Container)
        Assert.Equal(VideoCodecKind.H265, p.VideoCodec)
        Assert.True(p.TenBit)
        Assert.Equal(HardwareKind.Nvidia, p.Hardware)
        Assert.Equal(28, p.Quality)                         ' CQ 32 στο NVENC
        Assert.Equal(32, Encoders.NativeQuality(p, HardwareKind.Nvidia))
        Assert.Equal(4, p.Speed)                            ' medium → p4
        Assert.Equal(1920, p.MaxWidth)
        Assert.Equal(1080, p.MaxHeight)
        Assert.False(p.AllowUpscale)
        Assert.Equal(DeinterlaceMode.Auto, p.Deinterlace)
        Assert.True(p.AutoCrop)
        Assert.False(p.ConstantFrameRate)
        Assert.Equal(0.0, p.Fps)
        Assert.Equal(AudioCodecKind.AAC, p.AudioCodec)
        Assert.Equal(160, p.AudioBitrateKbps)
        Assert.Equal(2, p.AudioChannels)
        Assert.False(p.AudioCopyIfSame)                    ' ο encoder είναι av_aac, όχι passthru
        Assert.Equal(TrackSelection.First, p.AudioTracks)
        Assert.Equal(TrackSelection.None, p.SubtitleTracks)
        Assert.True(p.KeepChapters)
        Assert.True(p.KeepMetadata)
        Assert.False(p.WebOptimized)
        Assert.Empty(r(0).Warnings)
        Assert.Empty(p.Validate())
    End Sub

    <Fact>
    Public Sub BuiltInDefaultMatchesImport()
        Dim imported = HandBrakeImporter.Import(UserPresetJson())(0).Preset
        Dim builtIn = BuiltInPresets.QualityWithLowSize()
        Assert.Equal("Best Quality with low size", builtIn.Name)
        Assert.Equal("Καλύτερη ποιότητα με μικρό μέγεθος", BuiltInPresets.QualityWithLowSize(True).Name)
        ' Όλα τα ονόματα σε οποιαδήποτε γλώσσα (και τα παλιά) αναγνωρίζονται
        Assert.Equal("Καλύτερη ποιότητα με μικρό μέγεθος", BuiltInPresets.CanonicalName("Quality with low size", True))
        Assert.Equal("Best Quality with low size (Dolby Vision)", BuiltInPresets.CanonicalName("Quality with low size (Dolby Vision)", False))
        Assert.Equal("Audio only MP3", BuiltInPresets.CanonicalName("Μόνο ήχος MP3", False))
        Assert.Null(BuiltInPresets.CanonicalName("Δικό μου", True))
        For Each prop In GetType(Preset).GetProperties().Where(Function(x) x.CanWrite AndAlso x.Name <> "BuiltIn" AndAlso x.Name <> "Description" AndAlso x.Name <> "Name")
            Assert.True(Equals(prop.GetValue(imported), prop.GetValue(builtIn)), prop.Name)
        Next
    End Sub

    <Fact>
    Public Sub ImportsFoldersAndWarns()
        Dim json = "{""PresetList"":[{""Folder"":true,""ChildrenArray"":[" &
            "{""PresetName"":""A"",""VideoEncoder"":""x264"",""VideoQualitySlider"":20,""VideoPreset"":""slow"",""FileFormat"":""av_mkv"",""PictureDenoiseFilter"":""nlmeans""," &
            """AudioList"":[{""AudioEncoder"":""copy:ac3"",""AudioBitrate"":448,""AudioMixdown"":""5point1""}],""AudioEncoderFallback"":""ac3""}," &
            "{""PresetName"":""B"",""VideoEncoder"":""svt_av1_10bit"",""VideoQualitySlider"":35,""VideoPreset"":""6"",""VideoQualityType"":2,""AudioList"":[]}]}]}"
        Dim r = HandBrakeImporter.Import(json)
        Assert.Equal(2, r.Count)
        Dim a = r(0).Preset
        Assert.Equal(VideoCodecKind.H264, a.VideoCodec)
        Assert.Equal(HardwareKind.Cpu, a.Hardware)
        Assert.Equal(20, a.Quality)
        Assert.Equal(5, a.Speed)
        Assert.Equal("mkv", a.Container)
        Assert.Equal(AudioCodecKind.AC3, a.AudioCodec)
        Assert.True(a.AudioCopyIfSame)
        Assert.Equal(6, a.AudioChannels)
        Assert.True(a.Denoise)
        Assert.Contains("warn.hb.denoise", r(0).Warnings)
        Dim b = r(1).Preset
        Assert.Equal(VideoCodecKind.AV1, b.VideoCodec)
        Assert.True(b.TenBit)
        Assert.Equal(29, b.Quality)                         ' 35 στην κλίμακα του SVT-AV1
        Assert.Equal(5, b.Speed)
        Assert.Equal(AudioCodecKind.None, b.AudioCodec)
        For Each w In r.SelectMany(Function(x) x.Warnings)
            Dim key = If(w.Contains(":"), w.Substring(0, w.IndexOf(":"c)), w)
            Assert.True(Loc.Has(key), key)
        Next
    End Sub
End Class

Public Class ConvertArgsTests

    Private Shared Function Info(w As Integer, h As Integer, Optional dur As Double = 60, Optional subs As String = Nothing) As MediaInfo
        Dim m As New MediaInfo With {.Path = "in.mkv", .Duration = dur, .Width = w, .Height = h, .VideoCodec = "h264", .AudioCodec = "aac"}
        m.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video", .Codec = "h264"})
        m.Streams.Add(New StreamInfo With {.Index = 1, .Kind = "audio", .Codec = "aac"})
        If subs IsNot Nothing Then m.Streams.Add(New StreamInfo With {.Index = 2, .Kind = "subtitle", .Codec = subs})
        Return m
    End Function

    Private Shared Function Joined(r As BuildResult) As String
        Return String.Join(" ", r.Args)
    End Function

    <Fact>
    Public Sub HandBrakePresetOnNvidia()
        Dim r = ConvertArgs.Build(Info(3840, 2160), BuiltInPresets.QualityWithLowSize(), "out.mp4", {"hevc_nvenc"}, "3840:1600:0:280")
        Dim s = Joined(r)
        Assert.Contains("-c:v hevc_nvenc", s)
        Assert.Contains("-preset p4", s)
        Assert.Contains("-rc vbr -cq 32 -b:v 0", s)
        Assert.Contains("-profile:v main10 -pix_fmt p010le", s)
        Assert.Contains("bwdif=mode=send_frame:parity=auto:deint=interlaced,crop=3840:1600:0:280,scale=w=1920:h=1080:force_original_aspect_ratio=decrease", s)
        Assert.Contains("-c:a aac -b:a 160k -ac 2", s)
        Assert.Contains("-map 0:a:0?", s)
        Assert.Contains("-tag:v hvc1", s)
        Assert.Contains("-fps_mode passthrough", s)
        Assert.Contains("-map_chapters 0", s)
        Assert.DoesNotContain("faststart", s)
        Assert.Equal(HardwareKind.Nvidia, r.UsedHardware)
        Assert.Empty(r.Notes)
        Assert.Equal("out.mp4", r.Args.Last())
    End Sub

    <Fact>
    Public Sub HandBrakePresetFallsBackToCpu()
        Dim r = ConvertArgs.Build(Info(1920, 1080), BuiltInPresets.QualityWithLowSize(), "out.mp4", New String() {})
        Dim s = Joined(r)
        Assert.Contains("-c:v libx265", s)
        Assert.Contains("-crf 28", s)
        Assert.Contains("-pix_fmt yuv420p10le", s)
        Assert.DoesNotContain("scale=", s)
        Assert.Contains("note.fallback", r.Notes)
    End Sub

    <Fact>
    Public Sub AutoPicksAvailableGpu()
        Dim p = BuiltInPresets.All(True)(1)   ' H.264 Auto
        Dim fb As Boolean
        Assert.Equal(HardwareKind.Amd, Encoders.ResolveHardware(p.VideoCodec, p.Hardware, {"h264_amf", "h264_qsv"}, fb))
        Assert.False(fb)
        Assert.Equal(HardwareKind.Cpu, Encoders.ResolveHardware(p.VideoCodec, p.Hardware, New String() {}, fb))
        Assert.False(fb)
    End Sub

    <Fact>
    Public Sub WhatsAppTargetsSize()
        Dim p = BuiltInPresets.All(True).First(Function(x) x.TargetSizeMB > 0)
        Dim r = ConvertArgs.Build(Info(1920, 1080, 60), p, "o.mp4", New String() {})
        Dim kbps = ConvertArgs.TargetVideoKbps(15.5, 60, 96)
        Assert.Contains("-b:v " & kbps.ToString() & "k", Joined(r))
        Assert.InRange(kbps, 1800, 2000)
        Assert.Contains("scale=w=1280:h=720", Joined(r))
        Assert.Equal(ConvertArgs.MinTargetKbps, ConvertArgs.TargetVideoKbps(15.5, 3600, 96))
    End Sub

    <Fact>
    Public Sub ImageSubtitlesSkippedInMp4KeptInMkv()
        Dim p = BuiltInPresets.All(True)(1).Clone()
        p.SubtitleTracks = TrackSelection.All
        Dim mp4 = ConvertArgs.Build(Info(1280, 720, 10, "hdmv_pgs_subtitle"), p, "o.mp4", New String() {})
        Assert.Contains("note.subs.skipped", mp4.Notes)
        Assert.Contains("-sn", mp4.Args)
        p.Container = "mkv"
        Dim mkv = ConvertArgs.Build(Info(1280, 720, 10, "hdmv_pgs_subtitle"), p, "o.mkv", New String() {})
        Assert.Contains("-c:s copy", Joined(mkv))
        Dim txt = ConvertArgs.Build(Info(1280, 720, 10, "subrip"), BuiltInPresets.All(True)(1).Clone().With(Sub(x) x.SubtitleTracks = TrackSelection.First), "o.mp4", New String() {})
        Assert.Contains("-c:s mov_text", Joined(txt))
    End Sub

    <Fact>
    Public Sub AudioCopyWhenSame()
        Dim p = BuiltInPresets.All(True)(1)
        Assert.Contains("-c:a copy", Joined(ConvertArgs.Build(Info(640, 360), p, "o.mp4", New String() {})))
    End Sub

    <Fact>
    Public Sub ScaleRules()
        Assert.Equal("", ConvertArgs.ScaleFilter(1280, 720, 1920, 1080, False))
        Assert.Equal("", ConvertArgs.ScaleFilter(1920, 800, 1920, 1080, True))
        Assert.StartsWith("scale=w=1920:h=1080", ConvertArgs.ScaleFilter(1280, 720, 1920, 1080, True))
        Assert.Equal("scale=w=-2:h=720", ConvertArgs.ScaleFilter(1920, 1080, 0, 720, False))
        Assert.Equal("", ConvertArgs.ScaleFilter(1920, 1080, 0, 0, False))
        ' Κάθετο βίντεο κινητού: το 1080p αφορά τη μικρή πλευρά
        Assert.Equal("", ConvertArgs.ScaleFilter(1080, 1920, 1920, 1080, False))
        Assert.StartsWith("scale=w=720:h=1280", ConvertArgs.ScaleFilter(1080, 1920, 1280, 720, False))
    End Sub

    <Fact>
    Public Sub CropDetectParsing()
        Dim log = "[Parsed_cropdetect_0] x1:0 ... crop=1920:800:0:140" & vbLf & "[Parsed_cropdetect_0] ... crop=1920:804:0:138" & vbLf
        Assert.Equal("1920:804:0:138", ConvertArgs.ParseCropDetect(log, 1920, 1080))
        Assert.Equal("", ConvertArgs.ParseCropDetect("crop=1916:1076:2:2", 1920, 1080))
        Assert.Equal("", ConvertArgs.ParseCropDetect("crop=200:100:0:0", 1920, 1080))
        Assert.Equal("", ConvertArgs.ParseCropDetect("nothing", 1920, 1080))
    End Sub

    <Fact>
    Public Sub AllBuiltInPresetsAreValid()
        For Each greek In {True, False}
            For Each p In BuiltInPresets.All(greek)
                Assert.Empty(p.Validate())
            Next
        Next
    End Sub

    <Fact>
    Public Sub ValidationCatchesBadCombos()
        Dim p As New Preset With {.Name = "x", .Container = "webm", .VideoCodec = VideoCodecKind.H264, .AudioCodec = AudioCodecKind.AAC}
        Dim e = p.Validate()
        Assert.Contains("err.webm.video", e)
        Assert.Contains("err.webm.audio", e)
        For Each k In e
            Assert.True(Loc.Has(k), k)
        Next
    End Sub

    <Fact>
    Public Sub EncoderArgsForEveryCombination()
        For Each codec In {VideoCodecKind.H264, VideoCodecKind.H265, VideoCodecKind.AV1, VideoCodecKind.VP9}
            For Each hw In {HardwareKind.Cpu, HardwareKind.Nvidia, HardwareKind.Amd, HardwareKind.Intel}
                For speed = 1 To 7
                    Dim p As New Preset With {.VideoCodec = codec, .Speed = speed, .TenBit = True, .Quality = 50}
                    Dim a = Encoders.VideoArgs(p, If(codec = VideoCodecKind.VP9, HardwareKind.Cpu, hw), 0)
                    Assert.True(a.Count >= 4)
                    Assert.Contains("-pix_fmt", a)
                Next
            Next
        Next
        Dim h264hw = Encoders.VideoArgs(New Preset With {.VideoCodec = VideoCodecKind.H264, .TenBit = True}, HardwareKind.Nvidia, 0)
        Assert.Contains("yuv420p", h264hw)   ' H.264 σε κάρτα γραφικών μένει 8-bit
    End Sub
End Class

Public Module PresetExt
    <Runtime.CompilerServices.Extension>
    Public Function [With](p As Preset, change As Action(Of Preset)) As Preset
        change(p)
        Return p
    End Function
End Module

Public Class EditPlanTests

    Private Shared Function Clip(Optional dur As Double = 100, Optional audio As Boolean = True, Optional path As String = "a.mp4") As EditClip
        Dim m As New MediaInfo With {.Path = path, .Duration = dur, .Width = 1920, .Height = 1080, .Fps = 25, .VideoCodec = "h264"}
        m.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video", .Codec = "h264"})
        If audio Then m.Streams.Add(New StreamInfo With {.Index = 1, .Kind = "audio", .Codec = "aac"})
        Return New EditClip With {.Info = m}
    End Function

    <Fact>
    Public Sub FastCutUsesCopy()
        Dim c = Clip()
        c.InPoint = 10 : c.OutPoint = 20
        Dim plan As New EditPlan
        plan.Clips.Add(c)
        Assert.True(plan.CanStreamCopy)
        Dim err As String = Nothing
        Dim r = plan.Build(BuiltInPresets.All(True)(1), "o.mp4", New String() {}, True, err)
        Assert.Null(err)
        Dim s = String.Join(" ", r.Args)
        Assert.Contains("-ss 10 -i a.mp4", s)
        Assert.Contains("-t 10", s)
        Assert.Contains("-c copy", s)
    End Sub

    <Fact>
    Public Sub FastCutRefusedWithEdits()
        Dim plan As New EditPlan With {.Rotate = 90}
        plan.Clips.Add(Clip())
        Dim err As String = Nothing
        Assert.Null(plan.Build(BuiltInPresets.All(True)(1), "o.mp4", New String() {}, True, err))
        Assert.Equal("err.copy.edits", err)
    End Sub

    <Fact>
    Public Sub SingleClipFilters()
        Dim c = Clip()
        c.InPoint = 5 : c.OutPoint = 15
        Dim plan As New EditPlan With {.Rotate = 90, .FlipH = True, .Speed = 2, .Volume = 1.5, .SubtitlePath = "C:\Temp\sub_x.srt", .BurnSubtitles = True,
                                       .Crop = New CropRect With {.X = 10, .Y = 0, .Width = 1281, .Height = 720}}
        plan.Clips.Add(c)
        Dim err As String = Nothing
        Dim r = plan.Build(BuiltInPresets.All(True)(1), "o.mp4", New String() {}, False, err)
        Assert.Null(err)
        Dim s = String.Join(" ", r.Args)
        Assert.Contains("crop=1280:720:10:0,transpose=clock,hflip,setpts=PTS+5/TB,subtitles=filename='C\:/Temp/sub_x.srt',setpts=PTS-STARTPTS", s)
        Assert.Contains("setpts=PTS/2", s)
        Assert.Contains("-af volume=1.5,atempo=2", s)
        Assert.Contains("-c:a aac", s)    ' με φίλτρα ήχου δεν γίνεται copy
        Assert.Equal(5.0, plan.OutputDuration, 3)
    End Sub

    <Fact>
    Public Sub ConcatAddsSilenceForClipWithoutAudio()
        Dim plan As New EditPlan
        plan.Clips.Add(Clip(10, True, "a.mp4"))
        plan.Clips.Add(Clip(8, False, "b.mp4"))
        Dim err As String = Nothing
        Dim r = plan.Build(BuiltInPresets.All(True)(1), "o.mp4", New String() {}, False, err)
        Dim s = String.Join(" ", r.Args)
        Assert.Contains("anullsrc=r=48000:cl=stereo", s)
        Assert.Contains("concat=n=2:v=1:a=1[cv][ca]", s)
        Assert.Contains("[2:a:0]aresample", s)
        Assert.Contains("-map [cv]", s)
        Assert.Contains("-map [ca]", s)
    End Sub

    <Fact>
    Public Sub AtempoChains()
        Assert.Equal({"atempo=2.0", "atempo=2"}, EditPlan.AtempoChain(4).ToArray())
        Assert.Equal({"atempo=0.5", "atempo=0.5"}, EditPlan.AtempoChain(0.25).ToArray())
        Assert.Empty(EditPlan.AtempoChain(1))
    End Sub

    <Fact>
    Public Sub EmptyAndZeroLengthRejected()
        Dim err As String = Nothing
        Assert.Null(New EditPlan().Build(New Preset, "o.mp4", New String() {}, False, err))
        Assert.Equal("err.noclips", err)
        Dim plan As New EditPlan
        Dim c = Clip()
        c.InPoint = 50 : c.OutPoint = 50.01
        plan.Clips.Add(c)
        Assert.Null(plan.Build(New Preset, "o.mp4", New String() {}, False, err))
        Assert.Equal("err.cliplength", err)
    End Sub
End Class

Public Class MiscTests

    <Fact>
    Public Sub ProgressParsing()
        Dim p As New ProgressParser(10)
        Assert.False(p.Feed("out_time_us=5000000"))
        Assert.False(p.Feed("speed=2.5x"))
        Assert.True(p.Feed("progress=continue"))
        Assert.Equal(0.5, p.Current.Fraction, 3)
        Assert.Equal("2.5x", p.Current.Speed)
        p.Feed("out_time_us=N/A")
        Assert.Equal(0.5, p.Current.Fraction, 3)
        p.Feed("progress=end")
        Assert.Equal(1.0, p.Current.Fraction, 3)
    End Sub

    <Fact>
    Public Sub Versions()
        Assert.Equal(New Version(1, 2, 10), AppUpdater.ParseVersion("v1.2.10"))
        Assert.True(AppUpdater.IsNewer(AppUpdater.ParseVersion("1.2.10"), AppUpdater.ParseVersion("1.2.9")))
        Assert.False(AppUpdater.IsNewer(AppUpdater.ParseVersion("1.0.0"), New Version(1, 0, 0, 0)))
        Assert.Null(AppUpdater.ParseVersion("latest"))
    End Sub

    <Fact>
    Public Sub ReleaseParsing()
        Dim json = "{""tag_name"":""1.3.0"",""body"":""notes"",""html_url"":""u"",""assets"":[" &
                   "{""name"":""Fotogramma-Setup-1.3.0.exe"",""browser_download_url"":""https://x/setup.exe""}," &
                   "{""name"":""SHA256SUMS.txt"",""browser_download_url"":""https://x/sums""}]}"
        Dim r = AppUpdater.ParseRelease(json)
        Assert.Equal(New Version(1, 3, 0), r.Version)
        Assert.Equal("https://x/setup.exe", r.SetupUrl)
        Assert.Equal("https://x/sums", r.SumsUrl)
        Assert.Equal("abc", AppUpdater.FindHash("ABC  Fotogramma-Setup-1.3.0.exe" & vbLf & "def *other.zip", "Fotogramma-Setup-1.3.0.exe"))
        Assert.Equal("", AppUpdater.FindHash("abc  x.exe", "y.exe"))
    End Sub

    <Fact>
    Public Sub ReleaseFromTagUrlWithoutApi()
        Dim r = AppUpdater.FromTagUrl("https://github.com/polemarxos/Fotogramma/releases/tag/1.2.0")
        Assert.Equal(New Version(1, 2, 0), r.Version)
        Assert.Equal("https://github.com/polemarxos/Fotogramma/releases/download/1.2.0/Fotogramma-Setup-1.2.0.exe", r.SetupUrl)
        Assert.Equal("https://github.com/polemarxos/Fotogramma/releases/download/1.2.0/SHA256SUMS.txt", r.SumsUrl)
        Assert.Null(AppUpdater.FromTagUrl("https://github.com/polemarxos/Fotogramma/releases"))
        Dim log = "# Changelog" & vbLf & vbLf & "## 1.2.0" & vbLf & vbLf & "- new" & vbLf & vbLf & "## 1.1.0" & vbLf & "- old"
        Assert.Equal("- new", AppUpdater.ChangelogSection(log, "1.2.0"))
        Assert.True(AppUpdater.IsRateLimit(New Net.Http.HttpRequestException("x", Nothing, Net.HttpStatusCode.Forbidden)))
        Assert.False(AppUpdater.IsRateLimit(New Net.Http.HttpRequestException("x", Nothing, Net.HttpStatusCode.NotFound)))
    End Sub

    <Fact>
    Public Sub PicksFfmpegBuildFromReleasePage()
        Dim html = "<a href=""/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip"">" &
                   "<span>ffmpeg-n8.1-latest-win64-gpl-8.1.zip</span>" &
                   "<a href=""/FFmpeg-Builds/FFmpeg-Builds/releases/download/latest/ffmpeg-n9.0-latest-win64-gpl-9.0.zip"">ffmpeg-n9.0-latest-win64-gpl-9.0.zip</a>" &
                   "ffmpeg-n9.0-latest-win64-gpl-shared-9.0.zip ffmpeg-n9.0-latest-linux64-gpl-9.0.tar.xz"
        Dim d = FfmpegTools.PickBuildFromHtml(html)
        Assert.Equal("ffmpeg-n9.0-latest-win64-gpl-9.0.zip", d.Name)
        Assert.Equal("9.0", d.Version)
        Assert.Equal("https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/latest/ffmpeg-n9.0-latest-win64-gpl-9.0.zip", d.Url)
        Dim noHref = FfmpegTools.PickBuildFromHtml("ffmpeg-n8.1-latest-win64-gpl-8.1.zip")
        Assert.Equal(FfmpegTools.BuildsDownloadBase & "ffmpeg-n8.1-latest-win64-gpl-8.1.zip", noHref.Url)
        Assert.Null(FfmpegTools.PickBuildFromHtml("<html>nothing</html>"))
    End Sub

    <Fact>
    Public Sub PicksNewestStableFfmpegBuild()
        Dim json = "{""assets"":[" &
            "{""name"":""ffmpeg-master-latest-win64-gpl.zip"",""browser_download_url"":""m"",""size"":1}," &
            "{""name"":""ffmpeg-n7.1-latest-win64-gpl-7.1.zip"",""browser_download_url"":""a"",""size"":2}," &
            "{""name"":""ffmpeg-n8.0-latest-win64-gpl-8.0.zip"",""browser_download_url"":""b"",""size"":3}," &
            "{""name"":""ffmpeg-n8.0-latest-win64-gpl-shared-8.0.zip"",""browser_download_url"":""c"",""size"":4}," &
            "{""name"":""ffmpeg-n8.0-latest-linux64-gpl-8.0.tar.xz"",""browser_download_url"":""d"",""size"":5}]}"
        Dim d = FfmpegTools.PickBuild(json)
        Assert.Equal("b", d.Url)
        Assert.Equal("8.0", d.Version)
    End Sub

    <Fact>
    Public Sub UniqueOutputNames()
        Dim dir = Path.Combine(Path.GetTempPath(), "fg_" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(dir)
        Try
            Dim input = Path.Combine(dir, "video.mp4")
            File.WriteAllText(input, "x")
            Assert.Equal(Path.Combine(dir, "video (2).mp4"), OutputNaming.UniquePath(input, "", "", "mp4"))
            Assert.Equal(Path.Combine(dir, "video_f.mkv"), OutputNaming.UniquePath(input, dir, "_f", ".mkv"))
            Dim reserved As New HashSet(Of String) From {Path.Combine(dir, "video_f.mkv")}
            Assert.Equal(Path.Combine(dir, "video_f (2).mkv"), OutputNaming.UniquePath(input, dir, "_f", "mkv", reserved))
        Finally
            Directory.Delete(dir, True)
        End Try
    End Sub

    <Fact>
    Public Sub GreekSubtitlesFromWindows1253()
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Dim bytes = Encoding.GetEncoding(1253).GetBytes("Καλημέρα")
        Assert.Equal("Καλημέρα", SubtitleUtil.DecodeSubtitleBytes(bytes))
        Dim utf = New UTF8Encoding(True).GetPreamble().Concat(Encoding.UTF8.GetBytes("Γεια")).ToArray()
        Assert.Equal("Γεια", SubtitleUtil.DecodeSubtitleBytes(utf))
    End Sub

    <Fact>
    Public Sub PresetJsonRoundTrip()
        Dim p = BuiltInPresets.QualityWithLowSize()
        Dim back = PresetStore.FromJson(PresetStore.ToJson(p))
        Assert.Equal(p.VideoCodec, back.VideoCodec)
        Assert.Equal(p.Hardware, back.Hardware)
        Assert.Equal(p.Deinterlace, back.Deinterlace)
        Assert.Contains("""Nvidia""", PresetStore.ToJson(p))
    End Sub
End Class

''' <summary>Έλεγχος κειμένων: κάθε κλειδί υπάρχει, έχει και τις δύο γλώσσες και ίδια placeholders.</summary>
Public Class TextTests

    Private Shared Function SourceRoot() As String
        Dim d = New DirectoryInfo(AppContext.BaseDirectory)
        While d IsNot Nothing AndAlso Not Directory.Exists(Path.Combine(d.FullName, "Fotogramma", "UI"))
            d = d.Parent
        End While
        Return If(d Is Nothing, "", Path.Combine(d.FullName, "Fotogramma"))
    End Function

    <Fact>
    Public Sub EveryUsedKeyExists()
        Dim root = SourceRoot()
        Assert.True(root <> "", "source folder not found")
        Dim rx As New Text.RegularExpressions.Regex("Loc\.(?:L|Warning)\(""([a-z0-9._]+)""|""((?:err|note|warn|pe\.speed)\.[a-z0-9._]+)""")
        Dim missing As New List(Of String)
        For Each f In Directory.EnumerateFiles(root, "*.vb", SearchOption.AllDirectories).Where(Function(x) Not x.Contains(Path.DirectorySeparatorChar & "obj" & Path.DirectorySeparatorChar))
            If Path.GetFileName(f) = "Loc.vb" Then Continue For
            For Each m As Text.RegularExpressions.Match In rx.Matches(File.ReadAllText(f))
                Dim key = If(m.Groups(1).Success, m.Groups(1).Value, m.Groups(2).Value)
                If Not Loc.Has(key) Then missing.Add(Path.GetFileName(f) & ": " & key)
            Next
        Next
        For i = 1 To 7
            If Not Loc.Has("pe.speed." & i.ToString()) Then missing.Add("pe.speed." & i.ToString())
        Next
        Assert.Empty(missing)
    End Sub

    <Fact>
    Public Sub BothLanguagesCompleteAndConsistent()
        Dim rx As New Text.RegularExpressions.Regex("\{\d+\}")
        For Each k In Loc.AllKeys
            Dim p = Loc.Pair(k)
            Assert.False(String.IsNullOrWhiteSpace(p.El), k & " el")
            Assert.False(String.IsNullOrWhiteSpace(p.En), k & " en")
            Dim a = rx.Matches(p.El).Select(Function(m) m.Value).Distinct().OrderBy(Function(x) x).ToArray()
            Dim b = rx.Matches(p.En).Select(Function(m) m.Value).Distinct().OrderBy(Function(x) x).ToArray()
            Assert.True(a.SequenceEqual(b), k & " placeholders")
            If k.StartsWith("filter.") Then
                Assert.True(p.El.Split("|"c).Length Mod 2 = 0, k)
                Assert.True(p.En.Split("|"c).Length Mod 2 = 0, k)
            End If
        Next
    End Sub

    <Fact>
    Public Sub GreekTextHasNoLatinLookalikes()
        ' Συχνό λάθος: λατινικά γράμματα μέσα σε ελληνική λέξη (π.χ. "o" αντί για "ο").
        Dim rx As New Text.RegularExpressions.Regex("[α-ωά-ώΑ-Ω][a-zA-Z]|[a-zA-Z][α-ωά-ώΑ-Ω]")
        Dim bad = Loc.AllKeys.Where(Function(k) rx.IsMatch(Loc.Pair(k).El)).ToList()
        Assert.Empty(bad)
    End Sub
End Class
