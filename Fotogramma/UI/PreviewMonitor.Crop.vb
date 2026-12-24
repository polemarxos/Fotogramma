Option Strict On
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Threading
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>
    ''' Περικοπή πάνω στην προεπισκόπηση: δείχνει ολόκληρο το καρέ του κλιπ (χωρίς την περικοπή), με πλαίσιο που
    ''' σέρνεις από τις γωνίες/πλευρές ή μετακινείς, ή σχεδιάζεις καινούργιο. Αναλογία (ελεύθερη, του έργου, 16:9…),
    ''' «Μαύρες μπάρες», «Ολόκληρο», «Εφαρμογή» (Enter) και «Άκυρο» (Esc).
    ''' </summary>
    Partial Public Class PreviewMonitor

        ''' <summary>Ζητά αυτόματη ανίχνευση μαύρων μπαρών (ο Editor τη βάζει στο κλιπ).</summary>
        Public Event AutoCropRequested As EventHandler(Of TimelineClip)

        Private _cropClip As TimelineClip
        Private _cropImg As Bitmap
        ''' <summary>Διαστάσεις της πηγής όπως φαίνεται (με την αυτόματη περιστροφή του κινητού).</summary>
        Private _srcW, _srcH As Integer
        ''' <summary>Το πλαίσιο σε pixel της πηγής.</summary>
        Private _crop As RectangleF
        Private _cropDrag As Integer = -1          ' -1 κανένα, 0..7 λαβές, 8 μετακίνηση, 9 νέο πλαίσιο
        Private _cropDown As PointF
        Private _cropOrig As RectangleF
        Private _cropBar As FlowLayoutPanel
        Private _cbAspect As ComboBox
        Private _lblCropSize As Label

        Public ReadOnly Property IsCropping As Boolean
            Get
                Return _cropClip IsNot Nothing
            End Get
        End Property

        ''' <summary>Μπαίνει σε λειτουργία περικοπής για ένα κλιπ βίντεο/εικόνας.</summary>
        Public Async Sub BeginCrop(c As TimelineClip)
            If c Is Nothing OrElse c.Info Is Nothing OrElse Not c.Info.HasVideo Then Return
            If _live Then StopLive()
            EnsureCropBar()
            _cropClip = c
            _srcW = Math.Max(16, c.Info.DisplayWidth)
            _srcH = Math.Max(16, c.Info.DisplayHeight)
            _crop = If(c.Crop.IsSet, New RectangleF(c.Crop.X, c.Crop.Y, c.Crop.Width, c.Crop.Height), New RectangleF(0, 0, _srcW, _srcH))
            _cbAspect.SelectedIndex = 0
            _cropBar.Visible = True
            ' Η μπάρα πάνω, ο καμβάς γεμίζει το υπόλοιπο (όχι από κάτω της).
            cover.Visible = False
            canvas.Visible = True
            canvas.BringToFront()
            PerformLayout()
            UpdateCropLabel()
            canvas.Invalidate()
            canvas.Focus()
            RaiseEvent StatusChanged(Me, Loc.L("crop.hint"))
            Await LoadCropFrameAsync(c)
        End Sub

        ''' <summary>Το καρέ της πηγής (χωρίς περικοπή/περιστροφή) στη θέση της κεφαλής.</summary>
        Private Async Function LoadCropFrameAsync(c As TimelineClip) As Threading.Tasks.Task
            Try
                Dim t = If(c.Contains(Playhead), c.SourceTimeAt(Playhead), c.SourceIn + Math.Min(1, c.Duration / 2))
                Dim w = Math.Min(1280, _srcW)
                Dim vf = If(c.Info.IsHdr, ConvertArgs.ToneMapFilter(c.Info) & ",", "") & "scale=" & w.ToString() & ":-2,format=bgr24"
                Dim args As New List(Of String) From {"-hide_banner", "-nostdin", "-loglevel", "error"}
                If Not OutputNaming.IsImageFile(c.SourcePath) Then args.AddRange({"-ss", Math.Max(0, t).ToString("0.###", Globalization.CultureInfo.InvariantCulture)})
                args.AddRange({"-i", c.SourcePath, "-map", "0:v:0", "-frames:v", "1", "-vf", vf, "-c:v", "bmp", "-f", "image2pipe", "-"})
                Dim bytes = Await FfmpegRunner.CaptureBytesAsync(AppState.Tools.FfmpegPath, args, CancellationToken.None, 30000)
                If bytes Is Nothing OrElse bytes.Length < 100 OrElse _cropClip IsNot c Then Return
                Dim old = _cropImg
                Using ms As New MemoryStream(bytes)
                    _cropImg = New Bitmap(ms)
                End Using
                old?.Dispose()
                canvas.Invalidate()
                AppLog.Write("crop frame " & _cropImg.Width & "x" & _cropImg.Height & " · monitor " & Size.ToString() & " canvas " & canvas.Bounds.ToString() &
                             " bar " & _cropBar.Bounds.ToString() & " image " & CropImageRect().ToString())
            Catch ex As Exception
                AppLog.Write(ex, "crop frame")
            End Try
        End Function

        Private Sub EnsureCropBar()
            If _cropBar IsNot Nothing Then Return
            _cropBar = New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .WrapContents = True, .Padding = New Padding(6, 4, 6, 4), .Visible = False}
            _cbAspect = Combo(150)
            _cbAspect.Items.AddRange({Loc.L("crop.free"), Loc.L("crop.project"), Loc.L("crop.original"), "16:9", "9:16", "1:1", "4:3", "21:9"})
            _cbAspect.SelectedIndex = 0
            AddHandler _cbAspect.SelectedIndexChanged, Sub() ApplyAspect()
            _lblCropSize = New Label With {.AutoSize = True, .Margin = New Padding(8, 8, 8, 3), .Tag = "muted"}
            Dim tip As New ToolTip()
            _cropBar.Controls.Add(New Label With {.Text = Loc.L("crop.aspect"), .AutoSize = True, .Margin = New Padding(3, 8, 3, 3)})
            _cropBar.Controls.Add(_cbAspect)
            _cropBar.Controls.Add(Btn(Loc.L("ed.crop.auto"), Sub() RaiseEvent AutoCropRequested(Me, _cropClip), False, tip, Loc.L("ed.tip.autocrop")))
            _cropBar.Controls.Add(Btn(Loc.L("crop.full"), Sub()
                                                              _crop = New RectangleF(0, 0, _srcW, _srcH)
                                                              ApplyAspect()
                                                          End Sub))
            _cropBar.Controls.Add(_lblCropSize)
            _cropBar.Controls.Add(Btn(Loc.L("crop.apply"), Sub() EndCrop(True), True, tip, Loc.L("crop.apply.tip")))
            _cropBar.Controls.Add(Btn(Loc.L("crop.cancel"), Sub() EndCrop(False), False, tip, Loc.L("crop.cancel.tip")))
            Controls.Add(_cropBar)
            _cropBar.BringToFront()
            Theme.Apply(_cropBar)
        End Sub

        ''' <summary>Ο Editor βρήκε μαύρες μπάρες: το πλαίσιο παίρνει την περικοπή του κλιπ.</summary>
        Public Sub RefreshCropFromClip()
            If _cropClip Is Nothing OrElse Not _cropClip.Crop.IsSet Then Return
            Dim cr = _cropClip.Crop
            _crop = New RectangleF(cr.X, cr.Y, cr.Width, cr.Height)
            UpdateCropLabel()
            canvas.Invalidate()
        End Sub

        Private Sub EndCrop(apply As Boolean)
            Dim c = _cropClip
            If c Is Nothing Then Return
            If apply Then
                Dim r = Normalized(_crop)
                Dim x = CInt(Math.Round(r.X)), y = CInt(Math.Round(r.Y))
                Dim w = CInt(Math.Round(r.Width)), h = CInt(Math.Round(r.Height))
                w -= w Mod 2 : h -= h Mod 2
                Dim full = x <= 1 AndAlso y <= 1 AndAlso w >= _srcW - 2 AndAlso h >= _srcH - 2
                RaiseEvent EditStarting(Me, EventArgs.Empty)
                c.Crop = If(full, New CropRect(), New CropRect With {.X = x, .Y = y, .Width = w, .Height = h})
                AppLog.Write("crop on preview: " & If(full, "none", w & "x" & h & "+" & x & "+" & y))
            End If
            _cropClip = Nothing
            _cropImg?.Dispose() : _cropImg = Nothing
            _cropBar.Visible = False
            editBox.BringToFront()
            _cropDrag = -1
            canvas.Invalidate()
            If apply Then RaiseEvent EditFinished(Me, EventArgs.Empty) Else RequestFrame()
            RaiseEvent StatusChanged(Me, "")
        End Sub

        Private Function Normalized(r As RectangleF) As RectangleF
            Dim x1 = Math.Max(0, Math.Min(r.Left, r.Right)), y1 = Math.Max(0, Math.Min(r.Top, r.Bottom))
            Dim x2 = Math.Min(_srcW, Math.Max(r.Left, r.Right)), y2 = Math.Min(_srcH, Math.Max(r.Top, r.Bottom))
            Return RectangleF.FromLTRB(x1, y1, Math.Max(x1 + 16, x2), Math.Max(y1 + 16, y2))
        End Function

        ''' <summary>Αναλογία πλάτος/ύψος της επιλογής, ή 0 για ελεύθερη.</summary>
        Private Function AspectRatio() As Double
            Select Case If(_cbAspect Is Nothing, 0, _cbAspect.SelectedIndex)
                Case 1 : Return If(Project Is Nothing OrElse Project.Height = 0, 0, Project.Width / CDbl(Project.Height))
                Case 2 : Return _srcW / CDbl(_srcH)
                Case 3 : Return 16 / 9.0
                Case 4 : Return 9 / 16.0
                Case 5 : Return 1
                Case 6 : Return 4 / 3.0
                Case 7 : Return 21 / 9.0
            End Select
            Return 0
        End Function

        ''' <summary>Προσαρμόζει το πλαίσιο στην αναλογία, γύρω από το κέντρο του, μέσα στην εικόνα.</summary>
        Private Sub ApplyAspect()
            Dim a = AspectRatio()
            If a > 0 Then
                Dim r = Normalized(_crop)
                Dim cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2
                Dim w = r.Width, h = CSng(w / a)
                If h > r.Height Then h = r.Height : w = CSng(h * a)
                ' Όσο πιο μεγάλο χωρά στην εικόνα, αν το τωρινό είναι ολόκληρο.
                If r.Width >= _srcW - 2 AndAlso r.Height >= _srcH - 2 Then
                    w = _srcW : h = CSng(w / a)
                    If h > _srcH Then h = _srcH : w = CSng(h * a)
                End If
                Dim x = Math.Max(0, Math.Min(_srcW - w, cx - w / 2)), y = Math.Max(0, Math.Min(_srcH - h, cy - h / 2))
                _crop = New RectangleF(x, y, w, h)
            End If
            UpdateCropLabel()
            canvas.Invalidate()
        End Sub

        Private Sub UpdateCropLabel()
            If _lblCropSize Is Nothing Then Return
            Dim r = Normalized(_crop)
            _lblCropSize.Text = String.Format("{0}×{1}", CInt(r.Width) - CInt(r.Width) Mod 2, CInt(r.Height) - CInt(r.Height) Mod 2)
        End Sub

        ' ---------- συντεταγμένες: οθόνη ↔ πηγή ----------

        Private Function CropImageRect() As RectangleF
            Dim top = 0
            If _cropBar IsNot Nothing AndAlso _cropBar.Visible AndAlso _cropBar.Bounds.IntersectsWith(canvas.Bounds) Then top = Math.Max(0, _cropBar.Bottom - canvas.Top)
            Dim cw = canvas.ClientSize.Width, ch = canvas.ClientSize.Height - top
            Dim k = Math.Min(cw / CDbl(_srcW), Math.Max(10, ch) / CDbl(_srcH)) * 0.96
            Dim w = CSng(_srcW * k), h = CSng(_srcH * k)
            Return New RectangleF((cw - w) / 2, top + (ch - h) / 2, w, h)
        End Function

        Private Function SrcToScreen(x As Single, y As Single) As PointF
            Dim r = CropImageRect()
            Return New PointF(r.X + x / _srcW * r.Width, r.Y + y / _srcH * r.Height)
        End Function

        Private Function ScreenToSrc(p As Point) As PointF
            Dim r = CropImageRect()
            Return New PointF(CSng((p.X - r.X) / r.Width * _srcW), CSng((p.Y - r.Y) / r.Height * _srcH))
        End Function

        ''' <summary>Οι 8 λαβές: γωνίες (0 πάνω-αριστερά, 1 πάνω-δεξιά, 2 κάτω-δεξιά, 3 κάτω-αριστερά) και πλευρές (4 πάνω, 5 δεξιά, 6 κάτω, 7 αριστερά).</summary>
        Private Function CropHandles() As PointF()
            Dim r = Normalized(_crop)
            Dim a = SrcToScreen(r.Left, r.Top), b = SrcToScreen(r.Right, r.Bottom)
            Dim mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2
            Return {a, New PointF(b.X, a.Y), b, New PointF(a.X, b.Y), New PointF(mx, a.Y), New PointF(b.X, my), New PointF(mx, b.Y), New PointF(a.X, my)}
        End Function

        ' ---------- ζωγραφική ----------

        Friend Sub PaintCrop(g As Graphics)
            g.Clear(Color.Black)
            Dim ir = CropImageRect()
            g.InterpolationMode = InterpolationMode.HighQualityBilinear
            If _cropImg IsNot Nothing Then
                g.DrawImage(_cropImg, ir)
            Else
                Using fillB As New SolidBrush(Color.FromArgb(40, 40, 44))
                    g.FillRectangle(fillB, ir)
                End Using
                TextRenderer.DrawText(g, Loc.L("subs.loading"), Font, Rectangle.Round(ir), Color.Gray, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            End If
            Dim r = Normalized(_crop)
            Dim a = SrcToScreen(r.Left, r.Top), b = SrcToScreen(r.Right, r.Bottom)
            Dim sel = RectangleF.FromLTRB(a.X, a.Y, b.X, b.Y)
            ' Σκούρο έξω από την περικοπή
            Using shade As New SolidBrush(Color.FromArgb(150, 0, 0, 0))
                Using reg As New Region(ir)
                    reg.Exclude(sel)
                    g.FillRegion(shade, reg)
                End Using
            End Using
            g.SmoothingMode = SmoothingMode.AntiAlias
            ' Γραμμές τρίτων
            Using thin As New Pen(Color.FromArgb(110, 255, 255, 255), 1)
                For i = 1 To 2
                    g.DrawLine(thin, sel.X + sel.Width * i / 3, sel.Y, sel.X + sel.Width * i / 3, sel.Bottom)
                    g.DrawLine(thin, sel.X, sel.Y + sel.Height * i / 3, sel.Right, sel.Y + sel.Height * i / 3)
                Next
            End Using
            Using pen As New Pen(Theme.Accent, 2)
                g.DrawRectangle(pen, sel.X, sel.Y, sel.Width, sel.Height)
                For Each p In CropHandles()
                    Dim hr As New RectangleF(p.X - 5, p.Y - 5, 10, 10)
                    g.FillRectangle(Brushes.White, hr)
                    g.DrawRectangle(pen, hr.X, hr.Y, hr.Width, hr.Height)
                Next
            End Using
            ' Μέγεθος μέσα στο πλαίσιο
            Dim txt = _lblCropSize?.Text
            If Not String.IsNullOrEmpty(txt) Then
                Dim sz = TextRenderer.MeasureText(txt, Font)
                Dim tr As New Rectangle(CInt(sel.X + 6), CInt(sel.Y + 6), sz.Width + 8, sz.Height + 4)
                Using bg As New SolidBrush(Color.FromArgb(170, 0, 0, 0))
                    g.FillRectangle(bg, tr)
                End Using
                TextRenderer.DrawText(g, txt, Font, tr, Color.White, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            End If
        End Sub

        ' ---------- ποντίκι ----------

        Friend Sub CropMouseDown(e As MouseEventArgs)
            If e.Button <> MouseButtons.Left Then Return
            canvas.Focus()
            Dim hs = CropHandles()
            _cropDrag = -1
            For i = 0 To 7
                If Math.Abs(hs(i).X - e.X) <= 9 AndAlso Math.Abs(hs(i).Y - e.Y) <= 9 Then _cropDrag = i : Exit For
            Next
            Dim p = ScreenToSrc(e.Location)
            Dim r = Normalized(_crop)
            If _cropDrag < 0 Then _cropDrag = If(r.Contains(p), 8, 9)
            _cropDown = p
            _cropOrig = r
            If _cropDrag = 9 Then _crop = New RectangleF(Clamp(p.X, _srcW), Clamp(p.Y, _srcH), 0, 0)
            AppLog.Write("crop down at " & e.Location.ToString() & " handle " & _cropDrag & " canvas " & canvas.ClientSize.ToString() & " image " & CropImageRect().ToString())
        End Sub

        Private Shared Function Clamp(v As Single, max As Integer) As Single
            Return Math.Max(0, Math.Min(max, v))
        End Function

        Friend Sub CropMouseMove(e As MouseEventArgs)
            If _cropDrag < 0 Then
                ' Δείκτης ανάλογα με το τι είναι κάτω από το ποντίκι
                Dim hs = CropHandles()
                Dim cur = Cursors.Cross
                For i = 0 To 7
                    If Math.Abs(hs(i).X - e.X) <= 9 AndAlso Math.Abs(hs(i).Y - e.Y) <= 9 Then
                        cur = If(i = 0 OrElse i = 2, Cursors.SizeNWSE, If(i = 1 OrElse i = 3, Cursors.SizeNESW, If(i = 4 OrElse i = 6, Cursors.SizeNS, Cursors.SizeWE)))
                        Exit For
                    End If
                Next
                If cur Is Cursors.Cross AndAlso Normalized(_crop).Contains(ScreenToSrc(e.Location)) Then cur = Cursors.SizeAll
                canvas.Cursor = cur
                Return
            End If
            Dim p = ScreenToSrc(e.Location)
            Dim o = _cropOrig
            Dim l = o.Left, t = o.Top, rr = o.Right, b = o.Bottom
            Select Case _cropDrag
                Case 8
                    Dim dx = Math.Max(-o.Left, Math.Min(_srcW - o.Right, p.X - _cropDown.X))
                    Dim dy = Math.Max(-o.Top, Math.Min(_srcH - o.Bottom, p.Y - _cropDown.Y))
                    _crop = New RectangleF(o.X + dx, o.Y + dy, o.Width, o.Height)
                    UpdateCropLabel() : canvas.Invalidate() : Return
                Case 9
                    l = _cropDown.X : t = _cropDown.Y : rr = Clamp(p.X, _srcW) : b = Clamp(p.Y, _srcH)
                Case 0 : l = p.X : t = p.Y
                Case 1 : rr = p.X : t = p.Y
                Case 2 : rr = p.X : b = p.Y
                Case 3 : l = p.X : b = p.Y
                Case 4 : t = p.Y
                Case 5 : rr = p.X
                Case 6 : b = p.Y
                Case 7 : l = p.X
            End Select
            l = Clamp(l, _srcW) : rr = Clamp(rr, _srcW) : t = Clamp(t, _srcH) : b = Clamp(b, _srcH)
            Dim a = AspectRatio()
            If a > 0 Then
                ' Σταθερή αναλογία: το ύψος ακολουθεί το πλάτος (ή το πλάτος το ύψος στις πάνω/κάτω πλευρές).
                Dim w = Math.Abs(rr - l), h = Math.Abs(b - t)
                If _cropDrag = 4 OrElse _cropDrag = 6 Then
                    w = CSng(h * a)
                    Dim cx = (o.Left + o.Right) / 2
                    l = cx - w / 2 : rr = cx + w / 2
                Else
                    h = CSng(w / a)
                    If _cropDrag = 5 OrElse _cropDrag = 7 Then
                        Dim cy = (o.Top + o.Bottom) / 2
                        t = cy - h / 2 : b = cy + h / 2
                    ElseIf _cropDrag = 0 OrElse _cropDrag = 1 Then
                        t = b - h
                    ElseIf _cropDrag = 9 Then
                        b = If(p.Y >= _cropDown.Y, t + h, t - h)
                    Else
                        b = t + h
                    End If
                End If
                ' Αν βγήκε έξω από την εικόνα, δεν αλλάζει.
                If Math.Min(l, rr) < -0.5 OrElse Math.Max(l, rr) > _srcW + 0.5 OrElse Math.Min(t, b) < -0.5 OrElse Math.Max(t, b) > _srcH + 0.5 Then Return
            End If
            _crop = RectangleF.FromLTRB(Math.Min(l, rr), Math.Min(t, b), Math.Max(l, rr), Math.Max(t, b))
            UpdateCropLabel()
            canvas.Invalidate()
        End Sub

        Friend Sub CropMouseUp(e As MouseEventArgs)
            AppLog.Write("crop up at " & e.Location.ToString() & " handle " & _cropDrag & " rect " & _crop.ToString())
            If _cropDrag = 9 AndAlso (_crop.Width < 16 OrElse _crop.Height < 16) Then _crop = _cropOrig
            _cropDrag = -1
            _crop = Normalized(_crop)
            UpdateCropLabel()
            canvas.Invalidate()
        End Sub

        Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
            If _cropClip IsNot Nothing Then
                If keyData = Keys.Enter Then EndCrop(True) : Return True
                If keyData = Keys.Escape Then EndCrop(False) : Return True
            End If
            Return MyBase.ProcessCmdKey(msg, keyData)
        End Function

        ' ---------- αυτόματος έλεγχος GUI ----------
        Friend Function CropStateForTest() As String
            Dim r = Normalized(_crop)
            Return String.Format(Globalization.CultureInfo.InvariantCulture, "{0},{1},{2},{3} img={4}", CInt(r.X), CInt(r.Y), CInt(r.Width), CInt(r.Height), _cropImg IsNot Nothing)
        End Function
        Friend Function CropScreenPoint(x As Single, y As Single) As Point
            Return canvas.PointToScreen(Point.Round(SrcToScreen(x, y)))
        End Function
        Friend Sub EndCropForTest(apply As Boolean)
            EndCrop(apply)
        End Sub
    End Class

End Namespace
