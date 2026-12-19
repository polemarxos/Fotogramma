Option Strict On
Imports System.IO
Imports System.Net
Imports System.Net.Sockets
Imports System.Threading
Imports System.Threading.Tasks

Namespace Core

    ''' <summary>
    ''' Περνά την έξοδο του ffmpeg (stdout) σε μια τοπική σύνδεση TCP (μόνο 127.0.0.1) για το VLC.
    ''' Το VLC διαβάζει πολύ πιο σωστά από tcp:// παρά από stream της εφαρμογής: με StreamMediaInput
    ''' «τελείωνε» νωρίτερα (π.χ. στο 10ο δευτερόλεπτο) και ο χρόνος του πηδούσε.
    ''' </summary>
    Public NotInheritable Class LiveRelay
        Implements IDisposable

        Private ReadOnly _listener As TcpListener
        Private ReadOnly _cts As New CancellationTokenSource()
        Private _task As Task

        Public ReadOnly Property Port As Integer
        Public ReadOnly Property Url As String
            Get
                Return "tcp://127.0.0.1:" & Port.ToString(Globalization.CultureInfo.InvariantCulture)
            End Get
        End Property
        ''' <summary>Bytes που πέρασαν (για το debug log).</summary>
        Public ReadOnly Property BytesSent As Long
            Get
                Return Interlocked.Read(_sent)
            End Get
        End Property
        Private _sent As Long
        Public Property LastError As String = ""

        Public Sub New(source As Stream)
            _listener = New TcpListener(IPAddress.Loopback, 0)
            _listener.Start(1)
            Port = CType(_listener.LocalEndpoint, IPEndPoint).Port
            _task = Task.Run(Function() PumpAsync(source, _cts.Token))
        End Sub

        Private Async Function PumpAsync(source As Stream, ct As CancellationToken) As Task
            Try
                Using client = Await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(False)
                    _listener.Stop()
                    client.NoDelay = True
                    Using ns = client.GetStream()
                        Dim buf(65535) As Byte
                        Do
                            Dim n = Await source.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(False)
                            If n <= 0 Then Exit Do
                            Await ns.WriteAsync(buf, 0, n, ct).ConfigureAwait(False)
                            Interlocked.Add(_sent, n)
                        Loop
                    End Using
                End Using
            Catch ex As OperationCanceledException
            Catch ex As Exception
                ' Το VLC έκλεισε τη σύνδεση (Stop) ή το ffmpeg τερματίστηκε: τίποτα άλλο να κάνουμε.
                LastError = ex.Message
            Finally
                Try
                    _listener.Stop()
                Catch
                End Try
            End Try
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            _cts.Cancel()
            Try
                _listener.Stop()
            Catch
            End Try
        End Sub
    End Class

End Namespace
