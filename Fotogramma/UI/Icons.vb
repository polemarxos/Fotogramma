Option Strict On
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Text
Imports System.Windows.Forms

Namespace UI

    ''' <summary>
    ''' Εικονίδια: γραμματοσειρά Segoe Fluent Icons (Windows 11) ή Segoe MDL2 Assets (Windows 10),
    ''' και μερικά ζωγραφισμένα (κόψιμο αρχής/τέλους, crossfade, αποσύνδεση).
    ''' </summary>
    Public NotInheritable Class Icons

        Private Sub New()
        End Sub

        Public Const Play As String = ChrW(&HE768)
        Public Const Pause As String = ChrW(&HE769)
        Public Const Previous As String = ChrW(&HE892)
        Public Const [Next] As String = ChrW(&HE893)
        Public Const ChevronLeft As String = ChrW(&HE76B)
        Public Const ChevronRight As String = ChrW(&HE76C)
        Public Const Undo As String = ChrW(&HE7A7)
        Public Const Redo As String = ChrW(&HE7A6)
        Public Const Delete As String = ChrW(&HE74D)
        Public Const Cut As String = ChrW(&HE8C6)
        Public Const Link As String = ChrW(&HE71B)
        Public Const Add As String = ChrW(&HE710)
        Public Const ZoomIn As String = ChrW(&HE8A3)
        Public Const ZoomOut As String = ChrW(&HE71F)
        Public Const FitPage As String = ChrW(&HE9A6)
        Public Const Font As String = ChrW(&HE8D2)
        Public Const Save As String = ChrW(&HE74E)
        Public Const OpenFile As String = ChrW(&HE8E5)
        Public Const NewDoc As String = ChrW(&HE8A5)
        Public Const Volume As String = ChrW(&HE767)
        Public Const Mute As String = ChrW(&HE74F)
        Public Const View As String = ChrW(&HE890)
        Public Const Hide As String = ChrW(&HED1A)
        Public Const Settings As String = ChrW(&HE713)
        Public Const Video As String = ChrW(&HE714)
        Public Const Music As String = ChrW(&HEC4F)
        Public Const Export As String = ChrW(&HEDE1)
        Public Const Import As String = ChrW(&HE8B5)
        Public Const Picture As String = ChrW(&HE8B9)
        Public Const Camera As String = ChrW(&HE722)
        Public Const Sync As String = ChrW(&HE895)
        Public Const Pin As String = ChrW(&HE718)
        Public Const Cancel As String = ChrW(&HE711)
        Public Const Folder As String = ChrW(&HE838)
        Public Const Edit As String = ChrW(&HE70F)
        Public Const Filter As String = ChrW(&HE71C)
        Public Const Upload As String = ChrW(&HE898)
        Public Const Range As String = ChrW(&HE7C1)

        ' Ζωγραφισμένα
        Public Const TrimStart As String = "@trimstart"
        Public Const TrimEnd As String = "@trimend"
        Public Const Crossfade As String = "@crossfade"
        Public Const Unlink As String = "@unlink"
        Public Const RippleDelete As String = "@ripple"

        Private Shared _family As FontFamily
        Private Shared _checked As Boolean

        ''' <summary>Η γραμματοσειρά εικονιδίων (Nothing αν δεν υπάρχει).</summary>
        Public Shared ReadOnly Property Family As FontFamily
            Get
                If Not _checked Then
                    _checked = True
                    Using fc As New InstalledFontCollection()
                        For Each name In {"Segoe Fluent Icons", "Segoe MDL2 Assets"}
                            Dim f = fc.Families.FirstOrDefault(Function(x) x.Name = name)
                            If f IsNot Nothing Then
                                _family = New FontFamily(name)
                                Exit For
                            End If
                        Next
                    End Using
                End If
                Return _family
            End Get
        End Property

        ''' <summary>Χαρακτήρες για όταν λείπει η γραμματοσειρά εικονιδίων.</summary>
        Private Shared Function Fallback(glyph As String) As String
            Select Case glyph
                Case Play : Return "▶"
                Case Pause : Return "❚❚"
                Case Previous : Return "⏮"
                Case [Next] : Return "⏭"
                Case ChevronLeft : Return "‹"
                Case ChevronRight : Return "›"
                Case Undo : Return "↶"
                Case Redo : Return "↷"
                Case Delete : Return "✕"
                Case Cut : Return "✂"
                Case Add : Return "+"
                Case ZoomIn : Return "+"
                Case ZoomOut : Return "−"
                Case Cancel : Return "✕"
            End Select
            Return "•"
        End Function

        ''' <summary>Ζωγραφίζει εικονίδιο κεντραρισμένο στο rect.</summary>
        Public Shared Sub Draw(g As Graphics, glyph As String, rect As RectangleF, color As Color, Optional size As Single = 12)
            If String.IsNullOrEmpty(glyph) Then Return
            g.SmoothingMode = SmoothingMode.AntiAlias
            If glyph.StartsWith("@") Then
                DrawCustom(g, glyph, rect, color, size)
                Return
            End If
            DrawGlyph(g, glyph, rect, color, size)
        End Sub

        Private Shared Sub DrawGlyph(g As Graphics, glyph As String, rect As RectangleF, color As Color, size As Single)
            Dim fam = Family
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit
            Using sf As New StringFormat With {.Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center},
                  b As New SolidBrush(color)
                If fam IsNot Nothing Then
                    Using f As New Drawing.Font(fam, size, FontStyle.Regular, GraphicsUnit.Pixel)
                        g.DrawString(glyph, f, b, rect, sf)
                    End Using
                Else
                    Using f As New Drawing.Font("Segoe UI Symbol", size * 0.9F, FontStyle.Regular, GraphicsUnit.Pixel)
                        g.DrawString(Fallback(glyph), f, b, rect, sf)
                    End Using
                End If
            End Using
        End Sub

        Private Shared Sub DrawCustom(g As Graphics, glyph As String, r As RectangleF, color As Color, size As Single)
            Dim cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2
            Dim s = size
            Using p As New Pen(color, Math.Max(1.4F, s / 9)) With {.StartCap = LineCap.Round, .EndCap = LineCap.Round, .LineJoin = LineJoin.Round}
                Select Case glyph
                    Case TrimStart, TrimEnd
                        ' [✂  και  ✂]
                        Dim bw = s * 0.28F, bh = s * 0.95F
                        Dim leftSide = glyph = TrimStart
                        Dim bx = If(leftSide, cx - s * 0.55F, cx + s * 0.55F)
                        Dim dir = If(leftSide, 1.0F, -1.0F)
                        g.DrawLines(p, {New PointF(bx + dir * bw, cy - bh / 2), New PointF(bx, cy - bh / 2), New PointF(bx, cy + bh / 2), New PointF(bx + dir * bw, cy + bh / 2)})
                        Dim gr = New RectangleF(If(leftSide, cx - s * 0.2F, cx - s * 0.75F), cy - s * 0.5F, s * 0.95F, s)
                        DrawGlyph(g, Cut, gr, color, s * 0.8F)
                    Case Crossfade
                        ' δύο τρίγωνα που διασταυρώνονται
                        Dim w = s * 1.1F, h = s * 0.7F
                        Dim l = cx - w / 2, t = cy - h / 2
                        g.DrawLine(p, l, t + h, l + w, t)
                        g.DrawLine(p, l, t, l + w, t + h)
                        g.DrawLine(p, l, t + h, l + w, t + h)
                    Case Unlink
                        DrawGlyph(g, Link, r, color, s)
                        g.DrawLine(p, cx - s * 0.45F, cy - s * 0.45F, cx + s * 0.45F, cy + s * 0.45F)
                    Case RippleDelete
                        DrawGlyph(g, Delete, New RectangleF(r.X - s * 0.2F, r.Y, r.Width, r.Height), color, s * 0.85F)
                        Dim ax = cx + s * 0.35F
                        g.DrawLine(p, ax + s * 0.35F, cy + s * 0.35F, ax - s * 0.1F, cy + s * 0.35F)
                        g.DrawLines(p, {New PointF(ax + s * 0.05F, cy + s * 0.18F), New PointF(ax - s * 0.12F, cy + s * 0.35F), New PointF(ax + s * 0.05F, cy + s * 0.52F)})
                End Select
            End Using
        End Sub

    End Class

    ''' <summary>
    ''' Κουμπί με εικονίδιο και (προαιρετικά) κείμενο, στρογγυλεμένο, με hover/pressed/checked.
    ''' Κληρονομεί το Button ώστε να δουλεύουν AcceptButton, DialogResult κ.λπ.
    ''' </summary>
    Public Class IconButton
        Inherits Button

        Private _hover As Boolean
        Private _pressed As Boolean
        Private _checked As Boolean

        Public Property Glyph As String = ""
        Public Property GlyphSize As Single = 14
        Public Property Accent As Boolean
        ''' <summary>Μόνο εικονίδιο (τετράγωνο κουμπί).</summary>
        Public Property IconOnly As Boolean

        Public Property Checked As Boolean
            Get
                Return _checked
            End Get
            Set(value As Boolean)
                _checked = value : Invalidate()
            End Set
        End Property

        Public Sub New()
            SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            FlatStyle = FlatStyle.Flat
            FlatAppearance.BorderSize = 0
            Cursor = Cursors.Hand
            Margin = New Padding(2)
            Padding = New Padding(10, 4, 12, 4)
        End Sub

        Public Overrides Function GetPreferredSize(proposedSize As Size) As Size
            Dim h = Math.Max(30, Font.Height + 14)
            If IconOnly OrElse String.IsNullOrEmpty(Text) Then Return New Size(h + 2, h)
            Dim tw = TextRenderer.MeasureText(Text, Font).Width
            Dim iw = If(String.IsNullOrEmpty(Glyph), 0, CInt(GlyphSize) + 8)
            Return New Size(Padding.Left + iw + tw + Padding.Right, h)
        End Function

        Protected Overrides Sub OnMouseEnter(e As EventArgs)
            _hover = True : Invalidate() : MyBase.OnMouseEnter(e)
        End Sub

        Protected Overrides Sub OnMouseLeave(e As EventArgs)
            _hover = False : _pressed = False : Invalidate() : MyBase.OnMouseLeave(e)
        End Sub

        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            If e.Button = MouseButtons.Left Then _pressed = True : Invalidate()
            MyBase.OnMouseDown(e)
        End Sub

        Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
            _pressed = False : Invalidate() : MyBase.OnMouseUp(e)
        End Sub

        Protected Overrides Sub OnEnabledChanged(e As EventArgs)
            Invalidate() : MyBase.OnEnabledChanged(e)
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim parentBack = If(Parent IsNot Nothing, Parent.BackColor, Theme.Back)
            g.Clear(parentBack)
            Dim r As New RectangleF(0.5F, 0.5F, Width - 1.5F, Height - 1.5F)
            Dim bg As Color, fg As Color, border As Color = Color.Empty
            If Accent Then
                bg = If(_pressed, ControlPaint.Dark(Theme.Accent, 0.1F), If(_hover, ControlPaint.Light(Theme.Accent, 0.15F), Theme.Accent))
                fg = Color.White
            ElseIf _checked Then
                bg = If(Theme.Dark, Color.FromArgb(70, Theme.Accent), Color.FromArgb(50, Theme.Accent))
                fg = If(Theme.Dark, Color.FromArgb(255, 170, 140), Color.FromArgb(170, 60, 20))
                border = Theme.Accent
            Else
                bg = If(_pressed, Theme.Border, If(_hover, Theme.Surface2, If(IconOnly, parentBack, Theme.Surface2)))
                fg = Theme.Fore
                If Not IconOnly Then border = If(_hover, Theme.Border, Color.Empty)
            End If
            If Not Enabled Then
                fg = Theme.Muted
                If Accent Then bg = Theme.Surface2
            End If
            Using path = RoundRect(r, 6), b As New SolidBrush(bg)
                g.FillPath(b, path)
                If border <> Color.Empty Then
                    Using p As New Pen(border)
                        g.DrawPath(p, path)
                    End Using
                End If
            End Using
            If Focused AndAlso ShowFocusCues Then
                Using p As New Pen(Theme.Accent) With {.DashStyle = DashStyle.Dot}
                    g.DrawRectangle(p, 3, 3, Width - 7, Height - 7)
                End Using
            End If
            Dim hasText = Not IconOnly AndAlso Not String.IsNullOrEmpty(Text)
            If IconOnly OrElse Not hasText Then
                Icons.Draw(g, Glyph, New RectangleF(0, 0, Width, Height), fg, GlyphSize)
                Return
            End If
            Dim x = Padding.Left
            If Not String.IsNullOrEmpty(Glyph) Then
                Icons.Draw(g, Glyph, New RectangleF(x - 2, 0, GlyphSize + 4, Height), fg, GlyphSize)
                x += CInt(GlyphSize) + 8
            End If
            TextRenderer.DrawText(g, Text, Font, New Rectangle(x, 0, Width - x - 4, Height), fg,
                                  TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        End Sub

        Public Shared Function RoundRect(r As RectangleF, radius As Single) As GraphicsPath
            Dim p As New GraphicsPath()
            Dim d = radius * 2
            p.AddArc(r.X, r.Y, d, d, 180, 90)
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90)
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90)
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90)
            p.CloseFigure()
            Return p
        End Function
    End Class

    ''' <summary>Ενότητα με τίτλο και λεπτή γραμμή (αντί για GroupBox).</summary>
    ''' <summary>«Κάρτα» του Inspector: τίτλος και γραμμές ετικέτα–ρύθμιση με σταθερή στήλη ετικετών.</summary>
    Public Class InspectorCard
        Inherits Panel

        Public ReadOnly Grid As New TableLayoutPanel With {.ColumnCount = 2, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Dock = DockStyle.Top, .Margin = New Padding(0)}
        Private ReadOnly _title As Label

        Public Const LabelWidth As Integer = 92

        Public Sub New(title As String, width As Integer)
            Tag = "card"
            AutoSize = True
            AutoSizeMode = AutoSizeMode.GrowAndShrink
            Padding = New Padding(10, 6, 10, 8)
            Margin = New Padding(0, 0, 0, 8)
            MinimumSize = New Size(width, 0)
            MaximumSize = New Size(width, 0)
            Grid.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, LabelWidth))
            Grid.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
            Grid.Width = width - Padding.Horizontal
            Grid.MinimumSize = New Size(width - Padding.Horizontal, 0)
            Grid.MaximumSize = New Size(width - Padding.Horizontal, 0)
            _title = New Label With {.Text = If(title, "").ToUpperInvariant(), .AutoSize = True, .Tag = "muted", .Margin = New Padding(0, 2, 0, 6),
                                     .Font = New Font("Segoe UI Semibold", 8.25F)}
            Grid.RowCount = 1
            Grid.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            Grid.Controls.Add(_title, 0, 0)
            Grid.SetColumnSpan(_title, 2)
            Controls.Add(Grid)
        End Sub

        ''' <summary>Μια γραμμή: ετικέτα (Nothing = όλο το πλάτος) και ρύθμιση. Τα πεδία κειμένου/λίστες απλώνονται σε όλο το πλάτος.</summary>
        Public Sub AddRow(label As String, c As Control)
            Dim r = Grid.RowCount
            Grid.RowCount += 1
            Grid.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            Dim stretch = TypeOf c Is ComboBox OrElse TypeOf c Is TrackBar OrElse (TypeOf c Is TextBox AndAlso Not DirectCast(c, TextBox).Multiline)
            If stretch Then
                c.Anchor = AnchorStyles.Left Or AnchorStyles.Right
                c.MinimumSize = New Size(60, 0)
            End If
            If label Is Nothing Then
                c.Margin = New Padding(0, 2, 0, 4)
                Grid.Controls.Add(c, 0, r)
                Grid.SetColumnSpan(c, 2)
            Else
                Dim l As New Label With {.Text = label, .AutoSize = True, .Tag = "muted", .Anchor = AnchorStyles.Left,
                                         .MaximumSize = New Size(LabelWidth - 4, 0), .Margin = New Padding(0, 4, 4, 4)}
                Grid.Controls.Add(l, 0, r)
                If stretch Then c.Margin = New Padding(0, 3, 0, 3)
                Grid.Controls.Add(c, 1, r)
            End If
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            MyBase.OnPaint(e)
            Using p As New Pen(Theme.Border)
                e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1)
            End Using
        End Sub
    End Class

    Public Class SectionPanel
        Inherits TableLayoutPanel

        Private ReadOnly _title As Label

        Public Sub New(title As String, content As Control)
            ColumnCount = 1
            AutoSize = True
            AutoSizeMode = AutoSizeMode.GrowAndShrink
            Margin = New Padding(0, 0, 0, 10)
            Padding = New Padding(0)
            _title = New Label With {.Text = title, .AutoSize = True, .Margin = New Padding(2, 4, 2, 4), .Tag = "section"}
            _title.Font = New Drawing.Font("Segoe UI Semibold", 10.0F)
            RowStyles.Add(New RowStyle(SizeType.AutoSize))
            RowStyles.Add(New RowStyle(SizeType.AutoSize))
            Controls.Add(_title, 0, 0)
            content.Margin = New Padding(0)
            content.Dock = DockStyle.Fill
            Controls.Add(content, 0, 1)
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            MyBase.OnPaint(e)
            Using p As New Pen(Theme.Border)
                Dim y = _title.Bottom + 1
                e.Graphics.DrawLine(p, 2, y, Width - 2, y)
            End Using
        End Sub
    End Class

End Namespace
