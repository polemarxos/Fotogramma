Option Strict On
Imports System.IO
Imports System.Net.Sockets
Imports Fotogramma.Core
Imports Xunit

Public Class LiveRelayTests

    ''' <summary>Όλα τα bytes της πηγής φτάνουν στον αναγνώστη TCP, και η σύνδεση κλείνει στο τέλος (όπως το περιμένει το VLC).</summary>
    <Fact>
    Public Sub RelaysWholeStreamOverLoopback()
        Dim data(3 * 1024 * 1024 + 123) As Byte
        Dim rnd As New Random(7)
        rnd.NextBytes(data)
        Using relay As New LiveRelay(New MemoryStream(data))
            Assert.StartsWith("tcp://127.0.0.1:", relay.Url)
            Using c As New TcpClient()
                c.Connect("127.0.0.1", relay.Port)
                Using ns = c.GetStream(), ms As New MemoryStream()
                    ns.CopyTo(ms)
                    Assert.Equal(data, ms.ToArray())
                End Using
            End Using
            Assert.Equal(CLng(data.Length), relay.BytesSent)
        End Using
    End Sub

    <Fact>
    Public Sub DisposeBeforeConnectDoesNotHang()
        Dim relay As New LiveRelay(New MemoryStream(New Byte(10) {}))
        relay.Dispose()
        Using c As New TcpClient()
            Assert.ThrowsAny(Of Exception)(Sub() c.Connect("127.0.0.1", relay.Port))
        End Using
    End Sub
End Class
