Option Strict On
Imports System.Globalization
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks

Namespace Core

    ''' <summary>Μια ατάκα υποτίτλου για την προβολή στο παράθυρο «Υπότιτλοι».</summary>
    Public Class SubtitleCue
        Public Property Start As Double
        Public Property [End] As Double
        Public Property Text As String = ""
        ''' <summary>Το κείμενο όπως είναι στο αρχείο (με αλλαγές γραμμής και ετικέτες), για εγγραφή.</summary>
        Public Property Raw As String = ""
    End Class

    ''' <summary>Εργαλεία για τους υπότιτλους μέσα σε αρχεία βίντεο (μαζική μετατροπή): προβολή, εξαγωγή, δείγμα καψίματος.</summary>
    Public Module SubtitleTracks

        Private Function F(v As Double) As String
            Return v.ToString("0.###", CultureInfo.InvariantCulture)
        End Function

        ''' <summary>Ορίσματα για εξαγωγή υπότιτλου-κειμένου σε αρχείο (.ass κρατά τη μορφοποίηση, αλλιώς .srt).</summary>
        Public Function ExtractArgs(info As MediaInfo, s As StreamInfo, outPath As String) As List(Of String)
            Return New List(Of String) From {"-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-i", info.Path,
                                             "-map", "0:" & s.Index.ToString(CultureInfo.InvariantCulture), "-c:s", If(IsAss(s), "ass", "srt"), outPath}
        End Function

        Public Function IsAss(s As StreamInfo) As Boolean
            Return s.Codec = "ass" OrElse s.Codec = "ssa"
        End Function

        Public Function ExtractExtension(s As StreamInfo) As String
            Return If(IsAss(s), ".ass", ".srt")
        End Function

        ''' <summary>Ορίσματα που βγάζουν τον υπότιτλο-κείμενο ως SRT στο stdout (για τη λίστα ατακών).</summary>
        Public Function SrtToStdoutArgs(info As MediaInfo, s As StreamInfo) As List(Of String)
            Return New List(Of String) From {"-hide_banner", "-nostdin", "-loglevel", "error", "-i", info.Path,
                                             "-map", "0:" & s.Index.ToString(CultureInfo.InvariantCulture), "-c:s", "srt", "-f", "srt", "-"}
        End Function

        ''' <summary>ffprobe: χρόνοι των «πακέτων» ενός υπότιτλου-εικόνας (εκεί δεν υπάρχει κείμενο).</summary>
        Public Function PacketTimesArgs(info As MediaInfo, s As StreamInfo) As List(Of String)
            Return New List(Of String) From {"-v", "error", "-select_streams", s.Index.ToString(CultureInfo.InvariantCulture),
                                             "-show_entries", "packet=pts_time,duration_time", "-of", "csv=p=0", info.Path}
        End Function

        Public Function ParseSrt(text As String) As List(Of SubtitleCue)
            Dim list As New List(Of SubtitleCue)
            Dim rx As New Regex("(\d+):(\d+):(\d+)[,.](\d+)\s*-->\s*(\d+):(\d+):(\d+)[,.](\d+)")
            Dim blocks = Regex.Split(text.Replace(vbCr, ""), "\n\s*\n")
            For Each b In blocks
                Dim lines = b.Split(ChrW(10)).Where(Function(x) x.Trim() <> "").ToList()
                Dim ti = lines.FindIndex(Function(x) rx.IsMatch(x))
                If ti < 0 Then Continue For
                Dim m = rx.Match(lines(ti))
                ' Αριθμοί χωρίς την κουλτούρα του συστήματος (στα ελληνικά Windows το "0.5" θα γινόταν 5).
                Dim t = Function(g As Integer) Integer.Parse(m.Groups(g).Value, CultureInfo.InvariantCulture) * 3600.0 + Integer.Parse(m.Groups(g + 1).Value, CultureInfo.InvariantCulture) * 60.0 +
                                                Integer.Parse(m.Groups(g + 2).Value, CultureInfo.InvariantCulture) + Integer.Parse(m.Groups(g + 3).Value.PadRight(3, "0"c).Substring(0, 3), CultureInfo.InvariantCulture) / 1000.0
                Dim body = String.Join(" / ", lines.Skip(ti + 1).Select(Function(x) Regex.Replace(x, "<[^>]+>|\{[^}]*\}", "").Trim()))
                list.Add(New SubtitleCue With {.Start = t(1), .End = t(5), .Text = body, .Raw = String.Join(vbLf, lines.Skip(ti + 1))})
            Next
            Return list
        End Function

        ''' <summary>
        ''' Υπότιτλοι μιας ροής ενός βίντεο πάνω στη γραμμή χρόνου του Editor: για κάθε κομμάτι (κλιπ) του βίντεο κρατά τις
        ''' ατάκες του διαστήματος που χρησιμοποιείται και τις μεταφέρει εκεί που βρίσκεται το κλιπ (με την ταχύτητά του).
        ''' Έτσι οι υπότιτλοι ακολουθούν κοψίματα, μετακινήσεις και αλλαγές ταχύτητας. Επιστρέφει κείμενο SRT.
        ''' </summary>
        Public Function MapToTimeline(cues As IEnumerable(Of SubtitleCue), clips As IEnumerable(Of TimelineClip)) As String
            Dim outCues As New List(Of SubtitleCue)
            For Each c In clips.OrderBy(Function(x) x.Start)
                Dim sp = If(c.Speed > 0, c.Speed, 1.0)
                For Each q In cues
                    Dim a = Math.Max(q.Start, c.SourceIn), b = Math.Min(q.End, c.SourceOut)
                    If b - a < 0.05 Then Continue For
                    outCues.Add(New SubtitleCue With {.Start = c.Start + (a - c.SourceIn) / sp, .End = c.Start + (b - c.SourceIn) / sp, .Raw = If(q.Raw <> "", q.Raw, q.Text)})
                Next
            Next
            Dim sb As New Text.StringBuilder()
            Dim n = 0
            For Each q In outCues.OrderBy(Function(x) x.Start)
                n += 1
                sb.Append(n.ToString(CultureInfo.InvariantCulture)).Append(vbLf)
                sb.Append(SrtTime(q.Start)).Append(" --> ").Append(SrtTime(q.End)).Append(vbLf)
                sb.Append(q.Raw.Replace(vbCr, "")).Append(vbLf).Append(vbLf)
            Next
            Return sb.ToString()
        End Function

        Public Function SrtTime(t As Double) As String
            Dim ms = CLng(Math.Round(Math.Max(0, t) * 1000))
            Return String.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00},{3:000}", ms \ 3600000, (ms \ 60000) Mod 60, (ms \ 1000) Mod 60, ms Mod 1000)
        End Function

        Public Function ParsePacketTimes(csv As String) As List(Of SubtitleCue)
            Dim list As New List(Of SubtitleCue)
            For Each line In csv.Split({ChrW(10), ChrW(13)}, StringSplitOptions.RemoveEmptyEntries)
                Dim parts = line.Split(","c)
                Dim st, du As Double
                If Not Double.TryParse(parts(0), NumberStyles.Float, CultureInfo.InvariantCulture, st) Then Continue For
                If parts.Length > 1 Then Double.TryParse(parts(1), NumberStyles.Float, CultureInfo.InvariantCulture, du)
                ' Τα DVD/PGS έχουν και «κενά» πακέτα που σβήνουν τον υπότιτλο: τα κρατάμε όλα, η λίστα δείχνει τους χρόνους.
                If list.Count > 0 AndAlso Math.Abs(list(list.Count - 1).Start - st) < 0.01 Then Continue For
                list.Add(New SubtitleCue With {.Start = st, .End = st + If(du > 0, du, 2), .Text = ""})
            Next
            Return list
        End Function

        ''' <summary>
        ''' Ένα καρέ (BMP στο stdout, πλάτος w) τη στιγμή t, με τον υπότιτλο καμένο, για την προβολή στο παράθυρο.
        ''' Κείμενο: από το εξαγμένο αρχείο (burnFile)· εικόνα: overlay. Το -copyts κρατά τους χρόνους ώστε να συμπίπτουν.
        ''' </summary>
        Public Function FrameArgs(info As MediaInfo, s As StreamInfo, burnFile As String, t As Double, w As Integer) As List(Of String)
            Dim v = info.Streams.FirstOrDefault(Function(x) x.Kind = "video" AndAlso Not x.IsAttachedPicture)
            Dim vIdx = "0:" & If(v IsNot Nothing, v.Index.ToString(CultureInfo.InvariantCulture), "v:0")
            Dim a As New List(Of String) From {"-hide_banner", "-nostdin", "-loglevel", "error", "-ss", F(Math.Max(0, t - 2)), "-copyts", "-i", info.Path}
            Dim tail = "scale=" & w & ":-2,format=bgr24"
            Dim tone = If(info.IsHdr, ConvertArgs.ToneMapFilter(info) & ",", "")
            If s IsNot Nothing AndAlso s.IsImageSubtitle Then
                a.AddRange({"-filter_complex", "[" & vIdx & "][0:" & s.Index.ToString(CultureInfo.InvariantCulture) & "]overlay=eof_action=pass:format=auto," & tone & tail & "[o]", "-map", "[o]"})
            Else
                Dim chain = tone & "scale=" & w & ":-2"
                If s IsNot Nothing AndAlso burnFile <> "" Then chain &= ",subtitles=filename=" & SubtitleUtil.EscapeForFilter(burnFile)
                a.AddRange({"-map", vIdx, "-vf", chain & ",format=bgr24"})
            End If
            ' Αναζήτηση λίγο πριν (για να μη χαθεί το «πακέτο» του υπότιτλου) και ακριβής θέση στην έξοδο.
            a.AddRange({"-ss", F(Math.Max(0, t)), "-frames:v", "1", "-c:v", "bmp", "-f", "image2pipe", "-"})
            Return a
        End Function
    End Module

End Namespace
