Option Strict On
Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Windows.Forms
Imports Fotogramma.Core
Imports Vlc = LibVLCSharp.Shared

Namespace UI

    ''' <summary>Καρτέλα επεξεργασίας: προεπισκόπηση, κόψιμο, ένωση, εικόνα, ήχος, υπότιτλοι, ταχύτητα, εργαλεία.</summary>
    Public Class EditorPanel
        Inherits UserControl

        ' --- αναπαραγωγή ---
        Private _libVlc As Vlc.LibVLC
        Private _player As Vlc.MediaPlayer
        Private _media As Vlc.Media
        Private _vlcFailed As Boolean
        Private _pauseWhenPlaying As Boolean
        Private _pendingSeekMs As Long = -1
        Private ReadOnly videoHost As New Panel With {.Dock = DockStyle.Fill, .BackColor = Color.Black, .Tag = "keepcolor"}
        Private _videoView As LibVLCSharp.WinForms.VideoView
        Private ReadOnly lblNoPreview As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Color.Gray,
                                                         .BackColor = Color.Black, .Tag = "keepcolor", .AllowDrop = True}
        Private ReadOnly timeline As New TimelineBar With {.Dock = DockStyle.Fill}
        Private ReadOnly tmr As New System.Windows.Forms.Timer With {.Interval = 100}
        Private ReadOnly lblTime As Label = Lbl("00:00.0 / 00:00.0")
        Private btnPlay As Button

        ' --- κλιπ ---
        Private ReadOnly _clips As New List(Of EditClip)
        Private _current As EditClip
        Private ReadOnly lstClips As New ListBox With {.Size = New Size(350, 110), .IntegralHeight = False, .AllowDrop = True, .HorizontalScrollbar = True}
        Private ReadOnly txtIn As New TextBox With {.Width = 90, .Margin = New Padding(3, 5, 3, 3)}
        Private ReadOnly txtOut As New TextBox With {.Width = 90, .Margin = New Padding(3, 5, 3, 3)}
        Private ReadOnly lblLength As Label = Lbl("", True)

        ' --- επιλογές ---
        Private ReadOnly cbRotate As ComboBox = Combo(170)
        Private ReadOnly chkFlipH As New CheckBox With {.AutoSize = True}
        Private ReadOnly chkFlipV As New CheckBox With {.AutoSize = True}
        Private ReadOnly numCropX As NumericUpDown = Num(0, 16384, 0, 0, 64)
        Private ReadOnly numCropY As NumericUpDown = Num(0, 16384, 0, 0, 64)
        Private ReadOnly numCropW As NumericUpDown = Num(0, 16384, 0, 0, 64)
        Private ReadOnly numCropH As NumericUpDown = Num(0, 16384, 0, 0, 64)
        Private ReadOnly chkMute As New CheckBox With {.AutoSize = True}
        Private ReadOnly numVolume As NumericUpDown = Num(0, 400, 100, 0, 64)
        Private ReadOnly txtAudio As New TextBox With {.Width = 190, .ReadOnly = True, .Margin = New Padding(3, 5, 3, 3)}
        Private ReadOnly txtSubs As New TextBox With {.Width = 190, .ReadOnly = True, .Margin = New Padding(3, 5, 3, 3)}
        Private ReadOnly rbBurn As New RadioButton With {.AutoSize = True, .Checked = True}
        Private ReadOnly rbSoft As New RadioButton With {.AutoSize = True}
        Private ReadOnly cbSpeed As ComboBox = Combo(110)
        Private ReadOnly numGifW As NumericUpDown = Num(120, 1920, 480, 0, 64)
        Private ReadOnly numGifFps As NumericUpDown = Num(5, 30, 15, 0, 50)

        ' --- εξαγωγή ---
        Private ReadOnly cbPreset As ComboBox = Combo(300)
        Private ReadOnly chkFast As New CheckBox With {.AutoSize = True, .Margin = New Padding(6, 8, 3, 3)}
        Private ReadOnly pb As New ProgressBar With {.Width = 220, .Height = 18, .Maximum = 1000, .Margin = New Padding(6, 9, 3, 3)}
        Private ReadOnly lblStatus As Label = Lbl("", True)
        Private btnExport, btnCancel As Button
        Private ReadOnly _busyControls As New List(Of Control)
        Private ReadOnly tip As New ToolTip
        Private _cts As CancellationTokenSource
        Private _busy As Boolean
        Private _loadingPresets As Boolean
        Private _rightScroll As Panel

        Public Event Finished As EventHandler(Of String)
        Private ReadOnly _presetsHandler As EventHandler

        Public ReadOnly Property IsBusy As Boolean
            Get
                Return _busy
            End Get
        End Property

        Public Sub New()
            Dock = DockStyle.Fill
            Padding = New Padding(8)
            AllowDrop = True

            ' ===== Αριστερά: προεπισκόπηση =====
            lblNoPreview.Text = Loc.L("ed.drop")
            videoHost.Controls.Add(lblNoPreview)
            btnPlay = Btn("▶", AddressOf PlayPause, False, tip, Loc.L("ed.tip.play"))
            btnPlay.MinimumSize = New Size(44, 30)
            Dim transport = Flow(
                Btn("⏮", Sub() SeekTo(0), False, tip, Loc.L("ed.tip.start")),
                Btn("−5″", Sub() SeekRelative(-5), False, tip, Loc.L("ed.tip.back")),
                btnPlay,
                Btn("+5″", Sub() SeekRelative(5), False, tip, Loc.L("ed.tip.fwd")),
                Btn("▷|", AddressOf NextFrame, False, tip, Loc.L("ed.tip.frame")),
                lblTime)
            transport.WrapContents = False
            Dim inOut = Flow(
                Btn(Loc.L("ed.setin"), Sub() SetIn(), False, tip, Loc.L("ed.tip.setin")), txtIn,
                Btn(Loc.L("ed.setout"), Sub() SetOut(), False, tip, Loc.L("ed.tip.setout")), txtOut,
                Btn(Loc.L("ed.resetrange"), Sub() ResetRange()), lblLength)
            AddHandler txtIn.Leave, Sub() ApplyRangeText()
            AddHandler txtOut.Leave, Sub() ApplyRangeText()
            AddHandler txtIn.KeyDown, AddressOf RangeKeyDown
            AddHandler txtOut.KeyDown, AddressOf RangeKeyDown
            AddHandler timeline.Seek, Sub(s, t) SeekTo(t)

            Dim left As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4}
            left.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            left.RowStyles.Add(New RowStyle(SizeType.Absolute, 46))
            left.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            left.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            left.Controls.Add(videoHost, 0, 0)
            left.Controls.Add(timeline, 0, 1)
            left.Controls.Add(transport, 0, 2)
            left.Controls.Add(inOut, 0, 3)

            ' ===== Δεξιά: εργαλεία =====
            Dim stack As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoSize = True,
                                                   .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Dock = DockStyle.Top}

            ' Κλιπ
            Dim clipButtons = Flow(
                Btn(Loc.L("ed.clip.add"), AddressOf AddClipClick),
                Btn(Loc.L("ed.clip.remove"), AddressOf RemoveClipClick),
                Btn("▲", Sub() MoveClip(-1), False, tip, Loc.L("ed.tip.up")),
                Btn("▼", Sub() MoveClip(1), False, tip, Loc.L("ed.tip.down")))
            Dim clipBox As New TableLayoutPanel With {.ColumnCount = 1, .AutoSize = True, .Width = 360}
            clipBox.Controls.Add(lstClips)
            clipBox.Controls.Add(clipButtons)
            clipBox.Controls.Add(Hint(Loc.L("ed.clip.hint")))
            lstClips.Width = 350
            AddHandler lstClips.SelectedIndexChanged, AddressOf ClipSelected
            AddHandler lstClips.DragEnter, AddressOf OnDragEnterFiles
            AddHandler lstClips.DragDrop, AddressOf OnDropFiles
            stack.Controls.Add(Group(Loc.L("ed.g.clips"), clipBox))

            ' Εικόνα
            cbRotate.Items.AddRange({New Item(Of Integer)(Loc.L("ed.rot.0"), 0), New Item(Of Integer)(Loc.L("ed.rot.90"), 90),
                                     New Item(Of Integer)(Loc.L("ed.rot.180"), 180), New Item(Of Integer)(Loc.L("ed.rot.270"), 270)})
            cbRotate.SelectedIndex = 0
            chkFlipH.Text = Loc.L("ed.fliph")
            chkFlipV.Text = Loc.L("ed.flipv")
            Dim img = UiKit.Grid()
            AddRow(img, Loc.L("ed.rotate"), cbRotate)
            AddRow(img, Loc.L("ed.mirror"), Flow(chkFlipH, chkFlipV))
            AddRow(img, Loc.L("ed.crop"), Flow(Lbl("X"), numCropX, Lbl("Y"), numCropY))
            AddRow(img, "", Flow(Lbl(Loc.L("ed.crop.w")), numCropW, Lbl(Loc.L("ed.crop.h")), numCropH))
            AddRow(img, "", Flow(Btn(Loc.L("ed.crop.auto"), AddressOf AutoCropClick, False, tip, Loc.L("ed.tip.autocrop")),
                                 Btn(Loc.L("ed.crop.clear"), Sub() ClearCrop())))
            AddRow(img, Nothing, Hint(Loc.L("ed.preview.hint")))
            stack.Controls.Add(Group(Loc.L("ed.g.image"), img))

            ' Ήχος
            chkMute.Text = Loc.L("ed.mute")
            Dim aud = UiKit.Grid()
            AddRow(aud, "", chkMute)
            AddRow(aud, Loc.L("ed.volume"), Flow(numVolume, Lbl("%", True)))
            AddRow(aud, Loc.L("ed.replaceaudio"), Flow(txtAudio, Btn("…", AddressOf BrowseAudio), Btn("✕", Sub() txtAudio.Text = "", False, tip, Loc.L("ed.tip.clear"))))
            AddRow(aud, "", Btn(Loc.L("ed.extractaudio"), AddressOf ExtractAudioClick))
            AddHandler chkMute.CheckedChanged, Sub()
                                                   numVolume.Enabled = Not chkMute.Checked
                                                   txtAudio.Enabled = Not chkMute.Checked
                                               End Sub
            stack.Controls.Add(Group(Loc.L("ed.g.audio"), aud))

            ' Υπότιτλοι
            rbBurn.Text = Loc.L("ed.subs.burn")
            rbSoft.Text = Loc.L("ed.subs.soft")
            Dim subs = UiKit.Grid()
            AddRow(subs, Loc.L("ed.subs.file"), Flow(txtSubs, Btn("…", AddressOf BrowseSubs), Btn("✕", Sub() txtSubs.Text = "", False, tip, Loc.L("ed.tip.clear"))))
            AddRow(subs, "", Flow(rbBurn, rbSoft))
            stack.Controls.Add(Group(Loc.L("ed.g.subs"), subs))

            ' Ταχύτητα
            For Each s In {0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0, 4.0}
                cbSpeed.Items.Add(New Item(Of Double)(s.ToString("0.##", Globalization.CultureInfo.InvariantCulture) & "×", s))
            Next
            SelectValue(cbSpeed, 1.0)
            Dim sp = UiKit.Grid()
            AddRow(sp, Loc.L("ed.speed"), cbSpeed)
            stack.Controls.Add(Group(Loc.L("ed.g.speed"), sp))

            ' Εργαλεία
            Dim tools = UiKit.Grid()
            AddRow(tools, "", Btn(Loc.L("ed.frame"), AddressOf SaveFrameClick, False, tip, Loc.L("ed.tip.frame.save")))
            AddRow(tools, "GIF", Flow(Lbl(Loc.L("ed.gif.width")), numGifW, Lbl("fps"), numGifFps))
            AddRow(tools, "", Btn(Loc.L("ed.gif"), AddressOf GifClick))
            AddRow(tools, "", Btn(Loc.L("ed.testpreview"), AddressOf TestPreviewClick, False, tip, Loc.L("ed.tip.testpreview")))
            stack.Controls.Add(Group(Loc.L("ed.g.tools"), tools))
            numGifW.Value = Math.Max(120, Math.Min(1920, AppState.Settings.GifWidth))
            numGifFps.Value = Math.Max(5, Math.Min(30, AppState.Settings.GifFps))

            ' Οι γραμμές των εργαλείων δεν αναδιπλώνονται (αλλιώς το GroupBox κρατά κενό ύψος).
            For Each g As Control In stack.Controls
                NoWrap(g)
            Next

            Dim rightScroll As New Panel With {.Dock = DockStyle.Fill, .AutoScroll = True}
            rightScroll.Controls.Add(stack)
            _rightScroll = rightScroll

            Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .FixedPanel = FixedPanel.Panel2, .SplitterWidth = 6}
            split.Panel1.Controls.Add(left)
            split.Panel2.Controls.Add(rightScroll)
            AddHandler HandleCreated, Sub()
                                          Try
                                              split.Panel2MinSize = 300
                                              split.SplitterDistance = Math.Max(300, split.Width - 500)
                                          Catch
                                          End Try
                                      End Sub

            ' ===== Κάτω: εξαγωγή =====
            chkFast.Text = Loc.L("ed.fast")
            tip.SetToolTip(chkFast, Loc.L("ed.tip.fast"))
            btnExport = Btn(Loc.L("ed.export"), AddressOf ExportClick, True)
            btnCancel = Btn(Loc.L("common.cancel"), Sub() _cts?.Cancel())
            btnCancel.Enabled = False
            Dim exportBar = Flow(Lbl(Loc.L("ed.preset")), cbPreset, chkFast, btnExport, btnCancel, pb, lblStatus)
            exportBar.Dock = DockStyle.Bottom
            exportBar.Padding = New Padding(0, 6, 0, 0)
            AddHandler cbPreset.SelectedIndexChanged, Sub()
                                                          If _loadingPresets Then Return
                                                          Dim p = TryCast(cbPreset.SelectedItem, Preset)
                                                          If p IsNot Nothing Then tip.SetToolTip(cbPreset, BatchPanel.Describe(p))
                                                      End Sub

            Controls.Add(split)
            Controls.Add(exportBar)

            _busyControls.AddRange(New Control() {clipButtons, btnExport, cbPreset, chkFast, tools})

            AddHandler tmr.Tick, AddressOf OnTick
            AddHandler DragEnter, AddressOf OnDragEnterFiles
            AddHandler DragDrop, AddressOf OnDropFiles
            AddHandler lblNoPreview.DragEnter, AddressOf OnDragEnterFiles
            AddHandler lblNoPreview.DragDrop, AddressOf OnDropFiles
            _presetsHandler = Sub(s, e) If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub() LoadPresets()) Else If Not IsDisposed Then LoadPresets()
            AddHandler AppState.PresetsChanged, _presetsHandler
            LoadPresets()
            UpdateRangeUi()
        End Sub

        ''' <summary>Για τα στιγμιότυπα: κύλιση των εργαλείων στο τέλος.</summary>
        Friend Sub ScrollToolsToEnd()
            _rightScroll.AutoScrollPosition = New Point(0, _rightScroll.DisplayRectangle.Height)
        End Sub

        Private Shared Sub NoWrap(c As Control)
            Dim f = TryCast(c, FlowLayoutPanel)
            If f IsNot Nothing AndAlso f.FlowDirection = FlowDirection.LeftToRight Then f.WrapContents = False
            For Each child As Control In c.Controls
                NoWrap(child)
            Next
        End Sub

        Private Shared Function Hint(text As String) As Label
            Dim l = Lbl(text, True)
            l.MaximumSize = New Size(420, 0)
            Return l
        End Function

        Private Sub LoadPresets()
            _loadingPresets = True
            Dim current = TryCast(cbPreset.SelectedItem, Preset)?.Name
            cbPreset.Items.Clear()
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

        ' ================= Αναπαραγωγή =================

        Private Function EnsurePlayer() As Boolean
            If _player IsNot Nothing Then Return True
            If _vlcFailed Then Return False
            Try
                _libVlc = New Vlc.LibVLC("--no-video-title-show", "--quiet")
                _player = New Vlc.MediaPlayer(_libVlc) With {.EnableHardwareDecoding = True}
                _videoView = New LibVLCSharp.WinForms.VideoView With {.Dock = DockStyle.Fill, .BackColor = Color.Black, .MediaPlayer = _player}
                videoHost.Controls.Add(_videoView)
                _videoView.BringToFront()
                lblNoPreview.Visible = False
                Return True
            Catch ex As Exception
                _vlcFailed = True
                lblNoPreview.Text = Loc.L("ed.nopreview") & Environment.NewLine & ex.Message
                Return False
            End Try
        End Function

        Private Sub LoadIntoPlayer(clip As EditClip)
            _current = clip
            timeline.Duration = If(clip?.Info?.Duration, 0)
            timeline.Position = If(clip IsNot Nothing, clip.InPoint, 0)
            UpdateRangeUi()
            If clip Is Nothing Then
                If _player IsNot Nothing Then _player.Stop()
                Return
            End If
            If Not EnsurePlayer() Then Return
            Try
                Dim old = _media
                _media = New Vlc.Media(_libVlc, clip.Info.Path, Vlc.FromType.FromPath)
                _player.Mute = True
                _pauseWhenPlaying = True
                _pendingSeekMs = CLng(clip.InPoint * 1000)
                _player.Play(_media)
                old?.Dispose()
                tmr.Start()
            Catch ex As Exception
                lblStatus.Text = ex.Message
            End Try
        End Sub

        Private Sub OnTick(sender As Object, e As EventArgs)
            If _player Is Nothing Then Return
            Try
                If _player.IsPlaying AndAlso _pendingSeekMs >= 0 Then
                    If _pendingSeekMs > 0 Then _player.Time = _pendingSeekMs
                    _pendingSeekMs = -1
                End If
                If _player.IsPlaying AndAlso _pauseWhenPlaying Then
                    _pauseWhenPlaying = False
                    _player.SetPause(True)
                    _player.Mute = False
                End If
                Dim t = _player.Time / 1000.0
                If t >= 0 AndAlso _current IsNot Nothing Then
                    timeline.Position = t
                    lblTime.Text = TimeUtil.ToDisplay(t) & " / " & TimeUtil.ToDisplay(_current.Info.Duration)
                End If
                btnPlay.Text = If(_player.IsPlaying AndAlso Not _pauseWhenPlaying, "❚❚", "▶")
                If _player.State = Vlc.VLCState.Ended AndAlso _current IsNot Nothing Then
                    ' Στο τέλος ξαναφορτώνουμε για να μπορεί να γίνει πάλι αναζήτηση.
                    Dim c = _current
                    LoadIntoPlayer(c)
                    SeekTo(Math.Max(0, c.Info.Duration - 0.5))
                End If
            Catch
            End Try
        End Sub

        Private Sub PlayPause(sender As Object, e As EventArgs)
            If _player Is Nothing OrElse _current Is Nothing Then Return
            If _player.State = Vlc.VLCState.Ended OrElse _player.State = Vlc.VLCState.Stopped Then
                LoadIntoPlayer(_current)
                _pauseWhenPlaying = False
                _player.Mute = False
                Return
            End If
            _player.SetPause(_player.IsPlaying)
        End Sub

        Private Sub SeekTo(t As Double)
            If _current Is Nothing Then Return
            t = Math.Max(0, Math.Min(_current.Info.Duration, t))
            timeline.Position = t
            lblTime.Text = TimeUtil.ToDisplay(t) & " / " & TimeUtil.ToDisplay(_current.Info.Duration)
            If _player Is Nothing Then Return
            If _pauseWhenPlaying Then
                _pendingSeekMs = CLng(t * 1000)
            Else
                _player.Time = CLng(t * 1000)
            End If
        End Sub

        Private Sub SeekRelative(delta As Double)
            SeekTo(CurrentTime() + delta)
        End Sub

        Private Function CurrentTime() As Double
            Return timeline.Position
        End Function

        Private Sub NextFrame(sender As Object, e As EventArgs)
            If _player Is Nothing Then Return
            If _player.IsPlaying Then _player.SetPause(True)
            _player.NextFrame()
        End Sub

        Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
            Dim focused = ActiveControlDeep()
            Dim typing = TypeOf focused Is TextBox OrElse TypeOf focused Is NumericUpDown OrElse TypeOf focused Is ComboBox
            If Not typing AndAlso _current IsNot Nothing Then
                Select Case keyData
                    Case Keys.Space : PlayPause(Me, EventArgs.Empty) : Return True
                    Case Keys.I : SetIn() : Return True
                    Case Keys.O : SetOut() : Return True
                    Case Keys.Left : SeekRelative(-1) : Return True
                    Case Keys.Right : SeekRelative(1) : Return True
                    Case Keys.Shift Or Keys.Left : SeekRelative(-10) : Return True
                    Case Keys.Shift Or Keys.Right : SeekRelative(10) : Return True
                    Case Keys.OemPeriod : NextFrame(Me, EventArgs.Empty) : Return True
                End Select
            End If
            Return MyBase.ProcessCmdKey(msg, keyData)
        End Function

        Private Function ActiveControlDeep() As Control
            Dim c As Control = FindForm()?.ActiveControl
            While TypeOf c Is ContainerControl AndAlso DirectCast(c, ContainerControl).ActiveControl IsNot Nothing
                c = DirectCast(c, ContainerControl).ActiveControl
            End While
            Return c
        End Function

        ' ================= Κλιπ / εύρος =================

        Private Sub OnDragEnterFiles(sender As Object, e As DragEventArgs)
            If e.Data IsNot Nothing AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
        End Sub

        Private Sub OnDropFiles(sender As Object, e As DragEventArgs)
            Dim files = TryCast(e.Data?.GetData(DataFormats.FileDrop), String())
            If files IsNot Nothing Then AddFiles(files)
        End Sub

        Private Sub AddClipClick(sender As Object, e As EventArgs)
            Using dlg As New OpenFileDialog With {.Multiselect = True, .Filter = Loc.L("filter.media"), .Title = Loc.L("ed.clip.add")}
                If AppState.Settings.LastFolder <> "" AndAlso Directory.Exists(AppState.Settings.LastFolder) Then dlg.InitialDirectory = AppState.Settings.LastFolder
                If dlg.ShowDialog(FindForm()) = DialogResult.OK Then
                    AppState.Settings.LastFolder = Path.GetDirectoryName(dlg.FileNames(0))
                    AppState.Settings.Save()
                    AddFiles(dlg.FileNames)
                End If
            End Using
        End Sub

        Public Async Sub AddFiles(files As IEnumerable(Of String))
            If _busy Then Return
            If Not AppState.Tools.IsAvailable Then
                AppState.ShowError(FindForm(), Loc.L("err.noffmpeg"))
                Return
            End If
            Dim errors As New List(Of String)
            For Each f In files.Where(Function(x) File.Exists(x) AndAlso OutputNaming.IsMediaFile(x))
                Try
                    lblStatus.Text = Loc.L("job.analyzing") & " " & Path.GetFileName(f)
                    Dim info = Await AppState.Tools.ProbeAsync(f, CancellationToken.None)
                    If info.Duration <= 0 Then Throw New InvalidDataException(Loc.L("err.noduration"))
                    Dim clip As New EditClip With {.Info = info}
                    _clips.Add(clip)
                    lstClips.Items.Add(clip)
                Catch ex As Exception
                    errors.Add(Path.GetFileName(f) & ": " & ex.Message)
                End Try
            Next
            lblStatus.Text = ""
            If lstClips.Items.Count > 0 AndAlso (lstClips.SelectedIndex < 0 OrElse _current Is Nothing) Then lstClips.SelectedIndex = lstClips.Items.Count - 1
            If errors.Count > 0 Then AppState.ShowError(FindForm(), Loc.L("err.openfiles") & Environment.NewLine & String.Join(Environment.NewLine, errors))
            UpdateCropLimits()
        End Sub

        Private Sub ClipSelected(sender As Object, e As EventArgs)
            Dim c = TryCast(lstClips.SelectedItem, EditClip)
            If c Is Nothing OrElse c Is _current Then Return
            LoadIntoPlayer(c)
        End Sub

        Private Sub RemoveClipClick(sender As Object, e As EventArgs)
            Dim idx = lstClips.SelectedIndex
            If idx < 0 Then Return
            Dim c = DirectCast(lstClips.Items(idx), EditClip)
            _clips.Remove(c)
            lstClips.Items.RemoveAt(idx)
            If c Is _current Then
                _current = Nothing
                If lstClips.Items.Count > 0 Then
                    lstClips.SelectedIndex = Math.Min(idx, lstClips.Items.Count - 1)
                Else
                    LoadIntoPlayer(Nothing)
                    If _player IsNot Nothing Then _player.Stop()
                    lblTime.Text = "00:00.0 / 00:00.0"
                End If
            End If
            UpdateCropLimits()
        End Sub

        Private Sub MoveClip(delta As Integer)
            Dim idx = lstClips.SelectedIndex
            Dim n = idx + delta
            If idx < 0 OrElse n < 0 OrElse n >= lstClips.Items.Count Then Return
            Dim c = _clips(idx)
            _clips.RemoveAt(idx) : _clips.Insert(n, c)
            lstClips.Items.RemoveAt(idx) : lstClips.Items.Insert(n, c)
            lstClips.SelectedIndex = n
        End Sub

        Private Sub SetIn()
            If _current Is Nothing Then Return
            Dim t = CurrentTime()
            If _current.OutPoint > 0 AndAlso t >= _current.OutPoint Then _current.OutPoint = 0
            _current.InPoint = t
            UpdateRangeUi()
        End Sub

        Private Sub SetOut()
            If _current Is Nothing Then Return
            Dim t = CurrentTime()
            If t <= _current.InPoint Then
                lblStatus.Text = Loc.L("err.outbeforein")
                Return
            End If
            _current.OutPoint = If(t >= _current.Info.Duration - 0.01, 0, t)
            UpdateRangeUi()
        End Sub

        Private Sub ResetRange()
            If _current Is Nothing Then Return
            _current.InPoint = 0 : _current.OutPoint = 0
            UpdateRangeUi()
        End Sub

        Private Sub RangeKeyDown(sender As Object, e As KeyEventArgs)
            If e.KeyCode = Keys.Enter Then
                ApplyRangeText()
                e.SuppressKeyPress = True
            End If
        End Sub

        Private Sub ApplyRangeText()
            If _current Is Nothing Then Return
            Dim a, b As Double
            Dim okA = TimeUtil.TryParse(txtIn.Text, a)
            Dim okB = TimeUtil.TryParse(txtOut.Text, b)
            If okA AndAlso okB AndAlso a >= 0 AndAlso b > a AndAlso a < _current.Info.Duration Then
                _current.InPoint = a
                _current.OutPoint = If(b >= _current.Info.Duration - 0.01, 0, b)
                lblStatus.Text = ""
            ElseIf txtIn.Text <> "" OrElse txtOut.Text <> "" Then
                lblStatus.Text = Loc.L("err.badrange")
            End If
            UpdateRangeUi()
        End Sub

        Private Sub UpdateRangeUi()
            If _current Is Nothing Then
                txtIn.Text = "" : txtOut.Text = "" : lblLength.Text = ""
                timeline.SetRange(0, 0)
                txtIn.Enabled = False : txtOut.Enabled = False
                Return
            End If
            txtIn.Enabled = True : txtOut.Enabled = True
            txtIn.Text = TimeUtil.ToDisplay(_current.InPoint)
            txtOut.Text = TimeUtil.ToDisplay(_current.EffectiveOut)
            lblLength.Text = Loc.L("ed.length", TimeUtil.ToDisplay(_current.Length))
            timeline.SetRange(_current.InPoint, _current.EffectiveOut)
            Dim idx = _clips.IndexOf(_current)
            If idx >= 0 AndAlso idx < lstClips.Items.Count Then
                ' Ανανέωση κειμένου στη λίστα
                lstClips.Items(idx) = _current
            End If
        End Sub

        ' ================= Εικόνα =================

        Private Sub UpdateCropLimits()
            Dim c = If(_clips.FirstOrDefault(), Nothing)
            Dim w = If(c?.Info?.DisplayWidth, 0), h = If(c?.Info?.DisplayHeight, 0)
            If w > 0 AndAlso h > 0 Then
                numCropX.Maximum = w : numCropW.Maximum = w
                numCropY.Maximum = h : numCropH.Maximum = h
            End If
        End Sub

        Private Sub ClearCrop()
            numCropX.Value = 0 : numCropY.Value = 0 : numCropW.Value = 0 : numCropH.Value = 0
        End Sub

        Private Async Sub AutoCropClick(sender As Object, e As EventArgs)
            If _current Is Nothing OrElse _busy Then Return
            SetBusy(True, Loc.L("ed.crop.detecting"))
            Try
                _cts = New CancellationTokenSource()
                Dim v = Await AppState.Tools.DetectCropAsync(_current.Info, _cts.Token)
                If v = "" Then
                    lblStatus.Text = Loc.L("ed.crop.none")
                Else
                    Dim p = v.Split(":"c)
                    numCropW.Value = Math.Min(numCropW.Maximum, CDec(p(0))) : numCropH.Value = Math.Min(numCropH.Maximum, CDec(p(1)))
                    numCropX.Value = Math.Min(numCropX.Maximum, CDec(p(2))) : numCropY.Value = Math.Min(numCropY.Maximum, CDec(p(3)))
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

        ' ================= Αρχεία ήχου/υποτίτλων =================

        Private Sub BrowseAudio(sender As Object, e As EventArgs)
            Using dlg As New OpenFileDialog With {.Filter = Loc.L("filter.audio")}
                If dlg.ShowDialog(FindForm()) = DialogResult.OK Then txtAudio.Text = dlg.FileName
            End Using
        End Sub

        Private Sub BrowseSubs(sender As Object, e As EventArgs)
            Using dlg As New OpenFileDialog With {.Filter = Loc.L("filter.subs")}
                If dlg.ShowDialog(FindForm()) = DialogResult.OK Then txtSubs.Text = dlg.FileName
            End Using
        End Sub

        ' ================= Σχέδιο εξαγωγής =================

        Private Function BuildPlan(ByRef errorText As String) As EditPlan
            errorText = Nothing
            If _clips.Count = 0 Then
                errorText = Loc.L("err.noclips")
                Return Nothing
            End If
            Dim plan As New EditPlan With {
                .Rotate = SelectedValue(cbRotate, 0),
                .FlipH = chkFlipH.Checked, .FlipV = chkFlipV.Checked,
                .Mute = chkMute.Checked,
                .Volume = CDbl(numVolume.Value) / 100.0,
                .ReplaceAudioPath = If(chkMute.Checked, "", txtAudio.Text),
                .BurnSubtitles = rbBurn.Checked,
                .Speed = SelectedValue(cbSpeed, 1.0)
            }
            plan.Clips.AddRange(_clips)
            If numCropW.Value > 0 AndAlso numCropH.Value > 0 Then
                Dim first = _clips(0).Info
                If numCropX.Value + numCropW.Value > first.DisplayWidth OrElse numCropY.Value + numCropH.Value > first.DisplayHeight OrElse
                   numCropW.Value < 16 OrElse numCropH.Value < 16 Then
                    errorText = Loc.L("err.crop", first.DisplayWidth, first.DisplayHeight)
                    Return Nothing
                End If
                plan.Crop = New CropRect With {.X = CInt(numCropX.Value), .Y = CInt(numCropY.Value), .Width = CInt(numCropW.Value), .Height = CInt(numCropH.Value)}
            End If
            If txtAudio.Text <> "" AndAlso Not File.Exists(txtAudio.Text) Then errorText = Loc.L("err.filemissing", txtAudio.Text) : Return Nothing
            If txtSubs.Text <> "" Then
                If Not File.Exists(txtSubs.Text) Then errorText = Loc.L("err.filemissing", txtSubs.Text) : Return Nothing
                plan.SubtitlePath = SubtitleUtil.PrepareForFfmpeg(txtSubs.Text, AppPaths.TempDir)
            End If
            Return plan
        End Function

        Private Async Sub ExportClick(sender As Object, e As EventArgs)
            If _busy Then Return
            Dim p = TryCast(cbPreset.SelectedItem, Preset)
            If p Is Nothing Then Return
            Dim err As String = Nothing
            Dim plan As EditPlan
            Try
                plan = BuildPlan(err)
            Catch ex As Exception
                AppState.ShowError(FindForm(), ex.Message)
                Return
            End Try
            If plan Is Nothing Then
                AppState.ShowError(FindForm(), err)
                Return
            End If
            Dim fast = chkFast.Checked
            If fast AndAlso Not plan.CanStreamCopy Then
                AppState.ShowError(FindForm(), Loc.L("err.copy.edits"))
                Return
            End If
            Dim ext = If(fast, Path.GetExtension(plan.Clips(0).Info.Path).TrimStart("."c).ToLowerInvariant(), p.Container)
            If fast AndAlso plan.SubtitlePath <> "" AndAlso ext <> "mkv" AndAlso ext <> "mp4" AndAlso ext <> "mov" Then ext = "mkv"
            Dim suggested = OutputNaming.UniquePath(plan.Clips(0).Info.Path, AppState.Settings.OutputDir, AppState.Settings.OutputSuffix, ext)
            Dim outPath As String
            Using dlg As New SaveFileDialog With {.FileName = Path.GetFileName(suggested), .InitialDirectory = Path.GetDirectoryName(suggested),
                                                  .Filter = ext.ToUpperInvariant() & "|*." & ext, .DefaultExt = ext, .OverwritePrompt = True}
                If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
                outPath = dlg.FileName
            End Using
            If plan.Clips.Any(Function(c) String.Equals(c.Info.Path, outPath, StringComparison.OrdinalIgnoreCase)) Then
                AppState.ShowError(FindForm(), Loc.L("err.sameasinput"))
                Return
            End If
            Dim key As String = Nothing
            Dim build = plan.Build(p, outPath, AppState.AvailableEncoders, fast, key)
            If build Is Nothing Then
                AppState.ShowError(FindForm(), Loc.L(key))
                Return
            End If
            Dim ok = Await RunAsync(build.Args, plan.OutputDuration, Loc.L("ed.exporting"), outPath, build.UsedHardware = HardwareKind.Cpu)
            If Not ok AndAlso Not _lastCancelled AndAlso build.UsedHardware <> HardwareKind.Cpu Then
                ' Η κάρτα γραφικών δεν δέχτηκε τις ρυθμίσεις: ξανά με CPU.
                Dim cpu = p.Clone()
                cpu.Hardware = HardwareKind.Cpu
                build = plan.Build(cpu, outPath, AppState.AvailableEncoders, fast, key)
                build.Notes.Add("note.gpufailed")
                ok = Await RunAsync(build.Args, plan.OutputDuration, Loc.L("ed.exporting"), outPath)
            End If
            If ok Then
                Dim notes = build.Notes.Distinct().Select(Function(n) "• " & Loc.L(n)).ToList()
                Dim msg = Loc.L("ed.exported", Path.GetFileName(outPath)) & If(notes.Count > 0, Environment.NewLine & Environment.NewLine & String.Join(Environment.NewLine, notes), "")
                RaiseEvent Finished(Me, Loc.L("ed.exported", Path.GetFileName(outPath)))
                If MessageBox.Show(FindForm(), msg & Environment.NewLine & Environment.NewLine & Loc.L("batch.openfolder.q"), "Fotogramma",
                                   MessageBoxButtons.YesNo, MessageBoxIcon.Information) = DialogResult.Yes Then
                    OpenInExplorer(outPath)
                End If
            End If
        End Sub

        Private Async Sub TestPreviewClick(sender As Object, e As EventArgs)
            If _busy OrElse _current Is Nothing Then Return
            Dim p = TryCast(cbPreset.SelectedItem, Preset)
            If p Is Nothing Then Return
            Dim err As String = Nothing
            Dim plan As EditPlan
            Try
                plan = BuildPlan(err)
            Catch ex As Exception
                AppState.ShowError(FindForm(), ex.Message)
                Return
            End Try
            If plan Is Nothing Then
                AppState.ShowError(FindForm(), err)
                Return
            End If
            Dim start = CurrentTime()
            Dim clip As New EditClip With {.Info = _current.Info, .InPoint = start, .OutPoint = Math.Min(_current.Info.Duration, start + 5)}
            If clip.Length < 0.5 Then
                clip.InPoint = Math.Max(0, _current.Info.Duration - 5) : clip.OutPoint = _current.Info.Duration
            End If
            plan.Clips.Clear()
            plan.Clips.Add(clip)
            Dim q = p.Clone()
            q.Speed = 1 : q.TargetSizeMB = 0
            If q.IsAudioOnly Then
                q.Container = "m4a"
            ElseIf q.Container = "webm" OrElse q.Container = "mov" Then
                q.Container = "mkv"
            End If
            Directory.CreateDirectory(AppPaths.TempDir)
            Dim outPath = Path.Combine(AppPaths.TempDir, "preview_" & DateTime.Now.ToString("HHmmss") & "." & q.Container)
            Dim key As String = Nothing
            Dim build = plan.Build(q, outPath, AppState.AvailableEncoders, False, key)
            If build Is Nothing Then
                AppState.ShowError(FindForm(), Loc.L(key))
                Return
            End If
            If Await RunAsync(build.Args, plan.OutputDuration, Loc.L("ed.preparingpreview"), outPath) Then
                Try
                    Process.Start(New ProcessStartInfo(outPath) With {.UseShellExecute = True})
                Catch ex As Exception
                    AppState.ShowError(FindForm(), ex.Message)
                End Try
            End If
        End Sub

        Private Async Sub SaveFrameClick(sender As Object, e As EventArgs)
            If _busy OrElse _current Is Nothing Then Return
            Dim t = CurrentTime()
            Dim suggested = OutputNaming.UniquePath(_current.Info.Path, AppState.Settings.OutputDir, "_" & TimeUtil.ToDisplay(t).Replace(":", "-").Replace(".", "_"), "png")
            Using dlg As New SaveFileDialog With {.FileName = Path.GetFileName(suggested), .InitialDirectory = Path.GetDirectoryName(suggested), .Filter = "PNG|*.png", .DefaultExt = "png"}
                If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
                Dim geometry = FrameGeometry()
                Dim args = EditorTools.FrameArgs(_current.Info.Path, t, dlg.FileName)
                If geometry.Count > 0 Then args.InsertRange(args.Count - 1, {"-vf", String.Join(",", geometry)})
                If Await RunAsync(args, 0, Loc.L("ed.savingframe"), dlg.FileName) Then lblStatus.Text = Loc.L("ed.saved", Path.GetFileName(dlg.FileName))
            End Using
        End Sub

        ''' <summary>Crop/περιστροφή του Editor για καρέ/GIF (αν το crop είναι έγκυρο).</summary>
        Private Function FrameGeometry() As List(Of String)
            Dim plan As New EditPlan With {.Rotate = SelectedValue(cbRotate, 0), .FlipH = chkFlipH.Checked, .FlipV = chkFlipV.Checked}
            If _current IsNot Nothing AndAlso numCropW.Value >= 16 AndAlso numCropH.Value >= 16 AndAlso
               numCropX.Value + numCropW.Value <= _current.Info.DisplayWidth AndAlso numCropY.Value + numCropH.Value <= _current.Info.DisplayHeight Then
                plan.Crop = New CropRect With {.X = CInt(numCropX.Value), .Y = CInt(numCropY.Value), .Width = CInt(numCropW.Value), .Height = CInt(numCropH.Value)}
            End If
            Return plan.GeometryFilters()
        End Function

        Private Async Sub GifClick(sender As Object, e As EventArgs)
            If _busy OrElse _current Is Nothing Then Return
            Dim len = _current.Length
            If len > 30 AndAlso Not AppState.Confirm(FindForm(), Loc.L("ed.gif.long", TimeUtil.ToDisplay(len))) Then Return
            AppState.Settings.GifWidth = CInt(numGifW.Value)
            AppState.Settings.GifFps = CInt(numGifFps.Value)
            AppState.Settings.Save()
            Dim suggested = OutputNaming.UniquePath(_current.Info.Path, AppState.Settings.OutputDir, "", "gif")
            Using dlg As New SaveFileDialog With {.FileName = Path.GetFileName(suggested), .InitialDirectory = Path.GetDirectoryName(suggested), .Filter = "GIF|*.gif", .DefaultExt = "gif"}
                If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
                Dim args = EditorTools.GifArgs(_current.Info.Path, _current.InPoint, len, CInt(numGifW.Value), CInt(numGifFps.Value), dlg.FileName, FrameGeometry())
                If Await RunAsync(args, len, Loc.L("ed.makinggif"), dlg.FileName) Then lblStatus.Text = Loc.L("ed.saved", Path.GetFileName(dlg.FileName))
            End Using
        End Sub

        Private Async Sub ExtractAudioClick(sender As Object, e As EventArgs)
            If _busy OrElse _current Is Nothing Then Return
            If Not _current.Info.HasAudio Then
                AppState.ShowError(FindForm(), Loc.L("err.noaudio"))
                Return
            End If
            Dim suggested = OutputNaming.UniquePath(_current.Info.Path, AppState.Settings.OutputDir, "", "mp3")
            Using dlg As New SaveFileDialog With {.FileName = Path.GetFileName(suggested), .InitialDirectory = Path.GetDirectoryName(suggested), .Filter = "MP3|*.mp3", .DefaultExt = "mp3"}
                If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
                Dim len = If(_current.IsTrimmed, _current.Length, 0)
                Dim args = EditorTools.ExtractAudioArgs(_current.Info.Path, _current.InPoint, len, dlg.FileName)
                If Await RunAsync(args, _current.Length, Loc.L("ed.extracting"), dlg.FileName) Then lblStatus.Text = Loc.L("ed.saved", Path.GetFileName(dlg.FileName))
            End Using
        End Sub

        ' ================= Εκτέλεση =================

        Private Sub SetBusy(busy As Boolean, Optional status As String = "")
            _busy = busy
            For Each c In _busyControls
                c.Enabled = Not busy
            Next
            btnCancel.Enabled = busy
            If busy Then
                pb.Value = 0
                lblStatus.Text = status
                AppState.BusyCount += 1
            Else
                AppState.BusyCount -= 1
            End If
        End Sub

        Private _lastCancelled As Boolean

        Private Async Function RunAsync(args As List(Of String), duration As Double, status As String, outPath As String, Optional showError As Boolean = True) As Task(Of Boolean)
            _lastCancelled = False
            If Not AppState.Tools.IsAvailable Then
                AppState.ShowError(FindForm(), Loc.L("err.noffmpeg"))
                Return False
            End If
            SetBusy(True, status)
            _cts = New CancellationTokenSource()
            Try
                Dim runner As New FfmpegRunner()
                Dim result = Await runner.RunAsync(AppState.Tools.FfmpegPath, args, duration,
                    Sub(pi) BeginInvoke(Sub()
                                            pb.Value = CInt(Math.Max(0, Math.Min(1000, pi.Fraction * 1000)))
                                            lblStatus.Text = status & " " & (pi.Fraction * 100).ToString("0") & "%" & If(pi.Speed <> "", "  (" & pi.Speed & ")", "")
                                        End Sub), _cts.Token)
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
                pb.Value = 1000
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

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                RemoveHandler AppState.PresetsChanged, _presetsHandler
                tmr.Stop()
                Try
                    _player?.Stop()
                Catch
                End Try
                _videoView?.Dispose()
                _player?.Dispose()
                _media?.Dispose()
                _libVlc?.Dispose()
                tip.Dispose()
            End If
            MyBase.Dispose(disposing)
        End Sub
    End Class

End Namespace
