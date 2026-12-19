Option Strict On
Imports System.Diagnostics
Imports System.Globalization
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading

Namespace Core

    Public Class ProgressInfo
        Public Property Fraction As Double
        Public Property Seconds As Double
        Public Property Speed As String = ""
    End Class

    ''' <summary>Διαβάζει την έξοδο του "-progress pipe:1".</summary>
    Public Class ProgressParser
        Private ReadOnly _duration As Double
        Public Property Current As New ProgressInfo

        Public Sub New(durationSec As Double)
            _duration = durationSec
        End Sub

        ''' <summary>Επιστρέφει True όταν ολοκληρώθηκε ένα μπλοκ προόδου (γραμμή progress=...).</summary>
        Public Function Feed(line As String) As Boolean
            If String.IsNullOrEmpty(line) Then Return False
            Dim eq = line.IndexOf("="c)
            If eq <= 0 Then Return False
            Dim key = line.Substring(0, eq).Trim()
            Dim value = line.Substring(eq + 1).Trim()
            Select Case key
                Case "out_time_us", "out_time_ms"
                    Dim us As Long
                    If Long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, us) AndAlso us >= 0 Then
                        Current.Seconds = us / 1000000.0
                        If _duration > 0 Then Current.Fraction = Math.Max(0, Math.Min(1, Current.Seconds / _duration))
                    End If
                Case "speed"
                    Current.Speed = value
                Case "progress"
                    If value = "end" Then Current.Fraction = 1
                    Return True
            End Select
            Return False
        End Function
    End Class

    Public Class RunResult
        Public Property ExitCode As Integer
        Public Property Cancelled As Boolean
        Public Property ErrorText As String = ""
        Public ReadOnly Property Success As Boolean
            Get
                Return ExitCode = 0 AndAlso Not Cancelled
            End Get
        End Property
    End Class

    ''' <summary>Τρέχει ffmpeg/ffprobe χωρίς παράθυρο, με πρόοδο, ακύρωση και παύση.</summary>
    Public Class FfmpegRunner
        Private _process As Process
        Private _paused As Boolean
        Private _pendingPause As Boolean

        Public Shared Function QuoteArgs(args As IEnumerable(Of String)) As String
            Return String.Join(" ", args.Select(AddressOf Quote))
        End Function

        Private Shared Function Quote(s As String) As String
            If s = "" Then Return """"""
            If s.IndexOfAny({" "c, """"c, ChrW(9)}) < 0 Then Return s
            Return """" & s.Replace("""", "\""") & """"
        End Function

        Public Async Function RunAsync(exe As String, args As IEnumerable(Of String), durationSec As Double,
                                       progress As Action(Of ProgressInfo), ct As CancellationToken) As Task(Of RunResult)
            Dim psi As New ProcessStartInfo(exe) With {
                .UseShellExecute = False, .CreateNoWindow = True,
                .RedirectStandardOutput = True, .RedirectStandardError = True,
                .StandardOutputEncoding = Encoding.UTF8, .StandardErrorEncoding = Encoding.UTF8
            }
            For Each a In args
                psi.ArgumentList.Add(a)
            Next
            Dim parser As New ProgressParser(durationSec)
            Dim errBuf As New StringBuilder()
            Dim result As New RunResult
            AppLog.Write("run: " & AppLog.CommandLine(exe, args))

            Using p As New Process With {.StartInfo = psi, .EnableRaisingEvents = True}
                AddHandler p.OutputDataReceived, Sub(s, e)
                                                     If e.Data IsNot Nothing AndAlso parser.Feed(e.Data) AndAlso progress IsNot Nothing Then
                                                         progress(New ProgressInfo With {.Fraction = parser.Current.Fraction, .Seconds = parser.Current.Seconds, .Speed = parser.Current.Speed})
                                                     End If
                                                 End Sub
                AddHandler p.ErrorDataReceived, Sub(s, e)
                                                    If e.Data Is Nothing Then Return
                                                    SyncLock errBuf
                                                        If errBuf.Length < 200000 Then errBuf.AppendLine(e.Data)
                                                    End SyncLock
                                                End Sub
                p.Start()
                _process = p
                If _pendingPause Then
                    _pendingPause = False
                    Pause()
                End If
                Try
                    p.PriorityClass = ProcessPriorityClass.BelowNormal
                Catch
                End Try
                p.BeginOutputReadLine()
                p.BeginErrorReadLine()
                Using reg = ct.Register(Sub() KillQuietly(p))
                    Await p.WaitForExitAsync().ConfigureAwait(False)
                End Using
                p.WaitForExit()
                _process = Nothing
                result.ExitCode = p.ExitCode
                result.Cancelled = ct.IsCancellationRequested
                SyncLock errBuf
                    result.ErrorText = errBuf.ToString().Trim()
                End SyncLock
            End Using
            If result.Cancelled Then
                AppLog.Write("run: cancelled")
            ElseIf result.ExitCode <> 0 Then
                AppLog.Write("run: exit " & result.ExitCode.ToString() & Environment.NewLine & "    " & AppLog.Tail(result.ErrorText, 25))
            Else
                AppLog.Write("run: ok")
            End If
            Return result
        End Function

        ''' <summary>Τρέχει και επιστρέφει όλη την έξοδο (για ffprobe, -encoders κ.λπ.).</summary>
        Public Shared Async Function CaptureAsync(exe As String, args As IEnumerable(Of String), ct As CancellationToken, Optional timeoutMs As Integer = 60000) As Task(Of (ExitCode As Integer, StdOut As String, StdErr As String))
            Dim psi As New ProcessStartInfo(exe) With {
                .UseShellExecute = False, .CreateNoWindow = True,
                .RedirectStandardOutput = True, .RedirectStandardError = True,
                .StandardOutputEncoding = Encoding.UTF8, .StandardErrorEncoding = Encoding.UTF8
            }
            For Each a In args
                psi.ArgumentList.Add(a)
            Next
            Using p = Process.Start(psi)
                Dim outTask = p.StandardOutput.ReadToEndAsync()
                Dim errTask = p.StandardError.ReadToEndAsync()
                Using cts = CancellationTokenSource.CreateLinkedTokenSource(ct)
                    cts.CancelAfter(timeoutMs)
                    Try
                        Await p.WaitForExitAsync(cts.Token).ConfigureAwait(False)
                    Catch ex As OperationCanceledException
                        KillQuietly(p)
                        Throw
                    End Try
                End Using
                Return (p.ExitCode, Await outTask.ConfigureAwait(False), Await errTask.ConfigureAwait(False))
            End Using
        End Function

        ''' <summary>Τρέχει και επιστρέφει τα bytes της εξόδου (π.χ. καρέ JPEG).</summary>
        Public Shared Async Function CaptureBytesAsync(exe As String, args As IEnumerable(Of String), ct As CancellationToken, Optional timeoutMs As Integer = 60000) As Task(Of Byte())
            Dim psi As New ProcessStartInfo(exe) With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True}
            For Each a In args
                psi.ArgumentList.Add(a)
            Next
            Using p = Process.Start(psi), ms As New IO.MemoryStream()
                Dim errTask = p.StandardError.ReadToEndAsync()
                Using cts = CancellationTokenSource.CreateLinkedTokenSource(ct)
                    cts.CancelAfter(timeoutMs)
                    Try
                        Await p.StandardOutput.BaseStream.CopyToAsync(ms, cts.Token).ConfigureAwait(False)
                        Await p.WaitForExitAsync(cts.Token).ConfigureAwait(False)
                    Catch ex As OperationCanceledException
                        KillQuietly(p)
                        Throw
                    End Try
                End Using
                Await errTask.ConfigureAwait(False)
                If p.ExitCode <> 0 Then
                    AppLog.Write("capture failed (exit " & p.ExitCode.ToString() & "): " & AppLog.CommandLine(exe, args) & Environment.NewLine & "    " & AppLog.Tail(errTask.Result, 20))
                    Throw New InvalidOperationException(ShortError(errTask.Result))
                End If
                Return ms.ToArray()
            End Using
        End Function

        Public Shared Sub KillQuietly(p As Process)
            Try
                If Not p.HasExited Then p.Kill(True)
            Catch
            End Try
        End Sub

        Public ReadOnly Property IsPaused As Boolean
            Get
                Return _paused
            End Get
        End Property

        Public Sub Pause()
            Dim p = _process
            If p Is Nothing Then
                _pendingPause = True
                Return
            End If
            If _paused OrElse Not OperatingSystem.IsWindows() Then Return
            Try
                NtSuspendProcess(p.Handle)
                _paused = True
            Catch
            End Try
        End Sub

        Public Sub [Resume]()
            _pendingPause = False
            Dim p = _process
            If p Is Nothing OrElse Not _paused OrElse Not OperatingSystem.IsWindows() Then Return
            Try
                NtResumeProcess(p.Handle)
            Catch
            End Try
            _paused = False
        End Sub

        <DllImport("ntdll.dll")>
        Private Shared Function NtSuspendProcess(handle As IntPtr) As Integer
        End Function

        <DllImport("ntdll.dll")>
        Private Shared Function NtResumeProcess(handle As IntPtr) As Integer
        End Function

        ''' <summary>Σύντομο μήνυμα σφάλματος από την έξοδο του ffmpeg (οι τελευταίες γραμμές).</summary>
        Public Shared Function ShortError(stderr As String) As String
            If String.IsNullOrWhiteSpace(stderr) Then Return ""
            Dim lines = stderr.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)
            Return String.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - 4)))
        End Function
    End Class

End Namespace
