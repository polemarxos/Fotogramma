Option Strict On
Imports System.IO
Imports System.IO.Compression
Imports System.Net.Http
Imports System.Text.Json
Imports System.Text.RegularExpressions
Imports System.Threading

Namespace Core

    ''' <summary>Εύρεση, έλεγχος, λήψη και ενημέρωση του ffmpeg, και βοηθητικές κλήσεις (ffprobe, encoders, cropdetect).</summary>
    Public Class FfmpegTools
        Public Property FfmpegPath As String = ""
        Public Property FfprobePath As String = ""
        Private _encoders As HashSet(Of String)

        ''' <summary>Όλα τα εργαλεία της εφαρμογής μπαίνουν στον φάκελο "tools" δίπλα στο Fotogramma.exe.</summary>
        Public Shared ReadOnly Property ManagedDir As String
            Get
                Return AppPaths.ToolsDir
            End Get
        End Property

        Public ReadOnly Property IsAvailable As Boolean
            Get
                Return FfmpegPath <> "" AndAlso File.Exists(FfmpegPath) AndAlso FfprobePath <> "" AndAlso File.Exists(FfprobePath)
            End Get
        End Property

        ''' <summary>Ψάχνει: φάκελο ρυθμίσεων → φάκελο tools της εφαρμογής → φάκελο της εφαρμογής → PATH.</summary>
        Public Function Locate(customDir As String) As Boolean
            Dim exeName = If(OperatingSystem.IsWindows(), "ffmpeg.exe", "ffmpeg")
            Dim probeName = If(OperatingSystem.IsWindows(), "ffprobe.exe", "ffprobe")
            Dim candidates As New List(Of String)
            If Not String.IsNullOrWhiteSpace(customDir) Then candidates.Add(customDir)
            candidates.Add(ManagedDir)
            candidates.Add(AppContext.BaseDirectory)
            Dim envPath = Environment.GetEnvironmentVariable("PATH")
            If envPath IsNot Nothing Then candidates.AddRange(envPath.Split(Path.PathSeparator))
            For Each d In candidates
                Try
                    If String.IsNullOrWhiteSpace(d) Then Continue For
                    Dim f = Path.Combine(d.Trim(), exeName), pr = Path.Combine(d.Trim(), probeName)
                    If File.Exists(f) AndAlso File.Exists(pr) Then
                        FfmpegPath = f : FfprobePath = pr : _encoders = Nothing
                        Return True
                    End If
                Catch
                End Try
            Next
            FfmpegPath = "" : FfprobePath = ""
            Return False
        End Function

        Public ReadOnly Property IsManaged As Boolean
            Get
                Return FfmpegPath <> "" AndAlso FfmpegPath.StartsWith(ManagedDir, StringComparison.OrdinalIgnoreCase)
            End Get
        End Property

        Public Async Function ProbeAsync(file As String, ct As CancellationToken) As Task(Of MediaInfo)
            Dim r = Await FfmpegRunner.CaptureAsync(FfprobePath, {"-v", "error", "-print_format", "json", "-show_format", "-show_streams", file}, ct).ConfigureAwait(False)
            If r.ExitCode <> 0 OrElse String.IsNullOrWhiteSpace(r.StdOut) Then
                Throw New InvalidDataException(FfmpegRunner.ShortError(r.StdErr))
            End If
            Return MediaInfo.ParseFfprobeJson(r.StdOut, file)
        End Function

        Public Async Function VersionAsync(ct As CancellationToken) As Task(Of String)
            Try
                Dim r = Await FfmpegRunner.CaptureAsync(FfmpegPath, {"-hide_banner", "-version"}, ct, 15000).ConfigureAwait(False)
                Dim first = r.StdOut.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
                If first Is Nothing Then Return ""
                Dim m = Regex.Match(first, "ffmpeg version (\S+)")
                Return If(m.Success, m.Groups(1).Value, first)
            Catch
                Return ""
            End Try
        End Function

        ''' <summary>
        ''' Βρίσκει ποιοι hardware encoders δουλεύουν πραγματικά (υπάρχουν στο build ΚΑΙ στην κάρτα γραφικών),
        ''' κάνοντας ένα μικρό δοκιμαστικό encode για τον καθένα. Οι CPU encoders θεωρούνται πάντα διαθέσιμοι.
        ''' </summary>
        Public Async Function DetectEncodersAsync(ct As CancellationToken) As Task(Of HashSet(Of String))
            If _encoders IsNot Nothing Then Return _encoders
            Dim found As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim listed = ""
            Try
                listed = (Await FfmpegRunner.CaptureAsync(FfmpegPath, {"-hide_banner", "-encoders"}, ct, 20000).ConfigureAwait(False)).StdOut
            Catch ex As OperationCanceledException
                Throw
            Catch
            End Try
            For Each enc In Encoders.HardwareEncoders
                If Not Regex.IsMatch(listed, "\s" & Regex.Escape(enc) & "\s") Then Continue For
                ' Δοκιμή με δύο μορφές εικόνας (μερικοί drivers δέχονται μόνο τη μία).
                Dim pixes = If(enc.EndsWith("_qsv"), {"nv12"}, {"yuv420p", "nv12"})
                For Each pix In pixes
                    Try
                        Dim r = Await FfmpegRunner.CaptureAsync(FfmpegPath,
                            {"-hide_banner", "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=640x360:r=25:d=0.2",
                             "-pix_fmt", pix, "-c:v", enc, "-frames:v", "3", "-f", "null", "-"}, ct, 30000).ConfigureAwait(False)
                        If r.ExitCode = 0 Then
                            found.Add(enc)
                            AppLog.Write("encoder ok: " & enc & " (" & pix & ")")
                            Exit For
                        End If
                        AppLog.Write("encoder test failed: " & enc & " " & pix & " (exit " & r.ExitCode.ToString() & ")" & Environment.NewLine & "    " & AppLog.Tail(r.StdErr, 8))
                    Catch ex As OperationCanceledException
                        If ct.IsCancellationRequested Then Throw
                        AppLog.Write("encoder test timeout: " & enc)
                    Catch ex As Exception
                        AppLog.Write("encoder test error: " & enc & ": " & ex.Message)
                    End Try
                Next
            Next
            _encoders = found
            Return found
        End Function

        Public Async Function DetectCropAsync(info As MediaInfo, ct As CancellationToken) As Task(Of String)
            If info.Duration <= 0 OrElse Not info.HasVideo Then Return ""
            ' Δείγματα από 3 σημεία ώστε μια σκοτεινή σκηνή να μη δώσει λάθος crop.
            Dim results As New List(Of String)
            For Each frac In {0.25, 0.5, 0.75}
                Dim start = info.Duration * frac
                Dim len = Math.Min(4, Math.Max(1, info.Duration / 20))
                Dim r = Await FfmpegRunner.CaptureAsync(FfmpegPath, ConvertArgs.CropDetectArgs(info.Path, start, len), ct, 60000).ConfigureAwait(False)
                results.Add(ConvertArgs.ParseCropDetect(r.StdErr, info.DisplayWidth, info.DisplayHeight))
            Next
            ' Μόνο αν όλα τα δείγματα συμφωνούν ότι υπάρχουν λωρίδες· κρατάμε το μεγαλύτερο κάδρο.
            If results.Any(Function(x) x = "") Then Return ""
            Return results.OrderByDescending(Function(x)
                                                 Dim p = x.Split(":"c)
                                                 Return CLng(p(0)) * CLng(p(1))
                                             End Function).First()
        End Function

        ' ---------------- Λήψη / ενημέρωση ----------------

        ''' <summary>
        ''' Λίστα αρχείων του release "latest" ως σελίδα HTML του GitHub. Δεν χρησιμοποιούμε το API
        ''' (όριο 60 κλήσεων/ώρα ανά σύνδεση χωρίς λογαριασμό).
        ''' </summary>
        Public Const BuildsPage As String = "https://github.com/BtbN/FFmpeg-Builds/releases/expanded_assets/latest"
        Public Const BuildsDownloadBase As String = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/"

        Public Class DownloadInfo
            Public Property Url As String = ""
            Public Property Name As String = ""
            Public Property Version As String = ""
            Public Property UpdatedAt As String = ""
            Public Property Size As Long
        End Class

        ''' <summary>Διαλέγει το νεότερο σταθερό build "ffmpeg-nX.Y-latest-win64-gpl-X.Y.zip".</summary>
        Public Shared Function PickBuild(releaseJson As String) As DownloadInfo
            Dim best As DownloadInfo = Nothing
            Dim bestVer As Version = Nothing
            Using doc = JsonDocument.Parse(releaseJson)
                Dim assets As JsonElement
                If Not doc.RootElement.TryGetProperty("assets", assets) Then Return Nothing
                For Each a In assets.EnumerateArray()
                    Dim name = a.GetProperty("name").GetString()
                    Dim m = Regex.Match(name, "^ffmpeg-n(\d+)\.(\d+)(?:\.\d+)?-latest-win64-gpl-\d+\.\d+\.zip$")
                    If Not m.Success Then Continue For
                    Dim v As New Version(CInt(m.Groups(1).Value), CInt(m.Groups(2).Value))
                    If bestVer Is Nothing OrElse v > bestVer Then
                        bestVer = v
                        Dim upd As JsonElement
                        best = New DownloadInfo With {
                            .Url = a.GetProperty("browser_download_url").GetString(), .Name = name,
                            .Version = v.ToString(), .Size = a.GetProperty("size").GetInt64(),
                            .UpdatedAt = If(a.TryGetProperty("updated_at", upd), upd.GetString(), "")}
                    End If
                Next
            End Using
            Return best
        End Function

        Private Shared ReadOnly VersionFile As String = Path.Combine(ManagedDir, "build.txt")

        Public Shared Function InstalledBuildStamp() As String
            Try
                If File.Exists(VersionFile) Then Return File.ReadAllText(VersionFile).Trim()
            Catch
            End Try
            Return ""
        End Function

        ''' <summary>Διαλέγει το νεότερο σταθερό build από τη σελίδα HTML των αρχείων του release.</summary>
        Public Shared Function PickBuildFromHtml(html As String) As DownloadInfo
            Dim best As DownloadInfo = Nothing
            Dim bestVer As Version = Nothing
            For Each m As Match In Regex.Matches(html, "ffmpeg-n(\d+)\.(\d+)(?:\.\d+)?-latest-win64-gpl-\d+\.\d+\.zip")
                Dim v As New Version(CInt(m.Groups(1).Value), CInt(m.Groups(2).Value))
                If bestVer IsNot Nothing AndAlso v <= bestVer Then Continue For
                bestVer = v
                Dim name = m.Value
                ' Αν η σελίδα δίνει τον σύνδεσμο (π.χ. μετά από μετακίνηση του repo), τον προτιμάμε.
                Dim href = Regex.Match(html, "href=""(/[^""]+/releases/download/[^""]+/" & Regex.Escape(name) & ")" & ChrW(34))
                best = New DownloadInfo With {
                    .Name = name, .Version = v.ToString(),
                    .Url = If(href.Success, "https://github.com" & href.Groups(1).Value, BuildsDownloadBase & name)}
            Next
            Return best
        End Function

        Public Shared Async Function GetLatestBuildAsync(http As HttpClient, ct As CancellationToken) As Task(Of DownloadInfo)
            Dim html = Await http.GetStringAsync(BuildsPage, ct).ConfigureAwait(False)
            Dim d = PickBuildFromHtml(html)
            If d Is Nothing Then Return Nothing
            ' Μέγεθος για το μήνυμα λήψης (μη απαραίτητο).
            Try
                Using req As New HttpRequestMessage(HttpMethod.Head, d.Url)
                    Using resp = Await http.SendAsync(req, ct).ConfigureAwait(False)
                        If resp.IsSuccessStatusCode Then d.Size = If(resp.Content.Headers.ContentLength, 0L)
                    End Using
                End Using
            Catch ex As OperationCanceledException
                Throw
            Catch
            End Try
            Return d
        End Function

        ''' <summary>
        ''' Ταυτότητα build: μόνο το όνομα (π.χ. n8.0). Τα "latest" builds ξαναχτίζονται καθημερινά,
        ''' οπότε δεν κατεβάζουμε ~100 MB κάθε μέρα, μόνο σε νέα έκδοση του ffmpeg.
        ''' </summary>
        Public Shared Function StampOf(d As DownloadInfo) As String
            Return d.Name
        End Function

        ''' <summary>Μπορεί η εφαρμογή να γράψει στον φάκελο tools; (π.χ. φορητή έκδοση μέσα στο Program Files)</summary>
        Public Shared Function CanWriteManagedDir() As Boolean
            Try
                Directory.CreateDirectory(ManagedDir)
                Dim probe = Path.Combine(ManagedDir, ".write_test")
                File.WriteAllText(probe, "")
                File.Delete(probe)
                Return True
            Catch
                Return False
            End Try
        End Function

        ''' <summary>Κατεβάζει το zip και βάζει ffmpeg.exe/ffprobe.exe στο ManagedDir.</summary>
        Public Shared Async Function DownloadAsync(http As HttpClient, d As DownloadInfo, progress As Action(Of Double), ct As CancellationToken) As Task
            Directory.CreateDirectory(ManagedDir)
            Dim tmpZip = Path.Combine(ManagedDir, "download.tmp")
            Try
                Using resp = Await http.GetAsync(d.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                    resp.EnsureSuccessStatusCode()
                    Dim total = If(resp.Content.Headers.ContentLength, d.Size)
                    Using src = Await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(False),
                          dst As New FileStream(tmpZip, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, True)
                        Dim buf(65535) As Byte
                        Dim read As Long = 0
                        Do
                            Dim n = Await src.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(False)
                            If n = 0 Then Exit Do
                            Await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(False)
                            read += n
                            If total > 0 AndAlso progress IsNot Nothing Then progress(read / CDbl(total))
                        Loop
                    End Using
                End Using
                Using zip = ZipFile.OpenRead(tmpZip)
                    For Each wanted In {"ffmpeg.exe", "ffprobe.exe"}
                        Dim entry = zip.Entries.FirstOrDefault(Function(e) e.FullName.Replace("\", "/").EndsWith("/bin/" & wanted, StringComparison.OrdinalIgnoreCase))
                        If entry Is Nothing Then Throw New InvalidDataException(wanted & " not found in " & d.Name)
                        Dim target = Path.Combine(ManagedDir, wanted)
                        Dim newFile = target & ".new"
                        entry.ExtractToFile(newFile, True)
                        File.Move(newFile, target, True)
                    Next
                End Using
                File.WriteAllText(VersionFile, StampOf(d))
            Finally
                Try
                    If File.Exists(tmpZip) Then File.Delete(tmpZip)
                Catch
                End Try
            End Try
        End Function

    End Class

End Namespace
