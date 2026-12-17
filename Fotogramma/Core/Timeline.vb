Option Strict On
Imports System.Globalization
Imports System.IO
Imports System.Text.Json
Imports System.Text.Json.Serialization

Namespace Core

    Public Enum TrackKind
        Video
        Audio
        Text
    End Enum

    Public Enum TextPosition
        Bottom
        Center
        Top
    End Enum

    ''' <summary>Ένα κομμάτι στη γραμμή χρόνου (βίντεο, ήχος ή κείμενο).</summary>
    Public Class TimelineClip
        Public Property Id As String = Guid.NewGuid().ToString("N").Substring(0, 12)
        Public Property Kind As TrackKind
        Public Property SourcePath As String = ""
        ''' <summary>Δείκτης ροής στην πηγή (βίντεο ή ήχος). -1 = η πρώτη κατάλληλη.</summary>
        Public Property StreamIndex As Integer = -1
        <JsonIgnore> Public Property Info As MediaInfo
        Public Property SourceIn As Double
        Public Property SourceOut As Double
        ''' <summary>Θέση στη γραμμή χρόνου (δευτερόλεπτα).</summary>
        Public Property Start As Double
        Public Property Speed As Double = 1.0
        Public Property Volume As Double = 1.0
        Public Property FadeIn As Double
        Public Property FadeOut As Double
        ''' <summary>Κλιπ με το ίδιο LinkId κινούνται/κόβονται μαζί (βίντεο + ο ήχος του).</summary>
        Public Property LinkId As String = ""

        ' --- βίντεο ---
        Public Property Rotate As Integer
        Public Property FlipH As Boolean
        Public Property FlipV As Boolean
        Public Property Crop As New CropRect

        ' --- κείμενο ---
        Public Property Text As String = ""
        Public Property FontSize As Integer = 56
        Public Property Color As String = "#FFFFFF"
        Public Property Position As TextPosition = TextPosition.Bottom
        Public Property Box As Boolean = True

        <JsonIgnore> Public ReadOnly Property Duration As Double
            Get
                Return Math.Max(0, SourceOut - SourceIn) / If(Speed > 0, Speed, 1)
            End Get
        End Property

        <JsonIgnore> Public ReadOnly Property [End] As Double
            Get
                Return Start + Duration
            End Get
        End Property

        <JsonIgnore> Public ReadOnly Property Name As String
            Get
                If Kind = TrackKind.Text Then Return If(Text, "").Replace(vbCr, " ").Replace(vbLf, " ")
                Return Path.GetFileName(SourcePath)
            End Get
        End Property

        ''' <summary>Μέγιστη διάρκεια πηγής (για να μην επεκταθεί πέρα από το αρχείο).</summary>
        <JsonIgnore> Public ReadOnly Property SourceLength As Double
            Get
                If Kind = TrackKind.Text Then Return Double.MaxValue
                Return If(Info IsNot Nothing AndAlso Info.Duration > 0, Info.Duration, SourceOut)
            End Get
        End Property

        ''' <summary>Χρόνος πηγής για χρόνο γραμμής t.</summary>
        Public Function SourceTimeAt(t As Double) As Double
            Return SourceIn + (t - Start) * Speed
        End Function

        Public Function Contains(t As Double) As Boolean
            Return t >= Start - 0.0005 AndAlso t < [End] - 0.0005
        End Function

        Public Function ShallowCopy() As TimelineClip
            Return DirectCast(MemberwiseClone(), TimelineClip)
        End Function

        Public Function HasGeometry() As Boolean
            Return Rotate <> 0 OrElse FlipH OrElse FlipV OrElse Crop.IsSet
        End Function
    End Class

    Public Class Track
        Public Property Kind As TrackKind
        Public Property Muted As Boolean
        Public Property Hidden As Boolean
        Public Property Clips As New List(Of TimelineClip)
    End Class

    ''' <summary>Το έργο του Editor: κανάλια, κλιπ, ρυθμίσεις καμβά.</summary>
    Public Class Project
        Public Const MaxVideoTracks As Integer = 3
        Public Const MaxAudioTracks As Integer = 3

        Public Property Version As Integer = 1
        Public Property Width As Integer = 1920
        Public Property Height As Integer = 1080
        Public Property Fps As Double = 30
        ''' <summary>Μέγεθος/fps παίρνονται από το πρώτο βίντεο που προστίθεται.</summary>
        Public Property AutoFormat As Boolean = True
        Public Property Tracks As New List(Of Track)
        Public Property SubtitlePath As String = ""
        Public Property BurnSubtitles As Boolean = True
        ''' <summary>Εύρος εξαγωγής (0/0 = όλο).</summary>
        Public Property RangeIn As Double
        Public Property RangeOut As Double

        Public Shared Function CreateDefault() As Project
            Dim p As New Project
            p.Tracks.Add(New Track With {.Kind = TrackKind.Text})
            p.Tracks.Add(New Track With {.Kind = TrackKind.Video})
            p.Tracks.Add(New Track With {.Kind = TrackKind.Audio})
            p.Tracks.Add(New Track With {.Kind = TrackKind.Audio})
            Return p
        End Function

        ''' <summary>Τα κανάλια ενός είδους (V1 πρώτο, A1 πρώτο).</summary>
        Public Function TracksOf(kind As TrackKind) As List(Of Track)
            Return Tracks.Where(Function(t) t.Kind = kind).ToList()
        End Function

        Public Function TrackName(t As Track) As String
            Dim prefix = If(t.Kind = TrackKind.Video, "V", If(t.Kind = TrackKind.Audio, "A", "T"))
            Return prefix & (TracksOf(t.Kind).IndexOf(t) + 1).ToString(CultureInfo.InvariantCulture)
        End Function

        Public ReadOnly Property AllClips As IEnumerable(Of TimelineClip)
            Get
                Return Tracks.SelectMany(Function(t) t.Clips)
            End Get
        End Property

        <JsonIgnore> Public ReadOnly Property Duration As Double
            Get
                Dim ends = AllClips.Select(Function(c) c.End).ToList()
                Return If(ends.Count = 0, 0, ends.Max())
            End Get
        End Property

        <JsonIgnore> Public ReadOnly Property HasRange As Boolean
            Get
                Return RangeOut > RangeIn + 0.01
            End Get
        End Property

        Public Function TrackOf(clip As TimelineClip) As Track
            Return Tracks.FirstOrDefault(Function(t) t.Clips.Contains(clip))
        End Function

        Public Function FindClip(id As String) As TimelineClip
            Return AllClips.FirstOrDefault(Function(c) c.Id = id)
        End Function

        Public Function Linked(clip As TimelineClip) As List(Of TimelineClip)
            If String.IsNullOrEmpty(clip.LinkId) Then Return New List(Of TimelineClip) From {clip}
            Return AllClips.Where(Function(c) c.LinkId = clip.LinkId).ToList()
        End Function

        Public Function AddTrack(kind As TrackKind) As Track
            Dim existing = TracksOf(kind)
            If kind = TrackKind.Video AndAlso existing.Count >= MaxVideoTracks Then Return Nothing
            If kind = TrackKind.Audio AndAlso existing.Count >= MaxAudioTracks Then Return Nothing
            If kind = TrackKind.Text AndAlso existing.Count >= 1 Then Return Nothing
            Dim t As New Track With {.Kind = kind}
            ' Σειρά: T, V(ν..1) δεν μας νοιάζει εδώ· αποθηκεύουμε ανά είδος με τη σειρά προσθήκης.
            Dim lastIdx = Tracks.FindLastIndex(Function(x) x.Kind = kind)
            If lastIdx >= 0 Then Tracks.Insert(lastIdx + 1, t) Else Tracks.Add(t)
            Return t
        End Function

        Public Function RemoveTrack(t As Track) As Boolean
            If t.Clips.Count > 0 Then Return False
            If TracksOf(t.Kind).Count <= 1 Then Return False
            Return Tracks.Remove(t)
        End Function

        ' ---------- αποθήκευση ----------

        Private Shared ReadOnly JsonOptions As JsonSerializerOptions = MakeOptions()

        Private Shared Function MakeOptions() As JsonSerializerOptions
            Dim o As New JsonSerializerOptions With {.WriteIndented = True}
            o.Converters.Add(New JsonStringEnumConverter())
            Return o
        End Function

        Public Function ToJson() As String
            Return JsonSerializer.Serialize(Me, JsonOptions)
        End Function

        Public Shared Function FromJson(json As String) As Project
            Dim p = JsonSerializer.Deserialize(Of Project)(json, JsonOptions)
            If p Is Nothing Then Throw New InvalidDataException("Empty project")
            If Not p.Tracks.Any(Function(t) t.Kind = TrackKind.Video) Then p.Tracks.Add(New Track With {.Kind = TrackKind.Video})
            If Not p.Tracks.Any(Function(t) t.Kind = TrackKind.Audio) Then p.Tracks.Add(New Track With {.Kind = TrackKind.Audio})
            If Not p.Tracks.Any(Function(t) t.Kind = TrackKind.Text) Then p.Tracks.Insert(0, New Track With {.Kind = TrackKind.Text})
            Return p
        End Function

        ''' <summary>Αντίγραφο (για undo). Τα MediaInfo μεταφέρονται με αναφορά.</summary>
        Public Function Clone() As Project
            Dim c = FromJson(ToJson())
            Dim infos = AllClips.Where(Function(x) x.Info IsNot Nothing).GroupBy(Function(x) x.SourcePath).ToDictionary(Function(g) g.Key, Function(g) g.First().Info)
            For Each clip In c.AllClips
                Dim i As MediaInfo = Nothing
                If infos.TryGetValue(clip.SourcePath, i) Then clip.Info = i
            Next
            Return c
        End Function
    End Class

    ''' <summary>Αναίρεση/επανάληψη με στιγμιότυπα του έργου.</summary>
    Public Class EditHistory
        Private ReadOnly _undo As New Stack(Of Project)
        Private ReadOnly _redo As New Stack(Of Project)
        Public Const Limit As Integer = 200

        Public ReadOnly Property CanUndo As Boolean
            Get
                Return _undo.Count > 0
            End Get
        End Property

        Public ReadOnly Property CanRedo As Boolean
            Get
                Return _redo.Count > 0
            End Get
        End Property

        ''' <summary>Καλείται ΠΡΙΝ από κάθε αλλαγή.</summary>
        Public Sub Push(current As Project)
            _undo.Push(current.Clone())
            _redo.Clear()
            If _undo.Count > Limit Then
                Dim keep = _undo.Take(Limit).Reverse().ToList()
                _undo.Clear()
                For Each p In keep
                    _undo.Push(p)
                Next
            End If
        End Sub

        Public Function Undo(current As Project) As Project
            If _undo.Count = 0 Then Return current
            _redo.Push(current.Clone())
            Return _undo.Pop()
        End Function

        Public Function Redo(current As Project) As Project
            If _redo.Count = 0 Then Return current
            _undo.Push(current.Clone())
            Return _redo.Pop()
        End Function

        Public Sub Clear()
            _undo.Clear() : _redo.Clear()
        End Sub

        ''' <summary>Αφαιρεί το τελευταίο Push (η ενέργεια δεν άλλαξε τελικά τίποτα).</summary>
        Public Sub DiscardLast()
            If _undo.Count > 0 Then _undo.Pop()
        End Sub
    End Class

    ''' <summary>Οι επεξεργασίες της γραμμής χρόνου (χωρίς UI, ώστε να ελέγχονται με tests).</summary>
    Public Module TimelineOps

        Public Const MinClipLength As Double = 0.05

        ''' <summary>Προσθέτει αρχείο: βίντεο στο κανάλι V και ο ήχος του (συνδεδεμένος) στο κανάλι A.</summary>
        Public Function AddMedia(p As Project, info As MediaInfo, start As Double, Optional videoTrack As Track = Nothing, Optional audioTrack As Track = Nothing) As List(Of TimelineClip)
            Dim added As New List(Of TimelineClip)
            If info.HasVideo AndAlso p.AutoFormat AndAlso Not p.AllClips.Any(Function(c) c.Kind = TrackKind.Video) Then
                If info.DisplayWidth > 0 AndAlso info.DisplayHeight > 0 Then
                    p.Width = info.DisplayWidth - (info.DisplayWidth Mod 2)
                    p.Height = info.DisplayHeight - (info.DisplayHeight Mod 2)
                End If
                If info.Fps > 1 AndAlso info.Fps < 121 Then p.Fps = Math.Round(info.Fps, 3)
            End If
            Dim link = If(info.HasVideo AndAlso info.HasAudio, Guid.NewGuid().ToString("N").Substring(0, 8), "")
            Dim dur = info.Duration
            If info.HasVideo Then
                Dim vt = If(videoTrack, p.TracksOf(TrackKind.Video).First())
                Dim v = info.Streams.First(Function(s) s.Kind = "video" AndAlso Not s.IsAttachedPicture)
                Dim c As New TimelineClip With {.Kind = TrackKind.Video, .SourcePath = info.Path, .Info = info, .StreamIndex = v.Index,
                                                .SourceIn = 0, .SourceOut = dur, .Start = start, .LinkId = link}
                vt.Clips.Add(c) : added.Add(c)
            End If
            If info.HasAudio Then
                Dim at = If(audioTrack, p.TracksOf(TrackKind.Audio).First())
                Dim a = info.Streams.First(Function(s) s.Kind = "audio")
                Dim c As New TimelineClip With {.Kind = TrackKind.Audio, .SourcePath = info.Path, .Info = info, .StreamIndex = a.Index,
                                                .SourceIn = 0, .SourceOut = dur, .Start = start, .LinkId = link}
                at.Clips.Add(c) : added.Add(c)
            End If
            Return added
        End Function

        ''' <summary>Βρίσκει ελεύθερη θέση στο κανάλι (τέλος του τελευταίου κλιπ).</summary>
        Public Function EndOfTrack(t As Track) As Double
            Return If(t.Clips.Count = 0, 0, t.Clips.Max(Function(c) c.End))
        End Function

        Public Function AddText(p As Project, start As Double, text As String, Optional duration As Double = 3) As TimelineClip
            Dim tt = p.TracksOf(TrackKind.Text).FirstOrDefault()
            If tt Is Nothing Then tt = p.AddTrack(TrackKind.Text)
            Dim c As New TimelineClip With {.Kind = TrackKind.Text, .Text = text, .SourceIn = 0, .SourceOut = duration, .Start = start}
            tt.Clips.Add(c)
            Return c
        End Function

        ''' <summary>
        ''' Κόβει στο t. Αν δοθούν κλιπ, κόβει αυτά (και τα συνδεδεμένα τους)· αλλιώς όλα τα κλιπ που περνούν από το t.
        ''' Επιστρέφει τα νέα (δεξιά) κομμάτια.
        ''' </summary>
        Public Function Split(p As Project, t As Double, Optional only As IEnumerable(Of TimelineClip) = Nothing) As List(Of TimelineClip)
            Dim targets As List(Of TimelineClip)
            If only IsNot Nothing AndAlso only.Any() Then
                targets = only.SelectMany(Function(c) p.Linked(c)).Distinct().ToList()
            Else
                targets = p.AllClips.ToList()
            End If
            targets = targets.Where(Function(c) t > c.Start + MinClipLength AndAlso t < c.End - MinClipLength).ToList()
            Dim newLinks As New Dictionary(Of String, String)
            Dim created As New List(Of TimelineClip)
            For Each c In targets
                Dim track = p.TrackOf(c)
                Dim right = CloneClip(c)
                Dim cutSrc = c.SourceTimeAt(t)
                right.SourceIn = cutSrc
                right.Start = t
                right.FadeIn = 0
                c.SourceOut = cutSrc
                c.FadeOut = 0
                If c.LinkId <> "" Then
                    If Not newLinks.ContainsKey(c.LinkId) Then newLinks(c.LinkId) = Guid.NewGuid().ToString("N").Substring(0, 8)
                    right.LinkId = newLinks(c.LinkId)
                End If
                track.Clips.Add(right)
                created.Add(right)
            Next
            Return created
        End Function

        Public Function CloneClip(c As TimelineClip) As TimelineClip
            Dim n = c.ShallowCopy()
            n.Id = Guid.NewGuid().ToString("N").Substring(0, 12)
            n.Crop = New CropRect With {.X = c.Crop.X, .Y = c.Crop.Y, .Width = c.Crop.Width, .Height = c.Crop.Height}
            Return n
        End Function

        ''' <summary>Κρατά μόνο το κομμάτι από το t και μετά ([✂). Ισχύει και για τα συνδεδεμένα.</summary>
        Public Function TrimStartTo(p As Project, clip As TimelineClip, t As Double) As Boolean
            Dim group = p.Linked(clip)
            If group.Any(Function(c) Not (t > c.Start + 0.0005 AndAlso t < c.End - MinClipLength)) Then Return False
            For Each c In group
                c.SourceIn = c.SourceTimeAt(t)
                c.Start = t
                c.FadeIn = Math.Min(c.FadeIn, c.Duration / 2)
            Next
            Return True
        End Function

        ''' <summary>Κρατά μόνο το κομμάτι ως το t (✂]).</summary>
        Public Function TrimEndTo(p As Project, clip As TimelineClip, t As Double) As Boolean
            Dim group = p.Linked(clip)
            If group.Any(Function(c) Not (t > c.Start + MinClipLength AndAlso t < c.End - 0.0005)) Then Return False
            For Each c In group
                c.SourceOut = c.SourceTimeAt(t)
                c.FadeOut = Math.Min(c.FadeOut, c.Duration / 2)
            Next
            Return True
        End Function

        ''' <summary>Μετακίνηση αριστερής άκρης κατά delta (σύρσιμο άκρης). Επιστρέφει το delta που εφαρμόστηκε.</summary>
        Public Function TrimLeftEdge(clip As TimelineClip, delta As Double) As Double
            Dim minDelta = -Math.Min(clip.Start, If(clip.Kind = TrackKind.Text, clip.Start, clip.SourceIn / clip.Speed))
            Dim maxDelta = clip.Duration - MinClipLength
            Dim d = Math.Max(minDelta, Math.Min(maxDelta, delta))
            clip.Start += d
            If clip.Kind = TrackKind.Text Then
                clip.SourceOut -= d
            Else
                clip.SourceIn += d * clip.Speed
            End If
            Return d
        End Function

        Public Function TrimRightEdge(clip As TimelineClip, delta As Double) As Double
            Dim maxDelta = If(clip.Kind = TrackKind.Text, 3600, (clip.SourceLength - clip.SourceOut) / clip.Speed)
            Dim minDelta = -(clip.Duration - MinClipLength)
            Dim d = Math.Max(minDelta, Math.Min(maxDelta, delta))
            clip.SourceOut += d * clip.Speed
            Return d
        End Function

        ''' <summary>Διαγραφή. Με ripple, όσα ακολουθούν στα ίδια κανάλια μετακινούνται αριστερά.</summary>
        Public Sub Delete(p As Project, clips As IEnumerable(Of TimelineClip), ripple As Boolean)
            Dim all = clips.SelectMany(Function(c) p.Linked(c)).Distinct().ToList()
            For Each c In all.OrderByDescending(Function(x) x.Start)
                Dim track = p.TrackOf(c)
                If track Is Nothing Then Continue For
                track.Clips.Remove(c)
                If ripple Then
                    Dim gapStart = c.Start, gapLen = c.Duration
                    ' Το κενό κλείνει μόνο αν δεν το καλύπτει άλλο κλιπ του ίδιου καναλιού.
                    If track.Clips.Any(Function(o) o.Start < gapStart + gapLen - 0.001 AndAlso o.End > gapStart + 0.001) Then Continue For
                    For Each o In track.Clips.Where(Function(x) x.Start >= gapStart + gapLen - 0.001)
                        o.Start = Math.Max(0, o.Start - gapLen)
                    Next
                End If
            Next
        End Sub

        ''' <summary>Μετακινεί κλιπ (και τα συνδεδεμένα) κατά delta· δεν πάνε πριν από το 0.</summary>
        Public Function MoveBy(p As Project, clips As IEnumerable(Of TimelineClip), delta As Double) As Double
            Dim group = clips.SelectMany(Function(c) p.Linked(c)).Distinct().ToList()
            If group.Count = 0 Then Return 0
            Dim minStart = group.Min(Function(c) c.Start)
            Dim d = Math.Max(-minStart, delta)
            For Each c In group
                c.Start += d
            Next
            Return d
        End Function

        ''' <summary>Μεταφέρει κλιπ σε άλλο κανάλι ίδιου είδους.</summary>
        Public Function MoveToTrack(p As Project, clip As TimelineClip, target As Track) As Boolean
            If target Is Nothing OrElse target.Kind <> clip.Kind Then Return False
            Dim src = p.TrackOf(clip)
            If src Is target Then Return False
            src.Clips.Remove(clip)
            target.Clips.Add(clip)
            Return True
        End Function

        Public Sub Unlink(p As Project, clips As IEnumerable(Of TimelineClip))
            For Each c In clips.SelectMany(Function(x) p.Linked(x)).Distinct().ToList()
                c.LinkId = ""
            Next
        End Sub

        ''' <summary>Συνδέει ένα βίντεο με ένα κλιπ ήχου (π.χ. μετά από Unlink).</summary>
        Public Function Link(p As Project, clips As IEnumerable(Of TimelineClip)) As Boolean
            Dim list = clips.Distinct().ToList()
            If list.Count < 2 OrElse list.Any(Function(c) c.Kind = TrackKind.Text) Then Return False
            Dim id = Guid.NewGuid().ToString("N").Substring(0, 8)
            For Each c In list
                c.LinkId = id
            Next
            Return True
        End Function

        ''' <summary>
        ''' Crossfade στο σημείο κοπής t του καναλιού: το επόμενο κλιπ (και ό,τι ακολουθεί στο ίδιο κανάλι, με τα συνδεδεμένα)
        ''' μετακινείται αριστερά κατά d ώστε να επικαλύπτει το προηγούμενο, και κάνει fade-in από πάνω του.
        ''' Ο ήχος: fade-out το πρώτο, fade-in το δεύτερο.
        ''' </summary>
        Public Function Crossfade(p As Project, track As Track, t As Double, d As Double) As Boolean
            Dim a = track.Clips.Where(Function(c) Math.Abs(c.End - t) < 0.05).OrderByDescending(Function(c) c.Start).FirstOrDefault()
            Dim b = track.Clips.Where(Function(c) Math.Abs(c.Start - t) < 0.05).OrderBy(Function(c) c.Start).FirstOrDefault()
            If a Is Nothing OrElse b Is Nothing OrElse a Is b Then Return False
            d = Math.Min(d, Math.Min(a.Duration, b.Duration) / 2)
            If d < 0.05 Then Return False
            ' Ό,τι ξεκινά από το b και μετά στο ίδιο κανάλι μετακινείται (μαζί με τα συνδεδεμένα του).
            Dim moving = track.Clips.Where(Function(c) c.Start >= b.Start - 0.001).ToList()
            Dim group = moving.SelectMany(Function(c) p.Linked(c)).Distinct().ToList()
            ' Τα συνδεδεμένα του a που θα έπεφταν κάτω από το b μένουν στη θέση τους.
            For Each c In group
                c.Start -= d
            Next
            b.FadeIn = d
            For Each la In p.Linked(a).Where(Function(x) x.Kind = TrackKind.Audio)
                la.FadeOut = d
            Next
            For Each lb In p.Linked(b).Where(Function(x) x.Kind = TrackKind.Audio)
                lb.FadeIn = d
            Next
            If a.Kind = TrackKind.Audio Then a.FadeOut = d
            Return True
        End Function

        ''' <summary>Τα σημεία κοπής (άκρες κλιπ) για «επόμενο/προηγούμενο σημείο».</summary>
        Public Function EditPoints(p As Project) As List(Of Double)
            Return p.AllClips.SelectMany(Function(c) {c.Start, c.End}).Distinct().OrderBy(Function(x) x).ToList()
        End Function

        ''' <summary>Σημείο έλξης κοντά στο t (σε δευτερόλεπτα· tolerance επίσης σε δευτερόλεπτα).</summary>
        Public Function Snap(p As Project, t As Double, tolerance As Double, playhead As Double, Optional exclude As ICollection(Of TimelineClip) = Nothing) As Double
            Dim best = t, bestD = tolerance
            Dim candidates As New List(Of Double) From {0, playhead}
            For Each c In p.AllClips
                If exclude IsNot Nothing AndAlso exclude.Contains(c) Then Continue For
                candidates.Add(c.Start) : candidates.Add(c.End)
            Next
            If p.HasRange Then candidates.Add(p.RangeIn) : candidates.Add(p.RangeOut)
            For Each x In candidates
                Dim d = Math.Abs(x - t)
                If d < bestD Then bestD = d : best = x
            Next
            Return best
        End Function

        ''' <summary>Το πάνω ορατό κλιπ βίντεο στη θέση t (για την προεπισκόπηση).</summary>
        Public Function TopVideoAt(p As Project, t As Double) As TimelineClip
            Dim vts = p.TracksOf(TrackKind.Video)
            For i = vts.Count - 1 To 0 Step -1
                If vts(i).Hidden Then Continue For
                Dim c = vts(i).Clips.Where(Function(x) x.Contains(t)).OrderByDescending(Function(x) x.Start).FirstOrDefault()
                If c IsNot Nothing Then Return c
            Next
            Return Nothing
        End Function

    End Module

End Namespace
