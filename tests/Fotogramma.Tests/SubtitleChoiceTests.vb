Option Strict On
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Fotogramma.Core
Imports Xunit

''' <summary>Μαζική μετατροπή: επιλογή υποτίτλων ανά αρχείο και κάψιμο υποτίτλου στην εικόνα.</summary>
Public Class SubtitleChoiceTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    Private Function Run(args As List(Of String), what As String) As RunResult
        Dim res = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, args, 4, Nothing, CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(res.Success, what & Environment.NewLine & String.Join(" ", args) & Environment.NewLine & res.ErrorText)
        Return res
    End Function

    ''' <summary>MKV με βίντεο, ήχο και δύο υπότιτλους (ell «ΓΕΙΑ ΣΟΥ», eng «HELLO») από 1 έως 4 δευτ.</summary>
    Private Function TwoSubsMkv() As MediaInfo
        Dim mkv = Path.Combine(F.Dir, "twosubs.mkv")
        If Not File.Exists(mkv) Then
            Dim el = Path.Combine(F.Dir, "el.srt"), en = Path.Combine(F.Dir, "en.srt")
            File.WriteAllText(el, "1" & vbLf & "00:00:01,000 --> 00:00:04,000" & vbLf & "ΓΕΙΑ ΣΟΥ ΚΟΣΜΕ" & vbLf & vbLf, New UTF8Encoding(False))
            File.WriteAllText(en, "1" & vbLf & "00:00:01,000 --> 00:00:04,000" & vbLf & "<i>HELLO WORLD</i>" & vbLf & vbLf, New UTF8Encoding(False))
            Run(New List(Of String) From {"-y", "-f", "lavfi", "-i", "color=c=0x303030:s=640x360:r=25:d=5", "-f", "lavfi", "-i", "sine=d=5", "-i", el, "-i", en,
                                          "-map", "0", "-map", "1", "-map", "2", "-map", "3", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-c:s", "srt",
                                          "-metadata:s:s:0", "language=ell", "-metadata:s:s:1", "language=eng", "-metadata:s:s:1", "title=English", mkv}, "make mkv")
        End If
        Return F.Tools.ProbeAsync(mkv, CancellationToken.None).GetAwaiter().GetResult()
    End Function

    <Fact>
    Public Sub ParsesSubtitleStreams()
        If Not F.Available Then Return
        Dim info = TwoSubsMkv()
        Assert.Equal(2, info.Subtitles.Count)
        Assert.Contains(info.Subtitles(0).Language, {"ell", "gre"})   ' οι νέες εκδόσεις του ffmpeg γράφουν τον κωδικό B
        Assert.Equal(1, info.Subtitles(1).KindIndex)
        Assert.Equal("English", info.Subtitles(1).Title)
        Assert.False(info.Subtitles(0).IsImageSubtitle)
        Assert.Contains("eng", info.Subtitles(1).Describe())
    End Sub

    <Fact>
    Public Sub KeepsChosenAndBurnsOther()
        If Not F.Available Then Return
        Dim info = TwoSubsMkv()
        Dim ell = info.Subtitles(0), eng = info.Subtitles(1)
        ' Λίστα ατακών
        Dim srt = FfmpegRunner.CaptureAsync(F.Tools.FfmpegPath, SubtitleTracks.SrtToStdoutArgs(info, eng), CancellationToken.None).GetAwaiter().GetResult()
        Dim cues = SubtitleTracks.ParseSrt(srt.StdOut)
        Assert.Single(cues)
        Assert.InRange(cues(0).Start, 0.95, 1.1)
        Assert.Equal("HELLO WORLD", cues(0).Text)
        ' Εξαγωγή του ελληνικού για κάψιμο
        Dim burnFile = Path.Combine(F.Dir, "burn" & SubtitleTracks.ExtractExtension(ell))
        Run(SubtitleTracks.ExtractArgs(info, ell, burnFile), "extract")
        Assert.Contains("ΓΕΙΑ", File.ReadAllText(burnFile))

        Dim choice As New SubtitleChoice With {.BurnIn = ell.Index, .BurnFile = burnFile}
        choice.Keep.Add(eng.Index)
        Dim preset = BuiltInPresets.All(True)(1)   ' H.264 MP4
        Dim outPath = Path.Combine(F.Dir, "subs_out.mp4")
        Dim b = ConvertArgs.Build(info, preset, outPath, New String() {}, "", choice)
        Assert.Contains("note.subs.burned", b.Notes)
        Assert.Contains("mov_text", b.Args)
        Assert.Contains(b.Args, Function(x) x.Contains("subtitles=filename="))
        Run(b.Args, "convert")
        Dim outInfo = F.Tools.ProbeAsync(outPath, CancellationToken.None).GetAwaiter().GetResult()
        Assert.Single(outInfo.Subtitles)
        Assert.Equal("eng", outInfo.Subtitles(0).Language)

        ' Το καμένο κείμενο φαίνεται: καρέ στο 2″ φωτεινότερο από καρέ στο 4,5″ (χωρίς υπότιτλο).
        Assert.True(outInfo.Duration > 4.5, "duration " & outInfo.Duration)
        Dim lit = Bright(outInfo, 2), dark = Bright(outInfo, 4.3)
        Assert.True(lit > dark + 100, "burned text visible (" & lit & " vs " & dark & ")")

        ' Δείγμα καρέ στο παράθυρο με τον υπότιτλο καμένο
        Dim fr = FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, SubtitleTracks.FrameArgs(info, ell, burnFile, 2, 320), CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(fr IsNot Nothing AndAlso fr.Length > 1000 AndAlso fr(0) = AscW("B"c))
        Dim plain = FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, SubtitleTracks.FrameArgs(info, Nothing, "", 2, 320), CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(Count(fr) > Count(plain) + 50, "preview frame shows the subtitle")
    End Sub

    <Fact>
    Public Sub PresetRuleStillWorksWithoutChoice()
        Dim info As New MediaInfo With {.Path = "x.mkv", .Duration = 10}
        info.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video", .Codec = "h264"})
        info.Streams.Add(New StreamInfo With {.Index = 1, .Kind = "subtitle", .Codec = "hdmv_pgs_subtitle", .KindIndex = 0})
        info.Streams.Add(New StreamInfo With {.Index = 2, .Kind = "subtitle", .Codec = "subrip", .KindIndex = 1})
        Dim p = BuiltInPresets.All(True)(1).Clone()
        p.SubtitleTracks = TrackSelection.All
        ' MP4: μόνο το κείμενο μένει
        Dim b = ConvertArgs.Build(info, p, "o.mp4", New String() {})
        Assert.Contains("0:2", b.Args)
        Assert.DoesNotContain("0:1", b.Args)
        Assert.Contains("note.subs.skipped", b.Notes)
        ' Κάψιμο υπότιτλου-εικόνας: overlay σε filter_complex
        Dim c As New SubtitleChoice With {.BurnIn = 1}
        Dim b2 = ConvertArgs.Build(info, p, "o.mp4", New String() {}, "", c)
        Dim fc = b2.Args(b2.Args.IndexOf("-filter_complex") + 1)
        Assert.StartsWith("[0:0][0:1]overlay", fc)
        Assert.Contains("[vout]", b2.Args)
        Assert.DoesNotContain("-vf", b2.Args)
        ' Αντιγραφή βίντεο: χωρίς κάψιμο
        Dim cp = p.Clone() : cp.VideoCodec = VideoCodecKind.Copy
        Dim b3 = ConvertArgs.Build(info, cp, "o.mkv", New String() {}, "", c)
        Assert.Contains("note.subs.burn.copy", b3.Notes)
    End Sub

    <Fact>
    Public Sub ParsesSrtInAnyCulture()
        Dim old = Globalization.CultureInfo.CurrentCulture
        Try
            Globalization.CultureInfo.CurrentCulture = New Globalization.CultureInfo("el-GR")
            Dim c = SubtitleTracks.ParseSrt("1" & vbCrLf & "00:01:02,5 --> 00:01:03,250" & vbCrLf & "<b>Γεια</b>" & vbCrLf & "σου" & vbCrLf)
            Assert.Equal(62.5, c(0).Start, 3)
            Assert.Equal(63.25, c(0).End, 3)
            Assert.Equal("Γεια / σου", c(0).Text)
        Finally
            Globalization.CultureInfo.CurrentCulture = old
        End Try
    End Sub

    Private Function Bright(info As MediaInfo, t As Double) As Integer
        Dim args = SubtitleTracks.FrameArgs(info, Nothing, "", t, 640)
        Dim bytes = FfmpegRunner.CaptureBytesAsync(F.Tools.FfmpegPath, args, CancellationToken.None).GetAwaiter().GetResult()
        If bytes Is Nothing OrElse bytes.Length < 100 Then
            Dim r = FfmpegRunner.CaptureAsync(F.Tools.FfmpegPath, args, CancellationToken.None).GetAwaiter().GetResult()
            Assert.Fail("frame @" & t & ": " & String.Join(" ", args) & " → " & r.StdErr)
        End If
        Return Count(bytes)
    End Function

    ''' <summary>Πόσα «φωτεινά» pixel (γράμματα) έχει ένα BMP.</summary>
    Private Shared Function Count(bmp As Byte()) As Integer
        Dim off = BitConverter.ToInt32(bmp, 10)
        Dim n = 0
        For i = off To bmp.Length - 1 Step 3
            If bmp(i) > 120 Then n += 1
        Next
        Return n
    End Function
End Class

Public Class SubtitleMapTests
    Private Shared Function Info(ParamArray langs As String()) As MediaInfo
        Dim m As New MediaInfo With {.Path = "x.mkv"}
        m.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video"})
        m.Streams.Add(New StreamInfo With {.Index = 1, .Kind = "audio"})
        For i = 0 To langs.Length - 1
            m.Streams.Add(New StreamInfo With {.Index = 2 + i, .Kind = "subtitle", .Codec = "subrip", .Language = langs(i), .KindIndex = i})
        Next
        Return m
    End Function

    ''' <summary>«Ίδια επιλογή σε όλα»: το επόμενο επεισόδιο με άλλη σειρά υποτίτλων παίρνει τις ίδιες γλώσσες.</summary>
    <Fact>
    Public Sub MapsByLanguageThenPosition()
        Dim a = Info("eng", "ell", "ell")
        Dim c As New SubtitleChoice With {.BurnIn = 4}   ' το 2ο ελληνικό
        c.Keep.Add(2)                                    ' αγγλικά
        Dim b = Info("ell", "fre", "eng", "ell")
        Dim m = SubtitleChoice.MapTo(a, c, b)
        Assert.Equal({4}, m.Keep.ToArray())              ' eng → θέση 3 (index 4)
        Assert.Equal(5, m.BurnIn)                        ' 2ο ell → index 5
        Dim none = SubtitleChoice.MapTo(a, c, Info("ger"))
        Assert.Empty(none.Keep)
        Assert.Equal(-1, none.BurnIn)
        ' Χωρίς γλώσσες: ίδια θέση
        Dim m2 = SubtitleChoice.MapTo(Info("", ""), New SubtitleChoice With {.BurnIn = 3}, Info("", "", ""))
        Assert.Equal(3, m2.BurnIn)
    End Sub
