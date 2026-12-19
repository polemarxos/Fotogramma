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
        ''' <summary>Κανάλι εφέ (FX): φίλτρα και μεταβάσεις πάνω στην εικόνα από κάτω.</summary>
        Effect
    End Enum

    Public Enum TextPosition
        Bottom
        Center
        Top
        ''' <summary>Ελεύθερη θέση (PosX/PosY), π.χ. μετά από σύρσιμο στην προεπισκόπηση.</summary>
        Custom
    End Enum

    Public Enum TextAnimation
        None
        Typewriter
        SlideIn
        Pop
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
        Public Property Animation As TextAnimation = TextAnimation.None

        ' --- θέση/μέγεθος στην εικόνα (βίντεο, εικόνα, κείμενο) ---
        ''' <summary>Κέντρο ως ποσοστό του πλάτους/ύψους του καμβά (0.5 = στη μέση).</summary>
        Public Property PosX As Double = 0.5
        Public Property PosY As Double = 0.5
        ''' <summary>Μέγεθος βίντεο/εικόνας σε σχέση με το «χωράει στον καμβά» (1 = όλη η οθόνη).</summary>
        Public Property Scale As Double = 1.0
        ''' <summary>Περιστροφή σε μοίρες (ελεύθερη, δεξιόστροφα).</summary>
        Public Property Angle As Double

        ' --- εφέ (FX) ---
        Public Property Effect As String = ""
        ''' <summary>Ένταση 0–1 (η σημασία εξαρτάται από το εφέ).</summary>
        Public Property Amount As Double = 0.5
        ''' <summary>Κατεύθυνση για wipe/slide: left, right, up, down.</summary>
        Public Property Direction As String = "left"
        Public Property LutPath As String = ""
        ''' <summary>Περιοχή (για θόλωμα/pixelate), ως ποσοστά του καμβά.</summary>
        Public Property Region As New RegionRect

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
                If Kind = TrackKind.Effect Then Return Effects.DisplayName(Effect)
                Return Path.GetFileName(SourcePath)
            End Get
        End Property

        ''' <summary>Μέγιστη διάρκεια πηγής (για να μην επεκταθεί πέρα από το αρχείο).</summary>
        <JsonIgnore> Public ReadOnly Property SourceLength As Double
            Get
                If IsFreeLength Then Return Double.MaxValue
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

        ''' <summary>Κείμενο, εφέ ή εικόνα: χωρίς όρια πηγής, η διάρκεια ορίζεται ελεύθερα.</summary>
        <JsonIgnore> Public ReadOnly Property IsFreeLength As Boolean
            Get
                Return Kind = TrackKind.Text OrElse Kind = TrackKind.Effect OrElse (Info IsNot Nothing AndAlso Info.IsImage)
            End Get
        End Property

        ''' <summary>Έχει αρχείο πηγής (βίντεο, ήχος, εικόνα).</summary>
        <JsonIgnore> Public ReadOnly Property HasSource As Boolean
            Get
                Return Kind = TrackKind.Video OrElse Kind = TrackKind.Audio
            End Get
        End Property

        ''' <summary>Αλλαγμένη θέση/μέγεθος/περιστροφή (εικόνα σε εικόνα).</summary>
        Public Function HasTransform() As Boolean
            Return Math.Abs(PosX - 0.5) > 0.0005 OrElse Math.Abs(PosY - 0.5) > 0.0005 OrElse Math.Abs(Scale - 1) > 0.0005 OrElse Math.Abs(Angle) > 0.01
        End Function

        Public Function ShallowCopy() As TimelineClip
            Return DirectCast(MemberwiseClone(), TimelineClip)
        End Function

        Public Function HasGeometry() As Boolean
            Return Rotate <> 0 OrElse FlipH OrElse FlipV OrElse Crop.IsSet OrElse HasTransform()
        End Function
    End Class

    ''' <summary>Ορθογώνιο ως ποσοστά (0–1) του καμβά.</summary>
    Public Class RegionRect
        Public Property X As Double = 0.35
        Public Property Y As Double = 0.3
        Public Property Width As Double = 0.3
        Public Property Height As Double = 0.3

        Public Function Copy() As RegionRect
            Return New RegionRect With {.X = X, .Y = Y, .Width = Width, .Height = Height}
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
        Public Const MaxEffectTracks As Integer = 3

        Public Property Version As Integer = 1
        Public Property Width As Integer = 1920
        Public Property Height As Integer = 1080
        Public Property Fps As Double = 30
        ''' <summary>Μέγεθος/fps παίρνονται από το πρώτο βίντεο που προστίθεται.</summary>
        Public Property AutoFormat As Boolean = True
        Public Property Tracks As New List(Of Track)
        Public Property SubtitlePath As String = ""
        Public Property BurnSubtitles As Boolean = True
        ''' <summary>
        ''' Υπότιτλοι από ροή μέσα σε βίντεο του έργου (αντί για εξωτερικό αρχείο): το βίντεο και ο δείκτης της ροής.
        ''' Το SubtitlePath τότε δείχνει σε αρχείο που ξαναφτιάχνεται σε κάθε αλλαγή, ώστε να ακολουθεί τα κλιπ.
        ''' </summary>
        Public Property SubtitleFromPath As String = ""
        Public Property SubtitleFromStream As Integer = -1
        ''' <summary>Εύρος εξαγωγής (0/0 = όλο).</summary>
        Public Property RangeIn As Double
        Public Property RangeOut As Double

        Public Shared Function CreateDefault() As Project
            Dim p As New Project
            p.Tracks.Add(New Track With {.Kind = TrackKind.Text})
            p.Tracks.Add(New Track With {.Kind = TrackKind.Effect})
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
            Dim prefix As String
            Select Case t.Kind
                Case TrackKind.Video : prefix = "V"
                Case TrackKind.Audio : prefix = "A"
                Case TrackKind.Effect : prefix = "FX"
                Case Else : prefix = "T"
            End Select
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
            If kind = TrackKind.Effect AndAlso existing.Count >= MaxEffectTracks Then Return Nothing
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
            If Not p.Tracks.Any(Function(t) t.Kind = TrackKind.Effect) Then p.Tracks.Insert(1, New Track With {.Kind = TrackKind.Effect})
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
        ''' <summary>Αρχική διάρκεια μιας εικόνας στη γραμμή χρόνου.</summary>
        Public Const ImageDuration As Double = 5

        ''' <summary>Προσθέτει αρχείο: βίντεο στο κανάλι V και ο ήχος του (συνδεδεμένος) στο κανάλι A.</summary>
        Public Function AddMedia(p As Project, info As MediaInfo, start As Double, Optional videoTrack As Track = Nothing, Optional audioTrack As Track = Nothing) As List(Of TimelineClip)
            Dim added As New List(Of TimelineClip)
            If info.HasVideo AndAlso Not info.IsImage AndAlso p.AutoFormat AndAlso Not p.AllClips.Any(Function(c) c.Kind = TrackKind.Video AndAlso Not (c.Info IsNot Nothing AndAlso c.Info.IsImage)) Then
                If info.DisplayWidth > 0 AndAlso info.DisplayHeight > 0 Then
                    p.Width = info.DisplayWidth - (info.DisplayWidth Mod 2)
                    p.Height = info.DisplayHeight - (info.DisplayHeight Mod 2)
                End If
                If info.Fps > 1 AndAlso info.Fps < 121 Then p.Fps = Math.Round(info.Fps, 3)
            End If
            Dim link = If(info.HasVideo AndAlso info.HasAudio AndAlso Not info.IsImage, Guid.NewGuid().ToString("N").Substring(0, 8), "")
            Dim dur = If(info.IsImage, ImageDuration, info.Duration)
            If info.HasVideo Then
                Dim vt = If(videoTrack, p.TracksOf(TrackKind.Video).First())
                Dim v = info.Streams.First(Function(s) s.Kind = "video" AndAlso Not s.IsAttachedPicture)
                Dim c As New TimelineClip With {.Kind = TrackKind.Video, .SourcePath = info.Path, .Info = info, .StreamIndex = v.Index,
                                                .SourceIn = 0, .SourceOut = dur, .Start = start, .LinkId = link}
                vt.Clips.Add(c) : added.Add(c)
            End If
            If info.HasAudio AndAlso Not info.IsImage Then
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
            n.Region = c.Region.Copy()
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
            Dim minDelta = -Math.Min(clip.Start, If(clip.IsFreeLength, clip.Start, clip.SourceIn / clip.Speed))
            Dim maxDelta = clip.Duration - MinClipLength
            Dim d = Math.Max(minDelta, Math.Min(maxDelta, delta))
            clip.Start += d
            If clip.IsFreeLength Then
                clip.SourceOut -= d
            Else
                clip.SourceIn += d * clip.Speed
            End If
            Return d
        End Function

        Public Function TrimRightEdge(clip As TimelineClip, delta As Double) As Double
            Dim maxDelta = If(clip.IsFreeLength, 3600, (clip.SourceLength - clip.SourceOut) / clip.Speed)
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
            If list.Count < 2 OrElse list.Any(Function(c) Not c.HasSource) Then Return False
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

        ''' <summary>
        ''' Προσθέτει εφέ στο πρώτο κανάλι FX που είναι ελεύθερο σε αυτό το διάστημα (ή σε νέο, ως FX3).
        ''' Οι μεταβάσεις μπαίνουν κεντραρισμένες στο κοντινότερο σημείο κοπής.
        ''' </summary>
        Public Function AddEffect(p As Project, effectId As String, start As Double, Optional target As Track = Nothing, Optional duration As Double = -1) As TimelineClip
            Dim def = Effects.Find(effectId)
            If def Is Nothing Then Return Nothing
            Dim dur = If(duration > 0, duration, def.DefaultDuration)
            Dim s = Math.Max(0, start)
            If def.IsTransition Then
                ' Στην κοντινότερη κοπή, ή (αν είναι πιο κοντά / δεν υπάρχει κοπή) στην αρχή ή στο τέλος του βίντεο:
                ' εκεί γίνεται είσοδος από μαύρο ή έξοδος σε μαύρο.
                Dim cut = FindCut(p, start, Double.MaxValue)
                Dim edge As (IsIn As Boolean, Edge As Double)? = Nothing
                For Each eg In Edges(p)
                    If edge Is Nothing OrElse Math.Abs(eg.Edge - start) < Math.Abs(edge.Value.Edge - start) Then edge = eg
                Next
                If cut IsNot Nothing AndAlso (edge Is Nothing OrElse Math.Abs(cut.Value.T - start) <= Math.Abs(edge.Value.Edge - start)) Then
                    Dim a = cut.Value.A, b = cut.Value.B
                    dur = Math.Max(0.1, Math.Min(dur, Math.Min(a.Duration, b.Duration)))
                    s = Math.Max(0, cut.Value.T - dur / 2)
                ElseIf edge IsNot Nothing Then
                    Dim ev = edge.Value
                    Dim clip = p.TracksOf(TrackKind.Video).SelectMany(Function(t) t.Clips).
                               FirstOrDefault(Function(x) Math.Abs(If(ev.IsIn, x.Start, x.End) - ev.Edge) < 0.02)
                    If clip IsNot Nothing Then dur = Math.Max(0.1, Math.Min(dur, clip.Duration / 2))
                    s = If(ev.IsIn, ev.Edge, Math.Max(0, ev.Edge - dur))
                Else
                    Return Nothing
                End If
            Else
                ' Μέσα στο βίντεο: αν η κεφαλή είναι στο τέλος, το εφέ μπαίνει στα τελευταία δευτερόλεπτα.
                Dim videoEnd = p.TracksOf(TrackKind.Video).SelectMany(Function(t) t.Clips).Select(Function(x) x.End).DefaultIfEmpty(0).Max()
                If videoEnd <= 0 Then Return Nothing
                dur = Math.Max(0.1, Math.Min(dur, videoEnd))
                s = Math.Max(0, Math.Min(s, videoEnd - dur))
            End If
            Dim e = s + dur
            Dim free = Function(t As Track) Not t.Clips.Any(Function(x) x.Start < e - 0.001 AndAlso x.End > s + 0.001)
            Dim tr = target
            If tr Is Nothing OrElse tr.Kind <> TrackKind.Effect OrElse Not free(tr) Then
                tr = p.TracksOf(TrackKind.Effect).FirstOrDefault(free)
                If tr Is Nothing Then tr = p.AddTrack(TrackKind.Effect)
                If tr Is Nothing Then tr = If(target IsNot Nothing AndAlso target.Kind = TrackKind.Effect, target, p.TracksOf(TrackKind.Effect).Last())
            End If
            Dim c As New TimelineClip With {.Kind = TrackKind.Effect, .Effect = def.Id, .Amount = def.DefaultAmount, .SourceIn = 0, .SourceOut = dur, .Start = s}
            tr.Clips.Add(c)
            Return c
        End Function

        ''' <summary>
        ''' Μετάβαση χωρίς κοπή από κάτω: στην αρχή ενός κλιπ (χωρίς προηγούμενο) = είσοδος από μαύρο/λευκό,
        ''' στο τέλος (χωρίς επόμενο) = έξοδος. Nothing αν δεν βρίσκεται σε τέτοιο άκρο.
        ''' </summary>
        Public Function EdgeOf(p As Project, fx As TimelineClip) As (IsIn As Boolean, Edge As Double)?
            Dim mid = (fx.Start + fx.End) / 2
            Dim best As (IsIn As Boolean, Edge As Double)? = Nothing
            Dim bestD = Double.MaxValue
            For Each e In Edges(p)
                ' Το εφέ πρέπει να ακουμπά το άκρο, από τη σωστή πλευρά.
                Dim ok = If(e.IsIn, fx.Start <= e.Edge + 0.05 AndAlso fx.End > e.Edge + 0.05, fx.End >= e.Edge - 0.05 AndAlso fx.Start < e.Edge - 0.05)
                If Not ok Then Continue For
                Dim d = Math.Abs(e.Edge - mid)
                If d < bestD Then bestD = d : best = e
            Next
            Return best
        End Function

        ''' <summary>Άκρα του βίντεο χωρίς γειτονικό κλιπ (αρχές και τέλη), στο V1… Vn.</summary>
        Public Function Edges(p As Project) As List(Of (IsIn As Boolean, Edge As Double))
            Dim list As New List(Of (IsIn As Boolean, Edge As Double))
            For Each tr In p.TracksOf(TrackKind.Video).Where(Function(x) Not x.Hidden)
                For Each c In tr.Clips
                    If Not tr.Clips.Any(Function(x) x IsNot c AndAlso Math.Abs(x.End - c.Start) < 0.02) Then list.Add((True, c.Start))
                    If Not tr.Clips.Any(Function(x) x IsNot c AndAlso Math.Abs(x.Start - c.End) < 0.02) Then list.Add((False, c.End))
                Next
            Next
            Return list
        End Function

        ''' <summary>Το σημείο κοπής (τέλος ενός κλιπ βίντεο = αρχή του επόμενου στο ίδιο κανάλι) πιο κοντά στο t.</summary>
        Public Function FindCut(p As Project, t As Double, tolerance As Double) As (A As TimelineClip, B As TimelineClip, T As Double)?
            Dim best As (A As TimelineClip, B As TimelineClip, T As Double)? = Nothing
            Dim bestD = tolerance
            For Each tr In p.TracksOf(TrackKind.Video)
                For Each b In tr.Clips
                    Dim a = tr.Clips.FirstOrDefault(Function(x) x IsNot b AndAlso Math.Abs(x.End - b.Start) < 0.02)
                    If a Is Nothing Then Continue For
                    Dim dd = Math.Abs(b.Start - t)
                    If dd < bestD Then bestD = dd : best = (a, b, b.Start)
                Next
            Next
            Return best
        End Function

        ''' <summary>Μια μετάβαση που βρίσκει σημείο κοπής κάτω της.</summary>
        Public Structure TransitionInfo
            Public Fx As TimelineClip
            Public A As TimelineClip
            Public B As TimelineClip
            Public Cut As Double
        End Structure

        ''' <summary>Όλες οι μεταβάσεις: για κάθε κλιπ που «μπαίνει» (B), η μετάβαση από το προηγούμενο (A).</summary>
        Public Function Transitions(p As Project) As Dictionary(Of TimelineClip, TransitionInfo)
            Dim map As New Dictionary(Of TimelineClip, TransitionInfo)
            For Each ft In p.TracksOf(TrackKind.Effect).Where(Function(x) Not x.Hidden)
                For Each fx In ft.Clips.Where(Function(c) Effects.IsTransition(c))
                    For Each tr In p.TracksOf(TrackKind.Video)
                        Dim cuts = tr.Clips.Where(Function(b) b.Start > fx.Start + 0.01 AndAlso b.Start < fx.End - 0.01).
                                   Select(Function(b) (B:=b, A:=tr.Clips.FirstOrDefault(Function(x) x IsNot b AndAlso Math.Abs(x.End - b.Start) < 0.02))).
                                   Where(Function(x) x.A IsNot Nothing).
                                   OrderBy(Function(x) Math.Abs(x.B.Start - (fx.Start + fx.End) / 2)).ToList()
                        If cuts.Count = 0 Then Continue For
                        Dim cc = cuts(0)
                        If Not map.ContainsKey(cc.B) Then map(cc.B) = New TransitionInfo With {.Fx = fx, .A = cc.A, .B = cc.B, .Cut = cc.B.Start}
                    Next
                Next
            Next
            Return map
        End Function

        ''' <summary>Μέγεθος (pixels) της εικόνας του κλιπ μετά από περικοπή και στροφή 90°.</summary>
        Public Function SourceSize(c As TimelineClip, w As Integer, h As Integer) As (W As Integer, H As Integer)
            Dim sw = If(c.Info IsNot Nothing AndAlso c.Info.DisplayWidth > 0, c.Info.DisplayWidth, w)
            Dim sh = If(c.Info IsNot Nothing AndAlso c.Info.DisplayHeight > 0, c.Info.DisplayHeight, h)
            If c.Crop.IsSet Then sw = c.Crop.Width : sh = c.Crop.Height
            Dim r = ((c.Rotate Mod 360) + 360) Mod 360
            If r = 90 OrElse r = 270 Then
                Dim tmp = sw : sw = sh : sh = tmp
            End If
            Return (Math.Max(2, sw), Math.Max(2, sh))
        End Function

        ''' <summary>
        ''' Θέση και μέγεθος ενός βίντεο/εικόνας στον καμβά w×h: κέντρο, πλάτος/ύψος (πριν από την περιστροφή) και γωνία.
        ''' </summary>
        Public Function VideoBox(c As TimelineClip, w As Integer, h As Integer) As (CX As Double, CY As Double, W As Integer, H As Integer, Angle As Double)
            Dim src = SourceSize(c, w, h)
            Dim fit = Math.Min(w / CDbl(src.W), h / CDbl(src.H))
            Dim bw = Math.Max(2, CInt(Math.Round(src.W * fit * Math.Max(0.02, c.Scale) / 2)) * 2)
            Dim bh = Math.Max(2, CInt(Math.Round(src.H * fit * Math.Max(0.02, c.Scale) / 2)) * 2)
            Return (c.PosX * w, c.PosY * h, bw, bh, c.Angle)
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
