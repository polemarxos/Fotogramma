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
        Private ReadOnly mediaList As New ListView With {.View = View.LargeIcon, .Dock = DockStyle.Fill, .BorderStyle = BorderStyle.None, .MultiSelect = True,
                                                         .AllowDrop = True, .ShowItemToolTips = True}
        Private ReadOnly thumbs As New ImageList With {.ImageSize = New Size(ThumbW, ThumbH), .ColorDepth = ColorDepth.Depth32Bit}
        Private ReadOnly fxList As New ListView With {.View = View.LargeIcon, .Dock = DockStyle.Fill, .BorderStyle = BorderStyle.None, .MultiSelect = False,
                                                      .ShowItemToolTips = True, .HideSelection = False, .Visible = False, .ShowGroups = True}
        Private ReadOnly fxThumbs As New ImageList With {.ImageSize = New Size(ThumbW, ThumbH), .ColorDepth = ColorDepth.Depth32Bit}
        Private ReadOnly fxHoverTimer As New System.Windows.Forms.Timer With {.Interval = 140}
        Private ReadOnly _fxFrames As New Dictionary(Of String, Bitmap())
        Private ReadOnly _fxIndex As New Dictionary(Of String, Integer)
        Private _fxPreviewsStarted As Boolean
        Private _fxHover As ListViewItem
        Private _fxHoverFrame As Integer
        Private ReadOnly monitor As New PreviewMonitor With {.Dock = DockStyle.Fill}
        Private ReadOnly lblProgState As New Label With {.AutoSize = True, .Margin = New Padding(8, 13, 4, 0), .Tag = "muted"}
        Private ReadOnly lblTime As New Label With {.AutoSize = True, .Font = New Font("Consolas", 14.0F, FontStyle.Regular), .Margin = New Padding(8, 7, 2, 0)}
        Private ReadOnly lblTotal As New Label With {.AutoSize = True, .Font = New Font("Consolas", 9.5F, FontStyle.Regular), .Margin = New Padding(0, 13, 6, 0), .Tag = "muted"}
        Private ReadOnly cbPreset As ComboBox = Combo(260)
        Private ReadOnly pb As New ProgressBar With {.Width = 220, .Height = 14, .Maximum = 1000, .Margin = New Padding(6, 8, 6, 4), .Visible = False}
        Private ReadOnly lblStatus As New Label With {.AutoSize = True, .Margin = New Padding(6, 7, 6, 4), .Tag = "muted"}
        Private ReadOnly lblExportSum As New Label With {.AutoSize = True, .Margin = New Padding(4, 3, 8, 2), .Tag = "muted"}
        Private ReadOnly chkHdrEd As New CheckBox With {.AutoSize = True, .Margin = New Padding(4, 1, 4, 0), .Visible = False}
        Private ReadOnly tip As New ToolTip With {.InitialDelay = 400}
        Private btnPlay, btnUndo, btnRedo, btnLink, btnSnap, btnCancel, btnExport, btnFiles, btnFx As IconButton
        Private ReadOnly exportMenu As New ContextMenuStrip
        Private miFast As ToolStripMenuItem
        Private Const LVM_SETICONSPACING As Integer = &H1035
        <Runtime.InteropServices.DllImport("user32.dll")>
        Private Shared Function SendMessage(hWnd As IntPtr, msg As Integer, wParam As IntPtr, lParam As IntPtr) As IntPtr
        End Function
        Private Const ThumbW As Integer = 112
        Private Const ThumbH As Integer = 63

        ' ---------- αναπαραγωγή ----------
        Private _playing As Boolean
        Private _tempPreset As Preset
        Private ReadOnly tmr As New System.Windows.Forms.Timer With {.Interval = 40}

        ' ---------- εργασίες ----------
        Private _cts As CancellationTokenSource
        Private _busy As Boolean
        Private _lastCancelled As Boolean
        Private _loadingPresets As Boolean
        Private ReadOnly _presetsHandler As EventHandler
        Private ReadOnly _encodersHandler As EventHandler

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
            ' Αναίρεση/επανάληψη με κείμενο, ώστε να φαίνονται καθαρά.
            btnUndo = DirectCast(Btn(Loc.L("ed.tb.undo.short"), Sub() DoUndo(), False, tip, Loc.L("ed.tb.undo"), Icons.Undo), IconButton)
            btnRedo = DirectCast(Btn(Loc.L("ed.tb.redo.short"), Sub() DoRedo(), False, tip, Loc.L("ed.tb.redo"), Icons.Redo), IconButton)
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
            ' Κάτω από το preset: τι ακριβώς θα βγει (ανάλυση, fps, κωδικοποιητής, HDR) και η επιλογή HDR.
            chkHdrEd.Text = Loc.L("ed.hdr")
            chkHdrEd.Checked = AppState.Settings.KeepHdr
            tip.SetToolTip(chkHdrEd, Loc.L("ed.hdr.tip"))
            AddHandler chkHdrEd.CheckedChanged, Sub()
                                                    AppState.Settings.KeepHdr = chkHdrEd.Checked
                                                    AppState.Settings.Save()
                                                    UpdateExportSummary()
                                                End Sub
            Dim right2 As New FlowLayoutPanel With {.FlowDirection = FlowDirection.RightToLeft, .AutoSize = True, .WrapContents = False, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
            right2.Controls.AddRange(New Control() {lblExportSum, chkHdrEd})
            Dim topBar As New TableLayoutPanel With {.Dock = DockStyle.Top, .ColumnCount = 2, .RowCount = 2, .AutoSize = True, .Padding = New Padding(6, 4, 6, 2)}
            topBar.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
            topBar.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
            topBar.Controls.Add(left, 0, 0)
            topBar.Controls.Add(right, 1, 0)
            topBar.Controls.Add(right2, 1, 1)

            exportMenu.Items.Add(Loc.L("ed.ex.video"), Nothing, Sub() ExportVideo(False))
            miFast = New ToolStripMenuItem(Loc.L("ed.ex.fast"), Nothing, Sub() ExportVideo(True))
            exportMenu.Items.Add(miFast)
            exportMenu.Items.Add(Loc.L("ed.ex.audio"), Nothing, Sub() ExportAudio())
            exportMenu.Items.Add(New ToolStripSeparator())
            exportMenu.Items.Add(Loc.L("ed.ex.frame"), Nothing, Sub() ExportFrame())
            exportMenu.Items.Add(Loc.L("ed.ex.gif"), Nothing, Sub() ExportGif())
            AddHandler exportMenu.Opening, Sub() miFast.Enabled = TimelineRenderer.CanFastExport(_project)

            ' ===== Βιβλιοθήκη: αρχεία (μικρογραφίες) και λίστα εφέ (FX) =====
            mediaList.LargeImageList = thumbs
            ' Πυκνότερο πλέγμα μικρογραφιών (2 ανά σειρά στο συνηθισμένο πλάτος).
            AddHandler mediaList.HandleCreated, Sub() SetTileSpacing(mediaList)
            AddHandler mediaList.ItemDrag, Sub(s, e)
                                               Dim paths = mediaList.SelectedItems.Cast(Of ListViewItem)().Select(Function(i) CStr(i.Tag)).ToArray()
                                               If paths.Length > 0 Then mediaList.DoDragDrop(New DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy)
                                           End Sub
            ' Διπλό κλικ σε κενό σημείο της λίστας: εισαγωγή.
            AddHandler mediaList.MouseDoubleClick, Sub(s, e)
                                                       If mediaList.GetItemAt(e.X, e.Y) Is Nothing Then ImportMedia()
                                                   End Sub
            AddHandler mediaList.DoubleClick, Sub()
                                                  Dim paths = mediaList.SelectedItems.Cast(Of ListViewItem)().Select(Function(i) CStr(i.Tag)).ToList()
                                                  If paths.Count > 0 Then AddFiles(paths)
                                              End Sub
            AddHandler mediaList.DragEnter, AddressOf OnDragEnterFiles
            AddHandler mediaList.DragOver, AddressOf OnDragEnterFiles
            AddHandler mediaList.DragDrop, Sub(s, e)
                                               Dim files = TryCast(e.Data?.GetData(DataFormats.FileDrop), String())
                                               If files IsNot Nothing Then ImportToBin(files)
                                           End Sub
            BuildFxList()
            fxList.LargeImageList = fxThumbs
            AddHandler fxList.HandleCreated, Sub() SetTileSpacing(fxList)
            AddHandler fxList.ItemDrag, Sub(s, e)
                                            Dim it = TryCast(e.Item, ListViewItem)
                                            If it?.Tag Is Nothing Then Return
                                            SetFxHover(Nothing)
                                            fxList.DoDragDrop(New DataObject(TimelineControl.FxFormat, CStr(it.Tag)), DragDropEffects.Copy)
                                        End Sub
            AddHandler fxList.MouseDoubleClick, Sub(s, e)
                                                    Dim it = fxList.GetItemAt(e.X, e.Y)
                                                    If it?.Tag IsNot Nothing Then AddEffectAt(CStr(it.Tag), timeline.Playhead, Nothing)
                                                End Sub
            AddHandler fxList.KeyDown, Sub(s, e)
                                           If e.KeyCode = Keys.Enter AndAlso fxList.SelectedItems.Count = 1 Then
                                               AddEffectAt(CStr(fxList.SelectedItems(0).Tag), timeline.Playhead, Nothing)
                                               e.Handled = True
                                           End If
                                       End Sub
            AddHandler fxList.MouseMove, Sub(s, e) SetFxHover(fxList.GetItemAt(e.X, e.Y))
            AddHandler fxList.MouseLeave, Sub() SetFxHover(Nothing)
            AddHandler fxHoverTimer.Tick, Sub() FxHoverTick()
            Dim fxMenu As New ContextMenuStrip()
            fxMenu.Items.Add(Loc.L("ed.fx.addhere"), Nothing, Sub()
                                                                   If fxList.SelectedItems.Count = 1 Then AddEffectAt(CStr(fxList.SelectedItems(0).Tag), timeline.Playhead, Nothing)
                                                               End Sub)
            AddHandler fxList.MouseDown, Sub(s, e)
                                             If e.Button <> MouseButtons.Right Then Return
                                             Dim it = fxList.GetItemAt(e.X, e.Y)
                                             If it Is Nothing Then Return
                                             it.Selected = True
                                             fxMenu.Show(fxList, e.Location)
                                         End Sub
            btnFiles = DirectCast(Btn(Loc.L("ed.bin"), Sub() ShowBinPage(False), False, tip, Loc.L("ed.bin.hint"), Icons.Folder), IconButton)
            btnFx = DirectCast(Btn("FX", Sub() ShowBinPage(True), False, tip, Loc.L("ed.fx.hint"), Icons.Filter), IconButton)
            ' Εισαγωγή αρχείων και από εδώ (όχι μόνο με σύρσιμο).
            ' Μόνο εικονίδιο «+»: η στήλη είναι στενή και τα «Αρχεία»/«FX» πρέπει να χωρούν.
            btnBinImport = IconBtn(Icons.Add, Loc.L("ed.bin.import.tip"), Sub() ImportMedia(), tip, 16)
            Dim binTabs = Flow(btnFiles, btnFx, btnBinImport)
            binTabs.WrapContents = False
            binTabs.Margin = New Padding(4, 4, 4, 2)
            Dim binHint As New Label With {.AutoSize = True, .Margin = New Padding(8, 4, 4, 8), .Tag = "muted", .MaximumSize = New Size(240, 0)}
            ' Στο FX δεν χρειάζεται οδηγία (οι μικρογραφίες εξηγούν μόνες τους)· στα αρχεία μένει.
            AddHandler mediaList.VisibleChanged, Sub()
                                                     binHint.Visible = mediaList.Visible
                                                     UpdateBinEmpty()
                                                 End Sub
            binHint.Text = Loc.L("ed.bin.hint")
            Dim binBody As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0)}
            ' Άδεια λίστα αρχείων: μεγάλο κουμπί εισαγωγής στη μέση.
            btnBinEmpty = Btn(Loc.L("ed.bin.empty"), Sub() ImportMedia(), True, tip, Loc.L("ed.bin.import.tip"), Icons.Import)
            AddHandler binBody.Resize, Sub() btnBinEmpty.Location = New Point(Math.Max(4, (binBody.Width - btnBinEmpty.Width) \ 2), Math.Max(8, binBody.Height \ 3))
            binBody.Controls.Add(btnBinEmpty)
            binBody.Controls.Add(mediaList)
            binBody.Controls.Add(fxList)
            Dim bin As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3}
            bin.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            bin.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            bin.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            bin.Controls.Add(binTabs, 0, 0)
            bin.Controls.Add(binBody, 0, 1)
            bin.Controls.Add(binHint, 0, 2)
            ShowBinPage(False)

            ' ===== Προεπισκόπηση (μία οθόνη: το τελικό αποτέλεσμα) =====
            monitor.Project = _project
            monitor.SelectionProvider = Function() timeline.Selection
            monitor.DropTarget.Text = Loc.L("ed.drop")
            AddHandler monitor.DropTarget.DragEnter, AddressOf OnDragEnterFiles
            AddHandler monitor.DropTarget.DragDrop, AddressOf OnDropFiles
            AddHandler monitor.FrameControl.DragEnter, AddressOf OnDragEnterFiles
            AddHandler monitor.FrameControl.DragDrop, AddressOf OnDropFiles
            AddHandler monitor.EditStarting, Sub() BeginEdit()
            AddHandler monitor.EditFinished, Sub() EndEdit(True)
            AddHandler monitor.ClipPicked, Sub(s, c)
                                               timeline.Selection.Clear()
                                               If c IsNot Nothing Then timeline.Selection.Add(c)
                                               timeline.Invalidate()
                                               SelectionChanged()
                                           End Sub
            AddHandler monitor.StatusChanged, Sub(s, text)
                                                  lblProgState.Text = text
                                                  lblProgState.ForeColor = If(text.StartsWith("●"), Theme.Success, Theme.Muted)
                                              End Sub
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
                lblTime, lblTotal, lblProgState)
            ' Σε στενό παράθυρο ο χρόνος πάει στη δεύτερη γραμμή αντί να κόβεται.
            transport.WrapContents = True
            transport.Padding = New Padding(4, 4, 4, 2)
            tip.SetToolTip(monitor, Loc.L("ed.mon.program.tip"))
            Dim previewArea As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2}
            ' Η στήλη ακολουθεί το πλάτος του χώρου (αλλιώς σε στενά παράθυρα η προεπισκόπηση πήγαινε κάτω από τον Inspector).
            previewArea.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
            previewArea.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            previewArea.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            previewArea.Controls.Add(monitor, 0, 0)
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
                IconBtn(Icons.Filter, Loc.L("ed.tl.fxlist"), Sub() ShowBinPage(True), tip),
                IconBtn(Icons.Font, Loc.L("ed.tl.text"), Sub() DoAddText(), tip),
                Sep(),
                TrackBtn("V", Loc.L("ed.tl.addvideo"), TrackKind.Video),
                TrackBtn("A", Loc.L("ed.tl.addaudio"), TrackKind.Audio),
                TrackBtn("FX", Loc.L("ed.tl.addfx"), TrackKind.Effect),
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
                                              splitLeft.SplitterDistance = 264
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
            AddHandler timeline.EffectDropped, Sub(s, d) AddEffectAt(d.Id, d.Time, d.Track)
            AddHandler timeline.CutClicked, Sub(s, d) ShowCutMenu(d.A, d.B, d.Location)
            AddHandler inspector.Changing, Sub(s, key) BeginEdit(key)
            AddHandler inspector.Changed, Sub() EndEdit(False)
            AddHandler inspector.AutoCropRequested, AddressOf AutoCrop
            AddHandler inspector.CropRequested, Sub(s, c)
                                                    Pause()
                                                    monitor.BeginCrop(c)
                                                End Sub
            AddHandler monitor.AutoCropRequested, Sub(s, c) AutoCropThenRefresh(c)
            AddHandler inspector.InternalSubtitleRequested, Sub(s, e) UseInternalSubtitle(e.Path, e.Stream)
            AddHandler _cache.Updated, Sub()
                                           If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub()
                                                                                                          timeline.Invalidate()
                                                                                                          RefreshBinImages()
                                                                                                      End Sub)
                                       End Sub
            AddHandler tmr.Tick, AddressOf OnTick
            AddHandler DragEnter, AddressOf OnDragEnterFiles
            AddHandler DragDrop, AddressOf OnDropFiles
            AddHandler cbPreset.SelectedIndexChanged, Sub()
                                                          If _loadingPresets Then Return
                                                          Dim p = TryCast(cbPreset.SelectedItem, Preset)
                                                          If p IsNot Nothing Then tip.SetToolTip(cbPreset, BatchPanel.Describe(p))
                                                          If p IsNot Nothing AndAlso p IsNot _tempPreset Then AppState.Settings.LastPreset = p.Name
                                                          UpdateExportSummary()
                                                      End Sub
            _presetsHandler = Sub(s, e) If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub() LoadPresets()) Else If Not IsDisposed Then LoadPresets()
            AddHandler AppState.PresetsChanged, _presetsHandler
            _encodersHandler = Sub(s, e) If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub() UpdateExportSummary())
            AddHandler AppState.EncodersChanged, _encodersHandler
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
            Dim want = If(currentObj IsNot Nothing AndAlso currentObj Is _tempPreset, _tempPreset, AppState.ResolvePreset(name))
            Dim idx = If(want Is Nothing, -1, cbPreset.Items.IndexOf(want))
            If idx < 0 Then idx = cbPreset.Items.IndexOf(AppState.ResolvePreset(BuiltInPresets.HandBrakeDefaultName))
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
                StartAt(timeline.Playhead)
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

        ' ================= Υπότιτλοι από ροή βίντεο του έργου =================

        Private ReadOnly _subCues As New Dictionary(Of String, List(Of SubtitleCue))(StringComparer.OrdinalIgnoreCase)
        Private _linkedSubText As String = ""
        Private _loadingSubs As String = ""

        ''' <summary>Ο χρήστης διάλεξε υπότιτλο μέσα σε βίντεο του έργου (από τον Inspector).</summary>
        Private Async Sub UseInternalSubtitle(path As String, streamIndex As Integer)
            Dim key = path & "|" & streamIndex.ToString()
            If Not _subCues.ContainsKey(key) Then
                If Not Await LoadSubCuesAsync(path, streamIndex) Then Return
            End If
            BeginEdit("subs")
            _project.SubtitleFromPath = path
            _project.SubtitleFromStream = streamIndex
            Directory.CreateDirectory(IO.Path.Combine(AppPaths.DataDir, "subs"))
            _project.SubtitlePath = IO.Path.Combine(AppPaths.DataDir, "subs", "linked_" & Guid.NewGuid().ToString("N").Substring(0, 10) & ".srt")
            _linkedSubText = ""
            EndEdit(True)
        End Sub

        Private Async Function LoadSubCuesAsync(path As String, streamIndex As Integer) As Task(Of Boolean)
            Dim key = path & "|" & streamIndex.ToString()
            If _loadingSubs = key Then Return False
            _loadingSubs = key
            Try
                Dim info As MediaInfo = Nothing
                If Not _media.TryGetValue(path, info) Then info = Await AppState.Tools.ProbeAsync(path, CancellationToken.None)
                Dim s = info.Streams.FirstOrDefault(Function(x) x.Index = streamIndex)
                If s Is Nothing Then Return False
                lblStatus.Text = Loc.L("subs.loading")
                Dim r = Await FfmpegRunner.CaptureAsync(AppState.Tools.FfmpegPath, SubtitleTracks.SrtToStdoutArgs(info, s), CancellationToken.None, 300000)
                Dim cues = SubtitleTracks.ParseSrt(r.StdOut)
                _subCues(key) = cues
                lblStatus.Text = Loc.L("ed.subs.loaded", cues.Count, s.Describe())
                AppLog.Write("editor subtitles: " & IO.Path.GetFileName(path) & " #" & streamIndex & " · " & cues.Count & " lines")
                Return True
            Catch ex As Exception
                AppLog.Write(ex, "editor subtitles")
                lblStatus.Text = ex.Message
                Return False
            Finally
                _loadingSubs = ""
            End Try
        End Function

        ''' <summary>
        ''' Ξαναγράφει το αρχείο υποτίτλων από τη ροή του βίντεο ώστε να ακολουθεί τα κλιπ (κοψίματα, μετακινήσεις, ταχύτητα).
        ''' Γράφει μόνο όταν αλλάξει κάτι.
        ''' </summary>
        Private Async Sub SyncLinkedSubtitles()
            If _project Is Nothing OrElse _project.SubtitleFromPath = "" OrElse _project.SubtitlePath = "" Then Return
            Dim key = _project.SubtitleFromPath & "|" & _project.SubtitleFromStream.ToString()
            If Not _subCues.ContainsKey(key) Then
                If Not AppState.Tools.IsAvailable OrElse Not File.Exists(_project.SubtitleFromPath) Then Return
                If Not Await LoadSubCuesAsync(_project.SubtitleFromPath, _project.SubtitleFromStream) Then Return
            End If
            Dim clips = _project.TracksOf(TrackKind.Video).SelectMany(Function(t) t.Clips).
                        Where(Function(c) String.Equals(c.SourcePath, _project.SubtitleFromPath, StringComparison.OrdinalIgnoreCase)).ToList()
            Dim text = SubtitleTracks.MapToTimeline(_subCues(key), clips)
            If text = _linkedSubText AndAlso File.Exists(_project.SubtitlePath) Then Return
            Try
                Directory.CreateDirectory(IO.Path.GetDirectoryName(_project.SubtitlePath))
                File.WriteAllText(_project.SubtitlePath, text, New System.Text.UTF8Encoding(False))
                _linkedSubText = text
                monitor.RequestFrame()
            Catch ex As Exception
                AppLog.Write(ex, "linked subtitles")
            End Try
        End Sub

        Private Sub UpdateUi()
            SyncLinkedSubtitles()
            UpdateBinEmpty()
            btnUndo.Enabled = _history.CanUndo
            btnRedo.Enabled = _history.CanRedo
            Dim sel = timeline.Selection.ToList()
            Dim canUnlink = sel.Any(Function(c) c.LinkId <> "")
            btnLink.Glyph = If(canUnlink OrElse sel.Count < 2, Icons.Unlink, Icons.Link)
            tip.SetToolTip(btnLink, If(canUnlink OrElse sel.Count < 2, Loc.L("ed.tl.unlink"), Loc.L("ed.tl.link")))
            btnLink.Invalidate()
            btnExport.Enabled = Not _busy AndAlso _project.Duration > 0
            UpdateExportSummary()
            UpdateTime()
            RaiseEvent TitleChanged(Me, EventArgs.Empty)
        End Sub

        ''' <summary>Γράφει τι θα βγει στην εξαγωγή με πραγματικές τιμές και δείχνει την επιλογή HDR όταν υπάρχει βίντεο HDR.</summary>
        Private Sub UpdateExportSummary()
            Dim preset = ExportPreset()
            Dim hdr = _project.AllClips.FirstOrDefault(Function(c) c.Kind = TrackKind.Video AndAlso c.Info IsNot Nothing AndAlso c.Info.IsHdr)
            chkHdrEd.Visible = hdr IsNot Nothing
            If hdr IsNot Nothing Then chkHdrEd.Text = Loc.L("ed.hdr.found", hdr.Info.HdrLabel)
            lblExportSum.Text = If(preset Is Nothing OrElse _project.Duration <= 0, "", "→ " & TimelineRenderer.ExportSummary(_project, preset, AppState.AvailableEncoders))
        End Sub

        ''' <summary>Το preset της εξαγωγής με την επιλογή HDR.</summary>
        Private Function ExportPreset() As Preset
            Dim baseP = TryCast(cbPreset.SelectedItem, Preset)
            If baseP Is Nothing Then Return Nothing
            Dim p = baseP.Clone()
            p.Name = baseP.Name
            p.BuiltIn = baseP.BuiltIn
            p.KeepHdr = chkHdrEd.Checked
            Return p
        End Function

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
            monitor.InvalidateOverlay()
            UpdateUi()
        End Sub

        ' ================= Βιβλιοθήκη: μικρογραφίες και FX =================

        Private Sub ShowBinPage(fx As Boolean)
            mediaList.Visible = Not fx
            fxList.Visible = fx
            If fx Then EnsureFxPreviews()
            btnFiles.Checked = Not fx
            btnFx.Checked = fx
            btnFiles.Invalidate() : btnFx.Invalidate()
        End Sub

        Private Sub BuildFxList()
            fxList.BeginUpdate()
            fxList.Items.Clear()
            fxList.Groups.Clear()
            fxThumbs.Images.Clear()
            _fxIndex.Clear()
            For Each cat In [Enum].GetValues(Of EffectCategory)()
                Dim g = fxList.Groups.Add(cat.ToString(), Effects.CategoryName(cat))
                For Each d In Effects.All.Where(Function(x) x.Category = cat)
                    Dim idx = fxThumbs.Images.Count
                    Dim frames As Bitmap() = Nothing
                    fxThumbs.Images.Add(If(_fxFrames.TryGetValue(d.Id, frames), frames(PreviewStill(d)), FxPlaceholder(d)))
                    Dim it As New ListViewItem(Effects.DisplayName(d.Id), idx, g) With {.Tag = d.Id,
                        .ToolTipText = Effects.DisplayName(d.Id) & Environment.NewLine & Loc.L(If(d.IsTransition, "ed.fx.tip.transition", "ed.fx.tip.effect"))}
                    fxList.Items.Add(it)
                    _fxIndex(d.Id) = idx
                Next
            Next
            fxList.EndUpdate()
        End Sub

        ''' <summary>Το καρέ που δείχνει η λίστα όταν δεν περνά το ποντίκι (μεταβάσεις: η μέση).</summary>
        Private Shared Function PreviewStill(d As EffectDef) As Integer
            Return If(d.IsTransition, EffectPreview.Frames \ 2, Math.Min(EffectPreview.Frames - 1, 6))
        End Function

        Private Function FxPlaceholder(d As EffectDef) As Bitmap
            Dim bmp As New Bitmap(ThumbW, ThumbH)
            Using g = Graphics.FromImage(bmp)
                g.Clear(Color.FromArgb(32, 70, 72))
                Using p As New Pen(Color.FromArgb(70, 255, 255, 255))
                    g.DrawRectangle(p, 0, 0, ThumbW - 1, ThumbH - 1)
                End Using
                Using b As New SolidBrush(Color.FromArgb(200, 230, 240, 240)), f As New Font(Font.FontFamily, 8.5F)
                    Dim sf As New StringFormat With {.Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center}
                    g.DrawString(Effects.DisplayName(d.Id), f, b, New RectangleF(4, 0, ThumbW - 8, ThumbH), sf)
                End Using
            End Using
            Return bmp
        End Function

        ''' <summary>Φτιάχνει (μία φορά, στο παρασκήνιο) τα δείγματα των εφέ με ffmpeg και τα κρατά στον φάκελο temp.</summary>
        Private Async Sub EnsureFxPreviews()
            If _fxPreviewsStarted OrElse Not AppState.Tools.IsAvailable Then Return
            _fxPreviewsStarted = True
            Try
                Dim dir = Path.Combine(AppPaths.TempDir, "fxprev" & ThumbW & "x" & ThumbH & "v2")
                Directory.CreateDirectory(dir)
                Dim a = Path.Combine(dir, "sample_a.png"), b = Path.Combine(dir, "sample_b.png")
                If Not File.Exists(a) OrElse Not File.Exists(b) Then
                    Using s1 = SampleFrame(False), s2 = SampleFrame(True)
                        s1.Save(a, Imaging.ImageFormat.Png)
                        s2.Save(b, Imaging.ImageFormat.Png)
                    End Using
                End If
                For Each d In Effects.All
                    If IsDisposed Then Return
                    Dim file = Path.Combine(dir, d.Id & ".bmp")
                    Dim bytes As Byte() = Nothing
                    If IO.File.Exists(file) Then
                        bytes = Await IO.File.ReadAllBytesAsync(file)
                    Else
                        bytes = Await FfmpegRunner.CaptureBytesAsync(AppState.Tools.FfmpegPath, EffectPreview.Args(d.Id, a, b, ThumbW, ThumbH), CancellationToken.None, 30000)
                        If bytes IsNot Nothing AndAlso bytes.Length > 54 Then Await IO.File.WriteAllBytesAsync(file, bytes)
                    End If
                    If bytes Is Nothing OrElse bytes.Length <= 54 OrElse IsDisposed Then Continue For
                    Dim frames(EffectPreview.Frames - 1) As Bitmap
                    Using ms As New MemoryStream(bytes), strip As New Bitmap(ms)
                        For i = 0 To frames.Length - 1
                            frames(i) = strip.Clone(New Rectangle(i * ThumbW, 0, ThumbW, Math.Min(ThumbH, strip.Height)), Imaging.PixelFormat.Format24bppRgb)
                        Next
                    End Using
                    _fxFrames(d.Id) = frames
                    Dim idx As Integer
                    If _fxIndex.TryGetValue(d.Id, idx) AndAlso idx < fxThumbs.Images.Count Then
                        fxThumbs.Images(idx) = frames(PreviewStill(d))
                        fxList.Invalidate()
                    End If
                Next
            Catch ex As Exception
                AppLog.Write(ex, "fx previews")
            End Try
        End Sub

        ''' <summary>Κινούμενο δείγμα του εφέ κάτω από το ποντίκι.</summary>
        Private Sub FxHoverTick()
            Dim it = _fxHover
            If it Is Nothing OrElse Not fxList.Visible Then Return
            Dim id = CStr(it.Tag)
            Dim frames As Bitmap() = Nothing
            If Not _fxFrames.TryGetValue(id, frames) Then Return
            _fxHoverFrame = (_fxHoverFrame + 1) Mod frames.Length
            fxThumbs.Images(it.ImageIndex) = frames(_fxHoverFrame)
            fxList.Invalidate(it.Bounds)
        End Sub

        Private Sub SetFxHover(it As ListViewItem)
            If it Is _fxHover Then Return
            Dim old = _fxHover
            _fxHover = it
            _fxHoverFrame = 0
            If old IsNot Nothing Then
                Dim frames As Bitmap() = Nothing
                Dim def = Effects.Find(CStr(old.Tag))
                If def IsNot Nothing AndAlso _fxFrames.TryGetValue(def.Id, frames) Then
                    fxThumbs.Images(old.ImageIndex) = frames(PreviewStill(def))
                    fxList.Invalidate(old.Bounds)
                End If
            End If
            If it Is Nothing Then fxHoverTimer.Stop() Else fxHoverTimer.Start()
        End Sub

        ''' <summary>Εικόνα-δείγμα για τα εφέ: τοπίο (A) και το ίδιο τοπίο τη νύχτα (B, για τις μεταβάσεις).</summary>
        Private Shared Function SampleFrame(night As Boolean) As Bitmap
            Dim bmp As New Bitmap(320, 180)
            Using g = Graphics.FromImage(bmp)
                g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
                Dim top = If(night, Color.FromArgb(20, 24, 60), Color.FromArgb(255, 150, 80))
                Dim bottom = If(night, Color.FromArgb(70, 50, 120), Color.FromArgb(60, 90, 160))
                Using b As New Drawing2D.LinearGradientBrush(New Rectangle(0, 0, 320, 180), top, bottom, 90.0F)
                    g.FillRectangle(b, 0, 0, 320, 180)
                End Using
                Using b As New SolidBrush(If(night, Color.FromArgb(235, 235, 255), Color.FromArgb(255, 232, 160)))
                    g.FillEllipse(b, If(night, 60, 200), 34, 44, 44)
                End Using
                If night Then
                    Using b As New SolidBrush(Color.White)
                        For Each pt In {New Point(150, 20), New Point(230, 40), New Point(280, 18), New Point(30, 60), New Point(190, 70)}
                            g.FillEllipse(b, pt.X, pt.Y, 3, 3)
                        Next
                    End Using
                End If
                Using b As New SolidBrush(If(night, Color.FromArgb(14, 16, 34), Color.FromArgb(34, 46, 78)))
                    g.FillPolygon(b, {New Point(0, 180), New Point(0, 125), New Point(70, 82), New Point(140, 130), New Point(205, 98), New Point(320, 140), New Point(320, 180)})
                End Using
                Using b As New SolidBrush(If(night, Color.FromArgb(30, 40, 80), Color.FromArgb(60, 120, 170)))
                    g.FillRectangle(b, 0, 148, 320, 32)
                End Using
                Using p As New Pen(Color.FromArgb(120, 255, 255, 255), 2)
                    g.DrawLine(p, 30, 160, 110, 160) : g.DrawLine(p, 170, 168, 280, 168)
                End Using
            End Using
            Return bmp
        End Function

        ''' <summary>Προσθέτει εφέ από τη λίστα FX (οι μεταβάσεις πάνε στο κοντινότερο σημείο κοπής).</summary>
        Private Sub AddEffectAt(effectId As String, t As Double, track As Track)
            Dim def = Effects.Find(effectId)
            If def Is Nothing Then Return
            If Not _project.AllClips.Any(Function(c) c.Kind = TrackKind.Video) AndAlso Not def.IsTransition Then
                If _project.Duration <= 0 Then
                    lblStatus.Text = Loc.L("ed.fx.novideo")
                    Return
                End If
            End If
            Dim clip As TimelineClip = Nothing
            _history.Push(_project)
            _lastKey = ""
            clip = TimelineOps.AddEffect(_project, effectId, t, track)
            If clip Is Nothing Then
                AppLog.Write("fx not added: " & effectId & " at " & t.ToString("0.00", Globalization.CultureInfo.InvariantCulture))
                _history.DiscardLast()
                lblStatus.Text = Loc.L(If(def.IsTransition, "ed.crossfade.none", "ed.fx.novideo"))
                Media.SystemSounds.Beep.Play()
                Return
            End If
            timeline.Selection.Clear()
            timeline.Selection.Add(clip)
            EndEdit(True)
            Dim edge = If(def.IsTransition, TimelineOps.EdgeOf(_project, clip), Nothing)
            If edge IsNot Nothing AndAlso Not TimelineOps.Transitions(_project).Values.Any(Function(x) x.Fx Is clip) Then
                lblStatus.Text = Loc.L(If(edge.Value.IsIn, "ed.fx.edge.in", "ed.fx.edge.out"), Effects.DisplayName(effectId))
            Else
                lblStatus.Text = Loc.L("ed.fx.added", Effects.DisplayName(effectId), _project.TrackName(_project.TrackOf(clip)))
            End If
            AppLog.Write("fx added: " & effectId & " " & clip.Start.ToString("0.00", Globalization.CultureInfo.InvariantCulture) & "–" & clip.End.ToString("0.00", Globalization.CultureInfo.InvariantCulture))
        End Sub

        ''' <summary>Μικρογραφία για τη βιβλιοθήκη: εικόνα/καρέ, διάρκεια και σήμα είδους.</summary>
        Private Function BinImage(info As MediaInfo) As Bitmap
            Dim bmp As New Bitmap(ThumbW, ThumbH)
            Using g = Graphics.FromImage(bmp)
                g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
                g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
                g.Clear(Color.FromArgb(28, 28, 32))
                Dim poster = _cache.GetPoster(info.Path)
                If poster IsNot Nothing Then
                    Dim k = Math.Max(ThumbW / CDbl(poster.Width), ThumbH / CDbl(poster.Height))
                    Dim w = CInt(poster.Width * k), h = CInt(poster.Height * k)
                    g.DrawImage(poster, (ThumbW - w) \ 2, (ThumbH - h) \ 2, w, h)
                ElseIf Not info.HasVideo Then
                    Dim wave = _cache.GetWave(info.Path)
                    Using b As New SolidBrush(Color.FromArgb(46, 139, 87))
                        g.FillRectangle(b, 0, 0, ThumbW, ThumbH)
                    End Using
                    If wave IsNot Nothing AndAlso wave.Length > 0 Then
                        Using p As New Pen(Color.FromArgb(210, 230, 255, 230))
                            For x = 0 To ThumbW - 1
                                Dim i0 = CInt(x / CDbl(ThumbW) * wave.Length), i1 = Math.Max(i0, CInt((x + 1) / CDbl(ThumbW) * wave.Length) - 1)
                                Dim m = 0.0F
                                For i = i0 To Math.Min(wave.Length - 1, i1)
                                    m = Math.Max(m, wave(i))
                                Next
                                Dim hh = m * (ThumbH / 2.0F - 6)
                                g.DrawLine(p, x, ThumbH / 2.0F - hh, x, ThumbH / 2.0F + hh)
                            Next
                        End Using
                    End If
                End If
                ' Σήμα είδους
                Dim glyph = If(info.IsImage, Icons.Picture, If(info.HasVideo, Icons.Video, Icons.Music))
                Using b As New SolidBrush(Color.FromArgb(170, 0, 0, 0))
                    g.FillEllipse(b, 3, 3, 20, 20)
                End Using
                Icons.Draw(g, glyph, New RectangleF(3, 3, 20, 20), Color.White, 10)
                ' Διάρκεια
                If Not info.IsImage Then
                    Dim txt = TimeUtil.ToDisplay(info.Duration, False)
                    Using f As New Font("Segoe UI", 7.5F, FontStyle.Bold)
                        Dim sz = TextRenderer.MeasureText(txt, f, Size.Empty, TextFormatFlags.NoPadding)
                        Dim r As New Rectangle(ThumbW - sz.Width - 8, ThumbH - sz.Height - 5, sz.Width + 5, sz.Height + 2)
                        Using path = IconButton.RoundRect(New RectangleF(r.X, r.Y, r.Width, r.Height), 3), b As New SolidBrush(Color.FromArgb(190, 0, 0, 0))
                            g.FillPath(b, path)
                        End Using
                        TextRenderer.DrawText(g, txt, f, r, Color.White, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
                    End Using
                End If
            End Using
            Return bmp
        End Function

        Private Sub AddBinItem(info As MediaInfo)
            thumbs.Images.Add(info.Path, BinImage(info))
            Dim tipText = info.Path & Environment.NewLine & If(info.IsImage, info.Width.ToString() & "×" & info.Height.ToString(),
                          TimeUtil.ToDisplay(info.Duration, False) & If(info.HasVideo, " · " & info.DisplayWidth.ToString() & "×" & info.DisplayHeight.ToString(), ""))
            mediaList.Items.Add(New ListViewItem(Path.GetFileName(info.Path)) With {.Tag = info.Path, .ToolTipText = tipText, .ImageKey = info.Path})
        End Sub

        ''' <summary>Ανανεώνει τις μικρογραφίες όταν έρθουν από το παρασκήνιο.</summary>
        Private Sub RefreshBinImages()
            For Each it As ListViewItem In mediaList.Items
                Dim info As MediaInfo = Nothing
                If Not _media.TryGetValue(CStr(it.Tag), info) Then Continue For
                Dim idx = thumbs.Images.IndexOfKey(info.Path)
                If idx < 0 Then Continue For
                If _binReady.Contains(info.Path) Then Continue For
                Dim ready = _cache.GetPoster(info.Path) IsNot Nothing OrElse (Not info.HasVideo AndAlso _cache.GetWave(info.Path) IsNot Nothing)
                If Not ready Then Continue For
                _binReady.Add(info.Path)
                Dim old = thumbs.Images(idx)
                thumbs.Images(idx) = BinImage(info)
                old.Dispose()
            Next
            mediaList.Invalidate()
        End Sub

        Private ReadOnly _binReady As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

        ' ================= Αρχεία =================

        Private Sub OnDragEnterFiles(sender As Object, e As DragEventArgs)
            If e.Data IsNot Nothing AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
        End Sub

        Private Sub OnDropFiles(sender As Object, e As DragEventArgs)
            Dim files = TryCast(e.Data?.GetData(DataFormats.FileDrop), String())
            If files IsNot Nothing Then AddFiles(files)
        End Sub

        Private btnBinImport As Control
        Private btnBinEmpty As Button

        ' Το μεγάλο κουμπί «Εισαγωγή» φαίνεται όσο η λίστα αρχείων είναι άδεια.
        Private Sub UpdateBinEmpty()
            If btnBinEmpty Is Nothing Then Return
            Dim show = mediaList.Visible AndAlso mediaList.Items.Count = 0
            btnBinEmpty.Visible = show
            If show Then btnBinEmpty.BringToFront()
        End Sub

        ' Εισαγωγή βίντεο, ήχου ή εικόνων (και από το μενού Αρχείο, Ctrl+I).
        Public Sub ImportMedia()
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
                    list.AddRange(Directory.EnumerateFiles(f).Where(AddressOf OutputNaming.IsEditorFile).OrderBy(Function(x) x))
                ElseIf File.Exists(f) AndAlso OutputNaming.IsEditorFile(f) Then
                    list.Add(f)
                End If
            Next
            For Each f In list
                Try
                    Dim info As MediaInfo = Nothing
                    If Not _media.TryGetValue(f, info) Then
                        lblStatus.Text = Loc.L("job.analyzing") & " " & Path.GetFileName(f)
                        info = Await AppState.Tools.ProbeAsync(f, CancellationToken.None)
                        If info.Duration <= 0 AndAlso Not info.IsImage Then Throw New InvalidDataException(Loc.L("err.noduration"))
                        If Not info.HasVideo AndAlso Not info.HasAudio Then Throw New InvalidDataException(Loc.L("err.noduration"))
                        _media(f) = info
                        AddBinItem(info)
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
                If Not info.HasVideo AndAlso at Is Nothing AndAlso info.HasAudio Then
                    Dim audios = _project.TracksOf(TrackKind.Audio)
                    at = If(audios.Count > 1, audios(1), audios(0))
                End If
                Dim start = t
                If start < 0 Then
                    If info.HasVideo Then
                        start = TimelineOps.EndOfTrack(If(vt, _project.TracksOf(TrackKind.Video)(0)))
                        If info.HasAudio AndAlso Not info.IsImage Then start = Math.Max(start, TimelineOps.EndOfTrack(If(at, _project.TracksOf(TrackKind.Audio)(0))))
                    Else
                        start = TimelineOps.EndOfTrack(at)
                    End If
                End If
                added.AddRange(TimelineOps.AddMedia(_project, info, start, vt, at))
                If t >= 0 Then t = start + If(info.IsImage, TimelineOps.ImageDuration, info.Duration)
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
                Dim paths = p.AllClips.Where(Function(c) c.HasSource).Select(Function(c) c.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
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

        ''' <summary>Μενού στο κουμπί μιας κοπής: διάλεξε μετάβαση, διάρκεια ή αφαίρεσέ τη.</summary>
        Private Sub ShowCutMenu(a As TimelineClip, b As TimelineClip, location As Point)
            Dim trans = TimelineOps.Transitions(_project)
            Dim existing = If(trans.ContainsKey(b), trans(b).Fx, Nothing)
            Dim cutT = b.Start
            Dim m As New ContextMenuStrip
            Dim head As New ToolStripMenuItem(Loc.L(If(existing Is Nothing, "tl.cut.menu.add", "tl.cut.menu.edit"))) With {.Enabled = False}
            m.Items.Add(head)
            For Each d In Effects.All.Where(Function(x) x.IsTransition)
                Dim id = d.Id
                Dim it As New ToolStripMenuItem(Effects.DisplayName(id)) With {.Checked = existing IsNot Nothing AndAlso existing.Effect = id}
                AddHandler it.Click, Sub()
                                         If existing Is Nothing Then
                                             AddEffectAt(id, cutT, Nothing)
                                         Else
                                             BeginEdit()
                                             existing.Effect = id
                                             EndEdit(True)
                                         End If
                                     End Sub
                m.Items.Add(it)
            Next
            If existing IsNot Nothing Then
                m.Items.Add(New ToolStripSeparator())
                Dim durMenu As New ToolStripMenuItem(Loc.L("tl.cut.duration"))
                For Each sec In {0.5, 1.0, 1.5, 2.0, 3.0}
                    Dim d = sec
                    Dim it As New ToolStripMenuItem(d.ToString("0.#", Globalization.CultureInfo.InvariantCulture) & " s") With {.Checked = Math.Abs(existing.Duration - d) < 0.01}
                    AddHandler it.Click, Sub()
                                             Dim dd = Math.Max(0.1, Math.Min(d, Math.Min(a.Duration, b.Duration)))
                                             BeginEdit()
                                             existing.SourceIn = 0
                                             existing.SourceOut = dd
                                             existing.Start = Math.Max(0, cutT - dd / 2)
                                             EndEdit(True)
                                         End Sub
                    durMenu.DropDownItems.Add(it)
                Next
                m.Items.Add(durMenu)
                m.Items.Add(Loc.L("tl.cut.remove"), Nothing, Sub()
                                                                  BeginEdit()
                                                                  _project.TrackOf(existing)?.Clips.Remove(existing)
                                                                  timeline.Selection.Remove(existing)
                                                                  EndEdit(True)
                                                              End Sub)
            End If
            Theme.Apply(m)
            m.Show(timeline, location)
        End Sub

        ''' <summary>Crossfade (ως εφέ στο FX) στο σημείο κοπής κοντά στην κεφαλή.</summary>
        Private Sub DoCrossfade()
            Dim tol = Math.Max(0.5, 16 / timeline.PixelsPerSecond)
            Dim cut = TimelineOps.FindCut(_project, timeline.Playhead, tol)
            If cut Is Nothing Then
                lblStatus.Text = Loc.L("ed.crossfade.none")
                Media.SystemSounds.Beep.Play()
                Return
            End If
            AddEffectAt("crossfade", cut.Value.T, Nothing)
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

        Private Async Sub AutoCropThenRefresh(c As TimelineClip)
            AutoCrop(Me, c)
            ' Περιμένει να τελειώσει η ανίχνευση και περνά το αποτέλεσμα στο πλαίσιο της προεπισκόπησης.
            Do While _busy
                Await Task.Delay(150)
            Loop
            monitor.RefreshCropFromClip()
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

        ''' <summary>Δείχνει το καρέ της γραμμής χρόνου στη θέση t (σε παύση).</summary>
        Private Sub ShowFrameAt(t As Double)
            monitor.Playhead = t
            monitor.Project = _project
            monitor.Revision = _revision
            monitor.RequestFrame()
            monitor.InvalidateOverlay()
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

        Private Sub StartAt(t As Double)
            monitor.Project = _project
            monitor.Revision = _revision
            If Not monitor.StartLive(t) Then
                _playing = False
                btnPlay.Glyph = Icons.Play : btnPlay.Invalidate()
            End If
        End Sub

        Private Sub Pause()
            If Not _playing Then Return
            _playing = False
            btnPlay.Glyph = Icons.Play : btnPlay.Invalidate()
            monitor.StopLive()
            ShowFrameAt(timeline.Playhead)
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
                If Not _playing Then Return
                Dim ended As Boolean
                Dim t = monitor.LiveTime(ended)
                If t = -2 Then
                    ' Η ζωντανή ροή απέτυχε: σταματάμε εκεί που ήμασταν (όχι στο τέλος) και δείχνουμε γιατί.
                    Dim why = monitor.LiveError
                    Pause()
                    lblStatus.Text = Loc.L("ed.pg.error") & If(why <> "", " " & why.Replace(Environment.NewLine, " "), "")
                    Return
                End If
                If t < 0 Then Return
                If ended OrElse t >= _project.Duration - 0.001 Then
                    t = _project.Duration
                    timeline.Playhead = t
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
                Case Keys.Control Or Keys.R : monitor.RenderNow() : Return True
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
            Dim missing = _project.AllClips.Where(Function(c) c.HasSource AndAlso (c.Info Is Nothing OrElse Not File.Exists(c.SourcePath))).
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
            Dim first = _project.AllClips.FirstOrDefault(Function(c) c.HasSource)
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
            Dim preset = ExportPreset()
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
            TimelineOps.AddEffect(p, "crossfade", 19)
            Dim grade = TimelineOps.AddEffect(p, "vintage", 9, Nothing, 7)
            grade.FadeIn = 1 : grade.FadeOut = 1
            Dim music = TimelineOps.AddMedia(p, mk("Μουσική.mp3", 40, False, True), 0, Nothing, p.TracksOf(TrackKind.Audio)(1))(0)
            music.Volume = 0.4 : music.FadeIn = 2 : music.FadeOut = 3
            Dim v2 = p.AddTrack(TrackKind.Video)
            Dim logo = TimelineOps.AddMedia(p, mk("Λογότυπο.png", 0, True, False), 3, v2)(0)
            logo.Scale = 0.25 : logo.PosX = 0.85 : logo.PosY = 0.18
            Dim t = TimelineOps.AddText(p, 1, "Καλοκαίρι 2026", 4)
            t.FadeIn = 0.5 : t.FadeOut = 0.5 : t.Animation = TextAnimation.SlideIn
            p.RangeIn = 2 : p.RangeOut = 24
            For Each x In {"Λίμνη.mp4", "Πάρκο.mp4", "Μουσική.mp3", "Λογότυπο.png"}
                Dim info = p.AllClips.First(Function(c) c.SourcePath.EndsWith(x)).Info
                _media(info.Path) = info
                AddBinItem(info)
            Next
            _project = p
            timeline.Project = p
            timeline.Selection.Clear()
            timeline.Selection.Add(a(0))
            timeline.Playhead = 6.2
            _revision += 1
            _savedRevision = _revision
            monitor.Project = p
            monitor.Playhead = 6.2
            monitor.ShowDemoFrame(DemoFrame())
            inspector.ShowFor(_project, timeline.Selection.ToList())
            UpdateUi()
            timeline.ZoomToFit()
        End Sub

        ''' <summary>Εικόνα-δείγμα για τα στιγμιότυπα (χωρίς ffmpeg).</summary>
        Private Shared Function DemoFrame() As Bitmap
            Dim bmp As New Bitmap(960, 540)
            Using g = Graphics.FromImage(bmp)
                g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
                Using b As New Drawing2D.LinearGradientBrush(New Rectangle(0, 0, 960, 540), Color.FromArgb(255, 140, 70), Color.FromArgb(40, 60, 120), 90.0F)
                    g.FillRectangle(b, 0, 0, 960, 540)
                End Using
                Using b As New SolidBrush(Color.FromArgb(255, 230, 160))
                    g.FillEllipse(b, 600, 120, 140, 140)
                End Using
                Using b As New SolidBrush(Color.FromArgb(30, 40, 70))
                    g.FillPolygon(b, {New Point(0, 540), New Point(0, 380), New Point(220, 250), New Point(420, 390), New Point(620, 300), New Point(960, 420), New Point(960, 540)})
                End Using
                Using b As New SolidBrush(Color.FromArgb(60, 110, 160))
                    g.FillRectangle(b, 0, 440, 960, 100)
                End Using
            End Using
            Return bmp
        End Function

        Friend Sub SelectForDemo(kind As TrackKind)
            timeline.Selection.Clear()
            Dim c = _project.AllClips.FirstOrDefault(Function(x) x.Kind = kind AndAlso (kind <> TrackKind.Effect OrElse Not Effects.IsTransition(x)))
            If c IsNot Nothing Then timeline.Selection.Add(c)
            If kind = TrackKind.Text AndAlso c IsNot Nothing Then
                timeline.Playhead = c.Start + 1
                monitor.Playhead = timeline.Playhead
            End If
            timeline.ZoomToFit()
            timeline.Invalidate()
            SelectionChanged()
        End Sub

        ' ---------- για τον αυτόματο έλεγχο του GUI (--uitest) ----------
        Friend ReadOnly Property TestProject As Project
            Get
                Return _project
            End Get
        End Property
        Friend ReadOnly Property TestTimeline As TimelineControl
            Get
                Return timeline
            End Get
        End Property
        Friend ReadOnly Property TestInspector As Inspector
            Get
                Return inspector
            End Get
        End Property
        Friend ReadOnly Property TestStatus As String
            Get
                Return lblStatus.Text
            End Get
        End Property
        ''' <summary>Ένα βίντεο χωρίς κοπές (όπως όταν ο χρήστης μόλις πρόσθεσε ένα αρχείο).</summary>
        Friend Sub LoadSingleClipForTest()
            Dim m As New MediaInfo With {.Path = "C:\Videos\one.mp4", .Duration = 70, .Width = 1920, .Height = 1080, .Fps = 60, .VideoCodec = "hevc", .AudioCodec = "aac"}
            m.Streams.Add(New StreamInfo With {.Index = 0, .Kind = "video", .Codec = "hevc"})
            m.Streams.Add(New StreamInfo With {.Index = 1, .Kind = "audio", .Codec = "aac"})
            Dim p = Project.CreateDefault()
            TimelineOps.AddMedia(p, m, 0)
            _project = p
            timeline.Project = p
            timeline.Selection.Clear()
            timeline.Playhead = 0
            monitor.Project = p
            UpdateUi()
            timeline.ZoomToFit()
        End Sub
        ''' <summary>
        ''' Απόσταση των πλακιδίων: μικρογραφία + ΔΥΟ γραμμές κειμένου (π.χ. «Θερμοκρασία χρώματος»), ώστε τα ονόματα
        ''' να μην πέφτουν πάνω στην επόμενη σειρά. Υπολογίζεται από τη γραμματοσειρά (και την κλίμακα DPI).
        ''' </summary>
        Private Sub SetTileSpacing(lv As ListView)
            Dim lineH = TextRenderer.MeasureText("Άγ", lv.Font).Height
            Dim h = ThumbH + 2 * lineH + 16
            SendMessage(lv.Handle, LVM_SETICONSPACING, IntPtr.Zero, New IntPtr((h << 16) Or (ThumbW + 12)))
        End Sub

        ''' <summary>Για τον έλεγχο του GUI: πόσα ονόματα πέφτουν πάνω σε πλακίδιο της επόμενης σειράς.</summary>
        Friend Function FxLabelOverlaps() As Integer
            Dim n = 0
            For Each a As ListViewItem In fxList.Items
                Dim la = a.GetBounds(ItemBoundsPortion.Label)
                For Each b As ListViewItem In fxList.Items
                    If a Is b Then Continue For
                    Dim ib = b.GetBounds(ItemBoundsPortion.Icon)
                    If ib.Top > la.Top AndAlso la.IntersectsWith(ib) Then n += 1
                Next
            Next
            Return n
        End Function

        Friend ReadOnly Property BinImportVisibleForTest As Boolean
            Get
                ' Και το «+» χωρά ολόκληρο στη στήλη (δεν κόβεται).
                Dim col = btnBinImport.Parent?.Parent
                Dim fits = col Is Nothing OrElse col.RectangleToScreen(col.ClientRectangle).Contains(btnBinImport.RectangleToScreen(btnBinImport.ClientRectangle))
                Return btnBinEmpty IsNot Nothing AndAlso btnBinEmpty.Visible AndAlso btnBinImport.Visible AndAlso fits
            End Get
        End Property

        Friend ReadOnly Property FxPreviewsReady As Boolean
            Get
                Return _fxFrames.Count >= Effects.All.Count
            End Get
        End Property
        Friend ReadOnly Property TestMonitor As PreviewMonitor
            Get
                Return monitor
            End Get
        End Property

        Friend Sub UseInternalSubtitleForTest(path As String, stream As Integer)
            UseInternalSubtitle(path, stream)
        End Sub
        Friend Sub ShowProjectInspectorForTest()
            timeline.Selection.Clear()
            inspector.ShowFor(_project, Nothing)
        End Sub

        Friend Function FxDebug() As String
            Return "fxList visible=" & fxList.Visible & " size=" & fxList.Size.ToString() & " items=" & fxList.Items.Count &
                   " previews=" & _fxFrames.Count & " screen=" & fxList.RectangleToScreen(fxList.ClientRectangle).ToString()
        End Function
        ''' <summary>Οθόνη (screen) του εφέ στη λίστα FX, αφού γίνει ορατό.</summary>
        Friend Function FxNodeScreenPoint(id As String) As Point
            ShowBinPage(True)
            For Each it As ListViewItem In fxList.Items
                If CStr(it.Tag) = id Then
                    it.EnsureVisible()
                    Application.DoEvents()
                    Dim b = it.GetBounds(ItemBoundsPortion.Icon)
                    Return fxList.PointToScreen(New Point(b.Left + b.Width \ 2, b.Top + b.Height \ 2))
                End If
            Next
            Return Point.Empty
        End Function

        Friend Sub ShowFxListForDemo(show As Boolean)
            ShowBinPage(show)
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                RemoveHandler AppState.PresetsChanged, _presetsHandler
                RemoveHandler AppState.EncodersChanged, _encodersHandler
                tmr.Stop()
                monitor.StopLive()
                _cache.Dispose()
                thumbs.Dispose()
                tip.Dispose()
                exportMenu.Dispose()
            End If
            MyBase.Dispose(disposing)
        End Sub
    End Class

End Namespace