End Class

Public Class LanguageNameTests
    <Fact>
    Public Sub NamesFromThreeLetterCodes()
        Assert.Equal("Ελληνικά", StreamInfo.LanguageName("gre"))
        Assert.Equal("Ελληνικά", StreamInfo.LanguageName("ell"))
        Assert.Equal("English", StreamInfo.LanguageName("eng"))
        Assert.Equal("", StreamInfo.LanguageName("und"))
        Assert.Equal("", StreamInfo.LanguageName("zzz"))
    End Sub
End Class

Public Class AudioChoiceTests
    Private Shared Function Info() As MediaInfo
        Dim m As New MediaInfo With {.Path = "x.mkv", .Duration = 100}
        m.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video", .Codec = "h264"})
        m.Streams.Add(New StreamInfo With {.Index = 1, .Kind = "audio", .Codec = "eac3", .Language = "eng", .KindIndex = 0, .IsDefault = True, .Channels = 6})
        m.Streams.Add(New StreamInfo With {.Index = 2, .Kind = "audio", .Codec = "aac", .Language = "ell", .KindIndex = 1, .Channels = 2})
        m.Streams.Add(New StreamInfo With {.Index = 3, .Kind = "audio", .Codec = "aac", .Language = "fre", .KindIndex = 2, .Channels = 2})
        Return m
    End Function

    ''' <summary>Μένουν μόνο οι επιλεγμένες γλώσσες, με τη σειρά επιλογής· ο πρώτος γίνεται προεπιλεγμένος.</summary>
    <Fact>
    Public Sub KeepsChosenLanguagesInOrder()
        Dim p = BuiltInPresets.All(True)(1)
        Dim c As New AudioChoice
        c.Keep.AddRange({2, 1})   ' ελληνικά πρώτα, μετά αγγλικά
        Dim s = String.Join(" ", ConvertArgs.Build(Info(), p, "o.mp4", New String() {}, "", Nothing, c).Args)
        Assert.Contains("-map 0:2 -map 0:1", s)
        Assert.DoesNotContain("0:3", s)
        Assert.Contains("-disposition:a:0 default -disposition:a:1 0", s)
        ' Κανένας ήχος
        Dim none = String.Join(" ", ConvertArgs.Build(Info(), p, "o.mp4", New String() {}, "", Nothing, New AudioChoice()).Args)
        Assert.Contains(" -an ", none)
        ' Προεπιλογή preset «πρώτος» = ο προεπιλεγμένος του αρχείου
        Dim first = p.Clone() : first.AudioTracks = TrackSelection.First
        Assert.Equal({1}, AudioChoice.FromPreset(Info(), first).Keep.ToArray())
        Dim all = p.Clone() : all.AudioTracks = TrackSelection.All
        Assert.Equal({1, 2, 3}, AudioChoice.FromPreset(Info(), all).Keep.ToArray())
    End Sub

    <Fact>
    Public Sub MapsAudioByLanguage()
        Dim src = Info()
        Dim dst As New MediaInfo With {.Path = "y.mkv"}
        dst.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video"})
        dst.Streams.Add(New StreamInfo With {.Index = 1, .Kind = "audio", .Language = "ell", .KindIndex = 0})
        dst.Streams.Add(New StreamInfo With {.Index = 2, .Kind = "audio", .Language = "eng", .KindIndex = 1})
        Dim c As New AudioChoice
        c.Keep.AddRange({2, 1})
        Assert.Equal({1, 2}, AudioChoice.MapTo(src, c, dst).Keep.ToArray())
    End Sub
End Class

Public Class ExternalSubtitleTests
    Implements IClassFixture(Of FfmpegFixture)

    Private ReadOnly F As FfmpegFixture

    Public Sub New(f As FfmpegFixture)
        Me.F = f
    End Sub

    <Fact>
    Public Sub LanguageFromNames()
        Assert.Equal("ell", SubtitleChoice.LanguageFromFileName("C:\v\Ταινία.el.srt", "Ταινία"))
        Assert.Equal("eng", SubtitleChoice.LanguageFromFileName("C:\v\Movie.eng.forced.srt", "Movie"))
        Assert.Equal("", SubtitleChoice.LanguageFromFileName("C:\v\Movie.srt", "Movie"))
    End Sub

    <Fact>
    Public Sub FindsSidecarFiles()
        Dim d = Path.Combine(Path.GetTempPath(), "fg_side_" & Guid.NewGuid().ToString("N").Substring(0, 6))
        Directory.CreateDirectory(d)
        Try
            For Each n In {"Movie.mkv", "Movie.srt", "Movie.el.srt", "Movie 2.srt", "Other.srt", "Movie.txt"}
                File.WriteAllText(Path.Combine(d, n), "x")
            Next
            Dim found = SubtitleChoice.FindSidecars(Path.Combine(d, "Movie.mkv"))
            Assert.Equal({"Movie.el.srt", "Movie.srt"}, found.Select(Function(x) Path.GetFileName(x.Path)).OrderBy(Function(x) x).ToArray())
            Assert.Equal("ell", found.First(Function(x) x.Path.EndsWith(".el.srt")).Language)
        Finally
            Directory.Delete(d, True)
        End Try
    End Sub

    ''' <summary>Υπότιτλοι μέσα σε βίντεο, πάνω στη γραμμή χρόνου: ακολουθούν κόψιμο, μετακίνηση και ταχύτητα.</summary>
    <Fact>
    Public Sub MapsCuesOntoClips()
        Dim cues As New List(Of SubtitleCue) From {
            New SubtitleCue With {.Start = 1, .End = 3, .Raw = "A"},
            New SubtitleCue With {.Start = 10, .End = 12, .Raw = "B" & vbLf & "line2"},
            New SubtitleCue With {.Start = 20, .End = 22, .Raw = "C"}}
        ' Κομμάτι 1: 0–5 της πηγής στη θέση 0. Κομμάτι 2: 9–15 στη θέση 5, διπλή ταχύτητα. Το C (20″) κόπηκε.
        Dim clips As New List(Of TimelineClip) From {
            New TimelineClip With {.Kind = TrackKind.Video, .SourceIn = 0, .SourceOut = 5, .Start = 0},
            New TimelineClip With {.Kind = TrackKind.Video, .SourceIn = 9, .SourceOut = 15, .Start = 5, .Speed = 2}}
        Dim srt = SubtitleTracks.MapToTimeline(cues, clips)
        Dim back = SubtitleTracks.ParseSrt(srt)
        Assert.Equal(2, back.Count)
        Assert.Equal(1.0, back(0).Start, 3) : Assert.Equal(3.0, back(0).End, 3)
        Assert.Equal(5.5, back(1).Start, 3) : Assert.Equal(6.5, back(1).End, 3)
        Assert.Equal("B / line2", back(1).Text)
    End Sub

    ''' <summary>Εξωτερικό .srt (ελληνικά σε Windows-1253): μένει ως track με γλώσσα, ή καίγεται.</summary>
    <Fact>
    Public Sub ExternalSrtKeptAndBurned()
        If Not F.Available Then Return
        Dim vid = Path.Combine(F.Dir, "ext_src.mp4")
        Dim r = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, New List(Of String) From {"-y", "-f", "lavfi", "-i", "color=c=0x303030:s=640x360:r=25:d=5", "-c:v", "libx264", "-preset", "ultrafast", vid}, 5, Nothing, Threading.CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(r.Success, r.ErrorText)
        Dim srt = Path.Combine(F.Dir, "ext_src.el.srt")
        Text.Encoding.RegisterProvider(Text.CodePagesEncodingProvider.Instance)
        File.WriteAllBytes(srt, Text.Encoding.GetEncoding(1253).GetBytes("1" & vbCrLf & "00:00:01,000 --> 00:00:04,000" & vbCrLf & "ΓΕΙΑ ΣΟΥ ΚΟΣΜΕ" & vbCrLf & vbCrLf))
        Dim info = F.Tools.ProbeAsync(vid, Threading.CancellationToken.None).GetAwaiter().GetResult()
        Dim side = SubtitleChoice.FindSidecars(vid)
        Assert.Single(side)
        Dim c As New SubtitleChoice With {.External = side, .BurnIn = SubtitleChoice.ExternalBase}
        c.Keep.Add(SubtitleChoice.ExternalBase)
        c.External(0).PreparedPath = SubtitleUtil.PrepareForFfmpeg(srt, F.Dir)
        c.BurnFile = c.External(0).PreparedPath
        Dim outPath = Path.Combine(F.Dir, "ext_out.mp4")
        Dim b = ConvertArgs.Build(info, BuiltInPresets.All(True)(1), outPath, New String() {}, "", c)
        Assert.Contains("-metadata:s:s:0", b.Args)
        Assert.Contains("language=ell", b.Args)
        r = New FfmpegRunner().RunAsync(F.Tools.FfmpegPath, b.Args, 5, Nothing, Threading.CancellationToken.None).GetAwaiter().GetResult()
        Assert.True(r.Success, String.Join(" ", b.Args) & vbLf & r.ErrorText)
        Dim o = F.Tools.ProbeAsync(outPath, Threading.CancellationToken.None).GetAwaiter().GetResult()
        Assert.Single(o.Subtitles)
        Assert.Contains(o.Subtitles(0).Language, {"ell", "gre"})
        Dim txt = FfmpegRunner.CaptureAsync(F.Tools.FfmpegPath, SubtitleTracks.SrtToStdoutArgs(o, o.Subtitles(0)), Threading.CancellationToken.None).GetAwaiter().GetResult()
        Assert.Contains("ΓΕΙΑ ΣΟΥ ΚΟΣΜΕ", txt.StdOut)
        Assert.Contains("note.subs.burned", b.Notes)
    End Sub
End Class
