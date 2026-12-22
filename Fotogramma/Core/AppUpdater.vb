Option Strict On
Imports System.IO
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Threading

Namespace Core

    ''' <summary>Αυτόματη ενημέρωση από τα GitHub Releases του polemarxos/Fotogramma.</summary>
    Public Module AppUpdater

        Public Const Repo As String = "polemarxos/Fotogramma"
        Public Const LatestApi As String = "https://api.github.com/repos/" & Repo & "/releases/latest"

        Public Class ReleaseInfo
            Public Property Version As Version
            Public Property Tag As String = ""
            Public Property Notes As String = ""
            Public Property SetupUrl As String = ""
            Public Property SetupName As String = ""
            Public Property SumsUrl As String = ""
            Public Property ZipName As String = ""
            Public Property ZipUrl As String = ""
            Public Property PageUrl As String = ""
        End Class

        Public Function ParseVersion(tag As String) As Version
            Dim t = If(tag, "").Trim().TrimStart("v"c, "V"c)
            Dim dash = t.IndexOf("-"c)
            If dash > 0 Then t = t.Substring(0, dash)
            Dim v As Version = Nothing
            If Version.TryParse(t, v) Then Return v
            Dim n As Integer
            If Integer.TryParse(t, n) Then Return New Version(n, 0)
            Return Nothing
        End Function

        Public Function IsNewer(latest As Version, current As Version) As Boolean
            If latest Is Nothing OrElse current Is Nothing Then Return False
            Return Normalize(latest) > Normalize(current)
        End Function

        Private Function Normalize(v As Version) As Version
            Return New Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build))
        End Function

        Public Function ParseRelease(json As String) As ReleaseInfo
            Using doc = JsonDocument.Parse(json)
                Dim root = doc.RootElement
                Dim r As New ReleaseInfo With {.Tag = root.GetProperty("tag_name").GetString()}
                r.Version = ParseVersion(r.Tag)
                Dim body As JsonElement
                If root.TryGetProperty("body", body) AndAlso body.ValueKind = JsonValueKind.String Then r.Notes = body.GetString()
                Dim page As JsonElement
                If root.TryGetProperty("html_url", page) Then r.PageUrl = page.GetString()
                Dim assets As JsonElement
                If root.TryGetProperty("assets", assets) Then
                    For Each a In assets.EnumerateArray()
                        Dim name = a.GetProperty("name").GetString()
                        Dim url = a.GetProperty("browser_download_url").GetString()
                        If name.StartsWith("Fotogramma-Setup-", StringComparison.OrdinalIgnoreCase) AndAlso name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) Then
                            r.SetupName = name : r.SetupUrl = url
                        ElseIf name.StartsWith("Fotogramma-win-x64", StringComparison.OrdinalIgnoreCase) AndAlso name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) Then
                            r.ZipName = name : r.ZipUrl = url
                        ElseIf name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) Then
                            r.SumsUrl = url
                        End If
                    Next
                End If
                Return r
            End Using
        End Function

        ''' <summary>
        ''' Βρίσκει το τελευταίο release χωρίς το GitHub API (όριο 60 κλήσεων/ώρα ανά σύνδεση):
        ''' η σελίδα /releases/latest ανακατευθύνει στο /releases/tag/x.y.z και τα αρχεία έχουν σταθερά ονόματα.
        ''' </summary>
        Public Async Function GetLatestAsync(http As HttpClient, ct As CancellationToken) As Task(Of ReleaseInfo)
            Dim finalUrl As String
            Using req As New HttpRequestMessage(HttpMethod.Head, "https://github.com/" & Repo & "/releases/latest")
                Using resp = Await http.SendAsync(req, ct).ConfigureAwait(False)
                    resp.EnsureSuccessStatusCode()
                    finalUrl = resp.RequestMessage.RequestUri.ToString()
                End Using
            End Using
            Dim r = FromTagUrl(finalUrl)
            If r Is Nothing Then Throw New InvalidDataException("No release found")
            Try
                Dim changelog = Await http.GetStringAsync("https://raw.githubusercontent.com/" & Repo & "/" & r.Tag & "/CHANGELOG.md", ct).ConfigureAwait(False)
                r.Notes = ChangelogSection(changelog, r.Tag)
            Catch ex As OperationCanceledException
                Throw
            Catch
            End Try
            Return r
        End Function

        ''' <summary>Από ".../releases/tag/1.2.3" φτιάχνει τις διευθύνσεις των αρχείων του release.</summary>
        Public Function FromTagUrl(url As String) As ReleaseInfo
            Dim marker = "/releases/tag/"
            Dim i = If(url, "").IndexOf(marker, StringComparison.OrdinalIgnoreCase)
            If i < 0 Then Return Nothing
            Dim tag = Uri.UnescapeDataString(url.Substring(i + marker.Length).Split({"?"c, "#"c, "/"c})(0))
            Dim v = ParseVersion(tag)
            If v Is Nothing Then Return Nothing
            Dim baseUrl = "https://github.com/" & Repo & "/releases/download/" & Uri.EscapeDataString(tag) & "/"
            Dim setup = "Fotogramma-Setup-" & v.ToString(3) & ".exe"
            Return New ReleaseInfo With {.Tag = tag, .Version = v, .SetupName = setup, .SetupUrl = baseUrl & setup,
                                         .ZipName = ZipName(v), .ZipUrl = baseUrl & ZipName(v),
                                         .SumsUrl = baseUrl & "SHA256SUMS.txt", .PageUrl = url}
        End Function

        ''' <summary>Η ενότητα "## x.y.z" του CHANGELOG.md.</summary>
        Public Function ChangelogSection(changelog As String, version As String) As String
            Dim sb As New Text.StringBuilder()
            Dim inside = False
            For Each line In changelog.Replace(vbCr, "").Split(ChrW(10))
                If line.StartsWith("## ") Then
                    If inside Then Exit For
                    inside = line.Substring(3).Trim().Split(" "c)(0) = version
                    Continue For
                End If
                If inside Then sb.AppendLine(line)
            Next
            Return sb.ToString().Trim()
        End Function

        ''' <summary>Το GitHub περιόρισε τις κλήσεις (403/429).</summary>
        Public Function IsRateLimit(ex As Exception) As Boolean
            Dim h = TryCast(ex, HttpRequestException)
            Return h IsNot Nothing AndAlso h.StatusCode.HasValue AndAlso (CInt(h.StatusCode.Value) = 403 OrElse CInt(h.StatusCode.Value) = 429)
        End Function

        ''' <summary>Βρίσκει το hash ενός αρχείου μέσα σε SHA256SUMS.txt ("hash  όνομα").</summary>
        Public Function FindHash(sums As String, fileName As String) As String
            For Each line In sums.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                Dim parts = line.Trim().Split({" "c, ChrW(9)}, 2, StringSplitOptions.RemoveEmptyEntries)
                If parts.Length = 2 AndAlso parts(1).Trim().TrimStart("*"c).Equals(fileName, StringComparison.OrdinalIgnoreCase) Then
                    Return parts(0).Trim().ToLowerInvariant()
                End If
            Next
            Return ""
        End Function

        ''' <summary>Κατεβάζει το setup και ελέγχει το SHA-256. Επιστρέφει τη διαδρομή του.</summary>
        Public Async Function DownloadSetupAsync(http As HttpClient, r As ReleaseInfo, progress As Action(Of Double), ct As CancellationToken) As Task(Of String)
            If r.SetupUrl = "" OrElse r.SumsUrl = "" Then Throw New InvalidDataException("Release has no setup or checksums")
            Dim sums = Await http.GetStringAsync(r.SumsUrl, ct).ConfigureAwait(False)
            Dim expected = FindHash(sums, r.SetupName)
            If expected = "" Then Throw New InvalidDataException("No checksum for " & r.SetupName)
            Dim dir = Path.Combine(AppPaths.DataDir, "update")
            Directory.CreateDirectory(dir)
            Dim target = Path.Combine(dir, r.SetupName)
            Using resp = Await http.GetAsync(r.SetupUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                resp.EnsureSuccessStatusCode()
                Dim total = If(resp.Content.Headers.ContentLength, 0L)
                Using src = Await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(False),
                      dst As New FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 65536, True)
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
            Dim actual As String
            Using fs = File.OpenRead(target)
                actual = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant()
            End Using
            If actual <> expected Then
                File.Delete(target)
                Throw New InvalidDataException("Checksum mismatch")
            End If
            Return target
        End Function

        ' ================= Ενημέρωση στη θέση της (όπως το LocalMind) =================
        ' Κατεβαίνει μόνο το φορητό zip (όχι το setup), αντικαθιστά τα αρχεία της εφαρμογής δίπλα στο exe και η νέα
        ' έκδοση ανοίγει στην επόμενη εκκίνηση. Τα αρχεία που χρησιμοποιούνται (το exe, βιβλιοθήκες) μετονομάζονται σε
        ' .old (τα Windows το επιτρέπουν) και σβήνονται στην επόμενη εκκίνηση. Ο φάκελος tools (ffmpeg) δεν αγγίζεται.

        Public Function ZipName(v As Version) As String
            Return "Fotogramma-win-x64-" & v.ToString(3) & ".zip"
        End Function

        ''' <summary>Μπορεί η εφαρμογή να γράψει στον φάκελό της; (όχι σε Program Files χωρίς δικαίωμα)</summary>
        Public Function CanWriteAppDir(appDir As String) As Boolean
            Try
                Dim probe = Path.Combine(appDir, ".write_test_" & Guid.NewGuid().ToString("N").Substring(0, 8))
                File.WriteAllText(probe, "x")
                File.Delete(probe)
                Return True
            Catch
                Return False
            End Try
        End Function

        ''' <summary>Κατεβάζει ένα αρχείο του release και ελέγχει το SHA-256 του από το SHA256SUMS.txt.</summary>
        Public Async Function DownloadAssetAsync(http As HttpClient, r As ReleaseInfo, name As String, url As String,
                                                 progress As Action(Of Double), ct As CancellationToken) As Task(Of String)
            If r.SumsUrl = "" Then Throw New InvalidDataException("Release has no checksums")
            Dim sums = Await http.GetStringAsync(r.SumsUrl, ct).ConfigureAwait(False)
            Dim expected = FindHash(sums, name)
            If expected = "" Then Throw New InvalidDataException("No checksum for " & name)
            Dim dir = Path.Combine(AppPaths.DataDir, "update")
            Directory.CreateDirectory(dir)
            Dim target = Path.Combine(dir, name)
            Using resp = Await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                resp.EnsureSuccessStatusCode()
                Dim total = If(resp.Content.Headers.ContentLength, 0L)
                Using src = Await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(False),
                      dst As New FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 65536, True)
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
            Dim actual As String
            Using fs = File.OpenRead(target)
                actual = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant()
            End Using
            If actual <> expected Then
                File.Delete(target)
                Throw New InvalidDataException("Checksum mismatch")
            End If
            Return target
        End Function

        ''' <summary>
        ''' Αντικαθιστά τα αρχεία της εφαρμογής με αυτά του zip. Επιστρέφει πόσα αρχεία άλλαξαν.
        ''' Αν κάτι αποτύχει στη μέση, επαναφέρει όσα είχαν ήδη αντικατασταθεί.
        ''' </summary>
        Public Function InstallZip(zipPath As String, appDir As String, exeName As String) As Integer
            Dim staging = Path.Combine(appDir, "_update")
            If Directory.Exists(staging) Then Directory.Delete(staging, True)
            IO.Compression.ZipFile.ExtractToDirectory(zipPath, staging)
            Dim root = staging
            ' Το zip μπορεί να έχει τα αρχεία μέσα σε έναν φάκελο.
            If Not File.Exists(Path.Combine(root, exeName)) Then
                Dim inner = Directory.GetDirectories(staging).FirstOrDefault(Function(d) File.Exists(Path.Combine(d, exeName)))
                If inner Is Nothing Then
                    Directory.Delete(staging, True)
                    Throw New InvalidDataException(exeName & " not found in the update")
                End If
                root = inner
            End If
            Dim done As New List(Of (Target As String, Backup As String))
            Try
                For Each src In Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                    Dim rel = Path.GetRelativePath(root, src)
                    If rel.StartsWith("tools" & Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) Then Continue For
                    Dim target = Path.Combine(appDir, rel)
                    Directory.CreateDirectory(Path.GetDirectoryName(target))
                    Dim backup = ""
                    If File.Exists(target) Then
                        ' Πάντα μετονομασία (και για αρχεία που χρησιμοποιούνται τώρα), ώστε να γίνεται επαναφορά.
                        backup = target & ".old"
                        If File.Exists(backup) Then
                            Try
                                File.Delete(backup)
                            Catch
                                backup = target & "." & Guid.NewGuid().ToString("N").Substring(0, 6) & ".old"
                            End Try
                        End If
                        File.Move(target, backup)
                    End If
                    done.Add((target, backup))
                    File.Copy(src, target, True)
                Next
                ' Plugins του LibVLC που δεν υπάρχουν πια στη νέα έκδοση: φεύγουν (το VLC φορτώνει ό,τι βρει στον φάκελο).
                Dim inZip As New HashSet(Of String)(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(Function(f) Path.GetRelativePath(root, f)), StringComparer.OrdinalIgnoreCase)
                Dim vlcDir = Path.Combine(appDir, "libvlc")
                If Directory.Exists(vlcDir) AndAlso inZip.Any(Function(x) x.StartsWith("libvlc" & Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) Then
                    For Each f In Directory.EnumerateFiles(vlcDir, "*", SearchOption.AllDirectories).ToList()
                        If f.EndsWith(".old", StringComparison.OrdinalIgnoreCase) OrElse inZip.Contains(Path.GetRelativePath(appDir, f)) Then Continue For
                        Dim bak = f & ".old"
                        If File.Exists(bak) Then File.Delete(bak)
                        File.Move(f, bak)
                        done.Add((f, bak))
                    Next
                End If
            Catch
                ' Επαναφορά: η εφαρμογή πρέπει να μένει όπως ήταν.
                For Each d In Enumerable.Reverse(done)
                    Try
                        If File.Exists(d.Target) Then File.Delete(d.Target)
                        If d.Backup <> "" Then File.Move(d.Backup, d.Target)
                    Catch
                    End Try
                Next
                Throw
            Finally
                Try
                    Directory.Delete(staging, True)
                Catch
                End Try
            End Try
            Return done.Count
        End Function

        ''' <summary>Στην εκκίνηση: σβήνει τα .old της προηγούμενης ενημέρωσης (όχι μέσα στο tools).</summary>
        Public Sub CleanupOldFiles(appDir As String)
            Try
                For Each f In Directory.EnumerateFiles(appDir, "*.old", SearchOption.AllDirectories)
                    If Path.GetRelativePath(appDir, f).StartsWith("tools" & Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) Then Continue For
                    Try
                        File.Delete(f)
                    Catch
                    End Try
                Next
                Dim staging = Path.Combine(appDir, "_update")
                If Directory.Exists(staging) Then Directory.Delete(staging, True)
            Catch
            End Try
        End Sub

        Public Function CreateHttp() As HttpClient
            Dim h As New HttpClient With {.Timeout = TimeSpan.FromMinutes(30)}
            h.DefaultRequestHeaders.UserAgent.ParseAdd("Fotogramma/" & If(Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(), "1.0"))
            Return h
        End Function

    End Module

End Namespace
