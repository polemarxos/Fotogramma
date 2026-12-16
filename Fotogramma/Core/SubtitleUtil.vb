Option Strict On
Imports System.IO
Imports System.Text

Namespace Core

    Public Module SubtitleUtil

        ''' <summary>
        ''' Αντιγράφει τους υπότιτλους σε προσωρινό αρχείο UTF-8 με απλό όνομα,
        ''' ώστε να μην μπερδεύουν το ffmpeg ειδικοί χαρακτήρες στη διαδρομή ή ελληνικά σε Windows-1253.
        ''' </summary>
        Public Function PrepareForFfmpeg(path As String, tempDir As String) As String
            Dim bytes = File.ReadAllBytes(path)
            Dim text = DecodeSubtitleBytes(bytes)
            Directory.CreateDirectory(tempDir)
            Dim ext = IO.Path.GetExtension(path).ToLowerInvariant()
            If ext = "" Then ext = ".srt"
            Dim target = IO.Path.Combine(tempDir, "sub_" & Guid.NewGuid().ToString("N").Substring(0, 12) & ext)
            File.WriteAllText(target, text, New UTF8Encoding(False))
            Return target
        End Function

        ''' <summary>UTF-8 (με ή χωρίς BOM) ή UTF-16· αλλιώς Windows-1253 (ελληνικά).</summary>
        Public Function DecodeSubtitleBytes(bytes As Byte()) As String
            If bytes.Length >= 2 AndAlso bytes(0) = &HFF AndAlso bytes(1) = &HFE Then Return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)
            If bytes.Length >= 2 AndAlso bytes(0) = &HFE AndAlso bytes(1) = &HFF Then Return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2)
            Dim start = If(bytes.Length >= 3 AndAlso bytes(0) = &HEF AndAlso bytes(1) = &HBB AndAlso bytes(2) = &HBF, 3, 0)
            Try
                Dim strict As New UTF8Encoding(False, True)
                Return strict.GetString(bytes, start, bytes.Length - start)
            Catch ex As DecoderFallbackException
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
                Return Encoding.GetEncoding(1253).GetString(bytes)
            End Try
        End Function

        ''' <summary>Διαδρομή για την επιλογή filename του φίλτρου subtitles (π.χ. C\:/Temp/sub.srt).</summary>
        Public Function EscapeForFilter(path As String) As String
            ' Η διαδρομή είναι πάντα το προσωρινό αρχείο του PrepareForFfmpeg (απλό όνομα),
            ' οπότε αρκεί η διαφυγή της άνω-κάτω τελείας του δίσκου και οι κάθετες.
            Dim p = path.Replace("\", "/").Replace("'", "")
            p = p.Replace(":", "\:")
            Return "'" & p & "'"
        End Function

    End Module

End Namespace
