Option Strict On
Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>Ρυθμίσεις του επιλεγμένου κλιπ ή, χωρίς επιλογή, του έργου.</summary>
    Public Class Inspector
        Inherits Panel

        Private _project As Project
        Private _clips As New List(Of TimelineClip)
        Private _loading As Boolean
        Private ReadOnly stack As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoSize = True,
                                                            .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Dock = DockStyle.Top, .Padding = New Padding(10, 6, 10, 10)}
        Private ReadOnly tip As New ToolTip

        ''' <summary>Πριν από κάθε αλλαγή (για αναίρεση). Το κλειδί ενώνει συνεχόμενες αλλαγές στο ίδιο πεδίο.</summary>
        Public Event Changing As EventHandler(Of String)
        Public Event Changed As EventHandler
        Public Event AutoCropRequested As EventHandler(Of TimelineClip)
        ''' <summary>Διαλέχτηκε υπότιτλος μέσα σε βίντεο του έργου (ο Editor τον διαβάζει και τον «δένει» στα κλιπ).</summary>
        Public Event InternalSubtitleRequested As EventHandler(Of SubtitleSourceArgs)

        Public Class SubtitleSourceArgs
            Inherits EventArgs
            Public Property Path As String = ""
            Public Property Stream As Integer
        End Class

        Public Sub New()
            AutoScroll = True
            Controls.Add(stack)
            AddHandler resizeTimer.Tick, AddressOf ResizeTick
        End Sub

        Public Sub ShowFor(p As Project, clips As IEnumerable(Of TimelineClip))
            _project = p
            _clips = If(clips, Enumerable.Empty(Of TimelineClip)()).ToList()
            Rebuild()
        End Sub

        Public Sub Rebuild()
            _loading = True
            _builtWidth = ContentWidth
            SuspendLayout()
            stack.SuspendLayout()
            For Each c As Control In stack.Controls.Cast(Of Control).ToList()
                c.Dispose()
            Next
            stack.Controls.Clear()
            If _project IsNot Nothing Then
                If _clips.Count = 0 Then
                    BuildProject()
                ElseIf _clips.Count > 1 Then
                    BuildMulti()
                Else
                    Dim c = _clips(0)
                    Select Case c.Kind
                        Case TrackKind.Video : BuildVideo(c)
                        Case TrackKind.Audio : BuildAudio(c)
                        Case TrackKind.Text : BuildText(c)
                        Case TrackKind.Effect : BuildEffect(c)
                    End Select
                End If
            End If
            stack.ResumeLayout()
            ResumeLayout()
            Theme.Apply(Me)
            _loading = False
        End Sub

        ' ---------------- Βοηθητικά ----------------

        Private ReadOnly Property ContentWidth As Integer
            Get
                Return Math.Max(240, ClientSize.Width - 34)
            End Get
        End Property

        Private Function Section(title As String, ParamArray rows As (Label As String, Ctl As Control)()) As InspectorCard
            Dim card As New InspectorCard(title, ContentWidth)
            For Each r In rows
                ' "" = χωρίς ετικέτα αλλά στη στήλη των ρυθμίσεων, Nothing = όλο το πλάτος
                card.AddRow(r.Label, r.Ctl)
            Next
            stack.Controls.Add(card)
            Return card
        End Function

        ''' <summary>Πλάτος για ένα πεδίο στη στήλη ρυθμίσεων, αφήνοντας χώρο για «extra» pixels (κουμπιά δίπλα).</summary>
        Private Function FieldWidth(extra As Integer) As Integer
            Return Math.Max(80, ContentWidth - 20 - InspectorCard.LabelWidth - extra)
        End Function

        Private Function Info(text As String) As Label
            Dim l = Lbl(text, True)
            l.MaximumSize = New Size(ContentWidth - 24, 0)
            Return l
        End Function

        Private Sub Change(key As String, apply As Action)
            If _loading Then Return
            RaiseEvent Changing(Me, key)
            apply()
            RaiseEvent Changed(Me, EventArgs.Empty)
        End Sub

        Private Function Seconds(value As Double, max As Double, key As String, setter As Action(Of Double)) As NumericUpDown
            Dim n = Num(0, CDec(Math.Max(0.1, max)), CDec(Math.Min(max, Math.Max(0, value))), 2, 76)
            n.Increment = 0.1D
            AddHandler n.ValueChanged, Sub() Change(key, Sub() setter(CDbl(n.Value)))
            Return n
        End Function

        Private Function Percent(value As Double, key As String, setter As Action(Of Double)) As NumericUpDown
            Dim n = Num(0, 400, CDec(Math.Round(value * 100)), 0, 70)
            n.Increment = 5
            AddHandler n.ValueChanged, Sub() Change(key, Sub() setter(CDbl(n.Value) / 100.0))
            Return n
        End Function

        Private Function SpeedCombo(c As TimelineClip, enabled As Boolean) As ComboBox
            Dim cb = Combo(110)
            For Each s In {0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0, 4.0}
                cb.Items.Add(New Item(Of Double)(s.ToString("0.##", Globalization.CultureInfo.InvariantCulture) & "×", s))
            Next
            SelectValue(cb, c.Speed)
            cb.Enabled = enabled
            AddHandler cb.SelectedIndexChanged, Sub() Change("speed" & c.Id, Sub()
                                                                                  Dim v = SelectedValue(cb, 1.0)
                                                                                  For Each x In _project.Linked(c)
                                                                                      ' Ίδια διάρκεια πηγής, νέα ταχύτητα
                                                                                      x.Speed = v
                                                                                  Next
                                                                              End Sub)
            Return cb
        End Function

        Private Function FadeRows(c As TimelineClip) As (String, Control)()
            Return {(Loc.L("ins.fadein"), Flow(Seconds(c.FadeIn, c.Duration / 2, "fadein" & c.Id, Sub(v) c.FadeIn = v), Lbl("s", True))),
                    (Loc.L("ins.fadeout"), Flow(Seconds(c.FadeOut, c.Duration / 2, "fadeout" & c.Id, Sub(v) c.FadeOut = v), Lbl("s", True)))}
        End Function

        Private Sub Header(title As String, subtitle As String, glyph As String)
            Dim t As New Label With {.Text = title, .AutoSize = True, .Font = New Font("Segoe UI Semibold", 13.0F), .MaximumSize = New Size(ContentWidth, 0), .Margin = New Padding(0, 4, 0, 0)}
            stack.Controls.Add(t)
            If subtitle <> "" Then
                Dim s = Info(subtitle)
                s.Margin = New Padding(0, 0, 0, 10)
                stack.Controls.Add(s)
            End If
        End Sub

        Private Function TimingText(c As TimelineClip) As String
            Return Loc.L("ins.timing", TimeUtil.ToDisplay(c.Start), TimeUtil.ToDisplay(c.End), TimeUtil.ToDisplay(c.Duration))
        End Function

        ' ---------------- Έργο ----------------

        Private Sub BuildProject()
            Header(Loc.L("ins.project"), Loc.L("ins.project.sub", TimeUtil.ToDisplay(_project.Duration), _project.AllClips.Count()), "")
            Dim size = Combo(200)
            Dim cur = _project.Width.ToString() & "×" & _project.Height.ToString()
            Dim sizes = {"3840×2160", "2560×1440", "1920×1080", "1280×720", "1080×1920", "720×1280", "1080×1080"}
            If Not sizes.Contains(cur) Then size.Items.Add(New Item(Of String)(cur, cur))
            For Each s In sizes
                Dim label = s
                If s = "1080×1920" OrElse s = "720×1280" Then label &= "  " & Loc.L("ins.vertical")
                If s = "1080×1080" Then label &= "  " & Loc.L("ins.square")
                size.Items.Add(New Item(Of String)(label, s))
            Next
            SelectValue(size, cur)
            AddHandler size.SelectedIndexChanged, Sub() Change("size", Sub()
                                                                         Dim v = SelectedValue(size, cur).Split("×"c)
                                                                         _project.Width = CInt(v(0)) : _project.Height = CInt(v(1))
                                                                         _project.AutoFormat = False
                                                                     End Sub)
            Dim fps = Combo(110)
            For Each f In {23.976, 24.0, 25.0, 29.97, 30.0, 50.0, 59.94, 60.0}
                fps.Items.Add(New Item(Of Double)(f.ToString("0.###", Globalization.CultureInfo.InvariantCulture), f))
            Next
            If Not fps.Items.Cast(Of Item(Of Double)).Any(Function(i) Math.Abs(i.Value - _project.Fps) < 0.001) Then
                fps.Items.Add(New Item(Of Double)(_project.Fps.ToString("0.###", Globalization.CultureInfo.InvariantCulture), _project.Fps))
            End If
            SelectValue(fps, fps.Items.Cast(Of Item(Of Double)).First(Function(i) Math.Abs(i.Value - _project.Fps) < 0.001).Value)
            AddHandler fps.SelectedIndexChanged, Sub() Change("fps", Sub()
                                                                       _project.Fps = SelectedValue(fps, 30.0)
                                                                       _project.AutoFormat = False
                                                                   End Sub)
            Section(Loc.L("ins.format"), (Loc.L("ins.size"), size), (Loc.L("ins.fps"), fps))

            ' Υπότιτλοι: εξωτερικό αρχείο ή υπότιτλος μέσα σε βίντεο του έργου (ακολουθεί κοψίματα/μετακινήσεις).
            Dim src = Combo(FieldWidth(40))
            src.Items.Add(New Item(Of String)(Loc.L("ins.subs.none"), ""))
            If _project.SubtitlePath <> "" AndAlso _project.SubtitleFromPath = "" Then
                src.Items.Add(New Item(Of String)(Loc.L("ins.subs.filesel", Path.GetFileName(_project.SubtitlePath)), "file"))
            End If
            Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim withSubs = _project.TracksOf(TrackKind.Video).SelectMany(Function(t) t.Clips).
                           Where(Function(c) c.Info IsNot Nothing AndAlso c.Info.Subtitles.Any(Function(x) Not x.IsImageSubtitle) AndAlso seen.Add(c.SourcePath)).ToList()
            For Each c In withSubs
                For Each st In c.Info.Subtitles.Where(Function(x) Not x.IsImageSubtitle)
                    ' Πρώτα η γλώσσα (αυτό που ψάχνει ο χρήστης)· το όνομα του βίντεο μόνο αν υπάρχουν πολλά βίντεο με υπότιτλους.
                    Dim label = st.Describe() & If(withSubs.Count > 1, " — " & Path.GetFileName(c.SourcePath), "")
                    src.Items.Add(New Item(Of String)(label, "int|" & st.Index.ToString() & "|" & c.SourcePath))
                Next
            Next
            Dim curKey = If(_project.SubtitleFromPath <> "", "int|" & _project.SubtitleFromStream.ToString() & "|" & _project.SubtitleFromPath, If(_project.SubtitlePath <> "", "file", ""))
            SelectValue(src, curKey)
            If src.SelectedIndex < 0 Then src.SelectedIndex = 0
            tip.SetToolTip(src, Loc.L("ins.subs.src.tip"))
            AddHandler src.SelectedIndexChanged, Sub()
                                                     Dim v = SelectedValue(src, "")
                                                     If v = "" Then
                                                         Change("subs", Sub()
                                                                            _project.SubtitlePath = ""
                                                                            _project.SubtitleFromPath = ""
                                                                            _project.SubtitleFromStream = -1
                                                                        End Sub)
                                                         Rebuild()
                                                     ElseIf v.StartsWith("int|", StringComparison.Ordinal) Then
                                                         Dim parts = v.Split("|"c, 3)
                                                         RaiseEvent InternalSubtitleRequested(Me, New SubtitleSourceArgs With {.Path = parts(2), .Stream = Integer.Parse(parts(1))})
                                                     End If
                                                 End Sub
            Dim browse = IconBtn(Icons.OpenFile, Loc.L("ins.subs.browse"), Sub()
                                                                               Using dlg As New OpenFileDialog With {.Filter = Loc.L("filter.subs")}
                                                                                   If dlg.ShowDialog(FindForm()) = DialogResult.OK Then
                                                                                       Change("subs", Sub()
                                                                                                          _project.SubtitlePath = dlg.FileName
                                                                                                          _project.SubtitleFromPath = ""
                                                                                                          _project.SubtitleFromStream = -1
                                                                                                      End Sub)
                                                                                       Rebuild()
                                                                                   End If
                                                                               End Using
                                                                           End Sub, tip, 14)
            Dim burn As New RadioButton With {.Text = Loc.L("ed.subs.burn"), .AutoSize = True, .Checked = _project.BurnSubtitles}
            Dim soft As New RadioButton With {.Text = Loc.L("ed.subs.soft"), .AutoSize = True, .Checked = Not _project.BurnSubtitles}
            AddHandler burn.CheckedChanged, Sub() Change("burn", Sub() _project.BurnSubtitles = burn.Checked)
            Dim radios As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .AutoSize = True, .WrapContents = False}
            radios.Controls.AddRange({burn, soft})
            Dim fileRow = Flow(src, browse)
            fileRow.WrapContents = False
            Dim hint = Info(Loc.L(If(_project.SubtitleFromPath <> "", "ins.subs.linked", "ins.subs.hint")))
            Section(Loc.L("ed.g.subs"), (Loc.L("ins.subs.file"), fileRow), (Nothing, radios), (Nothing, hint))

            ' Εύρος εξαγωγής
            Dim rangeText = If(_project.HasRange, TimeUtil.ToDisplay(_project.RangeIn) & "  –  " & TimeUtil.ToDisplay(_project.RangeOut), Loc.L("ins.range.none"))
            Dim clr = Btn(Loc.L("ins.range.clear"), Sub()
                                                         Change("range", Sub()
                                                                             _project.RangeIn = 0 : _project.RangeOut = 0
                                                                         End Sub)
                                                         Rebuild()
                                                     End Sub, False, Nothing, "", Icons.Cancel)
            clr.Enabled = _project.HasRange
            Section(Loc.L("ins.range"), (Loc.L("ins.range.value"), Lbl(rangeText)), ("", clr), (Nothing, Info(Loc.L("ins.range.hint"))))

            Section(Loc.L("ins.tips"), (Nothing, Info(Loc.L("ins.tips.text"))))
        End Sub

        Private Sub BuildMulti()
            Header(Loc.L("ins.multi", _clips.Count), Loc.L("ins.multi.sub"), "")
            Dim vol = Percent(1, "multivol", Sub(v)
                                                 For Each c In _clips.Where(Function(x) x.Kind = TrackKind.Audio)
                                                     c.Volume = v
                                                 Next
                                             End Sub)
            vol.Enabled = _clips.Any(Function(x) x.Kind = TrackKind.Audio)
            Section(Loc.L("ed.g.audio"), (Loc.L("ed.volume"), Flow(vol, Lbl("%", True))))
        End Sub

        ' ---------------- Βίντεο ----------------

        Private Sub BuildVideo(c As TimelineClip)
            Dim inf = c.Info
            Dim sub_ = If(inf Is Nothing, Loc.L("ins.missing"),
                          If(inf.IsImage, Loc.L("ins.image") & " · " & inf.Width.ToString() & "×" & inf.Height.ToString(),
                          inf.DisplayWidth.ToString() & "×" & inf.DisplayHeight.ToString() & " · " & inf.VideoCodec & " · " & inf.Fps.ToString("0.##") & " fps" & If(inf.IsHdr, " · " & inf.HdrLabel, "")))
            Header(c.Name, sub_, Icons.Video)
            Dim linkedAudio = _project.Linked(c).FirstOrDefault(Function(x) x.Kind = TrackKind.Audio)
            If inf IsNot Nothing AndAlso inf.IsImage Then
                Dim dur = Seconds(c.Duration, 3600, "dur" & c.Id, Sub(v)
                                                                      c.SourceIn = 0
                                                                      c.SourceOut = Math.Max(TimelineOps.MinClipLength, v)
                                                                  End Sub)
                dur.Minimum = 0.1D
                Section(Loc.L("ins.timing.title"), (Nothing, Lbl(TimingText(c))), (Loc.L("ins.duration"), Flow(dur, Lbl("s", True))))
            Else
                Section(Loc.L("ins.timing.title"), (Nothing, Lbl(TimingText(c))), (Loc.L("ed.speed"), SpeedCombo(c, True)))
            End If
            Section(Loc.L("ins.transform"), TransformRows(c, False).ToArray())

            Dim rot = Combo(150)
            rot.Items.AddRange({New Item(Of Integer)(Loc.L("ed.rot.0"), 0), New Item(Of Integer)(Loc.L("ed.rot.90"), 90),
                                New Item(Of Integer)(Loc.L("ed.rot.180"), 180), New Item(Of Integer)(Loc.L("ed.rot.270"), 270)})
            SelectValue(rot, c.Rotate)
            AddHandler rot.SelectedIndexChanged, Sub() Change("rot" & c.Id, Sub() c.Rotate = SelectedValue(rot, 0))
            Dim fh As New CheckBox With {.Text = Loc.L("ed.fliph"), .AutoSize = True, .Checked = c.FlipH}
            Dim fv As New CheckBox With {.Text = Loc.L("ed.flipv"), .AutoSize = True, .Checked = c.FlipV}
            AddHandler fh.CheckedChanged, Sub() Change("fh" & c.Id, Sub() c.FlipH = fh.Checked)
            AddHandler fv.CheckedChanged, Sub() Change("fv" & c.Id, Sub() c.FlipV = fv.Checked)
            Dim maxW = If(inf?.DisplayWidth, 16384), maxH = If(inf?.DisplayHeight, 16384)
            Dim nx = Num(0, maxW, c.Crop.X, 0, 58), ny = Num(0, maxH, c.Crop.Y, 0, 58)
            Dim nw = Num(0, maxW, c.Crop.Width, 0, 58), nh = Num(0, maxH, c.Crop.Height, 0, 58)
            Dim applyCrop = Sub()
                                Change("crop" & c.Id, Sub()
                                                          Dim w = CInt(nw.Value), h = CInt(nh.Value), x = CInt(nx.Value), y = CInt(ny.Value)
                                                          If w >= 16 AndAlso h >= 16 AndAlso x + w <= maxW AndAlso y + h <= maxH Then
                                                              c.Crop = New CropRect With {.X = x, .Y = y, .Width = w, .Height = h}
                                                          Else
                                                              c.Crop = New CropRect
                                                          End If
                                                      End Sub)
                            End Sub
            For Each n In {nx, ny, nw, nh}
                AddHandler n.ValueChanged, Sub() applyCrop()
            Next
            Dim autoCrop = Btn(Loc.L("ed.crop.auto"), Sub() RaiseEvent AutoCropRequested(Me, c), False, tip, Loc.L("ed.tip.autocrop"))
            Dim resetCrop = Btn(Loc.L("ed.crop.clear"), Sub()
                                                            Change("crop" & c.Id, Sub() c.Crop = New CropRect)
                                                            Rebuild()
                                                        End Sub)
            Section(Loc.L("ed.g.image"),
                    (Loc.L("ed.rotate"), rot),
                    (Loc.L("ed.mirror"), Flow(fh, fv)),
                    (Loc.L("ins.crop.pos"), NoWrap(Flow(nx, ny))),
                    (Loc.L("ins.crop.size"), NoWrap(Flow(nw, nh))),
                    ("", Flow(autoCrop, resetCrop)))
            Section(Loc.L("ins.fades"), FadeRows(c))
            If linkedAudio IsNot Nothing Then
                Section(Loc.L("ed.g.audio"),
                        (Loc.L("ed.volume"), Flow(Percent(linkedAudio.Volume, "vol" & linkedAudio.Id, Sub(v) linkedAudio.Volume = v), Lbl("%", True))),
                        (Nothing, Info(Loc.L("ins.linked.hint"))))
            End If
        End Sub

        ' ---------------- Εφέ (FX) ----------------

        ''' <summary>Για τον αυτόματο έλεγχο: τιμές όλων των λιστών (ComboBox) του inspector.</summary>
        ''' <summary>Για τον έλεγχο GUI: πόσες λίστες κόβουν ονόματα όταν ανοίξουν (πρέπει 0).</summary>
        Friend Function CutComboItems() As Integer
            Dim n = 0
            Dim walk As Action(Of Control) = Nothing
            walk = Sub(ctl As Control)
                       For Each ch As Control In ctl.Controls
                           Dim cb = TryCast(ch, ComboBox)
                           If cb IsNot Nothing Then
                               FitDropDown(cb)
                               Dim room = Screen.FromControl(cb).WorkingArea.Right - cb.PointToScreen(Point.Empty).X - 8
                               For Each it In cb.Items
                                   Dim w = TextRenderer.MeasureText(cb.GetItemText(it), cb.Font).Width + 8
                                   If w > cb.DropDownWidth AndAlso w <= room Then n += 1
                               Next
                           End If
                           walk(ch)
                       Next
                   End Sub
            walk(Me)
            Return n
        End Function

        Friend Function FirstCombo() As ComboBox
            Dim found As ComboBox = Nothing
            Dim walk As Action(Of Control) = Nothing
            walk = Sub(ctl As Control)
                       For Each ch As Control In ctl.Controls
                           If found Is Nothing AndAlso TypeOf ch Is ComboBox AndAlso ch.Visible Then found = DirectCast(ch, ComboBox)
                           walk(ch)
                       Next
                   End Sub
            walk(Me)
            Return found
        End Function

        Friend Function DumpCombos() As String
            Dim list As New List(Of String)
            Dim walk As Action(Of Control) = Nothing
            walk = Sub(ctl As Control)
                       For Each ch As Control In ctl.Controls
                           Dim cb = TryCast(ch, ComboBox)
                           If cb IsNot Nothing Then list.Add("[" & cb.SelectedIndex & "/" & cb.Items.Count & " '" & cb.Text & "' " & cb.DrawMode.ToString() & " h=" & cb.IsHandleCreated & " vis=" & cb.Visible & " size=" & cb.Size.ToString() & "]")
                           walk(ch)
                       Next
                   End Sub
            walk(Me)
            Return String.Join(" ", list)
        End Function

        Private Sub BuildEffect(c As TimelineClip)
            Dim def = Effects.Find(c.Effect)
            Header(Effects.DisplayName(c.Effect), Effects.CategoryName(If(def?.Category, EffectCategory.Look)) & " · " & TimingText(c), Icons.Filter)
            If def Is Nothing Then Return
            ' Αλλαγή εφέ (ίδιου είδους: μετάβαση ή φίλτρο)
            Dim kind = Combo(FieldWidth(0))
            For Each d In Effects.All.Where(Function(x) x.IsTransition = def.IsTransition)
                kind.Items.Add(New Item(Of String)(Effects.DisplayName(d.Id), d.Id))
            Next
            SelectValue(kind, c.Effect)
            AddHandler kind.SelectedIndexChanged, Sub()
                                                      Dim id = SelectedValue(kind, c.Effect)
                                                      If id = c.Effect Then Return
                                                      Change("fxkind" & c.Id, Sub()
                                                                                   c.Effect = id
                                                                                   c.Amount = Effects.Find(id).DefaultAmount
                                                                               End Sub)
                                                      Rebuild()
                                                  End Sub
            Dim rows As New List(Of (String, Control)) From {(Loc.L("ins.fx.kind"), kind)}
            If def.UsesAmount Then
                Dim tb As New TrackBar With {.Minimum = 0, .Maximum = 100, .TickFrequency = 10, .Value = CInt(Math.Round(c.Amount * 100)), .Width = FieldWidth(50), .AutoSize = False, .Height = 30}
                Dim val = Lbl(CInt(Math.Round(c.Amount * 100)).ToString() & "%", True)
                val.AutoSize = False : val.Width = 40 : val.TextAlign = ContentAlignment.MiddleLeft : val.Height = 28
                AddHandler tb.ValueChanged, Sub()
                                                val.Text = tb.Value.ToString() & "%"
                                                Change("amount" & c.Id, Sub() c.Amount = tb.Value / 100.0)
                                            End Sub
                Dim amountRow = Flow(tb, val)
                amountRow.WrapContents = False
                rows.Add((Loc.L(If(def.AmountIsOpacity, "ins.fx.opacity", "ins.fx.amount")), amountRow))
            End If
            If def.HasDirection Then
                Dim dir = Combo(140)
                For Each d In {"left", "right", "up", "down"}
                    dir.Items.Add(New Item(Of String)(Loc.L(String.Concat("ins.dir.", d)), d))
                Next
                SelectValue(dir, If(c.Direction, "left"))
                AddHandler dir.SelectedIndexChanged, Sub() Change("dir" & c.Id, Sub() c.Direction = SelectedValue(dir, "left"))
                rows.Add((Loc.L("ins.fx.direction"), dir))
            End If
            If def.HasLut Then
                Dim txt As New TextBox With {.Width = FieldWidth(40), .ReadOnly = True, .Text = Path.GetFileName(c.LutPath), .Margin = New Padding(3, 5, 3, 3)}
                tip.SetToolTip(txt, c.LutPath)
                Dim browse = IconBtn(Icons.OpenFile, Loc.L("ins.fx.lut"), Sub()
                                                                              Using dlg As New OpenFileDialog With {.Filter = "LUT (*.cube)|*.cube|*.*|*.*"}
                                                                                  If dlg.ShowDialog(FindForm()) = DialogResult.OK Then
                                                                                      Change("lut" & c.Id, Sub() c.LutPath = dlg.FileName)
                                                                                      Rebuild()
                                                                                  End If
                                                                              End Using
                                                                          End Sub, tip, 14)
                rows.Add(("LUT", Flow(txt, browse)))
            End If
            Section(Loc.L("ins.fx"), rows.ToArray())
            If def.HasRegion Then
                Dim mk = Function(v As Double, key As String, setter As Action(Of Double)) As NumericUpDown
                             Dim n = Num(0, 100, CDec(Math.Round(v * 100)), 0, 52)
                             AddHandler n.ValueChanged, Sub() Change(key & c.Id, Sub() setter(CDbl(n.Value) / 100.0))
                             Return n
                         End Function
                Section(Loc.L("ins.fx.region"),
                        (Loc.L("ins.region.pos"), NoWrap(Flow(mk(c.Region.X, "rx", Sub(v) c.Region.X = v), mk(c.Region.Y, "ry", Sub(v) c.Region.Y = v), Lbl("%", True)))),
                        (Loc.L("ins.region.size"), NoWrap(Flow(mk(c.Region.Width, "rw", Sub(v) c.Region.Width = Math.Max(0.02, v)),
                                         mk(c.Region.Height, "rh", Sub(v) c.Region.Height = Math.Max(0.02, v)), Lbl("%", True)))),
                        (Nothing, Info(Loc.L("ins.fx.region.hint"))))
            End If
            Dim dur = Seconds(c.Duration, If(c.Effect = "reverse", Effects.MaxReverseSeconds, 3600), "dur" & c.Id, Sub(v)
                                                                                                                      c.SourceIn = 0
                                                                                                                      c.SourceOut = Math.Max(TimelineOps.MinClipLength, v)
                                                                                                                  End Sub)
            dur.Minimum = 0.1D
            Dim trows As New List(Of (String, Control)) From {(Loc.L("ins.duration"), Flow(dur, Lbl("s", True)))}
            If Not def.IsTransition Then trows.AddRange(FadeRows(c))
            Section(Loc.L("ins.timing.title"), trows.ToArray())
            If def.IsTransition Then
                Dim ok = TimelineOps.Transitions(_project).Values.Any(Function(x) x.Fx Is c)
                Section(Loc.L("ins.fx.transition"), (Nothing, Info(If(ok, Loc.L("ins.fx.trans.ok"), Loc.L("ins.fx.trans.none")))))
            Else
                Section(Loc.L("ins.fx.howto"), (Nothing, Info(Loc.L("ins.fx.stack"))))
            End If
        End Sub

        ''' <summary>Θέση, μέγεθος και περιστροφή στην εικόνα (βίντεο, εικόνα, κείμενο).</summary>
        Private Function TransformRows(c As TimelineClip, isText As Boolean) As List(Of (String, Control))
            Dim rows As New List(Of (String, Control))
            Dim mkPct = Function(v As Double, key As String, max As Integer, setter As Action(Of Double)) As NumericUpDown
                            Dim n = Num(-100, max, CDec(Math.Round(v * 100)), 0, 64)
                            AddHandler n.ValueChanged, Sub() Change(key & c.Id, Sub() setter(CDbl(n.Value) / 100.0))
                            Return n
                        End Function
            If Not isText Then
                Dim sc = Num(5, 500, CDec(Math.Round(c.Scale * 100)), 0, 64)
                AddHandler sc.ValueChanged, Sub() Change("scale" & c.Id, Sub() c.Scale = CDbl(sc.Value) / 100.0)
                rows.Add((Loc.L("ins.scale"), Flow(sc, Lbl("%", True))))
            End If
            Dim setCustom = Sub()
                                If isText AndAlso c.Position <> TextPosition.Custom Then c.Position = TextPosition.Custom
                            End Sub
            rows.Add((Loc.L("ins.pos.x"), Flow(mkPct(c.PosX, "px", 200, Sub(v)
                                                                          c.PosX = v
                                                                          setCustom()
                                                                      End Sub), Lbl("%", True))))
            rows.Add((Loc.L("ins.pos.y"), Flow(mkPct(c.PosY, "py", 200, Sub(v)
                                                                          c.PosY = v
                                                                          setCustom()
                                                                      End Sub), Lbl("%", True))))
            Dim ang = Num(-180, 180, CDec(Math.Round(c.Angle)), 0, 64)
            AddHandler ang.ValueChanged, Sub() Change("angle" & c.Id, Sub()
                                                                         c.Angle = CDbl(ang.Value)
                                                                         setCustom()
                                                                     End Sub)
            rows.Add((Loc.L("ins.angle"), Flow(ang, Lbl("°", True))))
            Dim reset = Btn(Loc.L("ins.transform.reset"), Sub()
                                                              Change("reset" & c.Id, Sub()
                                                                                         c.PosX = 0.5 : c.PosY = 0.5 : c.Scale = 1 : c.Angle = 0
                                                                                         If isText Then c.Position = TextPosition.Bottom
                                                                                     End Sub)
                                                              Rebuild()
                                                          End Sub, False, Nothing, "", Icons.Sync)
            rows.Add(("", reset))
            rows.Add((Nothing, Info(Loc.L(If(isText, "ins.text.drag", "ins.video.drag")))))
            Return rows
        End Function

        ' ---------------- Ήχος ----------------

        Private Sub BuildAudio(c As TimelineClip)
            Dim inf = c.Info
            Dim sub_ = If(inf Is Nothing, Loc.L("ins.missing"), inf.AudioCodec & " · " & TimeUtil.ToDisplay(inf.Duration))
            Header(c.Name, sub_, Icons.Music)
            Dim linked = c.LinkId <> ""
            Section(Loc.L("ins.timing.title"), (Nothing, Lbl(TimingText(c))), (Loc.L("ed.speed"), SpeedCombo(c, True)))
            Section(Loc.L("ed.g.audio"), (Loc.L("ed.volume"), Flow(Percent(c.Volume, "vol" & c.Id, Sub(v) c.Volume = v), Lbl("%", True))))
            Section(Loc.L("ins.fades"), FadeRows(c))
            Section(Loc.L("ins.link"), (Nothing, Info(If(linked, Loc.L("ins.audio.linked"), Loc.L("ins.audio.unlinked")))))
        End Sub

        ' ---------------- Κείμενο ----------------

        Private Sub BuildText(c As TimelineClip)
            Header(Loc.L("ins.text"), TimingText(c), Icons.Font)
            Dim tb As New TextBox With {.Multiline = True, .Text = c.Text.Replace(vbLf, vbCrLf).Replace(vbCr & vbCrLf, vbCrLf), .Width = ContentWidth - 22, .Height = 72,
                                        .ScrollBars = ScrollBars.Vertical, .AcceptsReturn = True}
            AddHandler tb.TextChanged, Sub() Change("text" & c.Id, Sub() c.Text = tb.Text.Replace(vbCrLf, vbLf))
            Dim size = Num(8, 300, c.FontSize, 0, 70)
            AddHandler size.ValueChanged, Sub() Change("fs" & c.Id, Sub() c.FontSize = CInt(size.Value))
            Dim color As New Button With {.Width = 70, .Height = 26, .FlatStyle = FlatStyle.Flat, .Text = ""}
            Try
                color.BackColor = ColorTranslator.FromHtml(c.Color)
            Catch
                color.BackColor = Drawing.Color.White
            End Try
            AddHandler color.Click, Sub()
                                        Using dlg As New ColorDialog With {.Color = color.BackColor, .FullOpen = True}
                                            If dlg.ShowDialog(FindForm()) = DialogResult.OK Then
                                                Change("color" & c.Id, Sub() c.Color = "#" & dlg.Color.R.ToString("X2") & dlg.Color.G.ToString("X2") & dlg.Color.B.ToString("X2"))
                                                color.BackColor = dlg.Color
                                            End If
                                        End Using
                                    End Sub
            Dim pos = Combo(140)
            pos.Items.AddRange({New Item(Of TextPosition)(Loc.L("ins.pos.bottom"), TextPosition.Bottom),
                                New Item(Of TextPosition)(Loc.L("ins.pos.center"), TextPosition.Center),
                                New Item(Of TextPosition)(Loc.L("ins.pos.top"), TextPosition.Top),
                                New Item(Of TextPosition)(Loc.L("ins.pos.custom"), TextPosition.Custom)})
            SelectValue(pos, c.Position)
            AddHandler pos.SelectedIndexChanged, Sub() Change("pos" & c.Id, Sub() c.Position = SelectedValue(pos, TextPosition.Bottom))
            Dim anim = Combo(160)
            For Each v In [Enum].GetValues(Of TextAnimation)()
                anim.Items.Add(New Item(Of TextAnimation)(Loc.L(String.Concat("ins.anim.", v.ToString().ToLowerInvariant())), v))
            Next
            SelectValue(anim, c.Animation)
            AddHandler anim.SelectedIndexChanged, Sub() Change("anim" & c.Id, Sub() c.Animation = SelectedValue(anim, TextAnimation.None))
            Dim box As New CheckBox With {.Text = Loc.L("ins.box"), .AutoSize = True, .Checked = c.Box}
            AddHandler box.CheckedChanged, Sub() Change("box" & c.Id, Sub() c.Box = box.Checked)
            Dim dur = Seconds(c.Duration, 3600, "dur" & c.Id, Sub(v)
                                                                   c.SourceIn = 0
                                                                   c.SourceOut = Math.Max(TimelineOps.MinClipLength, v)
                                                               End Sub)
            dur.Minimum = 0.1D
            Section(Loc.L("ins.text"), (Nothing, tb))
            Section(Loc.L("ins.style"),
                    (Loc.L("ins.fontsize"), size),
                    (Loc.L("ins.color"), color),
                    (Loc.L("ins.position"), pos),
                    ("", box),
                    (Loc.L("ins.anim"), anim))
            Section(Loc.L("ins.transform"), TransformRows(c, True).ToArray())
            Dim rows As New List(Of (String, Control)) From {(Loc.L("ins.duration"), Flow(dur, Lbl("s", True)))}
            rows.AddRange(FadeRows(c))
            Section(Loc.L("ins.timing.title"), rows.ToArray())
        End Sub

        Private _builtWidth As Integer
        Private ReadOnly resizeTimer As New Timer With {.Interval = 120}

        Protected Overrides Sub OnResize(eventargs As EventArgs)
            MyBase.OnResize(eventargs)
            ' Οι κάρτες έχουν σταθερό πλάτος: ξαναχτίζονται (με μικρή καθυστέρηση) όταν αλλάξει το πλάτος.
            If _project Is Nothing OrElse Math.Abs(ContentWidth - _builtWidth) < 6 Then Return
            resizeTimer.Stop()
            resizeTimer.Start()
        End Sub

        Private Sub ResizeTick(sender As Object, e As EventArgs)
            resizeTimer.Stop()
            If Not IsDisposed AndAlso Math.Abs(ContentWidth - _builtWidth) >= 6 Then Rebuild()
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then tip.Dispose()
            MyBase.Dispose(disposing)
        End Sub
        ''' <summary>Γραμμή που δεν σπάει σε δεύτερη γραμμή (π.χ. οι τιμές της περικοπής).</summary>
        Private Shared Function NoWrap(f As FlowLayoutPanel) As FlowLayoutPanel
            f.WrapContents = False
            Return f
        End Function

        Private Shared Function CropLbl(text As String) As Label
            Dim l = Lbl(text)
            l.Width = 22 : l.AutoSize = False
            l.TextAlign = ContentAlignment.MiddleRight
            l.Margin = New Padding(0, 6, 2, 0)
            Return l
        End Function
    End Class

End Namespace
