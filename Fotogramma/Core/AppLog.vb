Option Strict On
Imports System.Text

Namespace Core

    ''' <summary>
    ''' Καταγραφή για αποσφαλμάτωση (στη μνήμη, οι τελευταίες γραμμές): εντολές ffmpeg, σφάλματα, εξαιρέσεις.
    ''' Βοήθεια → «Αντιγραφή αρχείου καταγραφής» τη βάζει στο πρόχειρο.
    ''' </summary>
    Public Module AppLog
        Private ReadOnly _lines As New LinkedList(Of String)
        Private Const MaxLines As Integer = 1500

        Public Sub Write(message As String)
            If String.IsNullOrEmpty(message) Then Return
            Dim line = DateTime.Now.ToString("HH:mm:ss.fff", Globalization.CultureInfo.InvariantCulture) & "  " & message
            SyncLock _lines
                _lines.AddLast(line)
                While _lines.Count > MaxLines
                    _lines.RemoveFirst()
                End While
            End SyncLock
        End Sub

        Public Sub Write(ex As Exception, context As String)
            If ex Is Nothing Then Return
            Write("ERROR " & context & ": " & ex.ToString())
        End Sub

        ''' <summary>Μια εντολή ffmpeg όπως θα γραφόταν στη γραμμή εντολών (με εισαγωγικά όπου χρειάζονται).</summary>
        Public Function CommandLine(exe As String, args As IEnumerable(Of String)) As String
            Dim sb As New StringBuilder(IO.Path.GetFileName(exe))
            For Each a In args
                sb.Append(" "c)
                If a = "" OrElse a.IndexOfAny({" "c, """"c, "'"c, ";"c, "["c}) >= 0 Then
                    sb.Append(""""c).Append(a.Replace("""", "\""")).Append(""""c)
                Else
                    sb.Append(a)
                End If
            Next
            Return sb.ToString()
        End Function

        ''' <summary>Οι τελευταίες γραμμές του stderr (για σφάλματα).</summary>
        Public Function Tail(text As String, lines As Integer) As String
            If String.IsNullOrEmpty(text) Then Return ""
            Dim l = text.Replace(vbCr, "").Split(ChrW(10)).Where(Function(x) x.Trim() <> "").ToList()
            Return String.Join(Environment.NewLine & "    ", l.Skip(Math.Max(0, l.Count - lines)))
        End Function

        Public Function Snapshot() As String
            SyncLock _lines
                Return String.Join(Environment.NewLine, _lines)
            End SyncLock
        End Function

        Public Sub Clear()
            SyncLock _lines
                _lines.Clear()
            End SyncLock
        End Sub
    End Module

End Namespace
