Option Strict On
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>Γραμμή χρόνου πολλών καναλιών: κλιπ βίντεο/ήχου/κειμένου, σύρσιμο, κόψιμο άκρων, fades, έλξη (snap), zoom.</summary>
    Public Class TimelineControl
        Inherits Control

        Public Const HeaderW As Integer = 128
        Public Const RulerH As Integer = 30
        Private Const EdgeW As Integer = 6

        Private _project As Project
        Private _playhead As Double
        Private _pps As Double = 60
        Private _scroll As Double
        Private _scrollY As Integer
        Private ReadOnly hbar As New HScrollBar With {.Height = 14}
        Private ReadOnly vbar As New VScrollBar With {.Width = 14, .Visible = False}
        Private _updatingBars As Boolean

        Public Property Cache As MediaCache
        Public ReadOnly Property Selection As New HashSet(Of TimelineClip)
        Public Property SnapEnabled As Boolean = True

        Public Event Seek As EventHandler(Of Double)
        Public Event SelectionChanged As EventHandler
        Public Event BeforeEdit As EventHandler
        Public Event AfterEdit As EventHandler
        Public Event ClipMenuRequested As EventHandler(Of Point)
        Public Event HeaderMenuRequested As EventHandler(Of (Track As Track, Location As Point))
        Public Event FilesDropped As EventHandler(Of (Paths As String(), Time As Double, Track As Track))
        ''' <summary>Ένα εφέ από τη λίστα FX έπεσε στη γραμμή χρόνου.</summary>
        Public Event EffectDropped As EventHandler(Of (Id As String, Time As Double, Track As Track))
        ''' <summary>Κλικ στο κουμπί μιας κοπής (για να μπει/αλλάξει μετάβαση).</summary>
        Public Event CutClicked As EventHandler(Of (A As TimelineClip, B As TimelineClip, Location As Point))
        Private _hoverCut As (A As TimelineClip, B As TimelineClip, Center As Point, Row As Rectangle)?
        Private ReadOnly cutTip As New ToolTip With {.InitialDelay = 300}
        ''' <summary>Μορφή δεδομένων για το σύρσιμο εφέ από τη λίστα FX.</summary>
        Public Const FxFormat As String = "FotogrammaFx"
        Private _transitions As Dictionary(Of TimelineClip, TimelineOps.TransitionInfo)

        Private Enum DragMode
            None
            Playhead
            Move
            TrimLeft
            TrimRight
            FadeIn
            FadeOut
        End Enum

        Private _mode As DragMode
        Private _downX, _downY As Integer
        Private _primary As TimelineClip
        Private _changed As Boolean
        Private ReadOnly _orig As New Dictionary(Of TimelineClip, (Start As Double, SIn As Double, SOut As Double, FIn As Double, FOut As Double))
        Private _hoverClip As TimelineClip
        Private _snapLine As Double = -1
        Private _dropTime As Double = -1

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.UserPaint Or
                     ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
            AllowDrop = True
            TabStop = True
            Controls.Add(hbar)
            Controls.Add(vbar)
            AddHandler hbar.ValueChanged, Sub()
                                              If _updatingBars Then Return
                                              _scroll = hbar.Value / 10.0
                                              Invalidate()
                                          End Sub
            AddHandler vbar.ValueChanged, Sub()
                                              If _updatingBars Then Return
                                              _scrollY = vbar.Value
                                              Invalidate()
                                          End Sub
        End Sub

        Public Property Project As Project
            Get
                Return _project
            End Get
            Set(value As Project)
                _project = value
                Selection.RemoveWhere(Function(c) _project Is Nothing OrElse Not _project.AllClips.Contains(c))
                UpdateBars()
                Invalidate()
            End Set
        End Property

        Public Property Playhead As Double
            Get
                Return _playhead
            End Get
            Set(value As Double)
                Dim v = Math.Max(0, value)
                If Math.Abs(v - _playhead) < 0.0005 Then Return
                Dim oldX = TimeToX(_playhead), newX = TimeToX(v)
                _playhead = v
                Dim l = Math.Min(oldX, newX) - 8, r = Math.Max(oldX, newX) + 8
                Invalidate(New Rectangle(l, 0, r - l, Height))
            End Set
        End Property

        Public Property PixelsPerSecond As Double
            Get
                Return _pps
            End Get
            Set(value As Double)
                _pps = Math.Max(1, Math.Min(1000, value))
                UpdateBars()
                Invalidate()
            End Set
        End Property

        Public ReadOnly Property ScrollSeconds As Double
            Get
                Return _scroll
            End Get
        End Property

        Private ReadOnly Property TracksWidth As Integer
            Get
                Return Math.Max(10, Width - HeaderW - If(vbar.Visible, vbar.Width, 0))
            End Get
        End Property

        Public Function TimeToX(t As Double) As Integer
            Return HeaderW + CInt(Math.Round((t - _scroll) * _pps))
        End Function

        Public Function XToTime(x As Integer) As Double
            Return Math.Max(0, _scroll + (x - HeaderW) / _pps)
        End Function

        Public Sub ZoomToFit()
            Dim dur = If(_project Is Nothing, 0, _project.Duration)
            _scroll = 0
            PixelsPerSecond = (TracksWidth - 30) / Math.Max(5, dur)
        End Sub

        Public Sub ZoomBy(factor As Double, Optional anchorTime As Double = -1)
            If anchorTime < 0 Then anchorTime = _playhead
            Dim ax = TimeToX(anchorTime)
            _pps = Math.Max(1, Math.Min(1000, _pps * factor))
            _scroll = Math.Max(0, anchorTime - (ax - HeaderW) / _pps)
            UpdateBars()
            Invalidate()
        End Sub

        ''' <summary>Κρατά το t ορατό (π.χ. όταν παίζει).</summary>
        Public Sub EnsureVisible(t As Double)
            Dim x = TimeToX(t)
            If x < HeaderW OrElse x > HeaderW + TracksWidth - 20 Then
                _scroll = Math.Max(0, t - (TracksWidth * 0.1) / _pps)
                UpdateBars()
                Invalidate()
            End If
        End Sub

        Private Sub UpdateBars()
            _updatingBars = True
            Try
                Dim dur = If(_project Is Nothing, 0, _project.Duration)
                Dim visible = TracksWidth / _pps
                Dim total = Math.Max(dur + visible * 0.5, visible)
                hbar.Minimum = 0
                hbar.Maximum = CInt(total * 10)
                hbar.LargeChange = Math.Max(1, CInt(visible * 10))
                hbar.SmallChange = Math.Max(1, CInt(visible))
                hbar.Value = Math.Max(0, Math.Min(Math.Max(0, hbar.Maximum - hbar.LargeChange + 1), CInt(_scroll * 10)))
                Dim content = RowsHeight()
                Dim avail = Height - RulerH - hbar.Height
                vbar.Visible = content > avail
                If vbar.Visible Then
                    vbar.Maximum = content
                    vbar.LargeChange = Math.Max(1, avail)
                    _scrollY = Math.Min(_scrollY, Math.Max(0, content - avail))
                    vbar.Value = _scrollY
                Else
                    _scrollY = 0
                End If
            Finally
                _updatingBars = False
            End Try
        End Sub

        Protected Overrides Sub OnResize(e As EventArgs)
            MyBase.OnResize(e)
            hbar.SetBounds(HeaderW, Height - hbar.Height, Math.Max(10, Width - HeaderW - vbar.Width), hbar.Height)
            vbar.SetBounds(Width - vbar.Width, RulerH, vbar.Width, Math.Max(10, Height - RulerH - hbar.Height))
            UpdateBars()
        End Sub

        ' ---------------- Κανάλια ----------------

        Private Shared Function RowHeight(t As Track) As Integer
            Select Case t.Kind
                Case TrackKind.Text, TrackKind.Effect : Return 32
                Case TrackKind.Video : Return 64
                Case Else : Return 52
            End Select
        End Function

        ''' <summary>Σειρά εμφάνισης: T, FX3, FX2, FX1, V3, V2, V1, A1, A2, A3.</summary>
        Public Function OrderedTracks() As List(Of Track)
            Dim list As New List(Of Track)
            If _project Is Nothing Then Return list
            list.AddRange(_project.TracksOf(TrackKind.Text))
            Dim fx = _project.TracksOf(TrackKind.Effect)
            fx.Reverse()
            list.AddRange(fx)
            Dim v = _project.TracksOf(TrackKind.Video)
            v.Reverse()
            list.AddRange(v)
            list.AddRange(_project.TracksOf(TrackKind.Audio))
            Return list
        End Function

        Private Function RowsHeight() As Integer
            Return OrderedTracks().Sum(Function(t) RowHeight(t) + 2)
        End Function

        Private Function Rows() As List(Of (Track As Track, Rect As Rectangle))
            Dim list As New List(Of (Track As Track, Rect As Rectangle))
            Dim y = RulerH - _scrollY
            For Each t In OrderedTracks()
                Dim h = RowHeight(t)
                list.Add((t, New Rectangle(0, y, Width, h)))
                y += h + 2
            Next
            Return list
        End Function

        ''' <summary>Για τον αυτόματο έλεγχο του GUI: σημείο (client) στη μέση της γραμμής ενός καναλιού, στον χρόνο t.</summary>
        Friend Function PointFor(t As Double, tr As Track) As Point
            For Each r In Rows()
                If r.Track Is tr Then Return New Point(TimeToX(t), r.Rect.Top + r.Rect.Height \ 2)
            Next
            Return New Point(TimeToX(t), RulerH + 10)
        End Function

        Private Function TrackAt(y As Integer) As Track
            For Each r In Rows()
                If y >= r.Rect.Top AndAlso y < r.Rect.Bottom + 2 Then Return r.Track
            Next
            Return Nothing
        End Function

        Private Function ClipRect(c As TimelineClip, row As Rectangle) As Rectangle
            Dim x1 = TimeToX(c.Start), x2 = TimeToX(c.End)
            Return New Rectangle(x1, row.Top + 2, Math.Max(3, x2 - x1), row.Height - 4)
        End Function

        Private Function HitClip(p As Point, ByRef rect As Rectangle) As TimelineClip
            For Each r In Rows()
                If p.Y < r.Rect.Top OrElse p.Y >= r.Rect.Bottom Then Continue For
                ' Τα πιο πρόσφατα/δεξιά πρώτα (πάνω στις επικαλύψεις)
                For Each c In r.Track.Clips.OrderByDescending(Function(x) x.Start)
                    Dim cr = ClipRect(c, r.Rect)
                    If cr.Contains(p) Then rect = cr : Return c
                Next
            Next
            Return Nothing
        End Function

        ' ---------------- Σημεία κοπής και μεταβάσεις ----------------

        ''' <summary>Τα σημεία κοπής στα κανάλια βίντεο (ένα κλιπ τελειώνει και το επόμενο αρχίζει).</summary>
        Private Function Cuts() As List(Of (A As TimelineClip, B As TimelineClip, Center As Point, Row As Rectangle))
            Dim list As New List(Of (A As TimelineClip, B As TimelineClip, Center As Point, Row As Rectangle))
            If _project Is Nothing Then Return list
            For Each r In Rows()
                If r.Track.Kind <> TrackKind.Video Then Continue For
                For Each b In r.Track.Clips
                    Dim a = r.Track.Clips.FirstOrDefault(Function(o) o IsNot b AndAlso Math.Abs(o.End - b.Start) < 0.02)
                    If a Is Nothing Then Continue For
                    Dim x = TimeToX(b.Start)
                    If x < HeaderW OrElse x > HeaderW + TracksWidth Then Continue For
                    list.Add((a, b, New Point(x, r.Rect.Top + r.Rect.Height \ 2 + 4), r.Rect))
                Next
            Next
            Return list
        End Function

        Private Function CutAt(p As Point) As (A As TimelineClip, B As TimelineClip, Center As Point, Row As Rectangle)?
            For Each c In Cuts()
                If Math.Abs(p.X - c.Center.X) <= 11 AndAlso Math.Abs(p.Y - c.Center.Y) <= 11 Then Return c
            Next
            Return Nothing
        End Function

        ''' <summary>Η μετάβαση (κλιπ FX) που ζωγραφίζεται πάνω στο κανάλι βίντεο, στο σημείο p.</summary>
        Private Function TransitionAt(p As Point) As TimelineClip
            If _transitions Is Nothing Then Return Nothing
            For Each r In Rows()
                If r.Track.Kind <> TrackKind.Video OrElse p.Y < r.Rect.Top OrElse p.Y >= r.Rect.Bottom Then Continue For
                For Each ti In _transitions.Values.Where(Function(x) r.Track.Clips.Contains(x.B))
                    Dim rr = TransitionRect(ti.Fx, r.Rect)
                    If rr.Contains(p) Then Return ti.Fx
                Next
            Next
            Return Nothing
        End Function

        Private Function TransitionRect(fx As TimelineClip, row As Rectangle) As Rectangle
            Dim x1 = TimeToX(fx.Start), x2 = TimeToX(fx.End)
            Return New Rectangle(x1, row.Top + 18, Math.Max(8, x2 - x1), row.Height - 22)
        End Function

        ''' <summary>Μεταβάσεις πάνω στα κλιπ βίντεο (ώστε να φαίνεται πού εφαρμόζονται) και το κουμπί «+» στις κοπές.</summary>
        Private Sub DrawCutsAndTransitions(g As Graphics, rows As List(Of (Track As Track, Rect As Rectangle)))
            If _transitions IsNot Nothing Then
                For Each r In rows
                    If r.Track.Kind <> TrackKind.Video Then Continue For
                    For Each ti In _transitions.Values.Where(Function(x) r.Track.Clips.Contains(x.B))
                        Dim rr = TransitionRect(ti.Fx, r.Rect)
                        Dim sel = Selection.Contains(ti.Fx)
                        Using b As New SolidBrush(Color.FromArgb(150, 170, 110, 40)), pen As New Pen(If(sel, Color.White, Color.FromArgb(230, 255, 200, 120)), If(sel, 2.0F, 1.2F))
                            g.FillRectangle(b, rr)
                            g.DrawLine(pen, rr.Left, rr.Top, rr.Right, rr.Bottom)
                            g.DrawLine(pen, rr.Left, rr.Bottom, rr.Right, rr.Top)
                            g.DrawRectangle(pen, rr.X, rr.Y, rr.Width - 1, rr.Height - 1)
                        End Using
                        If rr.Width > 70 Then
                            Using f As New Font("Segoe UI", 7.5F, FontStyle.Bold)
                                TextRenderer.DrawText(g, Effects.DisplayName(ti.Fx.Effect), f, New Rectangle(rr.X + 2, rr.Bottom - 15, rr.Width - 4, 14), Color.White,
                                                      TextFormatFlags.HorizontalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
                            End Using
                        End If
                    Next
                Next
            End If
            If _hoverCut.HasValue AndAlso _mode = DragMode.None Then
                Dim c = _hoverCut.Value.Center
                Dim has = _transitions IsNot Nothing AndAlso _transitions.ContainsKey(_hoverCut.Value.B)
                Using b As New SolidBrush(Theme.Accent), pen As New Pen(Color.White, 1.5F)
                    g.FillEllipse(b, c.X - 10, c.Y - 10, 20, 20)
                    g.DrawEllipse(pen, c.X - 10, c.Y - 10, 20, 20)
                End Using
                Icons.Draw(g, If(has, Icons.Edit, Icons.Crossfade), New RectangleF(c.X - 10, c.Y - 10, 20, 20), Color.White, 9)
            End If
        End Sub

        ' ---------------- Ζωγραφική ----------------

        Private Shared Function KindColor(k As TrackKind) As Color
            Select Case k
                Case TrackKind.Video : Return Color.FromArgb(59, 110, 168)
                Case TrackKind.Audio : Return Color.FromArgb(46, 139, 87)
                Case TrackKind.Effect : Return Color.FromArgb(32, 146, 150)
                Case Else : Return Color.FromArgb(138, 92, 199)
            End Select
        End Function

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.Clear(Theme.Back)
            If _project Is Nothing Then Return
            Dim rows = Me.Rows()
            Dim trackRight = HeaderW + TracksWidth

            ' Γραμμές καναλιών
            For i = 0 To rows.Count - 1
                Dim r = rows(i).Rect
                If r.Bottom < RulerH OrElse r.Top > Height Then Continue For
                Using b As New SolidBrush(If(i Mod 2 = 0, Theme.Back, If(Theme.Dark, Color.FromArgb(34, 35, 39), Color.FromArgb(236, 236, 240))))
                    g.FillRectangle(b, HeaderW, r.Top, TracksWidth, r.Height)
                End Using
            Next

            ' Εύρος εξαγωγής
            If _project.HasRange Then
                Dim x1 = TimeToX(_project.RangeIn), x2 = TimeToX(_project.RangeOut)
                Using b As New SolidBrush(Color.FromArgb(28, Theme.Accent2))
                    g.FillRectangle(b, x1, RulerH, x2 - x1, Height - RulerH)
                End Using
            End If

            ' Κλιπ
            _transitions = TimelineOps.Transitions(_project)
            Dim oldClip = g.Clip
            g.SetClip(New Rectangle(HeaderW, RulerH, TracksWidth, Height - RulerH - hbar.Height))
            For Each r In rows
                For Each c In r.Track.Clips.OrderBy(Function(x) x.Start)
                    Dim cr = ClipRect(c, r.Rect)
                    If cr.Right < HeaderW OrElse cr.Left > trackRight Then Continue For
                    DrawClip(g, c, cr, r.Track)
                Next
            Next
            DrawCutsAndTransitions(g, rows)
            If _snapLine >= 0 Then
                Using p As New Pen(Theme.Accent2, 1) With {.DashStyle = DashStyle.Dash}
                    Dim x = TimeToX(_snapLine)
                    g.DrawLine(p, x, RulerH, x, Height)
                End Using
            End If
            If _dropTime >= 0 Then
                Using p As New Pen(Theme.Accent, 2)
                    Dim x = TimeToX(_dropTime)
                    g.DrawLine(p, x, RulerH, x, Height)
                End Using
            End If
            g.Clip = oldClip

            ' Κεφαλίδες καναλιών
            Using b As New SolidBrush(Theme.Surface)
                g.FillRectangle(b, 0, RulerH, HeaderW, Height - RulerH)
            End Using
            For Each r In rows
                If r.Rect.Bottom < RulerH Then Continue For
                DrawHeader(g, r.Track, New Rectangle(0, r.Rect.Top, HeaderW, r.Rect.Height))
            Next
            Using p As New Pen(Theme.Border)
                g.DrawLine(p, HeaderW - 1, RulerH, HeaderW - 1, Height)
            End Using

            DrawRuler(g)

            ' Κεφαλή αναπαραγωγής
            Dim px = TimeToX(_playhead)
            If px >= HeaderW AndAlso px <= trackRight Then
                Using p As New Pen(Theme.Accent, 2)
                    g.DrawLine(p, px, RulerH - 6, px, Height - hbar.Height)
                End Using
                Using b As New SolidBrush(Theme.Accent)
                    g.FillPolygon(b, {New Point(px - 7, RulerH - 14), New Point(px + 7, RulerH - 14), New Point(px + 7, RulerH - 7), New Point(px, RulerH), New Point(px - 7, RulerH - 7)})
                End Using
            End If
            ' Γωνία πάνω αριστερά
            Using b As New SolidBrush(Theme.Surface)
                g.FillRectangle(b, 0, 0, HeaderW, RulerH)
            End Using
            TextRenderer.DrawText(g, TimeUtil.ToDisplay(_project.Duration), Font, New Rectangle(8, 0, HeaderW - 10, RulerH), Theme.Muted,
                                  TextFormatFlags.VerticalCenter Or TextFormatFlags.Left)
            If Focused Then
                Using p As New Pen(Color.FromArgb(90, Theme.Accent))
                    g.DrawRectangle(p, 0, 0, Width - 1, Height - 1)
                End Using
            End If
        End Sub

        Private Sub DrawRuler(g As Graphics)
            Dim r As New Rectangle(HeaderW, 0, TracksWidth, RulerH)
            Using b As New SolidBrush(Theme.Surface)
                g.FillRectangle(b, r)
            End Using
            If _project.HasRange Then
                Dim x1 = Math.Max(HeaderW, TimeToX(_project.RangeIn)), x2 = Math.Min(r.Right, TimeToX(_project.RangeOut))
                If x2 > x1 Then
                    Using b As New SolidBrush(Color.FromArgb(120, Theme.Accent2))
                        g.FillRectangle(b, x1, RulerH - 6, x2 - x1, 6)
                    End Using
                End If
            End If
            ' Διάστημα ετικετών ώστε να μην πέφτουν η μία πάνω στην άλλη
            Dim labelW = TextRenderer.MeasureText("00:00:00", Font).Width + 16
            Dim steps = {0.04, 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600}
            Dim major = steps.FirstOrDefault(Function(s) s * _pps >= labelW)
            If major = 0 Then major = 7200
            Dim minor = major / 5
            Dim t0 = Math.Floor(_scroll / minor) * minor
            Dim tEnd = _scroll + TracksWidth / _pps
            Dim oldClip = g.Clip
            g.SetClip(r)
            Using pMajor As New Pen(Theme.Muted), pMinor As New Pen(Theme.Border)
                Dim t = t0
                Dim i = CLng(Math.Round(t0 / minor))
                While t <= tEnd + minor
                    Dim x = TimeToX(t)
                    Dim isMajor = i Mod 5 = 0
                    If isMajor Then
                        g.DrawLine(pMajor, x, RulerH - 12, x, RulerH)
                        Dim label = FormatRuler(t, major)
                        TextRenderer.DrawText(g, label, Font, New Point(x + 3, 3), Theme.Fore, TextFormatFlags.NoPadding)
                    Else
                        g.DrawLine(pMinor, x, RulerH - 6, x, RulerH)
                    End If
                    i += 1
                    t = i * minor
                End While
            End Using
            g.Clip = oldClip
            Using p As New Pen(Theme.Border)
                g.DrawLine(p, HeaderW, RulerH - 1, Width, RulerH - 1)
            End Using
        End Sub

        Private Shared Function FormatRuler(t As Double, stepSec As Double) As String
            Dim ts = TimeSpan.FromSeconds(Math.Max(0, t))
            Dim s As String
            If ts.TotalHours >= 1 Then
                s = String.Format(Globalization.CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", CInt(Math.Floor(ts.TotalHours)), ts.Minutes, ts.Seconds)
            Else
                s = String.Format(Globalization.CultureInfo.InvariantCulture, "{0:00}:{1:00}", ts.Minutes, ts.Seconds)
            End If
            If stepSec < 1 Then s &= "." & (ts.Milliseconds \ 100).ToString(Globalization.CultureInfo.InvariantCulture)
            Return s
        End Function

        Private Sub DrawHeader(g As Graphics, t As Track, r As Rectangle)
            Dim name = _project.TrackName(t)
            Dim col = KindColor(t.Kind)
            Using b As New SolidBrush(col)
                g.FillRectangle(b, r.Left, r.Top + 4, 4, r.Height - 8)
            End Using
            Using f As New Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold)
                TextRenderer.DrawText(g, name, f, New Rectangle(r.Left + 12, r.Top, 40, r.Height), Theme.Fore, TextFormatFlags.VerticalCenter Or TextFormatFlags.Left)
            End Using
            Dim kindGlyph = If(t.Kind = TrackKind.Video, Icons.Video, If(t.Kind = TrackKind.Audio, Icons.Music, If(t.Kind = TrackKind.Effect, Icons.Filter, Icons.Font)))
            Icons.Draw(g, kindGlyph, New RectangleF(r.Left + 46, r.Top, 20, r.Height), Theme.Muted, 13)
            Dim toggle = ToggleRect(r)
            Dim off = If(t.Kind = TrackKind.Audio, t.Muted, t.Hidden)
            Dim glyph = If(t.Kind = TrackKind.Audio, If(t.Muted, Icons.Mute, Icons.Volume), If(t.Hidden, Icons.Hide, Icons.View))
            Using path = IconButton.RoundRect(New RectangleF(toggle.X, toggle.Y, toggle.Width, toggle.Height), 5), b As New SolidBrush(If(off, Color.FromArgb(90, Theme.Danger), Theme.Surface2))
                g.FillPath(b, path)
            End Using
            Icons.Draw(g, glyph, New RectangleF(toggle.X, toggle.Y, toggle.Width, toggle.Height), If(off, Theme.Fore, Theme.Fore), 13)
            Using p As New Pen(Theme.Border)
                g.DrawLine(p, r.Left, r.Bottom + 1, r.Right, r.Bottom + 1)
            End Using
        End Sub

        Private Shared Function ToggleRect(header As Rectangle) As Rectangle
            Return New Rectangle(header.Right - 34, header.Top + (header.Height - 24) \ 2, 26, 24)
        End Function

        Private Sub DrawClip(g As Graphics, c As TimelineClip, r As Rectangle, t As Track)
            Dim selected = Selection.Contains(c)
            Dim linkedSel = Not selected AndAlso c.LinkId <> "" AndAlso Selection.Any(Function(s) s.LinkId = c.LinkId)
            Dim baseCol = KindColor(c.Kind)
            Dim dim_ = t.Hidden OrElse t.Muted
            Dim missing = c.HasSource AndAlso c.Info Is Nothing
            Dim isTrans = c.Kind = TrackKind.Effect AndAlso Effects.IsTransition(c)
            ' Μετάβαση χωρίς σημείο κοπής από κάτω: σκούρα (δεν κάνει τίποτα)
            Dim orphan = isTrans AndAlso _transitions IsNot Nothing AndAlso Not _transitions.Values.Any(Function(x) x.Fx Is c)
            If missing Then baseCol = Color.FromArgb(150, 60, 60)
            If isTrans Then baseCol = Color.FromArgb(170, 110, 40)
            Dim fill = If(dim_ OrElse orphan, Color.FromArgb(90, baseCol), Color.FromArgb(If(Theme.Dark, 200, 220), baseCol))
            Dim rf As New RectangleF(r.X + 0.5F, r.Y + 0.5F, r.Width - 1, r.Height - 1)
            Using path = IconButton.RoundRect(rf, 4)
                Using b As New SolidBrush(fill)
                    g.FillPath(b, path)
                End Using
                Dim oldClip = g.Clip
                g.SetClip(path, CombineMode.Intersect)
                ' Μικρογραφίες ή κυματομορφή
                Dim body As New Rectangle(r.X, r.Y + 17, r.Width, r.Height - 17)
                If c.Kind = TrackKind.Video AndAlso Cache IsNot Nothing Then
                    DrawThumbs(g, c, body)
                ElseIf c.Kind = TrackKind.Audio AndAlso Cache IsNot Nothing Then
                    DrawWave(g, c, body)
                End If
                ' Μετάβαση: σχήμα «Χ» από άκρη σε άκρη
                If isTrans Then
                    Using p As New Pen(Color.FromArgb(150, 255, 255, 255), 1.5F)
                        g.DrawLine(p, r.X, r.Y + 17, r.Right, r.Bottom)
                        g.DrawLine(p, r.X, r.Bottom, r.Right, r.Y + 17)
                    End Using
                End If
                ' Fades (διαγώνιες σκιές)
                If c.FadeIn > 0.001 Then
                    Dim fx = r.X + CInt(c.FadeIn * _pps)
                    Using b As New SolidBrush(Color.FromArgb(110, 0, 0, 0))
                        g.FillPolygon(b, {New Point(r.X, r.Y), New Point(fx, r.Y), New Point(r.X, r.Bottom)})
                    End Using
                End If
                If c.FadeOut > 0.001 Then
                    Dim fx = r.Right - CInt(c.FadeOut * _pps)
                    Using b As New SolidBrush(Color.FromArgb(110, 0, 0, 0))
                        g.FillPolygon(b, {New Point(fx, r.Y), New Point(r.Right, r.Y), New Point(r.Right, r.Bottom)})
                    End Using
                End If
                ' Τίτλος
                Using b As New SolidBrush(Color.FromArgb(70, 0, 0, 0))
                    g.FillRectangle(b, r.X, r.Y, r.Width, 17)
                End Using
                Dim title = c.Name
                If Math.Abs(c.Speed - 1) > 0.001 Then title &= "  " & c.Speed.ToString("0.##", Globalization.CultureInfo.InvariantCulture) & "×"
                If c.Kind = TrackKind.Audio AndAlso Math.Abs(c.Volume - 1) > 0.001 Then title &= "  " & CInt(c.Volume * 100).ToString() & "%"
                Dim tx = r.X + 4
                If c.LinkId <> "" Then
                    Icons.Draw(g, Icons.Link, New RectangleF(r.X + 2, r.Y, 16, 17), Color.FromArgb(220, 255, 255, 255), 11)
                    tx += 16
                End If
                TextRenderer.DrawText(g, title, Font, New Rectangle(tx, r.Y, Math.Max(0, r.Right - tx - 2), 17), Color.White,
                                      TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
                g.Clip = oldClip
                Dim borderCol = If(selected, Theme.Accent, If(linkedSel, Color.FromArgb(200, Theme.Accent2), ControlPaint.Dark(baseCol, 0.2F)))
                Using p As New Pen(borderCol, If(selected OrElse linkedSel, 2.0F, 1.0F))
                    g.DrawPath(p, path)
                End Using
            End Using
            ' Λαβές fade όταν το ποντίκι είναι πάνω στο κλιπ
            If (c Is _hoverClip OrElse selected) AndAlso Not isTrans Then
                For Each hx In {r.X + CInt(c.FadeIn * _pps), r.Right - CInt(c.FadeOut * _pps)}
                    Dim hr As New Rectangle(hx - 5, r.Y + 1, 10, 10)
                    Using b As New SolidBrush(Color.White), p As New Pen(Color.FromArgb(60, 60, 60))
                        g.FillEllipse(b, hr)
                        g.DrawEllipse(p, hr)
                    End Using
                Next
            End If
        End Sub

        Private Sub DrawThumbs(g As Graphics, c As TimelineClip, body As Rectangle)
            Dim th = Cache.GetThumbs(c.SourcePath)
            If th Is Nothing OrElse th.Images.Count = 0 OrElse body.Height < 10 Then Return
            Dim img0 = th.Images(0)
            Dim tw = Math.Max(10, CInt(img0.Width * body.Height / CDbl(img0.Height)))
            Dim visL = Math.Max(body.X, HeaderW), visR = Math.Min(body.Right, HeaderW + TracksWidth)
            Dim x = body.X
            While x < body.Right
                If x + tw >= visL AndAlso x <= visR Then
                    Dim t = c.Start + (x - body.X) / _pps
                    Dim srcT = c.SourceTimeAt(t)
                    Dim idx = Math.Max(0, Math.Min(th.Images.Count - 1, CInt(Math.Floor(srcT / th.Interval))))
                    g.DrawImage(th.Images(idx), New Rectangle(x, body.Y, tw, body.Height))
                End If
                x += tw
            End While
        End Sub

        Private Sub DrawWave(g As Graphics, c As TimelineClip, body As Rectangle)
            Dim w = Cache.GetWave(c.SourcePath)
            If w Is Nothing OrElse w.Length = 0 Then Return
            Dim mid = body.Y + body.Height / 2.0F
            Dim half = body.Height / 2.0F - 2
            Dim visL = Math.Max(body.X, HeaderW), visR = Math.Min(body.Right, HeaderW + TracksWidth)
            Using p As New Pen(Color.FromArgb(200, 220, 255, 220))
                For x = visL To visR - 1
                    Dim t0 = c.SourceTimeAt(c.Start + (x - body.X) / _pps)
                    Dim t1 = c.SourceTimeAt(c.Start + (x + 1 - body.X) / _pps)
                    Dim i0 = Math.Max(0, CInt(t0 * MediaCache.WaveRate)), i1 = Math.Min(w.Length - 1, Math.Max(i0, CInt(t1 * MediaCache.WaveRate)))
                    If i0 >= w.Length Then Exit For
                    Dim m = 0.0F
                    For i = i0 To i1
                        If w(i) > m Then m = w(i)
                    Next
                    m *= CSng(Math.Min(2, c.Volume))
                    Dim h = Math.Min(half, m * half)
                    g.DrawLine(p, x, mid - h, x, mid + h)
                Next
            End Using
        End Sub

        ' ---------------- Ποντίκι ----------------

        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            MyBase.OnMouseDown(e)
            Focus()
            If _project Is Nothing Then Return
            _downX = e.X : _downY = e.Y
            _changed = False
            ' Χάρακας: μετακίνηση κεφαλής
            If e.Y < RulerH AndAlso e.X >= HeaderW Then
                _mode = DragMode.Playhead
                RaiseEvent Seek(Me, XToTime(e.X))
                Return
            End If
            ' Κεφαλίδες: κουμπί σίγασης/απόκρυψης
            If e.X < HeaderW Then
                For Each r In Rows()
                    If e.Y >= r.Rect.Top AndAlso e.Y < r.Rect.Bottom Then
                        Dim hr = New Rectangle(0, r.Rect.Top, HeaderW, r.Rect.Height)
                        If e.Button = MouseButtons.Right Then
                            RaiseEvent HeaderMenuRequested(Me, (r.Track, e.Location))
                        ElseIf ToggleRect(hr).Contains(e.Location) Then
                            RaiseEvent BeforeEdit(Me, EventArgs.Empty)
                            If r.Track.Kind = TrackKind.Audio Then r.Track.Muted = Not r.Track.Muted Else r.Track.Hidden = Not r.Track.Hidden
                            RaiseEvent AfterEdit(Me, EventArgs.Empty)
                            Invalidate()
                        End If
                        Return
                    End If
                Next
                Return
            End If
            ' Κουμπί μετάβασης σε σημείο κοπής
            Dim cut = CutAt(e.Location)
            If cut.HasValue Then
                RaiseEvent CutClicked(Me, (cut.Value.A, cut.Value.B, e.Location))
                Return
            End If
            ' Κλικ σε μετάβαση πάνω στο βίντεο: επιλογή της (για ρυθμίσεις ή διαγραφή)
            Dim trans = TransitionAt(e.Location)
            If trans IsNot Nothing Then
                Selection.Clear()
                Selection.Add(trans)
                RaiseEvent SelectionChanged(Me, EventArgs.Empty)
                Invalidate()
                If e.Button = MouseButtons.Right Then RaiseEvent ClipMenuRequested(Me, e.Location)
                Return
            End If
            Dim cr As Rectangle
            Dim c = HitClip(e.Location, cr)
            If c Is Nothing Then
                If (ModifierKeys And Keys.Control) = 0 Then
                    Selection.Clear()
                    RaiseEvent SelectionChanged(Me, EventArgs.Empty)
                End If
                If e.Button = MouseButtons.Left Then
                    _mode = DragMode.Playhead
                    RaiseEvent Seek(Me, XToTime(e.X))
                End If
                Invalidate()
                Return
            End If
            ' Επιλογή
            If (ModifierKeys And Keys.Control) <> 0 Then
                If Not Selection.Remove(c) Then Selection.Add(c)
            ElseIf Not Selection.Contains(c) Then
                Selection.Clear()
                Selection.Add(c)
            End If
            RaiseEvent SelectionChanged(Me, EventArgs.Empty)
            Invalidate()
            If e.Button = MouseButtons.Right Then
                RaiseEvent ClipMenuRequested(Me, e.Location)
                Return
            End If
            If e.Button <> MouseButtons.Left Then Return
            _primary = c
            Dim fadeInX = cr.X + CInt(c.FadeIn * _pps), fadeOutX = cr.Right - CInt(c.FadeOut * _pps)
            Dim fadeOk = cr.Width > 24 AndAlso Not Effects.IsTransition(c)
            If e.Y <= cr.Y + 12 AndAlso Math.Abs(e.X - fadeInX) <= 6 AndAlso fadeOk Then
                _mode = DragMode.FadeIn
            ElseIf e.Y <= cr.Y + 12 AndAlso Math.Abs(e.X - fadeOutX) <= 6 AndAlso fadeOk Then
                _mode = DragMode.FadeOut
            ElseIf e.X <= cr.X + EdgeW Then
                _mode = DragMode.TrimLeft
            ElseIf e.X >= cr.Right - EdgeW Then
                _mode = DragMode.TrimRight
            Else
                _mode = DragMode.Move
            End If
            ' Αποθήκευση αρχικών τιμών (κλιπ, συνδεδεμένα και, στη μετακίνηση, όλη η επιλογή)
            _orig.Clear()
            Dim affected As IEnumerable(Of TimelineClip) = If(_mode = DragMode.Move, Selection.SelectMany(Function(x) _project.Linked(x)), _project.Linked(c))
            For Each x In affected.Distinct()
                _orig(x) = (x.Start, x.SourceIn, x.SourceOut, x.FadeIn, x.FadeOut)
            Next
            RaiseEvent BeforeEdit(Me, EventArgs.Empty)
        End Sub

        Private Sub Restore()
            For Each kv In _orig
                kv.Key.Start = kv.Value.Start : kv.Key.SourceIn = kv.Value.SIn : kv.Key.SourceOut = kv.Value.SOut
                kv.Key.FadeIn = kv.Value.FIn : kv.Key.FadeOut = kv.Value.FOut
            Next
        End Sub

        Private Function SnapTol() As Double
            Return If(SnapEnabled AndAlso (ModifierKeys And Keys.Alt) = 0, 8 / _pps, 0)
        End Function

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            MyBase.OnMouseMove(e)
            If _project Is Nothing Then Return
            If _mode = DragMode.None Then
                UpdateHover(e.Location)
                Return
            End If
            If _mode = DragMode.Playhead Then
                RaiseEvent Seek(Me, XToTime(e.X))
                Return
            End If
            If Math.Abs(e.X - _downX) < 2 AndAlso Math.Abs(e.Y - _downY) < 3 AndAlso Not _changed Then Return
            _changed = True
            Dim delta = (e.X - _downX) / _pps
            Restore()
            _snapLine = -1
            Dim exclude As New HashSet(Of TimelineClip)(_orig.Keys)
            Dim tol = SnapTol()
            Select Case _mode
                Case DragMode.Move
                    Dim o = _orig(_primary)
                    Dim newStart = o.Start + delta
                    Dim newEnd = newStart + _primary.Duration
                    If tol > 0 Then
                        Dim s1 = TimelineOps.Snap(_project, newStart, tol, _playhead, exclude)
                        Dim s2 = TimelineOps.Snap(_project, newEnd, tol, _playhead, exclude)
                        If Math.Abs(s1 - newStart) > 0.00001 AndAlso (Math.Abs(s1 - newStart) <= Math.Abs(s2 - newEnd) OrElse Math.Abs(s2 - newEnd) < 0.00001) Then
                            delta += s1 - newStart : _snapLine = s1
                        ElseIf Math.Abs(s2 - newEnd) > 0.00001 Then
                            delta += s2 - newEnd : _snapLine = s2
                        End If
                    End If
                    Dim minStart = _orig.Values.Min(Function(v) v.Start)
                    delta = Math.Max(-minStart, delta)
                    For Each kv In _orig
                        kv.Key.Start = kv.Value.Start + delta
                    Next
                    ' Αλλαγή καναλιού (ίδιου είδους)
                    Dim target = TrackAt(e.Y)
                    If target IsNot Nothing AndAlso target.Kind = _primary.Kind Then TimelineOps.MoveToTrack(_project, _primary, target)
                Case DragMode.TrimLeft
                    Dim o = _orig(_primary)
                    Dim newStart = o.Start + delta
                    If tol > 0 Then
                        Dim s = TimelineOps.Snap(_project, newStart, tol, _playhead, exclude)
                        If Math.Abs(s - newStart) > 0.00001 Then _snapLine = s
                        delta += s - newStart
                    End If
                    Dim applied = TimelineOps.TrimLeftEdge(_primary, delta)
                    For Each x In _orig.Keys.Where(Function(k) k IsNot _primary)
                        TimelineOps.TrimLeftEdge(x, applied)
                    Next
                Case DragMode.TrimRight
                    Dim o = _orig(_primary)
                    Dim newEnd = o.Start + (o.SOut - o.SIn) / _primary.Speed + delta
                    If tol > 0 Then
                        Dim s = TimelineOps.Snap(_project, newEnd, tol, _playhead, exclude)
                        If Math.Abs(s - newEnd) > 0.00001 Then _snapLine = s
                        delta += s - newEnd
                    End If
                    Dim applied = TimelineOps.TrimRightEdge(_primary, delta)
                    For Each x In _orig.Keys.Where(Function(k) k IsNot _primary)
                        TimelineOps.TrimRightEdge(x, applied)
                    Next
                Case DragMode.FadeIn, DragMode.FadeOut
                    Dim o = _orig(_primary)
                    Dim baseVal = If(_mode = DragMode.FadeIn, o.FIn, o.FOut)
                    Dim v = Math.Max(0, Math.Min(_primary.Duration / 2, baseVal + If(_mode = DragMode.FadeIn, delta, -delta)))
                    v = Math.Round(v, 2)
                    For Each x In _orig.Keys
                        If _mode = DragMode.FadeIn Then x.FadeIn = Math.Min(v, x.Duration / 2) Else x.FadeOut = Math.Min(v, x.Duration / 2)
                    Next
            End Select
            UpdateBars()
            Invalidate()
        End Sub

        Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
            MyBase.OnMouseUp(e)
            Dim wasEdit = _mode <> DragMode.None AndAlso _mode <> DragMode.Playhead
            _mode = DragMode.None
            _snapLine = -1
            If wasEdit Then
                If _changed Then
                    RaiseEvent AfterEdit(Me, EventArgs.Empty)
                Else
                    RaiseEvent AfterEdit(Me, New EditDoneEventArgs(True))
                    ' Απλό κλικ σε κλιπ: μετακίνηση της κεφαλής εκεί
                    RaiseEvent Seek(Me, XToTime(e.X))
                End If
            End If
            _orig.Clear()
            Invalidate()
        End Sub

        Private Sub UpdateHover(p As Point)
            Dim cut = If(p.X >= HeaderW AndAlso p.Y >= RulerH, CutAt(p), Nothing)
            ' Το κουμπί εμφανίζεται όταν το ποντίκι είναι κοντά στην κοπή
            Dim near As (A As TimelineClip, B As TimelineClip, Center As Point, Row As Rectangle)? = Nothing
            If p.X >= HeaderW AndAlso p.Y >= RulerH Then
                For Each c0 In Cuts()
                    If Math.Abs(p.X - c0.Center.X) <= 28 AndAlso p.Y >= c0.Row.Top AndAlso p.Y < c0.Row.Bottom Then near = c0 : Exit For
                Next
            End If
            If Not Nullable.Equals(near, _hoverCut) Then
                _hoverCut = near
                Invalidate()
            End If
            If cut.HasValue Then
                Cursor = Cursors.Hand
                Dim has = _transitions IsNot Nothing AndAlso _transitions.ContainsKey(cut.Value.B)
                Dim want = Loc.L(If(has, "tl.cut.edit", "tl.cut.add"))
                If cutTip.GetToolTip(Me) <> want Then cutTip.SetToolTip(Me, want)
                Return
            End If
            If cutTip.GetToolTip(Me) <> "" Then cutTip.SetToolTip(Me, "")
            If TransitionAt(p) IsNot Nothing Then
                Cursor = Cursors.Hand
                Return
            End If
            Dim cr As Rectangle
            Dim c = If(p.X >= HeaderW AndAlso p.Y >= RulerH, HitClip(p, cr), Nothing)
            If c IsNot _hoverClip Then
                _hoverClip = c
                Invalidate()
            End If
            If c Is Nothing Then
                Cursor = If(p.Y < RulerH AndAlso p.X >= HeaderW, Cursors.SizeWE, Cursors.Default)
                Return
            End If
            Dim fadeInX = cr.X + CInt(c.FadeIn * _pps), fadeOutX = cr.Right - CInt(c.FadeOut * _pps)
            If p.Y <= cr.Y + 12 AndAlso (Math.Abs(p.X - fadeInX) <= 6 OrElse Math.Abs(p.X - fadeOutX) <= 6) AndAlso cr.Width > 24 Then
                Cursor = Cursors.Cross
            ElseIf p.X <= cr.X + EdgeW OrElse p.X >= cr.Right - EdgeW Then
                Cursor = Cursors.SizeWE
            Else
                Cursor = Cursors.Hand
            End If
        End Sub

        Protected Overrides Sub OnMouseLeave(e As EventArgs)
            MyBase.OnMouseLeave(e)
            If _hoverClip IsNot Nothing Then _hoverClip = Nothing : Invalidate()
            If _hoverCut.HasValue Then _hoverCut = Nothing : Invalidate()
        End Sub

        Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
            MyBase.OnMouseWheel(e)
            If (ModifierKeys And Keys.Control) <> 0 Then
                ZoomBy(If(e.Delta > 0, 1.25, 0.8), XToTime(e.X))
            ElseIf (ModifierKeys And Keys.Shift) <> 0 AndAlso vbar.Visible Then
                vbar.Value = Math.Max(0, Math.Min(vbar.Maximum - vbar.LargeChange + 1, vbar.Value - e.Delta \ 2))
            Else
                _scroll = Math.Max(0, _scroll - e.Delta / 120.0 * (80 / _pps))
                UpdateBars()
                Invalidate()
            End If
        End Sub

        ' ---------------- Σύρσιμο αρχείων ----------------

        Protected Overrides Sub OnDragOver(e As DragEventArgs)
            MyBase.OnDragOver(e)
            If e.Data IsNot Nothing AndAlso (e.Data.GetDataPresent(DataFormats.FileDrop) OrElse e.Data.GetDataPresent(FxFormat)) Then
                e.Effect = DragDropEffects.Copy
                Dim p = PointToClient(New Point(e.X, e.Y))
                Dim t = XToTime(p.X)
                If _project IsNot Nothing AndAlso SnapEnabled Then t = TimelineOps.Snap(_project, t, 10 / _pps, _playhead)
                _dropTime = t
                Invalidate()
            End If
        End Sub

        Protected Overrides Sub OnDragLeave(e As EventArgs)
            MyBase.OnDragLeave(e)
            _dropTime = -1 : Invalidate()
        End Sub

        Protected Overrides Sub OnDragDrop(e As DragEventArgs)
            MyBase.OnDragDrop(e)
            Dim files = TryCast(e.Data?.GetData(DataFormats.FileDrop), String())
            Dim p = PointToClient(New Point(e.X, e.Y))
            Dim t = If(_dropTime >= 0, _dropTime, XToTime(p.X))
            _dropTime = -1
            Invalidate()
            Dim fxId = TryCast(e.Data?.GetData(FxFormat), String)
            If Not String.IsNullOrEmpty(fxId) Then
                RaiseEvent EffectDropped(Me, (fxId, t, TrackAt(p.Y)))
                Return
            End If
            If files IsNot Nothing AndAlso files.Length > 0 Then RaiseEvent FilesDropped(Me, (files, t, TrackAt(p.Y)))
        End Sub

        Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
            Select Case keyData And Keys.KeyCode
                Case Keys.Left, Keys.Right, Keys.Up, Keys.Down
                    Return True
            End Select
            Return MyBase.IsInputKey(keyData)
        End Function

        Protected Overrides Sub OnGotFocus(e As EventArgs)
            MyBase.OnGotFocus(e) : Invalidate()
        End Sub

        Protected Overrides Sub OnLostFocus(e As EventArgs)
            MyBase.OnLostFocus(e) : Invalidate()
        End Sub
    End Class

    ''' <summary>Σήμα «δεν άλλαξε τίποτα» στο AfterEdit.</summary>
    Public Class EditDoneEventArgs
        Inherits EventArgs
        Public ReadOnly Property NoChange As Boolean
        Public Sub New(noChange As Boolean)
            Me.NoChange = noChange
        End Sub
    End Class

End Namespace
