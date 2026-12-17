Option Strict On
Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Windows.Forms
Imports Fotogramma.Core
Imports Vlc = LibVLCSharp.Shared

Namespace UI

    ''' <summary>
    ''' Ο Editor: βιβλιοθήκη αρχείων, προεπισκόπηση, Inspector και γραμμή χρόνου πολλών καναλιών.
    ''' </summary>
    Public Class EditorPanel
        Inherits UserControl

        ' ---------- έργο ----------
        Private _project As Project = Project.CreateDefault()
        Private ReadOnly _history As New EditHistory
        Private _revision As Integer
        Private _savedRevision As Integer
        Private _projectPath As String = ""
        Private _lastKey As String = ""
        Private _lastKeyTime As DateTime
        Private ReadOnly _media As New Dictionary(Of String, MediaInfo)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _cache As New MediaCache

        ' ---------- controls ----------
        Private ReadOnly timeline As New TimelineControl With {.Dock = DockStyle.Fill}
        Private ReadOnly inspector As New Inspector With {.Dock = DockStyle.Fill}
        Private ReadOnly mediaList As New ListView With {.View = View.Details, .FullRowSelect = True, .HeaderStyle = ColumnHeaderStyle.None,
                                                         .Dock = DockStyle.Fill, .BorderStyle = BorderStyle.None, .MultiSelect = True, .AllowDrop = True,
                                                         .ShowItemToolTips = True}
        Private ReadOnly videoHost As New Panel With {.Dock = DockStyle.Fill, .BackColor = Color.Black, .Tag = "keepcolor"}
        Private ReadOnly cover As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Color.Gray,
                                                  .BackColor = Color.Black, .Tag = "keepcolor", .AllowDrop = True}
        Private _videoView As LibVLCSharp.WinForms.VideoView
        ' Οθόνη «Πρόγραμμα»: το τελικό αποτέλεσμα της γραμμής χρόνου (καρέ σε παύση, ζωντανή ροή στην αναπαραγωγή).
        Private ReadOnly progHost As New Panel With {.Dock = DockStyle.Fill, .BackColor = Color.Black, .Tag = "keepcolor"}
        Private ReadOnly progPic As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.Black, .Tag = "keepcolor", .Visible = False}
        Private ReadOnly progCover As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Color.Gray,
                                                      .BackColor = Color.Black, .Tag = "keepcolor"}
        Private ReadOnly lblProgState As New Label With {.AutoSize = True, .Margin = New Padding(8, 4, 4, 2), .Tag = "keepcolor"}
        Private _progView As LibVLCSharp.WinForms.VideoView
        Private ReadOnly lblTime As New Label With {.AutoSize = True, .Font = New Font("Consolas", 14.0F, FontStyle.Regular), .Margin = New Padding(8, 7, 2, 0)}
        Private ReadOnly lblTotal As New Label With {.AutoSize = True, .Font = New Font("Consolas", 9.5F, FontStyle.Regular), .Margin = New Padding(0, 13, 6, 0), .Tag = "muted"}
        Private ReadOnly cbPreset As ComboBox = Combo(260)
        Private ReadOnly pb As New ProgressBar With {.Width = 220, .Height = 14, .Maximum = 1000, .Margin = New Padding(6, 8, 6, 4), .Visible = False}
        Private ReadOnly lblStatus As New Label With {.AutoSize = True, .Margin = New Padding(6, 7, 6, 4), .Tag = "muted"}
        Private ReadOnly tip As New ToolTip With {.InitialDelay = 400}
        Private btnPlay, btnUndo, btnRedo, btnLink, btnSnap, btnCancel, btnExport As IconButton
        Private ReadOnly exportMenu As New ContextMenuStrip
        Private miFast As ToolStripMenuItem

        ' ---------- αναπαραγωγή ----------
        Private _libVlc As Vlc.LibVLC
        Private _player As Vlc.MediaPlayer
        Private _vlcMedia As Vlc.Media
        Private _vlcFailed As Boolean
        Private _loadedPath As String = ""
        Private _pendingSeekMs As Long = -1
        Private _pauseWhenPlaying As Boolean
        Private _muteAfterLoad As Boolean
        Private _playing As Boolean
        Private _playClip As TimelineClip
        Private ReadOnly _clock As New Stopwatch
        Private _clockBase As Double
        ' ---------- ζωντανή προεπισκόπηση (Πρόγραμμα) ----------
        Private _progPlayer As Vlc.MediaPlayer
        Private _liveProc As Process
        Private _liveInput As Vlc.StreamMediaInput
        Private _liveMedia As Vlc.Media
        Private _live As Boolean
        Private _liveFrom As Double
        Private ReadOnly frameTimer As New System.Windows.Forms.Timer With {.Interval = 110}
        Private _frameCts As CancellationTokenSource
        Private _frameReq As Integer
        Private _pvProject As Project
        Private _pvRevision As Integer = -1
        Private _tempPreset As Preset
        Private ReadOnly tmr As New System.Windows.Forms.Timer With {.Interval = 40}

        ' ---------- εργασίες ----------
        Private _cts As CancellationTokenSource
        Private _busy As Boolean
        Private _lastCancelled As Boolean
        Private _loadingPresets As Boolean
        Private ReadOnly _presetsHandler As EventHandler

        Public Event Finished As EventHandler(Of String)
        Public Event TitleChanged As EventHandler

        Public ReadOnly Property IsBusy As Boolean
            Get
                Return _busy
            End Get
        End Property

        Public ReadOnly Property IsDirty As Boolean
            Get
                Return _revision <> _savedRevision AndAlso _project.AllClips.Any()
            End Get
        End Property

        Public ReadOnly Property DocumentTitle As String
            Get
                Dim n = If(_projectPath = "", Loc.L("ed.untitled"), Path.GetFileNameWithoutExtension(_projectPath))
                Return n & If(IsDirty, " *", "")
            End Get
        End Property

        Public Sub New()
            Dock = DockStyle.Fill
            AllowDrop = True

            ' ===== Πάνω εργαλειοθήκη =====
            btnUndo = IconBtn(Icons.Undo, Loc.L("ed.tb.undo"), Sub() DoUndo(), tip)
            btnRedo = IconBtn(Icons.Redo, Loc.L("ed.tb.redo"), Sub() DoRedo(), tip)
            Dim left = Flow(
                IconBtn(Icons.NewDoc, Loc.L("ed.tb.new"), Sub() NewProject(), tip),
                IconBtn(Icons.OpenFile, Loc.L("ed.tb.open"), Sub() OpenProject(), tip),
                IconBtn(Icons.Save, Loc.L("ed.tb.save"), Sub() SaveProject(False), tip),
                Sep(),
                Btn(Loc.L("ed.tb.import"), Sub() ImportMedia(), False, tip, Loc.L("ed.tb.import.tip"), Icons.Import),
                Sep(), btnUndo, btnRedo)
            left.WrapContents = False
            btnExport = DirectCast(Btn(Loc.L("ed.tb.export"), Sub() exportMenu.Show(btnExport, New Point(0, btnExport.Height)), True, tip, Loc.L("ed.tb.export.tip"), Icons.Export), IconButton)
            Dim right As New FlowLayoutPanel With {.FlowDirection = FlowDirection.RightToLeft, .AutoSize = True, .WrapContents = False, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
            right.Controls.AddRange(New Control() {btnExport,
                                                   IconBtn(Icons.Add, Loc.L("ed.preset.new"), Sub() NewExportPreset(), tip),
                                                   IconBtn(Icons.Edit, Loc.L("ed.preset.edit"), Sub() EditExportPreset(), tip),
                                                   cbPreset, Lbl(Loc.L("ed.preset"), True)})
            Dim topBar As New TableLayoutPanel With {.Dock = DockStyle.Top, .ColumnCount = 2, .AutoSize = True, .Padding = New Padding(6, 4, 6, 4)}
            topBar.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
            topBar.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
            topBar.Controls.Add(left, 0, 0)
            topBar.Controls.Add(right, 1, 0)

            exportMenu.Items.Add(Loc.L("ed.ex.video"), Nothing, Sub() ExportVideo(False))
            miFast = New ToolStripMenuItem(Loc.L("ed.ex.fast"), Nothing, Sub() ExportVideo(True))
            exportMenu.Items.Add(miFast)
            exportMenu.Items.Add(Loc.L("ed.ex.audio"), Nothing, Sub() ExportAudio())
            exportMenu.Items.Add(New ToolStripSeparator())
            exportMenu.Items.Add(Loc.L("ed.ex.frame"), Nothing, Sub() ExportFrame())
            exportMenu.Items.Add(Loc.L("ed.ex.gif"), Nothing, Sub() ExportGif())
            AddHandler exportMenu.Opening, Sub() miFast.Enabled = TimelineRenderer.CanFastExport(_project)

            ' ===== Βιβλιοθήκη =====
            mediaList.Columns.Add("", 140)
            mediaList.Columns.Add("", 60, HorizontalAlignment.Right)
            AddHandler mediaList.ItemDrag, Sub(s, e)
                                               Dim paths = mediaList.SelectedItems.Cast(Of ListViewItem)().Select(Function(i) CStr(i.Tag)).ToArray()
                                               If paths.Length > 0 Then mediaList.DoDragDrop(New DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy)
                                           End Sub
            AddHandler mediaList.DoubleClick, Sub()
                                                  Dim paths = mediaList.SelectedItems.Cast(Of ListViewItem)().Select(Function(i) CStr(i.Tag)).ToList()
                                                  If paths.Count > 0 Then AddFiles(paths)
                                              End Sub
            AddHandler mediaList.ClientSizeChanged, Sub()
                                                        If mediaList.Columns.Count = 2 Then mediaList.Columns(0).Width = Math.Max(60, mediaList.ClientSize.Width - mediaList.Columns(1).Width - 4)
                                                    End Sub
            AddHandler mediaList.DragEnter, AddressOf OnDragEnterFiles
            AddHandler mediaList.DragDrop, Sub(s, e)
                                               Dim files = TryCast(e.Data?.GetData(DataFormats.FileDrop), String())
                                               If files IsNot Nothing Then ImportToBin(files)
                                           End Sub
            Dim binHeader = Lbl(Loc.L("ed.bin"))
            binHeader.Font = New Font("Segoe UI Semibold", 10.0F)
            binHeader.Margin = New Padding(8, 8, 4, 4)
            Dim binHint = Lbl(Loc.L("ed.bin.hint"), True)
            binHint.MaximumSize = New Size(190, 0)
            binHint.Margin = New Padding(8, 4, 4, 8)
            Dim bin As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3}
            bin.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            bin.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            bin.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            bin.Controls.Add(binHeader, 0, 0)
            bin.Controls.Add(mediaList, 0, 1)
            bin.Controls.Add(binHint, 0, 2)

            ' ===== Προεπισκόπηση =====
            cover.Text = Loc.L("ed.drop")
            videoHost.Controls.Add(cover)
            AddHandler cover.DragEnter, AddressOf OnDragEnterFiles
            AddHandler cover.DragDrop, AddressOf OnDropFiles
            btnPlay = IconBtn(Icons.Play, Loc.L("ed.tip.play"), Sub() TogglePlay(), tip, 18)
            btnPlay.Size = New Size(46, 38)
            Dim transport = Flow(
                IconBtn(Icons.Previous, Loc.L("ed.tp.start"), Sub() SeekTo(0), tip),
                IconBtn(Icons.ChevronLeft, Loc.L("ed.tp.prevedit"), Sub() JumpEdit(-1), tip),
                IconBtn(Icons.ChevronLeft, Loc.L("ed.tp.prevframe"), Sub() StepFrame(-1), tip, 11),
                btnPlay,
                IconBtn(Icons.ChevronRight, Loc.L("ed.tp.nextframe"), Sub() StepFrame(1), tip, 11),
                IconBtn(Icons.ChevronRight, Loc.L("ed.tp.nextedit"), Sub() JumpEdit(1), tip),
                IconBtn(Icons.Next, Loc.L("ed.tp.end"), Sub() SeekTo(_project.Duration), tip),
                lblTime, lblTotal)
            ' Σε στενό παράθυρο ο χρόνος πάει στη δεύτερη γραμμή αντί να κόβεται.
            transport.WrapContents = True
            transport.Padding = New Padding(4, 4, 4, 2)
            progHost.Controls.Add(progPic)
            progHost.Controls.Add(progCover)
            progCover.BringToFront()
            progCover.Text = Loc.L("ed.pg.empty")
            Dim monitors As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 2, .Margin = New Padding(0)}
            monitors.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
            monitors.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
            monitors.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            monitors.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            Dim srcTitle = Lbl(Loc.L("ed.mon.source"), True)
            srcTitle.Margin = New Padding(8, 4, 4, 2)
            tip.SetToolTip(srcTitle, Loc.L("ed.mon.source.tip"))
            Dim progTitle = Flow(Lbl(Loc.L("ed.mon.program")), lblProgState)
            progTitle.WrapContents = False
            progTitle.Margin = New Padding(0)
            tip.SetToolTip(progTitle, Loc.L("ed.mon.program.tip"))
            videoHost.Margin = New Padding(0, 0, 2, 0)
            progHost.Margin = New Padding(2, 0, 0, 0)
            monitors.Controls.Add(srcTitle, 0, 0)
            monitors.Controls.Add(progTitle, 1, 0)
            monitors.Controls.Add(videoHost, 0, 1)
            monitors.Controls.Add(progHost, 1, 1)
            AddHandler progHost.Resize, Sub() If Not _playing Then RequestProgramFrame()
            Dim previewArea As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2}
            previewArea.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            previewArea.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            previewArea.Controls.Add(monitors, 0, 0)
            previewArea.Controls.Add(transport, 0, 1)

            ' ===== Γραμμή χρόνου =====
            btnLink = IconBtn(Icons.Unlink, Loc.L("ed.tl.unlink"), Sub() DoToggleLink(), tip)
            btnSnap = IconBtn(Icons.Pin, Loc.L("ed.tl.snap"), Sub() ToggleSnap(), tip, 14)
            btnSnap.Checked = True
            Dim tlBar = Flow(
                IconBtn(Icons.Cut, Loc.L("ed.tl.split"), Sub() DoSplit(), tip),
                IconBtn(Icons.TrimStart, Loc.L("ed.tl.trimstart"), Sub() DoTrimStart(), tip, 15),
                IconBtn(Icons.TrimEnd, Loc.L("ed.tl.trimend"), Sub() DoTrimEnd(), tip, 15),
                IconBtn(Icons.Delete, Loc.L("ed.tl.delete"), Sub() DoDelete(False), tip),
                IconBtn(Icons.RippleDelete, Loc.L("ed.tl.ripple"), Sub() DoDelete(True), tip),
                Sep(),
                btnLink,
                IconBtn(Icons.Crossfade, Loc.L("ed.tl.crossfade"), Sub() DoCrossfade(), tip),
                IconBtn(Icons.Font, Loc.L("ed.tl.text"), Sub() DoAddText(), tip),
                Sep(),
                TrackBtn("V", Loc.L("ed.tl.addvideo"), TrackKind.Video),
                TrackBtn("A", Loc.L("ed.tl.addaudio"), TrackKind.Audio),
                Sep(),
                IconBtn(Icons.Range, Loc.L("ed.tl.rangein"), Sub() SetRange(True), tip, 14),
                IconBtn(Icons.Range, Loc.L("ed.tl.rangeout"), Sub() SetRange(False), tip, 14),
                Sep(),
                btnSnap,
                IconBtn(Icons.ZoomOut, Loc.L("ed.tl.zoomout"), Sub() timeline.ZoomBy(0.8), tip),
                IconBtn(Icons.ZoomIn, Loc.L("ed.tl.zoomin"), Sub() timeline.ZoomBy(1.25), tip),
                IconBtn(Icons.FitPage, Loc.L("ed.tl.fit"), Sub() timeline.ZoomToFit(), tip))
            tlBar.WrapContents = False
            tlBar.Padding = New Padding(4, 2, 4, 2)
            Dim tlArea As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2}
            tlArea.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            tlArea.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            tlArea.Controls.Add(tlBar, 0, 0)
            tlArea.Controls.Add(timeline, 0, 1)
            timeline.Project = _project
            timeline.Cache = _cache

            ' ===== Διάταξη =====
            Dim splitRight As New SplitContainer With {.Dock = DockStyle.Fill, .FixedPanel = FixedPanel.Panel2, .SplitterWidth = 5}
            splitRight.Panel1.Controls.Add(previewArea)
            splitRight.Panel2.Controls.Add(inspector)
            Dim splitLeft As New SplitContainer With {.Dock = DockStyle.Fill, .FixedPanel = FixedPanel.Panel1, .SplitterWidth = 5}
            splitLeft.Panel1.Controls.Add(bin)
            splitLeft.Panel2.Controls.Add(splitRight)
            Dim splitMain As New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Horizontal, .FixedPanel = FixedPanel.Panel2, .SplitterWidth = 5}
            splitMain.Panel1.Controls.Add(splitLeft)
            splitMain.Panel2.Controls.Add(tlArea)
            AddHandler HandleCreated, Sub()
                                          Try
                                              splitMain.Panel2MinSize = 200
                                              splitMain.SplitterDistance = Math.Max(250, splitMain.Height - 330)
                                              splitLeft.SplitterDistance = 200
                                              splitRight.Panel2MinSize = 280
                                              splitRight.SplitterDistance = Math.Max(300, splitRight.Width - 340)
                                          Catch
                                          End Try
                                      End Sub

            btnCancel = IconBtn(Icons.Cancel, Loc.L("common.cancel"), Sub() _cts?.Cancel(), tip, 12)
            btnCancel.Visible = False
            Dim statusBar = Flow(pb, btnCancel, lblStatus)
            statusBar.WrapContents = False
            statusBar.Dock = DockStyle.Bottom

            Controls.Add(splitMain)
            Controls.Add(statusBar)
            Controls.Add(topBar)

            ' ===== Συμβάντα =====
            AddHandler timeline.Seek, Sub(s, t) SeekTo(t)
            AddHandler timeline.SelectionChanged, Sub() SelectionChanged()
            AddHandler timeline.BeforeEdit, Sub() BeginEdit()
            AddHandler timeline.AfterEdit, Sub(s, e)
                                               If TypeOf e Is EditDoneEventArgs AndAlso DirectCast(e, EditDoneEventArgs).NoChange Then
                                                   _history.DiscardLast()
                                               Else
                                                   EndEdit(True)
                                               End If
                                           End Sub
            AddHandler timeline.ClipMenuRequested, AddressOf ShowClipMenu
            AddHandler timeline.HeaderMenuRequested, AddressOf ShowHeaderMenu
            AddHandler timeline.FilesDropped, Sub(s, d) AddFiles(d.Paths, d.Time, d.Track)
            AddHandler inspector.Changing, Sub(s, key) BeginEdit(key)
            AddHandler inspector.Changed, Sub() EndEdit(False)
            AddHandler inspector.AutoCropRequested, AddressOf AutoCrop
            AddHandler _cache.Updated, Sub()
                                           If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub() timeline.Invalidate())
                                       End Sub
            AddHandler tmr.Tick, AddressOf OnTick
            AddHandler frameTimer.Tick, Sub()
                                            frameTimer.Stop()
                                            RenderProgramFrame()
                                        End Sub
            AddHandler DragEnter, AddressOf OnDragEnterFiles
            AddHandler DragDrop, AddressOf OnDropFiles
            AddHandler cbPreset.SelectedIndexChanged, Sub()
                                                          If _loadingPresets Then Return
                                                          Dim p = TryCast(cbPreset.SelectedItem, Preset)
                                                          If p IsNot Nothing Then tip.SetToolTip(cbPreset, BatchPanel.Describe(p))
                                                          If p IsNot Nothing AndAlso p IsNot _tempPreset Then AppState.Settings.LastPreset = p.Name
                                                      End Sub
            _presetsHandler = Sub(s, e) If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub() LoadPresets()) Else If Not IsDisposed Then LoadPresets()
            AddHandler AppState.PresetsChanged, _presetsHandler
            LoadPresets()
            inspector.ShowFor(_project, Nothing)
            UpdateUi()
            tmr.Start()
        End Sub

        Private Function Sep() As Control
            Return New Panel With {.Width = 1, .Height = 26, .Margin = New Padding(6, 4, 6, 4), .BackColor = Theme.Border, .Tag = "keepcolor"}
        End Function

        Private Function TrackBtn(letter As String, tipText As String, kind As TrackKind) As IconButton
            Dim b = DirectCast(Btn(letter, Sub() AddTrack(kind), False, tip, tipText, Icons.Add), IconButton)
            b.GlyphSize = 11
            Return b
        End Function

        Private Sub LoadPresets()
            _loadingPresets = True
            Dim currentObj = TryCast(cbPreset.SelectedItem, Preset)
            Dim current = currentObj?.Name
            cbPreset.Items.Clear()
            If _tempPreset IsNot Nothing Then cbPreset.Items.Add(_tempPreset)
            For Each p In AppState.Presets.Where(Function(x) x.VideoCodec <> VideoCodecKind.Copy)
                cbPreset.Items.Add(p)
            Next
            Dim name = If(current, AppState.Settings.LastPreset)
            Dim idx = -1
            For i = 0 To cbPreset.Items.Count - 1
                If String.Equals(DirectCast(cbPreset.Items(i), Preset).Name, name, StringComparison.OrdinalIgnoreCase) Then idx = i
            Next
            cbPreset.SelectedIndex = If(idx >= 0, idx, If(cbPreset.Items.Count > 0, 0, -1))
            _loadingPresets = False
            Dim sel = TryCast(cbPreset.SelectedItem, Preset)
            If sel IsNot Nothing Then tip.SetToolTip(cbPreset, BatchPanel.Describe(sel))
        End Sub

        ' ================= Ιστορικό / αλλαγές =================

        Private Sub BeginEdit(Optional key As String = "")
            If key <> "" AndAlso key = _lastKey AndAlso (DateTime.UtcNow - _lastKeyTime).TotalSeconds < 1.5 Then
                _lastKeyTime = DateTime.UtcNow
                Return
            End If
            _lastKey = key : _lastKeyTime = DateTime.UtcNow
            _history.Push(_project)
        End Sub

        Private Sub EndEdit(rebuildInspector As Boolean)
            _revision += 1
            timeline.Project = _project
            timeline.Invalidate()
            If rebuildInspector Then inspector.ShowFor(_project, timeline.Selection.ToList())
            UpdateUi()
            If _playing Then
                If _live Then StartAt(timeline.Playhead)
            Else
                ShowFrameAt(timeline.Playhead)
            End If
        End Sub

        ''' <summary>Μια ολοκληρωμένη ενέργεια: ιστορικό, αλλαγή, ανανέωση.</summary>
        Private Sub Apply(action As Func(Of Boolean))
            _history.Push(_project)
            _lastKey = ""
            If action() Then
                EndEdit(True)
            Else
                _history.DiscardLast()
                Media.SystemSounds.Beep.Play()
            End If
        End Sub

        Private Sub DoUndo()
            If Not _history.CanUndo Then Return
            ReplaceProject(_history.Undo(_project))
        End Sub

        Private Sub DoRedo()
            If Not _history.CanRedo Then Return
            ReplaceProject(_history.Redo(_project))
        End Sub

        Private Sub ReplaceProject(p As Project)
            Dim ids = timeline.Selection.Select(Function(c) c.Id).ToHashSet()
            _project = p
            _lastKey = ""
            timeline.Selection.Clear()
            For Each c In _project.AllClips.Where(Function(x) ids.Contains(x.Id))
                timeline.Selection.Add(c)
            Next
            EndEdit(True)
        End Sub

        Private Sub UpdateUi()
            btnUndo.Enabled = _history.CanUndo
            btnRedo.Enabled = _history.CanRedo
            Dim sel = timeline.Selection.ToList()
            Dim canUnlink = sel.Any(Function(c) c.LinkId <> "")
            btnLink.Glyph = If(canUnlink OrElse sel.Count < 2, Icons.Unlink, Icons.Link)
            tip.SetToolTip(btnLink, If(canUnlink OrElse sel.Count < 2, Loc.L("ed.tl.unlink"), Loc.L("ed.tl.link")))
            btnLink.Invalidate()
            btnExport.Enabled = Not _busy AndAlso _project.Duration > 0
            UpdateTime()
            RaiseEvent TitleChanged(Me, EventArgs.Empty)
        End Sub

        Private Sub UpdateTime()
            Dim fps = If(_project.Fps > 0, _project.Fps, 30)
            lblTime.Text = Timecode(timeline.Playhead, fps)
            lblTotal.Text = "/ " & Timecode(_project.Duration, fps)
        End Sub

        ''' <summary>Χρονοκωδικός ΩΩ:ΛΛ:ΔΔ:ΚΚ (το τελευταίο είναι καρέ).</summary>
        Public Shared Function Timecode(t As Double, fps As Double) As String
            If t < 0 OrElse Double.IsNaN(t) Then t = 0
            Dim whole = Math.Floor(t + 0.0000001)
            Dim frame = CInt(Math.Floor((t - whole) * fps + 0.0001))
            Dim ts = TimeSpan.FromSeconds(whole)
            Return String.Format(Globalization.CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}:{3:00}", CInt(Math.Floor(ts.TotalHours)), ts.Minutes, ts.Seconds, frame)
        End Function

        Private Sub SelectionChanged()
            inspector.ShowFor(_project, timeline.Selection.ToList())
            UpdateUi()
        End Sub

        ' ================= Αρχεία =================

        Private Sub OnDragEnterFiles(sender As Object, e As DragEventArgs)
            If e.Data IsNot Nothing AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
        End Sub

        Private Sub OnDropFiles(sender As Object, e As DragEventArgs)
            Dim files = TryCast(e.Data?.GetData(DataFormats.FileDrop), String())
            If files IsNot Nothing Then AddFiles(files)
        End Sub

        Private Sub ImportMedia()
            Using dlg As New OpenFileDialog With {.Multiselect = True, .Filter = Loc.L("filter.media"), .Title = Loc.L("ed.tb.import")}
                If AppState.Settings.LastFolder <> "" AndAlso Directory.Exists(AppState.Settings.LastFolder) Then dlg.InitialDirectory = AppState.Settings.LastFolder
                If dlg.ShowDialog(FindForm()) = DialogResult.OK Then
                    AppState.Settings.LastFolder = Path.GetDirectoryName(dlg.FileNames(0))
                    AppState.Settings.Save()
                    AddFiles(dlg.FileNames)
                End If
            End Using
        End Sub

        ''' <summary>Διαβάζει αρχεία (ffprobe) και τα βάζει στη βιβλιοθήκη. Επιστρέφει όσα διαβάστηκαν.</summary>
        Private Async Function ProbeFilesAsync(files As IEnumerable(Of String)) As Task(Of List(Of MediaInfo))
            Dim result As New List(Of MediaInfo)
            If Not AppState.Tools.IsAvailable Then
                AppState.ShowError(FindForm(), Loc.L("err.noffmpeg"))
                Return result
            End If
            Dim errors As New List(Of String)
            Dim list As New List(Of String)
            For Each f In files
                If Directory.Exists(f) Then
                    list.AddRange(Directory.EnumerateFiles(f).Where(AddressOf OutputNaming.IsMediaFile).OrderBy(Function(x) x))
                ElseIf File.Exists(f) AndAlso OutputNaming.IsMediaFile(f) Then
                    list.Add(f)
                End If
            Next
            For Each f In list
                Try
                    Dim info As MediaInfo = Nothing
                    If Not _media.TryGetValue(f, info) Then
                        lblStatus.Text = Loc.L("job.analyzing") & " " & Path.GetFileName(f)
                        info = Await AppState.Tools.ProbeAsync(f, CancellationToken.None)
                        If info.Duration <= 0 Then Throw New InvalidDataException(Loc.L("err.noduration"))
                        If Not info.HasVideo AndAlso Not info.HasAudio Then Throw New InvalidDataException(Loc.L("err.noduration"))
                        _media(f) = info
                        mediaList.Items.Add(New ListViewItem({Path.GetFileName(f), TimeUtil.ToDisplay(info.Duration, False)}) With {.Tag = f, .ToolTipText = f})
                        _cache.Request(info)
                    End If
                    result.Add(info)
                Catch ex As Exception
                    errors.Add(Path.GetFileName(f) & ": " & ex.Message)
                End Try
            Next
            lblStatus.Text = ""
            If errors.Count > 0 Then AppState.ShowError(FindForm(), Loc.L("err.openfiles") & Environment.NewLine & String.Join(Environment.NewLine, errors))
            Return result
        End Function

        Private Async Sub ImportToBin(files As IEnumerable(Of String))
            Await ProbeFilesAsync(files)
        End Sub

        ''' <summary>Προσθέτει αρχεία στη γραμμή χρόνου (στο τέλος ή στη θέση/κανάλι όπου έπεσαν).</summary>
        Public Async Sub AddFiles(files As IEnumerable(Of String), Optional atTime As Double = -1, Optional target As Track = Nothing)
            If _busy Then Return
            Dim infos = Await ProbeFilesAsync(files)
            If infos.Count = 0 Then Return
            Dim wasEmpty = Not _project.AllClips.Any()
            _history.Push(_project)
            _lastKey = ""
            Dim t = atTime
            Dim added As New List(Of TimelineClip)
            For Each info In infos
                Dim vt As Track = Nothing, at As Track = Nothing
                If target IsNot Nothing AndAlso target.Kind = TrackKind.Video AndAlso _project.Tracks.Contains(target) Then vt = target
                If target IsNot Nothing AndAlso target.Kind = TrackKind.Audio AndAlso _project.Tracks.Contains(target) Then at = target
                If Not info.HasVideo AndAlso at Is Nothing Then
                    Dim audios = _project.TracksOf(TrackKind.Audio)
                    at = If(audios.Count > 1, audios(1), audios(0))
                End If
                Dim start = t
                If start < 0 Then
                    If info.HasVideo Then
                        start = TimelineOps.EndOfTrack(If(vt, _project.TracksOf(TrackKind.Video)(0)))
                        If info.HasAudio Then start = Math.Max(start, TimelineOps.EndOfTrack(If(at, _project.TracksOf(TrackKind.Audio)(0))))
                    Else
                        start = TimelineOps.EndOfTrack(at)
                    End If
                End If
                added.AddRange(TimelineOps.AddMedia(_project, info, start, vt, at))
                If t >= 0 Then t = start + info.Duration
            Next
            timeline.Selection.Clear()
            For Each c In added
                timeline.Selection.Add(c)
            Next
            EndEdit(True)
            If wasEmpty Then
                timeline.ZoomToFit()
                SeekTo(0)
            End If
        End Sub

        ' ================= Έργο =================

        Public Function ConfirmDiscard() As Boolean
            If Not IsDirty OrElse MainForm.ScreenshotMode Then Return True
            Dim r = MessageBox.Show(FindForm(), Loc.L("ed.save.q"), "Fotogramma", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question)
            If r = DialogResult.Cancel Then Return False
            If r = DialogResult.Yes Then Return SaveProject(False)
            Return True
        End Function

        Private Sub NewProject()
            If _busy OrElse Not ConfirmDiscard() Then Return
            Pause()
            _project = Project.CreateDefault()
            _projectPath = ""
            _history.Clear()
            _revision += 1 : _savedRevision = _revision
            timeline.Selection.Clear()
            timeline.Project = _project
            timeline.Playhead = 0
            inspector.ShowFor(_project, Nothing)
            ShowBlack()
            ShowFrameAt(0)
            UpdateUi()
        End Sub

        Private Function SaveProject(saveAs As Boolean) As Boolean
            Dim target = _projectPath
            If saveAs OrElse target = "" Then
                Using dlg As New SaveFileDialog With {.Filter = Loc.L("filter.project"), .DefaultExt = "fgproj",
                                                      .FileName = If(target = "", Loc.L("ed.untitled"), Path.GetFileName(target))}
                    If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return False
                    target = dlg.FileName
                End Using
            End If
            Try
                Dim tmp = target & ".tmp"
                File.WriteAllText(tmp, _project.ToJson())
                File.Move(tmp, target, True)
                _projectPath = target
                _savedRevision = _revision
                lblStatus.Text = Loc.L("ed.saved", Path.GetFileName(target))
                UpdateUi()
                Return True
            Catch ex As Exception
                AppState.ShowError(FindForm(), Loc.L("err.saveproject") & Environment.NewLine & ex.Message)
                Return False
            End Try
        End Function

        Private Async Sub OpenProject()
            If _busy OrElse Not ConfirmDiscard() Then Return
            Dim file_ As String
            Using dlg As New OpenFileDialog With {.Filter = Loc.L("filter.project")}
                If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
                file_ = dlg.FileName
            End Using
            Try
                Dim p = Project.FromJson(File.ReadAllText(file_))
                Dim paths = p.AllClips.Where(Function(c) c.Kind <> TrackKind.Text).Select(Function(c) c.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                Dim existing = paths.Where(Function(x) File.Exists(x)).ToList()
                Await ProbeFilesAsync(existing)
                For Each c In p.AllClips
                    Dim i As MediaInfo = Nothing
                    If _media.TryGetValue(c.SourcePath, i) Then c.Info = i
                Next
                Pause()
                _project = p
                _projectPath = file_
                _history.Clear()
                _revision += 1 : _savedRevision = _revision
                timeline.Selection.Clear()
                timeline.Project = _project
                timeline.ZoomToFit()
                inspector.ShowFor(_project, Nothing)
                SeekTo(0)
                UpdateUi()
                Dim missing = paths.Except(existing, StringComparer.OrdinalIgnoreCase).ToList()
                If missing.Count > 0 Then AppState.ShowError(FindForm(), Loc.L("err.missingfiles") & Environment.NewLine & String.Join(Environment.NewLine, missing))
            Catch ex As Exception
                AppState.ShowError(FindForm(), Loc.L("err.openproject") & Environment.NewLine & ex.Message)
            End Try
        End Sub

        ' ================= Εντολές γραμμής χρόνου =================

        ''' <summary>Τα κλιπ στα οποία εφαρμόζεται μια εντολή: τα επιλεγμένα ή, αν δεν υπάρχουν, όσα περνούν από την κεφαλή.</summary>
        Private Function Targets() As List(Of TimelineClip)
            If timeline.Selection.Count > 0 Then Return timeline.Selection.ToList()
            Return _project.AllClips.Where(Function(c) c.Contains(timeline.Playhead)).ToList()
        End Function

        Private Sub DoSplit()
            Dim t = timeline.Playhead
            Dim sel = If(timeline.Selection.Count > 0, timeline.Selection.ToList(), Nothing)
            Apply(Function() TimelineOps.Split(_project, t, sel).Count > 0)
        End Sub

        Private Sub DoTrimStart()
            Dim t = timeline.Playhead
            Dim list = Targets().Where(Function(x) x.Contains(t)).ToList()
            Apply(Function()
                      Dim ok = False
                      For Each c In list
                          ok = TimelineOps.TrimStartTo(_project, c, t) OrElse ok
                      Next
                      Return ok
                  End Function)
        End Sub

        Private Sub DoTrimEnd()
            Dim t = timeline.Playhead
            Dim list = Targets().Where(Function(x) x.Contains(t)).ToList()
            Apply(Function()
                      Dim ok = False
                      For Each c In list
                          ok = TimelineOps.TrimEndTo(_project, c, t) OrElse ok
                      Next
                      Return ok
                  End Function)
        End Sub

        Private Sub DoDelete(ripple As Boolean)
            If timeline.Selection.Count = 0 Then Return
            Dim sel = timeline.Selection.ToList()
            timeline.Selection.Clear()
            Apply(Function()
                      TimelineOps.Delete(_project, sel, ripple)
                      Return True
                  End Function)
        End Sub

        Private Sub DoToggleLink()
            Dim sel = timeline.Selection.ToList()
            If sel.Count = 0 Then Return
            Apply(Function()
                      If sel.Any(Function(c) c.LinkId <> "") Then
                          TimelineOps.Unlink(_project, sel)
                          Return True
                      End If
                      Return TimelineOps.Link(_project, sel)
                  End Function)
        End Sub

        Private Sub DoCrossfade()
            Dim t = timeline.Playhead
            Dim tol = Math.Max(0.3, 12 / timeline.PixelsPerSecond)
            Dim found = False
            Apply(Function()
                      For Each tr In _project.TracksOf(TrackKind.Video).Concat(_project.TracksOf(TrackKind.Audio))
                          Dim cuts = tr.Clips.Select(Function(c) c.Start).
                                     Where(Function(s) Math.Abs(s - t) <= tol AndAlso tr.Clips.Any(Function(o) Math.Abs(o.End - s) < 0.05)).
                                     OrderBy(Function(s) Math.Abs(s - t)).ToList()
                          If cuts.Count > 0 AndAlso TimelineOps.Crossfade(_project, tr, cuts(0), 1.0) Then
                              found = True
                              Return True
                          End If
                      Next
                      Return False
                  End Function)
            If Not found Then lblStatus.Text = Loc.L("ed.crossfade.none")
        End Sub

        Private Sub DoAddText()
            Dim t = timeline.Playhead
            Dim clip As TimelineClip = Nothing
            Apply(Function()
                      clip = TimelineOps.AddText(_project, t, Loc.L("ed.text.default"))
                      Return True
                  End Function)
            If clip IsNot Nothing Then
                timeline.Selection.Clear()
                timeline.Selection.Add(clip)
                timeline.Invalidate()
                SelectionChanged()
            End If
        End Sub

        Private Sub SetRange(isIn As Boolean)
            Dim t = timeline.Playhead
            Apply(Function()
                      If isIn Then
                          _project.RangeIn = t
                          If _project.RangeOut <= t Then _project.RangeOut = _project.Duration
                      Else
                          _project.RangeOut = t
                          If _project.RangeIn >= t Then _project.RangeIn = 0
                      End If
                      Return _project.HasRange
                  End Function)
        End Sub

        Private Sub AddTrack(kind As TrackKind)
            Apply(Function() _project.AddTrack(kind) IsNot Nothing)
        End Sub

        Private Sub ToggleSnap()
            timeline.SnapEnabled = Not timeline.SnapEnabled
            btnSnap.Checked = timeline.SnapEnabled
        End Sub

        Private Sub JumpEdit(direction As Integer)
            Dim t = timeline.Playhead
            Dim pts = TimelineOps.EditPoints(_project)
            Dim target = If(direction > 0, pts.Where(Function(x) x > t + 0.001).DefaultIfEmpty(_project.Duration).First(),
                                           pts.Where(Function(x) x < t - 0.001).DefaultIfEmpty(0).Last())
            SeekTo(target)
        End Sub

        Private Sub StepFrame(n As Integer)
            If _playing Then Pause()
            SeekTo(timeline.Playhead + n / Math.Max(1, _project.Fps))
        End Sub

        Private Sub ShowClipMenu(sender As Object, p As Point)
            Dim m As New ContextMenuStrip
            m.Items.Add(Loc.L("ed.tl.split"), Nothing, Sub() DoSplit())
            m.Items.Add(Loc.L("ed.tl.trimstart"), Nothing, Sub() DoTrimStart())
            m.Items.Add(Loc.L("ed.tl.trimend"), Nothing, Sub() DoTrimEnd())
            m.Items.Add(New ToolStripSeparator())
            m.Items.Add(If(timeline.Selection.Any(Function(c) c.LinkId <> ""), Loc.L("ed.tl.unlink"), Loc.L("ed.tl.link")), Nothing, Sub() DoToggleLink())
            m.Items.Add(New ToolStripSeparator())
            m.Items.Add(Loc.L("ed.tl.delete"), Nothing, Sub() DoDelete(False))
            m.Items.Add(Loc.L("ed.tl.ripple"), Nothing, Sub() DoDelete(True))
            Theme.Apply(m)
            m.Show(timeline, p)
        End Sub

        Private Sub ShowHeaderMenu(sender As Object, d As (Track As Track, Location As Point))
            Dim m As New ContextMenuStrip
            Dim it = m.Items.Add(Loc.L("ed.tl.removetrack"), Nothing, Sub() Apply(Function() _project.RemoveTrack(d.Track)))
            it.Enabled = d.Track.Clips.Count = 0 AndAlso _project.TracksOf(d.Track.Kind).Count > 1
            Theme.Apply(m)
            m.Show(timeline, d.Location)
        End Sub

        Private Async Sub AutoCrop(sender As Object, c As TimelineClip)
            If _busy OrElse c.Info Is Nothing Then Return
            SetBusy(True, Loc.L("ed.crop.detecting"))
            Try
                _cts = New CancellationTokenSource()
                Dim v = Await AppState.Tools.DetectCropAsync(c.Info, _cts.Token)
                If v = "" Then
                    lblStatus.Text = Loc.L("ed.crop.none")
                Else
                    Dim p = v.Split(":"c)
                    BeginEdit()
                    c.Crop = New CropRect With {.Width = CInt(p(0)), .Height = CInt(p(1)), .X = CInt(p(2)), .Y = CInt(p(3))}
                    EndEdit(True)
                    lblStatus.Text = Loc.L("ed.crop.found", v.Replace(":", " "))
                End If
            Catch ex As OperationCanceledException
                lblStatus.Text = Loc.L("job.cancelled")
            Catch ex As Exception
                lblStatus.Text = ex.Message
            Finally
                _cts?.Dispose() : _cts = Nothing
                SetBusy(False)
            End Try
        End Sub

        ' ================= Αναπαραγωγή =================

        Private Function EnsurePlayer() As Boolean
            If _player IsNot Nothing Then Return True
            If _vlcFailed Then Return False
            Try
                _libVlc = New Vlc.LibVLC("--no-video-title-show", "--quiet")
                _player = New Vlc.MediaPlayer(_libVlc) With {.EnableHardwareDecoding = True}
                _videoView = New LibVLCSharp.WinForms.VideoView With {.Dock = DockStyle.Fill, .BackColor = Color.Black, .MediaPlayer = _player}
                videoHost.Controls.Add(_videoView)
                cover.BringToFront()
                Return True
            Catch ex As Exception
                _vlcFailed = True
                cover.Text = Loc.L("ed.nopreview") & Environment.NewLine & ex.Message
                Return False
            End Try
        End Function

        Private Sub ShowBlack()
            cover.Text = If(_project.AllClips.Any(), "", Loc.L("ed.drop"))
            cover.Visible = True
            cover.BringToFront()
        End Sub

        Private Sub LoadMedia(path As String, seconds As Double, play As Boolean, rate As Single, volume As Integer)
            If Not EnsurePlayer() Then Return
            cover.Visible = False
            Try
                Dim st = _player.State
                Dim stopped = st = Vlc.VLCState.Ended OrElse st = Vlc.VLCState.Stopped OrElse st = Vlc.VLCState.Error OrElse st = Vlc.VLCState.NothingSpecial
                _muteAfterLoad = volume <= 0
                If Not String.Equals(path, _loadedPath, StringComparison.OrdinalIgnoreCase) OrElse stopped Then
                    Dim old = _vlcMedia
                    _vlcMedia = New Vlc.Media(_libVlc, path, Vlc.FromType.FromPath)
                    _loadedPath = path
                    _pendingSeekMs = CLng(Math.Max(0, seconds) * 1000)
                    _pauseWhenPlaying = Not play
                    _player.Mute = True
                    _player.Play(_vlcMedia)
                    old?.Dispose()
                Else
                    _pendingSeekMs = -1
                    _pauseWhenPlaying = False
                    _player.Time = CLng(Math.Max(0, seconds) * 1000)
                    _player.SetPause(Not play)
                    _player.Mute = Not play OrElse _muteAfterLoad
                End If
                _player.SetRate(rate)
                _player.Volume = Math.Max(0, Math.Min(200, volume))
            Catch ex As Exception
                lblStatus.Text = ex.Message
            End Try
        End Sub

        ''' <summary>Ένταση της προεπισκόπησης για το κλιπ βίντεο (από τον συνδεδεμένο ήχο του).</summary>
        Private Function PreviewVolume(c As TimelineClip) As Integer
            Dim a = _project.Linked(c).FirstOrDefault(Function(x) x.Kind = TrackKind.Audio)
            If a Is Nothing Then Return 0
            Dim tr = _project.TrackOf(a)
            If tr Is Nothing OrElse tr.Muted Then Return 0
            Return CInt(a.Volume * 100)
        End Function

        ''' <summary>Δείχνει το καρέ της γραμμής χρόνου στη θέση t (σε παύση).</summary>
        Private Sub ShowFrameAt(t As Double)
            RequestProgramFrame()
            Dim c = TimelineOps.TopVideoAt(_project, t)
            If c Is Nothing OrElse c.Info Is Nothing Then
                ShowBlack()
                Return
            End If
            LoadMedia(c.SourcePath, c.SourceTimeAt(t), False, CSng(c.Speed), PreviewVolume(c))
        End Sub

        Private Sub TogglePlay()
            If _playing Then Pause() Else Play()
        End Sub

        Private Sub Play()
            If Not _project.AllClips.Any() Then Return
            If timeline.Playhead >= _project.Duration - 0.05 Then timeline.Playhead = 0
            _playing = True
            btnPlay.Glyph = Icons.Pause : btnPlay.Invalidate()
            StartAt(timeline.Playhead)
        End Sub

        Private Sub StartAt(t As Double, Optional allowLive As Boolean = True)
            If allowLive AndAlso StartLive(t) Then
                ' Ο ήχος και ο χρόνος έρχονται από τη ζωντανή ροή· η Πηγή ακολουθεί σιωπηλή.
                _playClip = Nothing
                _clock.Reset()
                FollowSource(t)
                Return
            End If
            StopLive()
            Dim c = TimelineOps.TopVideoAt(_project, t)
            _playClip = c
            If c Is Nothing OrElse c.Info Is Nothing Then
                _playClip = Nothing
                ShowBlack()
                Try
                    If _player IsNot Nothing AndAlso _player.IsPlaying Then _player.SetPause(True)
                Catch
                End Try
                _clockBase = t
                _clock.Restart()
                Return
            End If
            _clock.Reset()
            LoadMedia(c.SourcePath, c.SourceTimeAt(t), True, CSng(c.Speed), PreviewVolume(c))
        End Sub

        Private Sub Pause()
            If Not _playing Then Return
            _playing = False
            _clock.Reset()
            btnPlay.Glyph = Icons.Play : btnPlay.Invalidate()
            Dim wasLive = _live
            StopLive()
            Try
                If _player IsNot Nothing AndAlso _player.IsPlaying Then _player.SetPause(True)
            Catch
            End Try
            If wasLive Then ShowFrameAt(timeline.Playhead)
        End Sub

        Private Sub SeekTo(t As Double)
            t = Math.Max(0, Math.Min(Math.Max(0, _project.Duration), t))
            timeline.Playhead = t
            timeline.EnsureVisible(t)
            UpdateTime()
            If _playing Then StartAt(t) Else ShowFrameAt(t)
        End Sub

        Private Sub OnTick(sender As Object, e As EventArgs)
            Try
                If _player IsNot Nothing AndAlso _player.IsPlaying Then
                    If _pendingSeekMs >= 0 Then
                        If _pendingSeekMs > 0 Then _player.Time = _pendingSeekMs
                        _pendingSeekMs = -1
                    End If
                    If _pauseWhenPlaying Then
                        _pauseWhenPlaying = False
                        _player.SetPause(True)
                    ElseIf _playing Then
                        _player.Mute = _muteAfterLoad
                    End If
                End If
                If Not _playing Then Return
                Dim t As Double
                If _live Then
                    Dim st = _progPlayer.State
                    If st = Vlc.VLCState.Error Then
                        ' Η ζωντανή ροή απέτυχε: συνέχεια με την Πηγή.
                        StartAt(timeline.Playhead, False)
                        Return
                    End If
                    If st = Vlc.VLCState.Ended Then
                        t = _project.Duration
                    ElseIf _progPlayer.IsPlaying Then
                        t = _liveFrom + Math.Max(0, _progPlayer.Time) / 1000.0
                    Else
                        t = _liveFrom
                    End If
                    lblProgState.Text = If(_progPlayer.IsPlaying, "● " & Loc.L("ed.pg.live"), Loc.L("ed.pg.starting"))
                    lblProgState.ForeColor = If(_progPlayer.IsPlaying, Theme.Success, Theme.Muted)
                    FollowSource(t)
                ElseIf _playClip Is Nothing Then
                    t = _clockBase + _clock.Elapsed.TotalSeconds
                    If TimelineOps.TopVideoAt(_project, t) IsNot Nothing Then StartAt(t, False)
                Else
                    If _player Is Nothing OrElse _pendingSeekMs >= 0 Then Return
                    Dim ended = _player.State = Vlc.VLCState.Ended
                    t = If(ended, _playClip.End, _playClip.Start + (_player.Time / 1000.0 - _playClip.SourceIn) / _playClip.Speed)
                    If ended OrElse t >= _playClip.End - 0.02 Then
                        t = _playClip.End
                        StartAt(t, False)
                    ElseIf TimelineOps.TopVideoAt(_project, t) IsNot _playClip Then
                        StartAt(t, False)
                    End If
                End If
                If t >= _project.Duration - 0.001 Then
                    t = _project.Duration
                    Pause()
                End If
                timeline.Playhead = t
                timeline.EnsureVisible(t)
                UpdateTime()
            Catch
            End Try
        End Sub

        Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
            Dim focused = ActiveControlDeep()
            Dim typing = TypeOf focused Is TextBox OrElse TypeOf focused Is NumericUpDown OrElse TypeOf focused Is ComboBox OrElse
                         (focused IsNot Nothing AndAlso TypeOf focused.Parent Is NumericUpDown)
            Select Case keyData
                Case Keys.Control Or Keys.S : SaveProject(False) : Return True
                Case Keys.Control Or Keys.Shift Or Keys.S : SaveProject(True) : Return True
                Case Keys.Control Or Keys.O : OpenProject() : Return True
                Case Keys.Control Or Keys.N : NewProject() : Return True
                Case Keys.Control Or Keys.I : ImportMedia() : Return True
                Case Keys.Control Or Keys.E : ExportVideo(False) : Return True
                Case Keys.Control Or Keys.R : _pvRevision = -1 : RenderProgramFrame() : Return True
            End Select
            If typing Then Return MyBase.ProcessCmdKey(msg, keyData)
            Select Case keyData
                Case Keys.Control Or Keys.Z : DoUndo() : Return True
                Case Keys.Control Or Keys.Y, Keys.Control Or Keys.Shift Or Keys.Z : DoRedo() : Return True
                Case Keys.Space : TogglePlay() : Return True
                Case Keys.S : DoSplit() : Return True
                Case Keys.Q : DoTrimStart() : Return True
                Case Keys.W : DoTrimEnd() : Return True
                Case Keys.Delete, Keys.Back : DoDelete(False) : Return True
                Case Keys.Shift Or Keys.Delete : DoDelete(True) : Return True
                Case Keys.Control Or Keys.L : DoToggleLink() : Return True
                Case Keys.Control Or Keys.T : DoCrossfade() : Return True
                Case Keys.T : DoAddText() : Return True
                Case Keys.I : SetRange(True) : Return True
                Case Keys.O : SetRange(False) : Return True
                Case Keys.N : ToggleSnap() : Return True
                Case Keys.Z : timeline.ZoomToFit() : Return True
                Case Keys.Oemplus, Keys.Add : timeline.ZoomBy(1.25) : Return True
                Case Keys.OemMinus, Keys.Subtract : timeline.ZoomBy(0.8) : Return True
                Case Keys.Left : StepFrame(-1) : Return True
                Case Keys.Right : StepFrame(1) : Return True
                Case Keys.Shift Or Keys.Left : SeekTo(timeline.Playhead - 1) : Return True
                Case Keys.Shift Or Keys.Right : SeekTo(timeline.Playhead + 1) : Return True
                Case Keys.Up : JumpEdit(-1) : Return True
                Case Keys.Down : JumpEdit(1) : Return True
                Case Keys.Home : SeekTo(0) : Return True
                Case Keys.End : SeekTo(_project.Duration) : Return True
                Case Keys.Escape
                    timeline.Selection.Clear() : timeline.Invalidate() : SelectionChanged() : Return True
                Case Keys.Control Or Keys.A
                    timeline.Selection.Clear()
                    For Each c In _project.AllClips
                        timeline.Selection.Add(c)
                    Next
                    timeline.Invalidate() : SelectionChanged() : Return True
            End Select
            Return MyBase.ProcessCmdKey(msg, keyData)
        End Function

        Private Function ActiveControlDeep() As Control
            Dim c As Control = FindForm()?.ActiveControl
            While TypeOf c Is ContainerControl AndAlso DirectCast(c, ContainerControl).ActiveControl IsNot Nothing
                c = DirectCast(c, ContainerControl).ActiveControl
            End While
            Return c
        End Function

        ' ================= Πρόγραμμα (ζωντανή προεπισκόπηση) =================

        Private _pvSource As Project
        Private _followClip As TimelineClip
        Private _followSet As Boolean

        Private Function EnsureProgramPlayer() As Boolean
            If _progPlayer IsNot Nothing Then Return True
            If Not EnsurePlayer() Then Return False
            Try
                _progPlayer = New Vlc.MediaPlayer(_libVlc) With {.EnableHardwareDecoding = True}
                _progView = New LibVLCSharp.WinForms.VideoView With {.Dock = DockStyle.Fill, .BackColor = Color.Black, .MediaPlayer = _progPlayer}
                progHost.Controls.Add(_progView)
                Return True
            Catch ex As Exception
                ShowProgramText(Loc.L("ed.nopreview") & Environment.NewLine & ex.Message)
                Return False
            End Try
        End Function

        Private Sub ShowProgramText(text As String)
            progCover.Text = text
            progCover.Visible = True
            progCover.BringToFront()
            progPic.Visible = False
            lblProgState.Text = ""
        End Sub

        ''' <summary>Αντίγραφο του έργου για την προεπισκόπηση (μία φορά ανά αλλαγή). Nothing αν λείπουν αρχεία.</summary>
        Private Function PreviewProject() As Project
            If _pvProject IsNot Nothing AndAlso _pvRevision = _revision AndAlso _pvSource Is _project Then Return _pvProject
            Dim missing = _project.AllClips.Any(Function(c) c.Kind <> TrackKind.Text AndAlso (c.Info Is Nothing OrElse Not File.Exists(c.SourcePath)))
            If missing Then
                ShowProgramText(Loc.L("ed.pg.missing"))
                Return Nothing
            End If
            Dim p = _project.Clone()
            If p.SubtitlePath <> "" Then
                Try
                    p.SubtitlePath = If(File.Exists(p.SubtitlePath), SubtitleUtil.PrepareForFfmpeg(p.SubtitlePath, AppPaths.TempDir), "")
                Catch
                    p.SubtitlePath = ""
                End Try
            End If
            _pvProject = p : _pvRevision = _revision : _pvSource = _project
            Return p
        End Function

        Private Function ProgramSize(live As Boolean) As Integer
            Dim w = Math.Max(progHost.Width, CInt(progHost.Height * 16 / 9.0))
            Return Math.Max(320, Math.Min(If(live, 960, 1600), w))
        End Function

        ''' <summary>Ζητά νέο καρέ για το Πρόγραμμα (με μικρή καθυστέρηση, ώστε το σύρσιμο να μη φορτώνει τον υπολογιστή).</summary>
        Private Sub RequestProgramFrame()
            If _live OrElse IsDisposed Then Return
            frameTimer.Stop()
            frameTimer.Start()
        End Sub

        Private Async Sub RenderProgramFrame()
            If _live OrElse IsDisposed OrElse MainForm.ScreenshotMode Then Return
            If Not _project.AllClips.Any() Then
                ShowProgramText(Loc.L("ed.pg.empty"))
                Return
            End If
            If Not AppState.Tools.IsAvailable Then
                ShowProgramText(Loc.L("ed.pg.noffmpeg"))
                Return
            End If
            Dim p = PreviewProject()
            If p Is Nothing Then Return
            _frameCts?.Cancel()
            Dim cts As New CancellationTokenSource()
            _frameCts = cts
            _frameReq += 1
            Dim req = _frameReq
            Dim err As String = Nothing
            Dim b = TimelineRenderer.Build(p, BuiltInPresets.QualityWithLowSize(), "", Array.Empty(Of String)(),
                                           New RenderOptions With {.Preview = True, .FrameAt = timeline.Playhead, .FrameToStdout = True,
                                                                   .TempDir = AppPaths.TempDir, .HwDecode = True, .PreviewSize = ProgramSize(False)}, err)
            If b Is Nothing Then
                _frameCts = Nothing
                cts.Dispose()
                ShowProgramText(Loc.L(err))
                Return
            End If
            lblProgState.Text = Loc.L("ed.pg.rendering")
            lblProgState.ForeColor = Theme.Muted
            Try
                Dim bytes = Await FfmpegRunner.CaptureBytesAsync(AppState.Tools.FfmpegPath, b.Args, cts.Token, 30000)
                If req <> _frameReq OrElse IsDisposed OrElse _live Then Return
                Dim bmp As Bitmap
                Using ms As New MemoryStream(bytes), img = Image.FromStream(ms)
                    bmp = New Bitmap(img)
                End Using
                Dim old = progPic.Image
                progPic.Image = bmp
                old?.Dispose()
                progPic.Visible = True
                progPic.BringToFront()
                progCover.Visible = False
                lblProgState.Text = ""
            Catch ex As OperationCanceledException
            Catch ex As Exception
                If req = _frameReq AndAlso Not IsDisposed Then ShowProgramText(Loc.L("ed.pg.error") & Environment.NewLine & ex.Message)
            Finally
                If _frameCts Is cts Then _frameCts = Nothing
                cts.Dispose()
            End Try
        End Sub

        ''' <summary>Ζωντανή απόδοση της γραμμής χρόνου από τη θέση t: ffmpeg σε MPEG-TS, απευθείας στην οθόνη Πρόγραμμα (με ήχο).</summary>
        Private Function StartLive(t As Double) As Boolean
            StopLive()
            If MainForm.ScreenshotMode OrElse Not AppState.Tools.IsAvailable Then Return False
            Dim p = PreviewProject()
            If p Is Nothing Then Return False
            If Not EnsureProgramPlayer() Then Return False
            Dim err As String = Nothing
            Dim b = TimelineRenderer.Build(p, BuiltInPresets.QualityWithLowSize(), "", Array.Empty(Of String)(),
                                           New RenderOptions With {.Preview = True, .LiveStream = True, .LiveFrom = t, .TempDir = AppPaths.TempDir,
                                                                   .HwDecode = True, .PreviewSize = ProgramSize(True)}, err)
            If b Is Nothing Then Return False
            frameTimer.Stop()
            _frameCts?.Cancel()
            _frameReq += 1
            Try
                Dim psi As New ProcessStartInfo(AppState.Tools.FfmpegPath) With {.UseShellExecute = False, .CreateNoWindow = True,
                                                                                .RedirectStandardOutput = True, .RedirectStandardError = True}
                For Each a In b.Args
                    psi.ArgumentList.Add(a)
                Next
                Dim proc = Process.Start(psi)
                AddHandler proc.ErrorDataReceived, Sub(s, e)
                                                   End Sub
                proc.BeginErrorReadLine()
                _liveProc = proc
                _liveInput = New Vlc.StreamMediaInput(proc.StandardOutput.BaseStream)
                _liveMedia = New Vlc.Media(_libVlc, _liveInput, ":demux=ts", ":network-caching=150", ":file-caching=150")
                _liveFrom = Math.Max(0, Math.Min(t, _project.Duration - 0.05))
                _live = True
                _progPlayer.Mute = False
                _progPlayer.Volume = 100
                _progPlayer.Play(_liveMedia)
                progPic.Visible = False
                progCover.Visible = False
                _progView.BringToFront()
                lblProgState.Text = Loc.L("ed.pg.starting")
                lblProgState.ForeColor = Theme.Muted
                Return True
            Catch ex As Exception
                StopLive()
                lblStatus.Text = ex.Message
                Return False
            End Try
        End Function

        Private Sub StopLive()
            _followSet = False
            If Not _live AndAlso _liveProc Is Nothing AndAlso _liveMedia Is Nothing Then Return
            _live = False
            Dim proc = _liveProc
            _liveProc = Nothing
            Try
                If proc IsNot Nothing AndAlso Not proc.HasExited Then proc.Kill(True)
            Catch
            End Try
            Try
                _progPlayer?.Stop()
            Catch
            End Try
            _liveMedia?.Dispose() : _liveMedia = Nothing
            _liveInput?.Dispose() : _liveInput = Nothing
            proc?.Dispose()
            If Not IsDisposed Then lblProgState.Text = ""
        End Sub

        ''' <summary>Κατά τη ζωντανή αναπαραγωγή η Πηγή δείχνει (σιωπηλά) το κλιπ κάτω από την κεφαλή.</summary>
        Private Sub FollowSource(t As Double)
            Dim c = TimelineOps.TopVideoAt(_project, t)
            If _followSet AndAlso c Is _followClip Then Return
            _followSet = True
            _followClip = c
            If c Is Nothing OrElse c.Info Is Nothing Then
                ShowBlack()
                Try
                    If _player IsNot Nothing AndAlso _player.IsPlaying Then _player.SetPause(True)
                Catch
                End Try
                Return
            End If
            LoadMedia(c.SourcePath, c.SourceTimeAt(t), True, CSng(c.Speed), 0)
        End Sub

        ' ================= Preset εξαγωγής =================

        Private Const TempPrefix As String = "✎ "

        Private Sub EditExportPreset()
            Dim p = TryCast(cbPreset.SelectedItem, Preset)
            If p Is Nothing Then Return
            If p Is _tempPreset Then
                ShowPresetEditor(p.Clone(), False, Nothing)
            ElseIf p.BuiltIn Then
                Dim c = p.Clone()
                c.Name = p.Name & " " & Loc.L("batch.copysuffix")
                ShowPresetEditor(c, True, Nothing)
            Else
                ShowPresetEditor(p.Clone(), False, p)
            End If
        End Sub

        Private Sub NewExportPreset()
            Dim baseP = If(TryCast(cbPreset.SelectedItem, Preset), BuiltInPresets.QualityWithLowSize())
            ShowPresetEditor(baseP.Clone(), True, Nothing)
        End Sub

        ''' <summary>Επεξεργασία preset από τον Editor: αποθήκευση ως preset ή «μόνο για αυτή την εξαγωγή».</summary>
        Private Sub ShowPresetEditor(p As Preset, isNew As Boolean, replace As Preset)
            If p.Name.StartsWith(TempPrefix, StringComparison.Ordinal) Then p.Name = TempBaseName(p.Name)
            Using f As New PresetEditorForm(p, isNew, True)
                If f.ShowDialog(FindForm()) <> DialogResult.OK Then Return
                Dim r = f.Result
                If f.IsTemporary Then
                    r.Name = TempPrefix & r.Name & " " & Loc.L("ed.preset.tempsuffix")
                    _tempPreset = r
                    LoadPresets()
                    cbPreset.SelectedItem = r
                    lblStatus.Text = Loc.L("ed.preset.tempset")
                    Return
                End If
                If replace IsNot Nothing Then
                    Dim i = AppState.Presets.IndexOf(replace)
                    If i >= 0 Then AppState.Presets(i) = r Else AppState.Presets.Add(r)
                Else
                    AppState.Presets.Add(r)
                End If
                AppState.Settings.LastPreset = r.Name
                Try
                    AppState.SaveUserPresets()
                Catch ex As Exception
                    AppState.ShowError(FindForm(), Loc.L("err.savepresets") & Environment.NewLine & ex.Message)
                End Try
                LoadPresets()
                For Each it In cbPreset.Items
                    If it IsNot _tempPreset AndAlso String.Equals(DirectCast(it, Preset).Name, r.Name, StringComparison.OrdinalIgnoreCase) Then cbPreset.SelectedItem = it
                Next
            End Using
        End Sub

        Private Function TempBaseName(n As String) As String
            n = n.Substring(TempPrefix.Length)
            Dim suffix = " " & Loc.L("ed.preset.tempsuffix")
            If n.EndsWith(suffix, StringComparison.Ordinal) Then n = n.Substring(0, n.Length - suffix.Length)
            Return n
        End Function

        ' ================= Εξαγωγή =================

        ''' <summary>Αντίγραφο του έργου για το ffmpeg (υπότιτλοι σε προσωρινό UTF-8 αρχείο). Nothing αν λείπουν αρχεία.</summary>
        Private Function PrepareForRender() As Project
            Dim missing = _project.AllClips.Where(Function(c) c.Kind <> TrackKind.Text AndAlso (c.Info Is Nothing OrElse Not File.Exists(c.SourcePath))).
                                            Select(Function(c) c.SourcePath).Distinct().ToList()
            If missing.Count > 0 Then
                AppState.ShowError(FindForm(), Loc.L("err.missingfiles") & Environment.NewLine & String.Join(Environment.NewLine, missing))
                Return Nothing
            End If
            Dim p = _project.Clone()
            If p.SubtitlePath <> "" Then
                If Not File.Exists(p.SubtitlePath) Then
                    AppState.ShowError(FindForm(), Loc.L("err.filemissing", p.SubtitlePath))
                    Return Nothing
                End If
                p.SubtitlePath = SubtitleUtil.PrepareForFfmpeg(p.SubtitlePath, AppPaths.TempDir)
            End If
            Return p
        End Function

        Private Shared Function RenderOpts(Optional preview As Boolean = False, Optional frameAt As Double = -1) As RenderOptions
            Return New RenderOptions With {.Preview = preview, .FrameAt = frameAt, .TempDir = AppPaths.TempDir, .UseRange = Not preview}
        End Function

        Private Function DefaultName() As String
            If _projectPath <> "" Then Return _projectPath
            Dim first = _project.AllClips.FirstOrDefault(Function(c) c.Kind <> TrackKind.Text)
            Return If(first?.SourcePath, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Fotogramma"))
        End Function

        Private Function AskOutput(ext As String, Optional suffix As String = Nothing) As String
            Dim suggested = OutputNaming.UniquePath(DefaultName(), AppState.Settings.OutputDir, If(suffix, AppState.Settings.OutputSuffix), ext)
            Using dlg As New SaveFileDialog With {.FileName = Path.GetFileName(suggested), .InitialDirectory = Path.GetDirectoryName(suggested),
                                                  .Filter = ext.ToUpperInvariant() & "|*." & ext, .DefaultExt = ext, .OverwritePrompt = True}
                If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return Nothing
                If _project.AllClips.Any(Function(c) String.Equals(c.SourcePath, dlg.FileName, StringComparison.OrdinalIgnoreCase)) Then
                    AppState.ShowError(FindForm(), Loc.L("err.sameasinput"))
                    Return Nothing
                End If
                Return dlg.FileName
            End Using
        End Function

        Private Async Sub ExportVideo(fast As Boolean)
            If _busy OrElse _project.Duration <= 0 Then Return
            Pause()
            Dim preset = TryCast(cbPreset.SelectedItem, Preset)
            If preset Is Nothing Then Return
            Dim p = PrepareForRender()
            If p Is Nothing Then Return
            If fast AndAlso Not TimelineRenderer.CanFastExport(p) Then
                AppState.ShowError(FindForm(), Loc.L("err.copy.edits"))
                Return
            End If
            Dim ext = If(fast, Path.GetExtension(p.AllClips.First(Function(c) c.Kind = TrackKind.Video).SourcePath).TrimStart("."c).ToLowerInvariant(), preset.Container)
            Dim outPath = AskOutput(ext)
            If outPath Is Nothing Then Return
            Dim build As BuildResult
            Dim err As String = Nothing
            If fast Then
                build = TimelineRenderer.BuildFastCopy(p, outPath)
            Else
                build = TimelineRenderer.Build(p, preset, outPath, AppState.AvailableEncoders, RenderOpts(), err)
                If build Is Nothing Then
                    AppState.ShowError(FindForm(), Loc.L(err))
                    Return
                End If
            End If
            Dim dur = If(p.HasRange, p.RangeOut - p.RangeIn, p.Duration)
            Dim ok = Await RunAsync(build.Args, dur, Loc.L("ed.exporting"), outPath, build.UsedHardware = HardwareKind.Cpu)
            If Not ok AndAlso Not _lastCancelled AndAlso Not fast AndAlso build.UsedHardware <> HardwareKind.Cpu Then
                ' Η κάρτα γραφικών δεν δέχτηκε τις ρυθμίσεις: ξανά με CPU.
                Dim cpu = preset.Clone()
                cpu.Hardware = HardwareKind.Cpu
                build = TimelineRenderer.Build(p, cpu, outPath, AppState.AvailableEncoders, RenderOpts(), err)
                build.Notes.Add("note.gpufailed")
                ok = Await RunAsync(build.Args, dur, Loc.L("ed.exporting"), outPath)
            End If
            If ok Then Done(outPath, build.Notes)
        End Sub

        Private Sub Done(outPath As String, notes As IEnumerable(Of String))
            Dim n = notes.Distinct().Select(Function(x) "• " & Loc.L(x)).ToList()
            Dim msg = Loc.L("ed.exported", Path.GetFileName(outPath)) & If(n.Count > 0, Environment.NewLine & Environment.NewLine & String.Join(Environment.NewLine, n), "")
            RaiseEvent Finished(Me, Loc.L("ed.exported", Path.GetFileName(outPath)))
            If MessageBox.Show(FindForm(), msg & Environment.NewLine & Environment.NewLine & Loc.L("batch.openfolder.q"), "Fotogramma",
                               MessageBoxButtons.YesNo, MessageBoxIcon.Information) = DialogResult.Yes Then
                OpenInExplorer(outPath)
            End If
        End Sub

        Private Async Sub ExportAudio()
            If _busy OrElse _project.Duration <= 0 Then Return
            Pause()
            Dim p = PrepareForRender()
            If p Is Nothing Then Return
            Dim mp3 = BuiltInPresets.All(Loc.Language = "el").First(Function(x) x.Container = "mp3")
            Dim outPath = AskOutput("mp3", "")
            If outPath Is Nothing Then Return
            Dim err As String = Nothing
            Dim build = TimelineRenderer.Build(p, mp3, outPath, AppState.AvailableEncoders, RenderOpts(), err)
            If build Is Nothing Then
                AppState.ShowError(FindForm(), Loc.L(err))
                Return
            End If
            If Await RunAsync(build.Args, If(p.HasRange, p.RangeOut - p.RangeIn, p.Duration), Loc.L("ed.extracting"), outPath) Then Done(outPath, build.Notes)
        End Sub

        Private Async Sub ExportFrame()
            If _busy OrElse _project.Duration <= 0 Then Return
            Pause()
            Dim p = PrepareForRender()
            If p Is Nothing Then Return
            Dim t = timeline.Playhead
            Dim outPath = AskOutput("png", "_" & Timecode(t, p.Fps).Replace(":", "-"))
            If outPath Is Nothing Then Return
            Dim err As String = Nothing
            Dim build = TimelineRenderer.Build(p, BuiltInPresets.QualityWithLowSize(), outPath, AppState.AvailableEncoders, RenderOpts(False, t), err)
            If build Is Nothing Then
                AppState.ShowError(FindForm(), Loc.L(err))
                Return
            End If
            If Await RunAsync(build.Args, 0, Loc.L("ed.savingframe"), outPath) Then lblStatus.Text = Loc.L("ed.saved", Path.GetFileName(outPath))
        End Sub

        Private Async Sub ExportGif()
            If _busy OrElse _project.Duration <= 0 Then Return
            Pause()
            Dim p = PrepareForRender()
            If p Is Nothing Then Return
            Dim len = If(p.HasRange, p.RangeOut - p.RangeIn, p.Duration)
            If len > 30 AndAlso Not AppState.Confirm(FindForm(), Loc.L("ed.gif.long", TimeUtil.ToDisplay(len))) Then Return
            Dim outPath = AskOutput("gif", "")
            If outPath Is Nothing Then Return
            Directory.CreateDirectory(AppPaths.TempDir)
            Dim tmp = Path.Combine(AppPaths.TempDir, "gif_" & Guid.NewGuid().ToString("N").Substring(0, 8) & ".mp4")
            Dim err As String = Nothing
            Dim opt = RenderOpts(True)
            opt.UseRange = True
            Dim build = TimelineRenderer.Build(p, BuiltInPresets.QualityWithLowSize(), tmp, AppState.AvailableEncoders, opt, err)
            If build Is Nothing Then
                AppState.ShowError(FindForm(), Loc.L(err))
                Return
            End If
            If Not Await RunAsync(build.Args, len, Loc.L("ed.makinggif"), tmp) Then Return
            Dim w = Math.Max(120, Math.Min(1920, AppState.Settings.GifWidth))
            Dim fps = Math.Max(5, Math.Min(30, AppState.Settings.GifFps))
            Dim ok = Await RunAsync(EditorTools.GifArgs(tmp, 0, len, w, fps, outPath), len, Loc.L("ed.makinggif"), outPath)
            TryDelete(tmp)
            If ok Then lblStatus.Text = Loc.L("ed.saved", Path.GetFileName(outPath))
        End Sub

        Private Sub SetBusy(busy As Boolean, Optional status As String = "")
            _busy = busy
            pb.Visible = busy
            btnCancel.Visible = busy
            If busy Then
                pb.Value = 0
                lblStatus.Text = status
                AppState.BusyCount += 1
            Else
                AppState.BusyCount -= 1
            End If
            UpdateUi()
        End Sub

        Private Async Function RunAsync(args As List(Of String), duration As Double, status As String, outPath As String, Optional showError As Boolean = True) As Task(Of Boolean)
            _lastCancelled = False
            If Not AppState.Tools.IsAvailable Then
                AppState.ShowError(FindForm(), Loc.L("err.noffmpeg"))
                Return False
            End If
            SetBusy(True, status)
            _cts = New CancellationTokenSource()
            Try
                Dim result = Await New FfmpegRunner().RunAsync(AppState.Tools.FfmpegPath, args, duration,
                    Sub(pi)
                        If IsHandleCreated AndAlso Not IsDisposed Then
                            BeginInvoke(Sub()
                                            pb.Value = CInt(Math.Max(0, Math.Min(1000, pi.Fraction * 1000)))
                                            lblStatus.Text = status & " " & (pi.Fraction * 100).ToString("0") & "%" & If(pi.Speed <> "", "  (" & pi.Speed & ")", "")
                                        End Sub)
                        End If
                    End Sub, _cts.Token)
                If result.Cancelled Then
                    TryDelete(outPath)
                    lblStatus.Text = Loc.L("job.cancelled")
                    _lastCancelled = True
                    Return False
                End If
                If Not result.Success Then
                    TryDelete(outPath)
                    lblStatus.Text = Loc.L("job.failed")
                    If showError Then AppState.ShowError(FindForm(), Loc.L("err.ffmpeg") & Environment.NewLine & Environment.NewLine & FfmpegRunner.ShortError(result.ErrorText))
                    Return False
                End If
                lblStatus.Text = Loc.L("job.done")
                Return True
            Catch ex As Exception
                TryDelete(outPath)
                lblStatus.Text = Loc.L("job.failed")
                AppState.ShowError(FindForm(), ex.Message)
                Return False
            Finally
                _cts.Dispose() : _cts = Nothing
                SetBusy(False)
            End Try
        End Function

        Private Shared Sub TryDelete(path As String)
            Try
                If File.Exists(path) Then File.Delete(path)
            Catch
            End Try
        End Sub

        Public Shared Sub OpenInExplorer(path As String)
            Try
                Process.Start("explorer.exe", "/select,""" & path & """")
            Catch
            End Try
        End Sub

        Public Sub CancelWork()
            _cts?.Cancel()
        End Sub

        ' ================= Στιγμιότυπα (CI) =================

        ''' <summary>Δείγμα έργου για τα στιγμιότυπα του CI (χωρίς πραγματικά αρχεία).</summary>
        Friend Sub LoadDemo()
            Dim mk = Function(name As String, dur As Double, video As Boolean, audio As Boolean)
                         Dim m As New MediaInfo With {.Path = "C:\Videos\" & name, .Duration = dur, .Width = 1920, .Height = 1080, .Fps = 30, .VideoCodec = "h264", .AudioCodec = "aac"}
                         If video Then m.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video", .Codec = "h264"})
                         If audio Then m.Streams.Add(New StreamInfo With {.Index = If(video, 1, 0), .Kind = "audio", .Codec = "aac"})
                         Return m
                     End Function
            Dim p = Project.CreateDefault()
            Dim a = TimelineOps.AddMedia(p, mk("Λίμνη.mp4", 19, True, True), 0)
            TimelineOps.AddMedia(p, mk("Πάρκο.mp4", 12, True, True), 19)
            TimelineOps.Split(p, 8, {a(0)})
            TimelineOps.Crossfade(p, p.TracksOf(TrackKind.Video)(0), 19, 1)
            Dim music = TimelineOps.AddMedia(p, mk("Μουσική.mp3", 40, False, True), 0, Nothing, p.TracksOf(TrackKind.Audio)(1))(0)
            music.Volume = 0.4 : music.FadeIn = 2 : music.FadeOut = 3
            Dim v2 = p.AddTrack(TrackKind.Video)
            TimelineOps.AddMedia(p, mk("Λογότυπο.mov", 4, True, False), 3, v2)
            Dim t = TimelineOps.AddText(p, 1, "Καλοκαίρι 2026", 4)
            t.FadeIn = 0.5 : t.FadeOut = 0.5
            p.RangeIn = 2 : p.RangeOut = 24
            For Each x In {"Λίμνη.mp4", "Πάρκο.mp4", "Μουσική.mp3", "Λογότυπο.mov"}
                Dim info = p.AllClips.First(Function(c) c.SourcePath.EndsWith(x)).Info
                mediaList.Items.Add(New ListViewItem({x, TimeUtil.ToDisplay(info.Duration, False)}) With {.Tag = info.Path})
            Next
            _project = p
            timeline.Project = p
            timeline.Selection.Clear()
            timeline.Selection.Add(a(0))
            timeline.Playhead = 6.2
            _revision += 1
            _savedRevision = _revision
            cover.Text = ""
            cover.Visible = True
            inspector.ShowFor(_project, timeline.Selection.ToList())
            UpdateUi()
            timeline.ZoomToFit()
        End Sub

        Friend Sub SelectForDemo(kind As TrackKind)
            timeline.Selection.Clear()
            Dim c = _project.AllClips.FirstOrDefault(Function(x) x.Kind = kind)
            If c IsNot Nothing Then timeline.Selection.Add(c)
            timeline.ZoomToFit()
            timeline.Invalidate()
            SelectionChanged()
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                RemoveHandler AppState.PresetsChanged, _presetsHandler
                tmr.Stop()
                frameTimer.Stop()
                _frameCts?.Cancel()
                StopLive()
                Try
                    _player?.Stop()
                Catch
                End Try
                _progView?.Dispose()
                _progPlayer?.Dispose()
                progPic.Image?.Dispose()
                _videoView?.Dispose()
                _player?.Dispose()
                _vlcMedia?.Dispose()
                _libVlc?.Dispose()
                _cache.Dispose()
                tip.Dispose()
                exportMenu.Dispose()
            End If
            MyBase.Dispose(disposing)
        End Sub
    End Class

End Namespace
