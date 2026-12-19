Option Strict On
Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    Public Enum JobStatus
        Waiting
        Analyzing
        Running
        Done
        Failed
        Cancelled
    End Enum

    Public Class BatchJob
        Public Property Path As String = ""
        Public Property Info As MediaInfo
        Public Property Status As JobStatus = JobStatus.Waiting
        Public Property Progress As Double
        Public Property OutputPath As String = ""
        Public Property ErrorText As String = ""
        Public Property Notes As New List(Of String)
        Public Property Item As ListViewItem
        Public Property Runner As FfmpegRunner
        ''' <summary>Επιλογή υποτίτλων του χρήστη· Nothing = ο κανόνας του preset.</summary>
        Public Property Subs As SubtitleChoice
        ''' <summary>Επιλογή καναλιών ήχου του χρήστη· Nothing = ο κανόνας του preset.</summary>
        Public Property Audio As AudioChoice
        ''' <summary>Εξωτερικά αρχεία υποτίτλων (αυτόματα δίπλα στο βίντεο, ή που πρόσθεσε ο χρήστης).</summary>
        Public Property ExternalSubs As New List(Of ExternalSubtitle)

        ''' <summary>Η επιλογή υποτίτλων που ισχύει: του χρήστη, ή του preset + όλα τα εξωτερικά αρχεία.</summary>
        Public Function EffectiveSubs(p As Preset) As SubtitleChoice
            If Subs IsNot Nothing Then
                Subs.External = ExternalSubs
                Return Subs
            End If
            Dim c = If(Info IsNot Nothing AndAlso p IsNot Nothing, SubtitleChoice.FromPreset(Info, p), New SubtitleChoice())
            c.External = ExternalSubs
            For i = 0 To ExternalSubs.Count - 1
                c.Keep.Add(SubtitleChoice.ExternalBase + i)
            Next
            Return c
        End Function

        ''' <summary>Ενσωματωμένοι + εξωτερικοί υπότιτλοι (τα εξωτερικά με Index = ExternalBase + i).</summary>
        Public Function AllSubs() As List(Of StreamInfo)
            Dim list = If(Info Is Nothing, New List(Of StreamInfo)(), Info.Subtitles)
            Dim c As New SubtitleChoice With {.External = ExternalSubs}
            For i = 0 To ExternalSubs.Count - 1
                list.Add(c.ExternalStream(i))
            Next
            Return list
        End Function
    End Class

    ''' <summary>Καρτέλα μαζικής μετατροπής.</summary>
    Public Class BatchPanel
        Inherits UserControl

        Private ReadOnly _jobs As New List(Of BatchJob)
        Private ReadOnly lv As New ListView With {.View = View.Details, .FullRowSelect = True, .Dock = DockStyle.Fill, .AllowDrop = True,
                                                  .HideSelection = False, .OwnerDraw = True, .BorderStyle = BorderStyle.FixedSingle}
        Private ReadOnly cbPreset As ComboBox = Combo(300)
        Private ReadOnly cbRes As ComboBox = Combo(250)
        Private ReadOnly chkQuality As New CheckBox With {.AutoSize = True, .Margin = New Padding(3, 7, 0, 3)}
        Private ReadOnly numQuality As NumericUpDown = Num(0, 51, 22, 0, 60)
        Private ReadOnly cbFps As ComboBox = Combo(190)
        Private ReadOnly cbHw As ComboBox = Combo(330)
        Private ReadOnly chkHdr As New CheckBox With {.AutoSize = True, .Margin = New Padding(3, 7, 6, 3)}
        Private ReadOnly lblHdr As Label = Lbl("", True)
        Private ReadOnly numParallel As NumericUpDown = Num(1, 4, 1, 0, 50)
        Private ReadOnly txtOut As New TextBox With {.Width = 320, .Margin = New Padding(3, 5, 3, 3)}
        Private ReadOnly lblPresetInfo As Label = Lbl("", True)
        Private ReadOnly pbTotal As New ProgressBar With {.Dock = DockStyle.Fill, .Height = 18, .Maximum = 1000}
        Private ReadOnly lblStatus As Label = Lbl("", True)
        Private ReadOnly tip As New ToolTip
        Private btnStart, btnPause, btnCancel, btnAddFiles, btnAddFolder, btnRemove, btnClear As Button
        Private _cts As CancellationTokenSource
        Private _running As Boolean
        Private _paused As Boolean
        Private _loadingPresets As Boolean
        Private ReadOnly _pauseGate As New ManualResetEventSlim(True)

        Public Event Finished As EventHandler(Of String)
        Private ReadOnly _presetsHandler As EventHandler
        Private ReadOnly _encodersHandler As EventHandler

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                RemoveHandler AppState.PresetsChanged, _presetsHandler
                RemoveHandler AppState.EncodersChanged, _encodersHandler
                tip.Dispose()
                _pauseGate.Dispose()
            End If
            MyBase.Dispose(disposing)
        End Sub

        Public ReadOnly Property IsRunning As Boolean
            Get
                Return _running
            End Get
        End Property

        Public Sub New()
            Dock = DockStyle.Fill
            Padding = New Padding(8)

            lv.ShowItemToolTips = True
            Try
                GetType(Control).GetProperty("DoubleBuffered", Reflection.BindingFlags.Instance Or Reflection.BindingFlags.NonPublic).SetValue(lv, True)
            Catch
            End Try
            lv.Columns.Add(Loc.L("batch.col.file"), 300)
            lv.Columns.Add(Loc.L("batch.col.duration"), 80)
            lv.Columns.Add(Loc.L("batch.col.video"), 140)
            lv.Columns.Add(Loc.L("batch.col.status"), 150)
            lv.Columns.Add(Loc.L("batch.col.progress"), 140)
            lv.Columns.Add(Loc.L("batch.col.output"), 260)
            lv.Columns.Add(Loc.L("batch.col.subs"), 150)
            lv.Columns.Add(Loc.L("batch.col.audio"), 150)
            lv.Columns(6).DisplayIndex = 3   ' δίπλα στο «Πηγή»
            lv.Columns(7).DisplayIndex = 4
            AddHandler lv.DrawColumnHeader, AddressOf DrawHeader
            AddHandler lv.DrawItem, Sub(s, e) e.DrawDefault = False
            AddHandler lv.DrawSubItem, AddressOf DrawSubItem
            AddHandler lv.DragEnter, AddressOf Lv_DragEnter
            AddHandler lv.DragDrop, AddressOf Lv_DragDrop
            AddHandler lv.KeyDown, Sub(s, e)
                                       If e.KeyCode = Keys.Delete Then RemoveSelected()
                                   End Sub
            AddHandler lv.DoubleClick, AddressOf ShowJobDetails
            ' Κλικ στη στήλη «Υπότιτλοι»/«Ήχος» → η αντίστοιχη καρτέλα των ρυθμίσεων· δεξί κλικ → μενού.
            AddHandler lv.MouseUp, Sub(s, e)
                                       Dim hit = lv.HitTest(e.Location)
                                       If hit.Item Is Nothing Then Return
                                       Dim job = DirectCast(hit.Item.Tag, BatchJob)
                                       Dim col = If(hit.SubItem Is Nothing, -1, hit.Item.SubItems.IndexOf(hit.SubItem))
                                       If e.Button = MouseButtons.Left Then
                                           If col = SubsCol Then ShowSettingsTab(1)
                                           If col = AudioCol Then ShowSettingsTab(2)
                                       ElseIf e.Button = MouseButtons.Right Then
                                           Dim m As New ContextMenuStrip
                                           m.Items.Add(Loc.L("subs.menu"), Nothing, Sub() ShowSettingsTab(1))
                                           m.Items.Add(Loc.L("audio.menu"), Nothing, Sub() ShowSettingsTab(2))
                                           m.Items.Add(Loc.L("batch.details"), Nothing, Sub() ShowJobDetails(Nothing, EventArgs.Empty))
                                           Theme.Apply(m)
                                           m.Show(lv, e.Location)
                                       End If
                                   End Sub
            AddHandler lv.SelectedIndexChanged, Sub() BindTrackPanels()

            btnAddFiles = Btn(Loc.L("batch.addfiles"), AddressOf AddFilesClick)
            btnAddFolder = Btn(Loc.L("batch.addfolder"), AddressOf AddFolderClick)
            btnRemove = Btn(Loc.L("batch.remove"), Sub() RemoveSelected())
            btnClear = Btn(Loc.L("batch.clear"), AddressOf ClearClick)
            Dim top = Flow(btnAddFiles, btnAddFolder, btnRemove, btnClear, Lbl(Loc.L("batch.drophint"), True))

            ' --- ρυθμίσεις ---
            ' Η πρώτη επιλογή γράφει την πραγματική τιμή (π.χ. «Πρωτότυπη 1920×1080»), όχι «από το preset».
            cbRes.Items.AddRange({New Item(Of Integer)(Loc.L("batch.res.original0"), 0), New Item(Of Integer)("3840×2160 (4K)", 2160),
                                  New Item(Of Integer)("2560×1440", 1440), New Item(Of Integer)("1920×1080", 1080), New Item(Of Integer)("1280×720", 720),
                                  New Item(Of Integer)("854×480", 480)})
            cbRes.SelectedIndex = 0
            cbFps.Items.AddRange({New Item(Of Double)(Loc.L("batch.fps.original0"), 0),
                                  New Item(Of Double)("24", 24), New Item(Of Double)("25", 25), New Item(Of Double)("30", 30),
                                  New Item(Of Double)("50", 50), New Item(Of Double)("60", 60)})
            cbFps.SelectedIndex = 0
            cbHw.Items.Add(New Item(Of Integer)(Loc.L("batch.hw.auto0"), -1))
            chkHdr.Text = Loc.L("batch.hdr")
            chkHdr.Checked = AppState.Settings.KeepHdr
            tip.SetToolTip(chkHdr, Loc.L("batch.hdr.tip"))
            AddHandler chkHdr.CheckedChanged, Sub()
                                                  AppState.Settings.KeepHdr = chkHdr.Checked
                                                  AppState.Settings.Save()
                                                  UpdateSourceLabels()
                                                  UpdatePresetInfo()
                                              End Sub
            For Each cb In {cbRes, cbFps, cbHw}
                AddHandler cb.SelectedIndexChanged, Sub() UpdatePresetInfo()
            Next
            AddHandler chkQuality.CheckedChanged, Sub() UpdatePresetInfo()
            AddHandler numQuality.ValueChanged, Sub() UpdatePresetInfo()
            For Each h In [Enum].GetValues(Of HardwareKind)()
                cbHw.Items.Add(New Item(Of Integer)(HardwareText(h), CInt(h)))
            Next
            cbHw.SelectedIndex = 0
            chkQuality.Text = Loc.L("batch.quality")
            numQuality.Enabled = False
            AddHandler chkQuality.CheckedChanged, Sub() numQuality.Enabled = chkQuality.Checked
            tip.SetToolTip(numQuality, Loc.L("pe.quality.hint"))
            numParallel.Value = Math.Max(1, Math.Min(4, AppState.Settings.ParallelJobs))
            AddHandler numParallel.ValueChanged, Sub()
                                                     AppState.Settings.ParallelJobs = CInt(numParallel.Value)
                                                     AppState.Settings.Save()
                                                 End Sub
            txtOut.Text = AppState.Settings.OutputDir
            txtOut.PlaceholderText = Loc.L("batch.out.placeholder")
            AddHandler txtOut.Leave, Sub()
                                         AppState.Settings.OutputDir = txtOut.Text.Trim()
                                         AppState.Settings.Save()
                                     End Sub
            AddHandler cbPreset.SelectedIndexChanged, AddressOf PresetChanged

            Dim grid = UiKit.Grid()
            AddRow(grid, Loc.L("batch.preset"), Flow(cbPreset,
                Btn(Loc.L("batch.preset.edit"), AddressOf EditPresetClick),
                Btn(Loc.L("batch.preset.new"), AddressOf NewPresetClick),
                Btn(Loc.L("batch.preset.delete"), AddressOf DeletePresetClick),
                Btn(Loc.L("batch.preset.import"), Sub() ImportPresets(FindForm())),
                Btn(Loc.L("batch.preset.export"), Sub(s, e) ShowExportMenu(DirectCast(s, Control)))))
            AddRow(grid, "", lblPresetInfo)
            AddRow(grid, Loc.L("batch.overrides"), Flow(Lbl(Loc.L("pe.res")), cbRes, Lbl(Loc.L("pe.fps")), cbFps, chkQuality, numQuality))
            AddRow(grid, Loc.L("batch.encoder"), cbHw)
            AddRow(grid, "HDR", Flow(chkHdr, lblHdr))
            AddRow(grid, Loc.L("batch.output"), Flow(txtOut, Btn("…", AddressOf BrowseOut), Lbl(Loc.L("batch.parallel")), numParallel,
                                                      Btn(Loc.L("batch.saveaspreset"), AddressOf SaveAsPresetClick)))
            ' Καρτέλες: Γενικά | Υπότιτλοι | Ήχος (οι δύο τελευταίες για το επιλεγμένο αρχείο).
            Dim tabTip As New ToolTip()
            btnTabGeneral = DirectCast(Btn(Loc.L("batch.tab.general"), Sub() ShowSettingsTab(0), False, tabTip, Loc.L("batch.tab.general"), Icons.Settings), IconButton)
            btnTabSubs = DirectCast(Btn(Loc.L("batch.tab.subs"), Sub() ShowSettingsTab(1), False, tabTip, Loc.L("batch.tab.subs.tip"), Icons.Font), IconButton)
            btnTabAudio = DirectCast(Btn(Loc.L("batch.tab.audio"), Sub() ShowSettingsTab(2), False, tabTip, Loc.L("batch.tab.audio.tip"), Icons.Music), IconButton)
            Dim tabs = Flow(btnTabGeneral, btnTabSubs, btnTabAudio)
            subsPanel.Visible = False
            audioPanel.Visible = False
            subsPanel.Dock = DockStyle.Fill
            audioPanel.Dock = DockStyle.Fill
            AddHandler subsPanel.Changed, Sub(j) TracksChanged()
            AddHandler audioPanel.Changed, Sub(j) TracksChanged()
            AddHandler subsPanel.ApplyAllRequested, AddressOf ApplySubsToAll
            AddHandler audioPanel.ApplyAllRequested, AddressOf ApplyAudioToAll
            grid.Dock = DockStyle.Top
            settingsHost.Controls.Add(subsPanel)
            settingsHost.Controls.Add(audioPanel)
            settingsHost.Controls.Add(grid)
            Dim settingsContent As New TableLayoutPanel With {.ColumnCount = 1, .RowCount = 2}
            settingsContent.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            settingsContent.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            settingsContent.Controls.Add(tabs, 0, 0)
            settingsContent.Controls.Add(settingsHost, 0, 1)
            settingsHost.Dock = DockStyle.Fill
            Dim settingsBox = Group(Loc.L("batch.settings"), settingsContent)
            _settingsBox = settingsBox
            _grid = grid

            btnStart = Btn(Loc.L("batch.start"), AddressOf StartClick, True)
            btnPause = Btn(Loc.L("batch.pause"), AddressOf PauseClick)
            btnCancel = Btn(Loc.L("batch.cancel"), AddressOf CancelClick)
            Dim bottom As New TableLayoutPanel With {.Dock = DockStyle.Bottom, .ColumnCount = 4, .AutoSize = True, .Padding = New Padding(0, 6, 0, 0)}
            bottom.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
            bottom.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
            bottom.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
            bottom.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
            bottom.Controls.Add(btnStart, 0, 0)
            bottom.Controls.Add(btnPause, 1, 0)
            bottom.Controls.Add(btnCancel, 2, 0)
            Dim right As New TableLayoutPanel With {.Dock = DockStyle.Fill, .RowCount = 2, .AutoSize = True, .ColumnCount = 1}
            pbTotal.Margin = New Padding(6, 6, 3, 0)
            lblStatus.Margin = New Padding(6, 2, 3, 0)
            right.Controls.Add(pbTotal, 0, 0)
            right.Controls.Add(lblStatus, 0, 1)
            bottom.Controls.Add(right, 3, 0)

            top.Dock = DockStyle.Top
            Controls.Add(lv)
            Controls.Add(settingsBox)
            Controls.Add(top)
            Controls.Add(bottom)
            settingsBox.Dock = DockStyle.Bottom
            ' Το AutoSize του GroupBox υπολογίζει το ύψος σε μικρότερο πλάτος (με αναδίπλωση) και αφήνει κενό·
            ' το ύψος ορίζεται από το πραγματικό πλάτος.
            settingsBox.AutoSize = False
            AddHandler settingsBox.SizeChanged, Sub() FitSettingsBox(settingsBox, grid)
            ShowSettingsTab(0)
            AddHandler lv.ClientSizeChanged, Sub() FitLastColumn()

            _presetsHandler = Sub(s, e) If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub() LoadPresets()) Else If Not IsDisposed Then LoadPresets()
            _encodersHandler = Sub(s, e) If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub() UpdatePresetInfo())
            AddHandler AppState.PresetsChanged, _presetsHandler
            AddHandler AppState.EncodersChanged, _encodersHandler
            LoadPresets()
            UpdateButtons()
            UpdateTotals()
        End Sub

        Private _fitting As Boolean

        Private Sub FitSettingsBox(box As Control, grid As TableLayoutPanel)
            If _fitting Then Return
            _fitting = True
            Try
                Dim inner = box.ClientSize.Width - box.Padding.Horizontal
                If inner > 50 Then
                    Dim h = grid.GetPreferredSize(New Size(inner, 0)).Height
                    ' Υπότιτλοι/Ήχος: λίστες και καρέ χρειάζονται περισσότερο ύψος (η λίστα αρχείων μικραίνει).
                    If _tab > 0 Then h = Math.Max(h, Math.Min(340, Math.Max(220, (Height - 160) \ 2)))
                    Dim header = If(box.Controls.Count > 0, box.Controls(0).Height + 10, 0)
                    Dim tabsH = If(btnTabGeneral IsNot Nothing, btnTabGeneral.Height + 10, 0)
                    box.Height = h + header + tabsH + box.Padding.Vertical + 6
                End If
            Finally
                _fitting = False
            End Try
        End Sub

        ''' <summary>Η τελευταία ΕΜΦΑΝΙΖΟΜΕΝΗ στήλη (Έξοδος) γεμίζει το υπόλοιπο πλάτος.</summary>
        Private Sub FitLastColumn()
            If lv.Columns.Count = 0 Then Return
            Dim last = lv.Columns.Cast(Of ColumnHeader)().OrderBy(Function(c) c.DisplayIndex).Last()
            Dim others = lv.Columns.Cast(Of ColumnHeader)().Where(Function(c) c IsNot last).Sum(Function(c) c.Width)
            last.Width = Math.Max(120, lv.ClientSize.Width - others - 2)
        End Sub

        ''' <summary>Δείγμα λίστας για τα στιγμιότυπα του CI (χωρίς αρχεία).</summary>
        ' ---------- για τον αυτόματο έλεγχο του GUI ----------
        Friend Sub AddPathsForTest(paths As String())
            AddPaths(paths)
        End Sub
        Friend ReadOnly Property JobsForTest As List(Of BatchJob)
            Get
                Return _jobs
            End Get
        End Property
        Friend ReadOnly Property SubsPanelForTest As SubtitlePanel
            Get
                Return subsPanel
            End Get
        End Property
        Friend ReadOnly Property AudioPanelForTest As AudioPanel
            Get
                Return audioPanel
            End Get
        End Property
        Friend Sub SelectJobForTest(job As BatchJob)
            lv.SelectedItems.Clear()
            job.Item.Selected = True
        End Sub
        Friend Function AudioCellForTest(job As BatchJob) As String
            Return job.Item.SubItems(AudioCol).Text
        End Function
        Friend Function SubsCellForTest(job As BatchJob) As String
            Return job.Item.SubItems(SubsCol).Text
        End Function

        Friend Sub AddDemoJobs()
            Dim demo = {("Διακοπές 2026.mp4", JobStatus.Done, 1.0, 754.0), ("Γάμος – βίντεο.mkv", JobStatus.Running, 0.45, 3605.0),
                        ("clip_003.mov", JobStatus.Failed, 0.12, 42.0), ("Συναυλία.avi", JobStatus.Waiting, 0.0, 1820.0)}
            For Each d In demo
                Dim info As New MediaInfo With {.Path = "C:\Videos\" & d.Item1, .Duration = d.Item4, .Width = 1920, .Height = 1080, .VideoCodec = "h264"}
                info.Streams.Add(New StreamInfo With {.Kind = "video", .Codec = "h264"})
                Dim job As New BatchJob With {.Path = info.Path, .Info = info, .Status = d.Item2, .Progress = d.Item3,
                                              .OutputPath = If(d.Item2 = JobStatus.Waiting, "", "C:\Videos\" & IO.Path.GetFileNameWithoutExtension(d.Item1) & "_fotogramma.mp4")}
                job.Item = New ListViewItem({d.Item1, TimeUtil.ToDisplay(d.Item4, False), "1920×1080 h264", "", "", "", "", ""}) With {.Tag = job}
                _jobs.Add(job)
                lv.Items.Add(job.Item)
                RefreshJob(job)
            Next
            UpdateButtons()
        End Sub

        ''' <summary>Μετά από αλλαγή στις Ρυθμίσεις.</summary>
        Public Sub ApplySettings()
            numParallel.Value = Math.Max(1, Math.Min(4, AppState.Settings.ParallelJobs))
            txtOut.Text = AppState.Settings.OutputDir
        End Sub

        ' ---------------- Presets ----------------

        Private Sub LoadPresets()
            _loadingPresets = True
            Dim current = If(TryCast(cbPreset.SelectedItem, Preset)?.Name, AppState.Settings.LastPreset)
            cbPreset.Items.Clear()
            For Each p In AppState.Presets
                cbPreset.Items.Add(p)
            Next
            Dim want = AppState.ResolvePreset(current)
            Dim idx = If(want Is Nothing, -1, AppState.Presets.IndexOf(want))
            cbPreset.SelectedIndex = If(idx >= 0, idx, If(cbPreset.Items.Count > 0, 0, -1))
            _loadingPresets = False
            UpdatePresetInfo()
        End Sub

        Private Sub PresetChanged(sender As Object, e As EventArgs)
            RefreshSubsCells()
            If _loadingPresets Then Return
            Dim p = TryCast(cbPreset.SelectedItem, Preset)
            If p IsNot Nothing Then
                AppState.Settings.LastPreset = p.Name
                AppState.Settings.Save()
            End If
            UpdatePresetInfo()
        End Sub

        Public Shared Function Describe(p As Preset) As String
            If p Is Nothing Then Return ""
            Dim parts As New List(Of String) From {p.Container.ToUpperInvariant()}
            Select Case p.VideoCodec
                Case VideoCodecKind.Copy : parts.Add(Loc.L("pe.video.copy"))
                Case VideoCodecKind.None : parts.Add(Loc.L("pe.video.none"))
                Case Else
                    Dim fb As Boolean
                    Dim hw = Encoders.ResolveHardware(p.VideoCodec, p.Hardware, AppState.AvailableEncoders, fb)
                    Dim v = p.VideoCodec.ToString().Replace("H264", "H.264").Replace("H265", "H.265") & If(p.TenBit AndAlso (p.VideoCodec <> VideoCodecKind.H264 OrElse hw = HardwareKind.Cpu), " 10-bit", "")
                    v &= " · " & Encoders.EncoderName(p.VideoCodec, hw)
                    If fb Then v &= " (" & Loc.L("batch.fallback.short") & ")"
                    parts.Add(v)
                    If p.TargetSizeMB > 0 Then
                        parts.Add("≤ " & p.TargetSizeMB.ToString("0.#") & " MB")
                    ElseIf p.VideoBitrateKbps > 0 Then
                        parts.Add(p.VideoBitrateKbps.ToString() & " kbps")
                    Else
                        parts.Add(Loc.L("batch.qualityshort") & " " & Encoders.NativeQuality(p, hw).ToString())
                    End If
                    If p.MaxHeight > 0 Then parts.Add("≤ " & p.MaxHeight.ToString() & "p")
            End Select
            Select Case p.AudioCodec
                Case AudioCodecKind.None : parts.Add(Loc.L("pe.audio.none"))
                Case AudioCodecKind.Copy : parts.Add(Loc.L("pe.audio.copy"))
                Case AudioCodecKind.FLAC : parts.Add("FLAC")
                Case Else : parts.Add(p.AudioCodec.ToString().ToUpperInvariant().Replace("OPUS", "Opus") & " " & p.AudioBitrateKbps.ToString() & "k")
            End Select
            Return String.Join("  ·  ", parts)
        End Function

        Private Sub UpdatePresetInfo()
            lblPresetInfo.Text = Describe(EffectivePreset())
            UpdateSourceLabels()
        End Sub

        Private Sub EditPresetClick(sender As Object, e As EventArgs)
            Dim p = TryCast(cbPreset.SelectedItem, Preset)
            If p Is Nothing Then Return
            If p.BuiltIn Then
                AppState.ShowInfo(FindForm(), Loc.L("batch.builtin.copy"))
                Dim c = p.Clone()
                c.Name = p.Name & " " & Loc.L("batch.copysuffix")
                ShowEditor(c, True, Nothing)
            Else
                ShowEditor(p, False, p)
            End If
        End Sub

        Private Sub NewPresetClick(sender As Object, e As EventArgs)
            Dim baseP = If(TryCast(cbPreset.SelectedItem, Preset), New Preset)
            ShowEditor(baseP.Clone(), True, Nothing)
        End Sub

        Private Sub ShowEditor(p As Preset, isNew As Boolean, replace As Preset)
            Using f As New PresetEditorForm(p, isNew)
                If f.ShowDialog(FindForm()) = DialogResult.OK Then
                    If replace IsNot Nothing Then
                        Dim i = AppState.Presets.IndexOf(replace)
                        If i >= 0 Then AppState.Presets(i) = f.Result Else AppState.Presets.Add(f.Result)
                    Else
                        AppState.Presets.Add(f.Result)
                    End If
                    AppState.Settings.LastPreset = f.Result.Name
                    SavePresetsSafe()
                End If
            End Using
        End Sub

        Private Sub SavePresetsSafe()
            Try
                AppState.SaveUserPresets()
            Catch ex As Exception
                AppState.ShowError(FindForm(), Loc.L("err.savepresets") & Environment.NewLine & ex.Message)
            End Try
        End Sub

        Private Sub DeletePresetClick(sender As Object, e As EventArgs)
            Dim p = TryCast(cbPreset.SelectedItem, Preset)
            If p Is Nothing Then Return
            If p.BuiltIn Then
                AppState.ShowInfo(FindForm(), Loc.L("batch.builtin.nodelete"))
                Return
            End If
            If Not AppState.Confirm(FindForm(), Loc.L("batch.preset.confirmdelete", p.Name)) Then Return
            AppState.Presets.Remove(p)
            SavePresetsSafe()
        End Sub

        Private Sub SaveAsPresetClick(sender As Object, e As EventArgs)
            Dim p = EffectivePreset()
            If p Is Nothing Then Return
            Dim c = p.Clone()
            c.Name = ""
            ShowEditor(c, True, Nothing)
        End Sub

        ''' <summary>Εισαγωγή presets από HandBrake (.json).</summary>
        Public Shared Sub ImportHandBrakeText(owner As IWin32Window, json As String)
            If True Then
                Try
                    Dim results = HandBrakeImporter.Import(json)
                    If results.Count = 0 Then
                        AppState.ShowError(owner, Loc.L("hb.none"))
                        Return
                    End If
                    Dim report As New System.Text.StringBuilder()
                    For Each r In results
                        Dim name = r.Preset.Name
                        Dim n = 2
                        While AppState.Presets.Any(Function(x) String.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                            name = r.Preset.Name & " (" & n.ToString() & ")" : n += 1
                        End While
                        r.Preset.Name = name
                        AppState.Presets.Add(r.Preset)
                        AppState.Settings.LastPreset = name
                        report.AppendLine("✓ " & name)
                        For Each w In r.Warnings
                            report.AppendLine("   – " & Loc.Warning(w))
                        Next
                    Next
                    AppState.SaveUserPresets()
                    AppState.ShowInfo(owner, Loc.L("hb.imported") & Environment.NewLine & Environment.NewLine & report.ToString())
                Catch ex As Exception
                    AppState.ShowError(owner, Loc.L("hb.error") & Environment.NewLine & ex.Message)
                End Try
            End If
        End Sub

        ' ---------------- Ανάλυση / fps / encoder / HDR με πραγματικές τιμές ----------------

        ''' <summary>Τα αρχεία της λίστας που έχουν βίντεο (και έχουν διαβαστεί).</summary>
        Private Function VideoInfos() As List(Of MediaInfo)
            Return _jobs.Where(Function(j) j.Info IsNot Nothing AndAlso j.Info.HasVideo).Select(Function(j) j.Info).ToList()
        End Function

        ''' <summary>Γράφει στις επιλογές τις πραγματικές τιμές (ανάλυση και fps των αρχείων, encoder, HDR που εντοπίστηκε).</summary>
        Private Sub UpdateSourceLabels()
            Dim infos = VideoInfos()
            Dim sizes = infos.Select(Function(i) i.DisplayWidth.ToString() & "×" & i.DisplayHeight.ToString()).Distinct().ToList()
            Dim resText = If(sizes.Count = 0, Loc.L("batch.res.original0"), If(sizes.Count = 1, Loc.L("batch.res.original", sizes(0)), Loc.L("batch.res.original.many")))
            Dim fpsList = infos.Where(Function(i) i.Fps > 0).Select(Function(i) i.Fps.ToString("0.##", Globalization.CultureInfo.InvariantCulture)).Distinct().ToList()
            Dim fpsText = If(fpsList.Count = 0, Loc.L("batch.fps.original0"), If(fpsList.Count = 1, Loc.L("batch.fps.original", fpsList(0)), Loc.L("batch.fps.original.many")))
            SetFirstItem(cbRes, New Item(Of Integer)(resText, 0))
            SetFirstItem(cbFps, New Item(Of Double)(fpsText, 0))
            ' Encoder: τι θα χρησιμοποιηθεί αυτόματα
            Dim baseP = TryCast(cbPreset.SelectedItem, Preset)
            Dim hwText = Loc.L("batch.hw.auto0")
            If baseP IsNot Nothing AndAlso baseP.VideoCodec <> VideoCodecKind.None AndAlso baseP.VideoCodec <> VideoCodecKind.Copy Then
                Dim fb As Boolean
                Dim hw = Encoders.ResolveHardware(baseP.VideoCodec, baseP.Hardware, AppState.AvailableEncoders, fb)
                Dim hwName = If(hw = HardwareKind.Nvidia, "NVIDIA", If(hw = HardwareKind.Amd, "AMD", If(hw = HardwareKind.Intel, "Intel", "CPU")))
                hwText = Loc.L("batch.hw.auto", hwName & " · " & Encoders.EncoderName(baseP.VideoCodec, hw))
            End If
            SetFirstItem(cbHw, New Item(Of Integer)(hwText, -1))
            ' HDR
            Dim hdr = infos.Where(Function(i) i.IsHdr).ToList()
            If hdr.Count = 0 Then
                lblHdr.Text = If(infos.Count = 0, Loc.L("batch.hdr.none0"), Loc.L("batch.hdr.none"))
                lblHdr.ForeColor = Theme.Muted
            Else
                Dim kinds = String.Join(", ", hdr.Select(Function(i) i.HdrLabel).Distinct())
                lblHdr.Text = Loc.L("batch.hdr.found", hdr.Count, kinds) & If(chkHdr.Checked AndAlso hdr.Any(Function(i) i.DolbyVisionProfile > 0), " · " & Loc.L("batch.hdr.dvcpu"), "")
                lblHdr.ForeColor = If(chkHdr.Checked, Theme.Success, Theme.Danger)
            End If
        End Sub

        Private Shared Sub SetFirstItem(cb As ComboBox, item As Object)
            If cb.Items.Count = 0 Then Return
            If cb.Items(0).ToString() = item.ToString() Then Return
            Dim sel = cb.SelectedIndex
            cb.Items(0) = item
            cb.SelectedIndex = sel
        End Sub

        ''' <summary>Εισαγωγή presets: του Fotogramma (εξαγωγή από άλλον υπολογιστή) ή του HandBrake.</summary>
        Public Shared Sub ImportPresets(owner As IWin32Window)
            Using dlg As New OpenFileDialog With {.Filter = Loc.L("filter.presets"), .Title = Loc.L("menu.presets.import")}
                If dlg.ShowDialog(owner) <> DialogResult.OK Then Return
                Try
                    Dim json = File.ReadAllText(dlg.FileName)
                    If PresetStore.IsHandBrakeJson(json) Then
                        ImportHandBrakeText(owner, json)
                        Return
                    End If
                    Dim list = PresetStore.ImportJson(json)
                    If list.Count = 0 Then
                        AppState.ShowError(owner, Loc.L("presets.none"))
                        Return
                    End If
                    Dim report As New System.Text.StringBuilder()
                    For Each p In list
                        Dim name = p.Name
                        Dim n = 2
                        While AppState.Presets.Any(Function(x) String.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                            name = p.Name & " (" & n.ToString() & ")" : n += 1
                        End While
                        p.Name = name
                        Dim errs = p.Validate()
                        If errs.Count > 0 Then
                            report.AppendLine("✗ " & name & ": " & String.Join(", ", errs.Select(Function(k) Loc.L(k))))
                            Continue For
                        End If
                        AppState.Presets.Add(p)
                        AppState.Settings.LastPreset = name
                        report.AppendLine("✓ " & name)
                    Next
                    AppState.SaveUserPresets()
                    AppState.ReloadPresets()
                    AppState.ShowInfo(owner, Loc.L("presets.imported") & Environment.NewLine & Environment.NewLine & report.ToString())
                Catch ex As Exception
                    AppState.ShowError(owner, Loc.L("presets.importerror") & Environment.NewLine & ex.Message)
                End Try
            End Using
        End Sub

        ''' <summary>Εξαγωγή presets σε αρχείο: ένα (αν δοθεί) ή όλα τα δικά σου.</summary>
        Public Shared Sub ExportPresets(owner As IWin32Window, only As Preset)
            Dim list = If(only IsNot Nothing, New List(Of Preset) From {only}, AppState.Presets.Where(Function(p) Not p.BuiltIn).ToList())
            If list.Count = 0 Then
                AppState.ShowInfo(owner, Loc.L("presets.nocustom"))
                Return
            End If
            Dim fileName = If(only IsNot Nothing, OutputNaming.SafeFileName(only.Name), Loc.L("presets.filename")) & ".fgpresets.json"
            Using dlg As New SaveFileDialog With {.Filter = Loc.L("filter.presets"), .FileName = fileName, .Title = Loc.L("menu.presets.export")}
                If dlg.ShowDialog(owner) <> DialogResult.OK Then Return
                Try
                    File.WriteAllText(dlg.FileName, PresetStore.ExportJson(list))
                    AppState.ShowInfo(owner, Loc.L("presets.exported", list.Count, dlg.FileName))
                Catch ex As Exception
                    AppState.ShowError(owner, ex.Message)
                End Try
            End Using
        End Sub

        ''' <summary>Το preset με τις αλλαγές της καρτέλας (ανάλυση, fps, ποιότητα, encoder).</summary>
        Private Function EffectivePreset() As Preset
            Dim baseP = TryCast(cbPreset.SelectedItem, Preset)
            If baseP Is Nothing Then Return Nothing
            Dim p = baseP.Clone()
            p.BuiltIn = baseP.BuiltIn
            p.Name = baseP.Name
            Dim res = SelectedValue(cbRes, 0)
            If res = 0 Then
                ' Πρωτότυπη ανάλυση
                p.MaxHeight = 0 : p.MaxWidth = 0
            ElseIf res > 0 Then
                p.MaxHeight = res : p.MaxWidth = CInt(Math.Round(res * 16 / 9.0 / 2) * 2)
            End If
            p.Fps = SelectedValue(cbFps, 0.0)
            p.KeepHdr = chkHdr.Checked
            p.KeepDolbyVision = chkHdr.Checked
            If chkQuality.Checked Then
                p.Quality = CInt(numQuality.Value)
                p.TargetSizeMB = 0 : p.VideoBitrateKbps = 0
            End If
            Dim hw = SelectedValue(cbHw, -1)
            If hw >= 0 Then p.Hardware = CType(hw, HardwareKind)
            Return p
        End Function

        ' ---------------- Λίστα ----------------

        Private Sub Lv_DragEnter(sender As Object, e As DragEventArgs)
            If e.Data IsNot Nothing AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
        End Sub

        Private Sub Lv_DragDrop(sender As Object, e As DragEventArgs)
            Dim files = TryCast(e.Data?.GetData(DataFormats.FileDrop), String())
            If files IsNot Nothing Then AddPaths(files)
        End Sub

        Private Sub AddFilesClick(sender As Object, e As EventArgs)
            Using dlg As New OpenFileDialog With {.Multiselect = True, .Filter = Loc.L("filter.media"), .Title = Loc.L("batch.addfiles")}
                If AppState.Settings.LastFolder <> "" AndAlso Directory.Exists(AppState.Settings.LastFolder) Then dlg.InitialDirectory = AppState.Settings.LastFolder
                If dlg.ShowDialog(FindForm()) = DialogResult.OK Then
                    AppState.Settings.LastFolder = Path.GetDirectoryName(dlg.FileNames(0))
                    AppState.Settings.Save()
                    AddPaths(dlg.FileNames)
                End If
            End Using
        End Sub

        Private Sub AddFolderClick(sender As Object, e As EventArgs)
            Using dlg As New FolderBrowserDialog With {.Description = Loc.L("batch.addfolder"), .UseDescriptionForTitle = True}
                If dlg.ShowDialog(FindForm()) = DialogResult.OK Then AddPaths({dlg.SelectedPath})
            End Using
        End Sub

        Public Sub AddPaths(paths As IEnumerable(Of String))
            Dim files As New List(Of String)
            For Each p In paths
                Try
                    If Directory.Exists(p) Then
                        files.AddRange(Directory.EnumerateFiles(p, "*.*", SearchOption.AllDirectories).Where(AddressOf OutputNaming.IsMediaFile).OrderBy(Function(x) x))
                    ElseIf File.Exists(p) AndAlso OutputNaming.IsMediaFile(p) Then
                        files.Add(p)
                    End If
                Catch
                End Try
            Next
            Dim added = 0
            For Each f In files
                If _jobs.Any(Function(j) String.Equals(j.Path, f, StringComparison.OrdinalIgnoreCase) AndAlso j.Status = JobStatus.Waiting) Then Continue For
                Dim job As New BatchJob With {.Path = f}
                job.Item = New ListViewItem({Path.GetFileName(f), "", "", Loc.L("job.waiting"), "", "", "", ""}) With {.Tag = job, .ToolTipText = f}
                _jobs.Add(job)
                lv.Items.Add(job.Item)
                added += 1
                ProbeLater(job)
            Next
            If added = 0 AndAlso files.Count = 0 Then lblStatus.Text = Loc.L("batch.nomedia")
            UpdateTotals()
            UpdateButtons()
        End Sub

        Private Async Sub ProbeLater(job As BatchJob)
            If Not AppState.Tools.IsAvailable Then Return
            Try
                job.Info = Await AppState.Tools.ProbeAsync(job.Path, CancellationToken.None)
                ' Υπότιτλοι δίπλα στο βίντεο με το ίδιο όνομα (ταινία.srt, ταινία.el.srt): μπαίνουν αυτόματα.
                If job.ExternalSubs.Count = 0 AndAlso job.Info.HasVideo Then
                    job.ExternalSubs.AddRange(SubtitleChoice.FindSidecars(job.Path))
                    If job.ExternalSubs.Count > 0 Then AppLog.Write("sidecar subtitles: " & String.Join(", ", job.ExternalSubs.Select(Function(x) Path.GetFileName(x.Path))))
                End If
                If job.Item.ListView Is Nothing Then Return
                job.Item.SubItems(1).Text = TimeUtil.ToDisplay(job.Info.Duration, False)
                job.Item.SubItems(SubsCol).Text = SubsCellText(job)
                job.Item.SubItems(2).Text = If(job.Info.HasVideo, job.Info.DisplayWidth.ToString() & "×" & job.Info.DisplayHeight.ToString() & " " & job.Info.VideoCodec & If(job.Info.IsHdr, " · " & job.Info.HdrLabel, ""), Loc.L("batch.audioonly") & " " & job.Info.AudioCodec)
                UpdateTotals()
            Catch ex As Exception
                If job.Status = JobStatus.Waiting Then
                    job.Status = JobStatus.Failed
                    job.ErrorText = Loc.L("job.unreadable") & " " & ex.Message
                    RefreshJob(job)
                End If
            End Try
        End Sub

        Private Sub RemoveSelected()
            For Each it As ListViewItem In lv.SelectedItems.Cast(Of ListViewItem)().ToList()
                Dim job = DirectCast(it.Tag, BatchJob)
                If job.Status = JobStatus.Running OrElse job.Status = JobStatus.Analyzing Then Continue For
                _jobs.Remove(job)
                lv.Items.Remove(it)
            Next
            UpdateTotals()
            UpdateButtons()
        End Sub

        Private Sub ClearClick(sender As Object, e As EventArgs)
            For Each job In _jobs.ToList()
                If job.Status = JobStatus.Running OrElse job.Status = JobStatus.Analyzing Then Continue For
                _jobs.Remove(job)
                lv.Items.Remove(job.Item)
            Next
            UpdateTotals()
            UpdateButtons()
        End Sub

        Private Sub BrowseOut(sender As Object, e As EventArgs)
            Using dlg As New FolderBrowserDialog With {.Description = Loc.L("batch.output"), .UseDescriptionForTitle = True}
                If txtOut.Text <> "" AndAlso Directory.Exists(txtOut.Text) Then dlg.InitialDirectory = txtOut.Text
                If dlg.ShowDialog(FindForm()) = DialogResult.OK Then
                    txtOut.Text = dlg.SelectedPath
                    AppState.Settings.OutputDir = dlg.SelectedPath
                    AppState.Settings.Save()
                End If
            End Using
        End Sub

        Private Sub ShowJobDetails(sender As Object, e As EventArgs)
            If lv.SelectedItems.Count = 0 Then Return
            Dim job = DirectCast(lv.SelectedItems(0).Tag, BatchJob)
            Dim sb As New System.Text.StringBuilder()
            sb.AppendLine(job.Path)
            If job.OutputPath <> "" Then sb.AppendLine("→ " & job.OutputPath)
            sb.AppendLine()
            sb.AppendLine(StatusText(job))
            For Each n In job.Notes.Distinct()
                sb.AppendLine("• " & Loc.L(n))
            Next
            If job.ErrorText <> "" Then sb.AppendLine().AppendLine(job.ErrorText)
            If job.Status = JobStatus.Done AndAlso File.Exists(job.OutputPath) Then
                sb.AppendLine().AppendLine(Loc.L("batch.openfolder.q"))
                If MessageBox.Show(FindForm(), sb.ToString(), "Fotogramma", MessageBoxButtons.YesNo, MessageBoxIcon.Information) = DialogResult.Yes Then
                    Try
                        Process.Start("explorer.exe", "/select,""" & job.OutputPath & """")
                    Catch
                    End Try
                End If
            Else
                MessageBox.Show(FindForm(), sb.ToString(), "Fotogramma", MessageBoxButtons.OK, If(job.Status = JobStatus.Failed, MessageBoxIcon.Warning, MessageBoxIcon.Information))
            End If
        End Sub

        ' ---------------- Ζωγραφική ----------------

        Private Sub DrawHeader(sender As Object, e As DrawListViewColumnHeaderEventArgs)
            Using b As New SolidBrush(Theme.Surface2)
                e.Graphics.FillRectangle(b, e.Bounds)
            End Using
            Using p As New Pen(Theme.Border)
                e.Graphics.DrawLine(p, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4)
            End Using
            TextRenderer.DrawText(e.Graphics, e.Header.Text, lv.Font, Rectangle.Inflate(e.Bounds, -6, 0), Theme.Fore,
                                  TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.EndEllipsis)
        End Sub

        Private Sub DrawSubItem(sender As Object, e As DrawListViewSubItemEventArgs)
            Dim job = TryCast(e.Item.Tag, BatchJob)
            Dim selected = e.Item.Selected
            Dim bg = If(selected, Theme.Surface2, Theme.Surface)
            Using b As New SolidBrush(bg)
                e.Graphics.FillRectangle(b, e.Bounds)
            End Using
            If e.ColumnIndex = 4 AndAlso job IsNot Nothing Then
                ' Μπάρα αριστερά, ποσοστό δεξιά (να μη σκεπάζεται το κείμενο).
                Dim textW = 44
                Dim r As New Rectangle(e.Bounds.X + 5, e.Bounds.Y + e.Bounds.Height \ 2 - 4, Math.Max(10, e.Bounds.Width - textW - 10), 8)
                Using b As New SolidBrush(Theme.Back)
                    e.Graphics.FillRectangle(b, r)
                End Using
                Dim w = CInt(r.Width * Math.Max(0, Math.Min(1, job.Progress)))
                If w > 0 Then
                    Using b As New SolidBrush(If(job.Status = JobStatus.Failed, Theme.Danger, If(job.Status = JobStatus.Done, Theme.Success, Theme.Accent)))
                        e.Graphics.FillRectangle(b, r.X, r.Y, w, r.Height)
                    End Using
                End If
                Dim pct = If(job.Status = JobStatus.Waiting, "", (job.Progress * 100).ToString("0") & "%")
                Dim tr As New Rectangle(e.Bounds.Right - textW - 2, e.Bounds.Y, textW, e.Bounds.Height)
                TextRenderer.DrawText(e.Graphics, pct, lv.Font, tr, Theme.Fore, TextFormatFlags.Right Or TextFormatFlags.VerticalCenter)
                Return
            End If
            Dim color = Theme.Fore
            If (e.ColumnIndex = SubsCol AndAlso job?.Info IsNot Nothing AndAlso job.Info.HasVideo) OrElse
               (e.ColumnIndex = AudioCol AndAlso job?.Info IsNot Nothing AndAlso job.Info.AudioStreams.Count > 1) Then color = Theme.Highlight   ' πατιέται
            If e.ColumnIndex = 3 AndAlso job IsNot Nothing Then
                Select Case job.Status
                    Case JobStatus.Done : color = Theme.Success
                    Case JobStatus.Failed : color = Theme.Danger
                    Case JobStatus.Running, JobStatus.Analyzing : color = Theme.Highlight
                    Case JobStatus.Cancelled : color = Theme.Muted
                End Select
            End If
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, lv.Font, Rectangle.Inflate(e.Bounds, -4, 0), color,
                                  TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        End Sub

        ' ---------------- Υπότιτλοι ανά αρχείο ----------------

        Private Const SubsCol As Integer = 6

        ''' <summary>Τι δείχνει η στήλη «Υπότιτλοι»: «2 από 3 · κάψιμο: ell», ή «—» αν το αρχείο δεν έχει.</summary>
        Private Function SubsCellText(job As BatchJob) As String
            If job.Info Is Nothing Then Return ""
            Dim subs = job.AllSubs()
            If subs.Count = 0 Then Return Loc.L("subs.none")
            Dim c = job.EffectiveSubs(TryCast(cbPreset.SelectedItem, Preset))
            Dim kept = subs.Where(Function(x) c.Keep.Contains(x.Index)).Select(Function(x) If(x.Language <> "" AndAlso x.Language <> "und", x.Language, "#" & (x.KindIndex + 1).ToString())).ToList()
            Dim t = Loc.L("subs.cell", kept.Count, subs.Count) & If(kept.Count > 0, " (" & String.Join(", ", kept) & ")", "")
            Dim b = subs.FirstOrDefault(Function(x) x.Index = c.BurnIn)
            If b IsNot Nothing Then t &= " · " & Loc.L("subs.cell.burn", If(b.Language <> "" AndAlso b.Language <> "und", b.Language, "#" & (b.KindIndex + 1).ToString()))
            Return t
        End Function

        Private Sub RefreshSubsCells()
            For Each j In _jobs
                If j.Item?.ListView Is Nothing OrElse j.Item.SubItems.Count <= AudioCol Then Continue For
                Dim t = SubsCellText(j)
                If j.Item.SubItems(SubsCol).Text <> t Then j.Item.SubItems(SubsCol).Text = t
                Dim a = AudioCellText(j)
                If j.Item.SubItems(AudioCol).Text <> a Then j.Item.SubItems(AudioCol).Text = a
            Next
            ' Το επιλεγμένο αρχείο μόλις διαβάστηκε (ffprobe) ή άλλαξε preset: ανανέωση της καρτέλας.
            If _tab > 0 AndAlso (_bindPending OrElse _boundPreset IsNot TryCast(cbPreset.SelectedItem, Preset)) Then BindTrackPanels()
            If lv.SelectedItems.Count = 1 Then UpdateTabTitles(DirectCast(lv.SelectedItems(0).Tag, BatchJob))
        End Sub

        Private Const AudioCol As Integer = 7
        Private ReadOnly subsPanel As New SubtitlePanel()
        Private ReadOnly audioPanel As New AudioPanel()
        Private ReadOnly settingsHost As New Panel()
        Private btnTabGeneral, btnTabSubs, btnTabAudio As IconButton
        Private _tab As Integer
        Private _settingsBox As Control
        Private _grid As TableLayoutPanel

        ''' <summary>0 = Γενικά, 1 = Υπότιτλοι, 2 = Ήχος.</summary>
        Friend Sub ShowSettingsTab(i As Integer)
            _tab = i
            _grid.Visible = i = 0
            subsPanel.Visible = i = 1
            audioPanel.Visible = i = 2
            btnTabGeneral.Checked = i = 0 : btnTabSubs.Checked = i = 1 : btnTabAudio.Checked = i = 2
            btnTabGeneral.Invalidate() : btnTabSubs.Invalidate() : btnTabAudio.Invalidate()
            If i > 0 AndAlso lv.SelectedItems.Count = 0 AndAlso lv.Items.Count > 0 Then lv.Items(0).Selected = True
            BindTrackPanels()
            If _settingsBox IsNot Nothing Then FitSettingsBox(_settingsBox, _grid)
        End Sub

        Private _boundJob As BatchJob
        Private _boundPreset As Preset

        ''' <summary>Οι καρτέλες Υπότιτλοι/Ήχος δείχνουν το επιλεγμένο αρχείο.</summary>
        Private Sub BindTrackPanels()
            Dim job = If(lv.SelectedItems.Count = 1, DirectCast(lv.SelectedItems(0).Tag, BatchJob), Nothing)
            Dim p = TryCast(cbPreset.SelectedItem, Preset)
            UpdateTabTitles(job)
            If _tab = 0 Then Return
            If job Is _boundJob AndAlso p Is _boundPreset AndAlso _tab = _boundTab AndAlso Not _bindPending Then Return
            _boundJob = job : _boundPreset = p
            _bindPending = job IsNot Nothing AndAlso job.Info Is Nothing
            Dim editable = job IsNot Nothing AndAlso job.Status <> JobStatus.Running AndAlso job.Status <> JobStatus.Analyzing
            If _tab = 1 Then subsPanel.Bind(job, p, editable) Else audioPanel.Bind(job, p, editable)
            _boundTab = _tab
        End Sub
        Private _bindPending As Boolean
        Private _boundTab As Integer

        Private Sub UpdateTabTitles(job As BatchJob)
            If btnTabSubs Is Nothing Then Return
            Dim ns = If(job?.Info Is Nothing, -1, job.AllSubs().Count)
            Dim na = If(job?.Info Is Nothing, -1, job.Info.AudioStreams.Count)
            btnTabSubs.Text = Loc.L("batch.tab.subs") & If(ns >= 0, " (" & ns & ")", "")
            btnTabAudio.Text = Loc.L("batch.tab.audio") & If(na >= 0, " (" & na & ")", "")
        End Sub

        Private Sub TracksChanged()
            RefreshSubsCells()
            lv.Invalidate()
        End Sub

        Private Async Sub ApplySubsToAll(job As BatchJob)
            If job?.Info Is Nothing Then Return
            job.Subs = job.EffectiveSubs(TryCast(cbPreset.SelectedItem, Preset))
            Dim n = 0
            For Each o In _jobs.Where(Function(j) j IsNot job AndAlso j.Status <> JobStatus.Running AndAlso j.Status <> JobStatus.Analyzing).ToList()
                Try
                    If o.Info Is Nothing Then o.Info = Await AppState.Tools.ProbeAsync(o.Path, CancellationToken.None)
                    o.Subs = SubtitleChoice.MapTo(job.Info, job.Subs, o.Info)
                    ' Εξωτερικά αρχεία: ίδια γλώσσα στο άλλο αρχείο (τα δικά του εξωτερικά).
                    For k = 0 To o.ExternalSubs.Count - 1
                        Dim lang = o.ExternalSubs(k).Language
                        Dim id = SubtitleChoice.ExternalBase + k
                        For i2 = 0 To job.ExternalSubs.Count - 1
                            If job.ExternalSubs(i2).Language <> lang Then Continue For
                            If job.Subs.Keep.Contains(SubtitleChoice.ExternalBase + i2) AndAlso Not o.Subs.Keep.Contains(id) Then o.Subs.Keep.Add(id)
                            If job.Subs.BurnIn = SubtitleChoice.ExternalBase + i2 AndAlso o.Subs.BurnIn < 0 Then o.Subs.BurnIn = id
                        Next
                    Next
                    o.Subs.External = o.ExternalSubs
                    n += 1
                Catch
                End Try
            Next
            TracksChanged()
            lblStatus.Text = Loc.L("tracks.applied", n)
        End Sub

        Private Async Sub ApplyAudioToAll(job As BatchJob)
            If job?.Info Is Nothing OrElse job.Audio Is Nothing Then Return
            Dim n = 0
            For Each o In _jobs.Where(Function(j) j IsNot job AndAlso j.Status <> JobStatus.Running AndAlso j.Status <> JobStatus.Analyzing).ToList()
                Try
                    If o.Info Is Nothing Then o.Info = Await AppState.Tools.ProbeAsync(o.Path, CancellationToken.None)
                    o.Audio = AudioChoice.MapTo(job.Info, job.Audio, o.Info)
                    n += 1
                Catch
                End Try
            Next
            TracksChanged()
            lblStatus.Text = Loc.L("tracks.applied", n)
        End Sub

        ''' <summary>Στήλη «Ήχος»: «2 από 3 (ell, eng)».</summary>
        Private Function AudioCellText(job As BatchJob) As String
            If job.Info Is Nothing Then Return ""
            Dim a = job.Info.AudioStreams
            If a.Count = 0 Then Return Loc.L("subs.none")
            Dim p = TryCast(cbPreset.SelectedItem, Preset)
            Dim c = If(job.Audio, If(p IsNot Nothing, AudioChoice.FromPreset(job.Info, p), New AudioChoice()))
            Dim kept = c.Keep.Select(Function(i) a.FirstOrDefault(Function(x) x.Index = i)).Where(Function(x) x IsNot Nothing).
                       Select(Function(x) If(x.Language <> "" AndAlso x.Language <> "und", x.Language, "#" & (x.KindIndex + 1).ToString())).ToList()
            Return Loc.L("subs.cell", kept.Count, a.Count) & If(kept.Count > 0, " (" & String.Join(", ", kept) & ")", "")
        End Function

        ''' <summary>Πριν τη μετατροπή: εξαγωγή του υπότιτλου-κειμένου που θα καεί σε προσωρινό αρχείο.</summary>
        Private Async Function PrepareSubsAsync(job As BatchJob, p As Preset, ct As CancellationToken) As Task(Of SubtitleChoice)
            If job.Subs Is Nothing AndAlso job.ExternalSubs.Count = 0 Then Return Nothing
            Dim c = job.EffectiveSubs(p).Clone()
            Directory.CreateDirectory(AppPaths.TempDir)
            ' Εξωτερικά αρχεία: αντίγραφο UTF-8 (π.χ. ελληνικά .srt σε Windows-1253) με απλό όνομα για το ffmpeg.
            For i = 0 To c.External.Count - 1
                Dim id = SubtitleChoice.ExternalBase + i
                If Not c.Keep.Contains(id) AndAlso c.BurnIn <> id Then Continue For
                Try
                    c.External(i).PreparedPath = SubtitleUtil.PrepareForFfmpeg(c.External(i).Path, AppPaths.TempDir)
                Catch ex As Exception
                    AppLog.Write(ex, "external subtitle " & c.External(i).Path)
                    c.Keep.Remove(id)
                    If c.BurnIn = id Then c.BurnIn = -1
                End Try
            Next
            Dim ext = c.ExternalFor(c.BurnIn)
            If ext IsNot Nothing Then
                c.BurnFile = ext.PreparedPath
                Return c
            End If
            Dim s = job.Info.Subtitles.FirstOrDefault(Function(x) x.Index = c.BurnIn)
            If s Is Nothing OrElse s.IsImageSubtitle Then Return c
            c.BurnFile = Path.Combine(AppPaths.TempDir, "burn_" & Guid.NewGuid().ToString("N").Substring(0, 10) & SubtitleTracks.ExtractExtension(s))
            Dim r = Await FfmpegRunner.CaptureAsync(AppState.Tools.FfmpegPath, SubtitleTracks.ExtractArgs(job.Info, s, c.BurnFile), ct, 300000)
            If r.ExitCode <> 0 OrElse Not File.Exists(c.BurnFile) Then
                AppLog.Write("subtitle extract failed: " & r.StdErr)
                c.BurnFile = ""
            End If
            Return c
        End Function

        Private Shared Sub CleanupSubs(c As SubtitleChoice)
            If c Is Nothing Then Return
            For Each f In c.External.Select(Function(x) x.PreparedPath).Concat({c.BurnFile}).Where(Function(x) x <> "").Distinct()
                Try
                    If f.StartsWith(AppPaths.TempDir, StringComparison.OrdinalIgnoreCase) Then File.Delete(f)
                Catch
                End Try
            Next
        End Sub

        ' ---------------- Εκτέλεση ----------------

        Private Function StatusText(job As BatchJob) As String
            Select Case job.Status
                Case JobStatus.Waiting : Return Loc.L("job.waiting")
                Case JobStatus.Analyzing : Return Loc.L("job.analyzing")
                Case JobStatus.Running : Return If(_paused, Loc.L("job.paused"), Loc.L("job.running"))
                Case JobStatus.Done : Return If(job.Notes.Contains("note.fallback") OrElse job.Notes.Contains("note.gpufailed"), Loc.L("job.done.cpu"), Loc.L("job.done"))
                Case JobStatus.Failed : Return Loc.L("job.failed")
                Case JobStatus.Cancelled : Return Loc.L("job.cancelled")
            End Select
            Return ""
        End Function

        Private Sub RefreshJob(job As BatchJob)
            If InvokeRequired Then
                BeginInvoke(Sub() RefreshJob(job))
                Return
            End If
            If job.Item.ListView Is Nothing Then Return
            job.Item.SubItems(3).Text = StatusText(job)
            job.Item.SubItems(5).Text = If(job.OutputPath <> "", Path.GetFileName(job.OutputPath), "")
            lv.Invalidate(job.Item.Bounds)
            UpdateTotals()
        End Sub

        Private Sub ShowExportMenu(anchor As Control)
            Dim cur = TryCast(cbPreset.SelectedItem, Preset)
            Dim m As New ContextMenuStrip
            If cur IsNot Nothing Then m.Items.Add(Loc.L("presets.export.this", cur.Name), Nothing, Sub() ExportPresets(FindForm(), cur))
            Dim mine = AppState.Presets.Where(Function(p) Not p.BuiltIn).Count()
            Dim all = m.Items.Add(Loc.L("presets.export.mine", mine), Nothing, Sub() ExportPresets(FindForm(), Nothing))
            all.Enabled = mine > 0
            Theme.Apply(m)
            m.Show(anchor, New Point(0, anchor.Height))
        End Sub

        Private Sub UpdateTotals()
            UpdateSourceLabels()
            RefreshSubsCells()
            Dim total = _jobs.Count
            Dim done = _jobs.Where(Function(j) j.Status = JobStatus.Done).Count()
            Dim failed = _jobs.Where(Function(j) j.Status = JobStatus.Failed).Count()
            Dim active = _jobs.Where(Function(j) j.Status = JobStatus.Running OrElse j.Status = JobStatus.Analyzing OrElse (_running AndAlso j.Status = JobStatus.Waiting) OrElse j.Status = JobStatus.Done).ToList()
            If _running AndAlso active.Count > 0 Then
                Dim weights = active.Select(Function(j) Math.Max(1.0, If(j.Info?.Duration, 1.0))).ToList()
                Dim sumW = weights.Sum()
                Dim sumP = active.Select(Function(j, i) weights(i) * If(j.Status = JobStatus.Done, 1.0, j.Progress)).Sum()
                pbTotal.Value = CInt(Math.Max(0, Math.Min(1000, sumP / sumW * 1000)))
            ElseIf Not _running Then
                pbTotal.Value = If(total > 0 AndAlso done + failed = total, 1000, 0)
            End If
            Dim totalDur = _jobs.Where(Function(j) j.Info IsNot Nothing).Sum(Function(j) j.Info.Duration)
            lblStatus.Text = Loc.L("batch.summary", total, done, failed, TimeUtil.ToDisplay(totalDur, False)) & If(_paused, "  —  " & Loc.L("job.paused"), "")
        End Sub

        Private Sub UpdateButtons()
            btnStart.Enabled = Not _running AndAlso _jobs.Any(Function(j) j.Status = JobStatus.Waiting OrElse j.Status = JobStatus.Failed OrElse j.Status = JobStatus.Cancelled)
            btnPause.Enabled = _running
            btnPause.Text = If(_paused, Loc.L("batch.resume"), Loc.L("batch.pause"))
            btnCancel.Enabled = _running
            btnClear.Enabled = _jobs.Count > 0
            btnRemove.Enabled = _jobs.Count > 0
            cbPreset.Enabled = Not _running
            numParallel.Enabled = Not _running
        End Sub

        Private Async Sub StartClick(sender As Object, e As EventArgs)
            If _running Then Return
            If Not AppState.Tools.IsAvailable Then
                AppState.ShowError(FindForm(), Loc.L("err.noffmpeg"))
                Return
            End If
            Dim preset = EffectivePreset()
            If preset Is Nothing Then Return
            Dim errs = preset.Validate()
            If errs.Count > 0 Then
                AppState.ShowError(FindForm(), String.Join(Environment.NewLine, errs.Select(Function(k) "• " & Loc.L(k))))
                Return
            End If
            Dim outDir = txtOut.Text.Trim()
            If outDir <> "" Then
                Try
                    Directory.CreateDirectory(outDir)
                Catch ex As Exception
                    AppState.ShowError(FindForm(), Loc.L("err.outdir") & Environment.NewLine & ex.Message)
                    Return
                End Try
            End If
            AppState.Settings.OutputDir = outDir
            AppState.Settings.Save()

            ' Ξαναδοκιμάζουμε όσα απέτυχαν ή ακυρώθηκαν.
            For Each j In _jobs.Where(Function(x) x.Status = JobStatus.Failed OrElse x.Status = JobStatus.Cancelled)
                If j.Info Is Nothing AndAlso Not File.Exists(j.Path) Then Continue For
                j.Status = JobStatus.Waiting : j.Progress = 0 : j.ErrorText = "" : j.Notes.Clear() : j.OutputPath = ""
                RefreshJob(j)
            Next

            _running = True : _paused = False : _pauseGate.Set()
            _cts = New CancellationTokenSource()
            AppState.BusyCount += 1
            UpdateButtons()
            Dim reserved As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim parallel = CInt(numParallel.Value)
            Dim sem As New SemaphoreSlim(parallel)
            Dim tasks As New List(Of Task)
            Try
                For Each job In _jobs.Where(Function(j) j.Status = JobStatus.Waiting).ToList()
                    Await sem.WaitAsync()
                    If _cts.IsCancellationRequested Then
                        sem.Release()
                        Exit For
                    End If
                    Try
                        Await Task.Run(Sub() _pauseGate.Wait(_cts.Token))
                    Catch ex As OperationCanceledException
                    End Try
                    If _cts.IsCancellationRequested Then
                        sem.Release()
                        Exit For
                    End If
                    Dim j = job
                    tasks.Add(RunJobAsync(j, preset, outDir, reserved, _cts.Token).ContinueWith(Sub(t) sem.Release()))
                Next
                Await Task.WhenAll(tasks)
            Finally
                For Each j In _jobs.Where(Function(x) x.Status = JobStatus.Waiting AndAlso _cts.IsCancellationRequested)
                    j.Status = JobStatus.Cancelled
                    RefreshJob(j)
                Next
                _running = False : _paused = False : _pauseGate.Set()
                AppState.BusyCount -= 1
                _cts.Dispose() : _cts = Nothing
                UpdateButtons()
                UpdateTotals()
            End Try
            Dim done = _jobs.Where(Function(j) j.Status = JobStatus.Done).Count()
            Dim failed = _jobs.Where(Function(j) j.Status = JobStatus.Failed).Count()
            RaiseEvent Finished(Me, Loc.L("batch.finished", done, failed))
        End Sub

        Private Async Function RunJobAsync(job As BatchJob, preset As Preset, outDir As String, reserved As HashSet(Of String), ct As CancellationToken) As Task
            Try
                job.Status = JobStatus.Analyzing
                RefreshJob(job)
                If job.Info Is Nothing Then job.Info = Await AppState.Tools.ProbeAsync(job.Path, ct)
                Dim p = preset
                If Not job.Info.HasVideo AndAlso Not p.IsAudioOnly Then
                    job.Notes.Add("note.novideo")
                End If
                If (p.IsAudioOnly OrElse Not job.Info.HasVideo) AndAlso Not job.Info.HasAudio Then
                    Throw New InvalidDataException(Loc.L("err.noaudio"))
                End If
                Dim crop = ""
                If p.AutoCrop AndAlso job.Info.HasVideo AndAlso p.VideoCodec <> VideoCodecKind.Copy AndAlso Not p.IsAudioOnly Then
                    crop = Await AppState.Tools.DetectCropAsync(job.Info, ct)
                    If crop <> "" Then job.Notes.Add("note.cropped")
                End If
                Dim ext = p.Container
                If p.IsAudioOnly = False AndAlso Not job.Info.HasVideo AndAlso (ext = "mp4" OrElse ext = "mov") Then ext = "m4a"
                SyncLock reserved
                    job.OutputPath = OutputNaming.UniquePath(job.Path, outDir, AppState.Settings.OutputSuffix, ext, reserved)
                    reserved.Add(job.OutputPath)
                End SyncLock
                Dim subs = Await PrepareSubsAsync(job, p, ct)
                Dim build = ConvertArgs.Build(job.Info, p, job.OutputPath, AppState.AvailableEncoders, crop, subs, job.Audio)
                job.Notes.AddRange(build.Notes)
                job.Status = JobStatus.Running
                RefreshJob(job)

                Dim result = Await RunFfmpegAsync(job, build.Args, ct)
                If Not result.Success AndAlso Not result.Cancelled AndAlso build.UsedHardware <> HardwareKind.Cpu Then
                    ' Η κάρτα γραφικών υπάρχει αλλά δεν δέχτηκε τις ρυθμίσεις (π.χ. 10-bit σε παλιά κάρτα): ξανά με CPU.
                    Dim cpu = p.Clone()
                    cpu.Hardware = HardwareKind.Cpu
                    build = ConvertArgs.Build(job.Info, cpu, job.OutputPath, AppState.AvailableEncoders, crop, subs, job.Audio)
                    job.Notes.Add("note.gpufailed")
                    job.Progress = 0
                    RefreshJob(job)
                    result = Await RunFfmpegAsync(job, build.Args, ct)
                End If
                If Not result.Success AndAlso Not result.Cancelled AndAlso build.Notes.Contains("note.dv.kept") Then
                    ' Το ffmpeg δεν δέχτηκε το Dolby Vision (π.χ. παλιά έκδοση): ξανά κρατώντας μόνο το HDR.
                    Dim noDv = p.Clone()
                    noDv.KeepDolbyVision = False
                    build = ConvertArgs.Build(job.Info, noDv, job.OutputPath, AppState.AvailableEncoders, crop, subs, job.Audio)
                    job.Notes.Remove("note.dv.kept")
                    job.Notes.Add("note.dv.failed")
                    job.Progress = 0
                    RefreshJob(job)
                    result = Await RunFfmpegAsync(job, build.Args, ct)
                End If
                CleanupSubs(subs)
                If result.Cancelled Then
                    job.Status = JobStatus.Cancelled
                    TryDelete(job.OutputPath)
                ElseIf result.Success Then
                    job.Status = JobStatus.Done
                    job.Progress = 1
                Else
                    job.Status = JobStatus.Failed
                    job.ErrorText = FfmpegRunner.ShortError(result.ErrorText)
                    TryDelete(job.OutputPath)
                End If
            Catch ex As OperationCanceledException
                job.Status = JobStatus.Cancelled
                TryDelete(job.OutputPath)
            Catch ex As Exception
                job.Status = JobStatus.Failed
                job.ErrorText = ex.Message
                TryDelete(job.OutputPath)
            End Try
            RefreshJob(job)
        End Function

        Private Async Function RunFfmpegAsync(job As BatchJob, args As List(Of String), ct As CancellationToken) As Task(Of RunResult)
            Dim runner As New FfmpegRunner()
            job.Runner = runner
            If _paused Then runner.Pause() ' εφαρμόζεται μόλις ξεκινήσει η διεργασία
            Dim lastRefresh = DateTime.MinValue
            Try
                Return Await runner.RunAsync(AppState.Tools.FfmpegPath, args, job.Info.Duration,
                    Sub(pi)
                        job.Progress = pi.Fraction
                        If (DateTime.UtcNow - lastRefresh).TotalMilliseconds > 250 Then
                            lastRefresh = DateTime.UtcNow
                            RefreshJob(job)
                        End If
                    End Sub, ct)
            Finally
                job.Runner = Nothing
            End Try
        End Function

        Private Shared Sub TryDelete(path As String)
            Try
                If path <> "" AndAlso File.Exists(path) Then File.Delete(path)
            Catch
            End Try
        End Sub

        Private Sub PauseClick(sender As Object, e As EventArgs)
            If Not _running Then Return
            _paused = Not _paused
            If _paused Then _pauseGate.Reset() Else _pauseGate.Set()
            For Each j In _jobs.Where(Function(x) x.Runner IsNot Nothing)
                If _paused Then j.Runner.Pause() Else j.Runner.Resume()
                RefreshJob(j)
            Next
            UpdateButtons()
            UpdateTotals()
        End Sub

        Private Sub CancelClick(sender As Object, e As EventArgs)
            If Not _running OrElse _cts Is Nothing Then Return
            If Not AppState.Confirm(FindForm(), Loc.L("batch.cancel.confirm")) Then Return
            For Each j In _jobs.Where(Function(x) x.Runner IsNot Nothing)
                j.Runner.Resume()
            Next
            _pauseGate.Set()
            _cts.Cancel()
        End Sub

        Public Sub CancelAll()
            If _cts IsNot Nothing Then
                For Each j In _jobs.Where(Function(x) x.Runner IsNot Nothing)
                    j.Runner.Resume()
                Next
                _pauseGate.Set()
                _cts.Cancel()
            End If
        End Sub
    End Class

End Namespace
