Option Strict On
Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports Fotogramma.Core

Namespace UI

    ''' <summary>Μικρογραφίες και κυματομορφές για τη γραμμή χρόνου (φτιάχνονται στο παρασκήνιο με ffmpeg, μόνο στη μνήμη).</summary>
    Public Class MediaCache
        Implements IDisposable

        Public Class Thumbs
            Public Property Interval As Double
            Public Property Images As New List(Of Image)
        End Class

        Private ReadOnly _thumbs As New Dictionary(Of String, Thumbs)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _waves As New Dictionary(Of String, Single())(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _posters As New Dictionary(Of String, Image)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _pending As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _gate As New SemaphoreSlim(2)
        Private ReadOnly _cts As New CancellationTokenSource()
        Public Const WaveRate As Integer = 100   ' τιμές ανά δευτερόλεπτο

        ''' <summary>Νέα δεδομένα είναι έτοιμα (καλείται στο νήμα του UI μέσω του owner).</summary>
        Public Event Updated As EventHandler

        Public Function GetThumbs(path As String) As Thumbs
            SyncLock _thumbs
                Dim t As Thumbs = Nothing
                Return If(_thumbs.TryGetValue(path, t), t, Nothing)
            End SyncLock
        End Function

        ''' <summary>Μία μεγαλύτερη μικρογραφία για τη βιβλιοθήκη.</summary>
        Public Function GetPoster(path As String) As Image
            SyncLock _posters
                Dim i As Image = Nothing
                Return If(_posters.TryGetValue(path, i), i, Nothing)
            End SyncLock
        End Function

        Public Function GetWave(path As String) As Single()
            SyncLock _waves
                Dim w As Single() = Nothing
                Return If(_waves.TryGetValue(path, w), w, Nothing)
            End SyncLock
        End Function

        ''' <summary>Ζητά μικρογραφίες/κυματομορφή για ένα αρχείο (μία φορά).</summary>
        Public Sub Request(info As MediaInfo)
            If info Is Nothing OrElse Not AppState.Tools.IsAvailable Then Return
            SyncLock _pending
                If Not _pending.Add(info.Path) Then Return
            End SyncLock
            Dim ct = _cts.Token
            Task.Run(Async Function()
                         Await _gate.WaitAsync(ct)
                         Try
                             If info.HasVideo Then
                                 Await LoadPosterAsync(info, ct)
                                 RaiseEvent Updated(Me, EventArgs.Empty)
                                 Await LoadThumbsAsync(info, ct)
                             End If
                             If info.HasAudio Then Await LoadWaveAsync(info, ct)
                         Catch
                         Finally
                             _gate.Release()
                         End Try
                         RaiseEvent Updated(Me, EventArgs.Empty)
                     End Function)
        End Sub

        Private Async Function LoadPosterAsync(info As MediaInfo, ct As CancellationToken) As Task
            Dim args As New List(Of String) From {"-hide_banner", "-nostdin", "-loglevel", "error"}
            If Not info.IsImage AndAlso info.Duration > 2 Then args.AddRange({"-ss", (info.Duration * 0.1).ToString("0.###", Globalization.CultureInfo.InvariantCulture)})
            args.AddRange({"-i", info.Path, "-frames:v", "1", "-vf", "scale=240:-2", "-c:v", "mjpeg", "-q:v", "4", "-f", "image2pipe", "-"})
            Try
                Dim bytes = Await FfmpegRunner.CaptureBytesAsync(AppState.Tools.FfmpegPath, args, ct, 60000)
                Using ms As New MemoryStream(bytes), img = Image.FromStream(ms)
                    Dim bmp As New Bitmap(img)
                    SyncLock _posters
                        _posters(info.Path) = bmp
                    End SyncLock
                End Using
            Catch ex As OperationCanceledException
                Throw
            Catch
            End Try
        End Function

        Private Async Function LoadThumbsAsync(info As MediaInfo, ct As CancellationToken) As Task
            Dim count = 60
            Dim interval = Math.Max(0.5, info.Duration / count)
            Dim dir = Path.Combine(AppPaths.TempDir, "thumbs_" & Guid.NewGuid().ToString("N").Substring(0, 8))
            Directory.CreateDirectory(dir)
            Try
                Dim args = New List(Of String) From {"-hide_banner", "-nostdin", "-loglevel", "error", "-skip_frame", "nokey", "-i", info.Path,
                    "-vf", "fps=1/" & interval.ToString("0.###", Globalization.CultureInfo.InvariantCulture) & ",scale=-2:54",
                    "-fps_mode", "vfr", "-q:v", "6", "-frames:v", (count + 2).ToString(), Path.Combine(dir, "t%04d.jpg")}
                Await FfmpegRunner.CaptureAsync(AppState.Tools.FfmpegPath, args, ct, 180000)
                Dim t As New Thumbs With {.Interval = interval}
                For Each f In Directory.GetFiles(dir, "t*.jpg").OrderBy(Function(x) x)
                    Using fs = File.OpenRead(f), img = Image.FromStream(fs)
                        t.Images.Add(New Bitmap(img))
                    End Using
                Next
                If t.Images.Count > 0 Then
                    SyncLock _thumbs
                        _thumbs(info.Path) = t
                    End SyncLock
                End If
            Finally
                Try
                    Directory.Delete(dir, True)
                Catch
                End Try
            End Try
        End Function

        Private Async Function LoadWaveAsync(info As MediaInfo, ct As CancellationToken) As Task
            Dim psi As New ProcessStartInfo(AppState.Tools.FfmpegPath) With {
                .UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True}
            For Each a In {"-hide_banner", "-nostdin", "-loglevel", "error", "-i", info.Path, "-map", "0:a:0", "-ac", "1", "-ar", "8000", "-f", "s16le", "-"}
                psi.ArgumentList.Add(a)
            Next
            Using p = Process.Start(psi)
                Dim errTask = p.StandardError.ReadToEndAsync()
                Dim peaks As New List(Of Single)
                Dim perPeak = 8000 \ WaveRate
                Dim buf(16383) As Byte
                Dim carry As Integer = -1
                Dim count = 0, maxV = 0
                Using s = p.StandardOutput.BaseStream, reg = ct.Register(Sub()
                                                                            Try
                                                                                p.Kill()
                                                                            Catch
                                                                            End Try
                                                                        End Sub)
                    Do
                        Dim n = Await s.ReadAsync(buf.AsMemory(0, buf.Length), ct)
                        If n = 0 Then Exit Do
                        Dim i = 0
                        If carry >= 0 Then
                            Dim v = Math.Abs(CInt(BitConverter.ToInt16(New Byte() {CByte(carry), buf(0)}, 0)))
                            maxV = Math.Max(maxV, v) : count += 1 : i = 1 : carry = -1
                        End If
                        While i + 1 < n
                            Dim v = Math.Abs(CInt(BitConverter.ToInt16(buf, i)))
                            If v > maxV Then maxV = v
                            count += 1
                            If count >= perPeak Then
                                peaks.Add(CSng(Math.Min(1.0, maxV / 32768.0)))
                                count = 0 : maxV = 0
                            End If
                            i += 2
                        End While
                        If i < n Then carry = buf(i)
                    Loop
                End Using
                Await p.WaitForExitAsync(ct)
                Await errTask
                If peaks.Count > 0 Then
                    ' Κανονικοποίηση ώστε και οι σιγανοί ήχοι να φαίνονται.
                    Dim m = Math.Max(0.05F, peaks.Max())
                    Dim arr = peaks.Select(Function(x) Math.Min(1.0F, x / m)).ToArray()
                    SyncLock _waves
                        _waves(info.Path) = arr
                    End SyncLock
                End If
            End Using
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            _cts.Cancel()
            SyncLock _thumbs
                For Each t In _thumbs.Values
                    For Each i In t.Images
                        i.Dispose()
                    Next
                Next
                _thumbs.Clear()
            End SyncLock
            SyncLock _posters
                For Each i In _posters.Values
                    i.Dispose()
                Next
                _posters.Clear()
            End SyncLock
        End Sub
    End Class

End Namespace
