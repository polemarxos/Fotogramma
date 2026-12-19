Option Strict On
Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>
    ''' Υπότιτλοι ενός αρχείου της μαζικής μετατροπής: ποιοι μένουν (κουτάκι), ποιος καίγεται στην εικόνα,
    ''' και προβολή: οι ατάκες του επιλεγμένου υπότιτλου και καρέ με τον υπότιτλο καμένο.
    ''' </summary>
    Public Class SubtitleDialog
        Inherits Form

        Private ReadOnly _info As MediaInfo
        Private ReadOnly _preset As Preset
        Private ReadOnly lvTracks As New ListView With {.View = View.Details, .CheckBoxes = True, .FullRowSelect = True, .Dock = DockStyle.Fill, .HideSelection = False, .MultiSelect = False, .HeaderStyle = ColumnHeaderStyle.Nonclickable}
        Private ReadOnly cbBurn As ComboBox = Combo(300)
        Private ReadOnly lvCues As New ListView With {.View = View.Details, .FullRowSelect = True, .Dock = DockStyle.Fill, .HideSelection = False, .MultiSelect = False, .HeaderStyle = ColumnHeaderStyle.Nonclickable}
        Private ReadOnly pic As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.Black}
        Private ReadOnly lblCues As New Label With {.AutoSize = False, .Dock = DockStyle.Fill, .Height = 26, .AutoEllipsis = True, .Tag = "muted", .Margin = New Padding(3, 6, 3, 3), .TextAlign = ContentAlignment.MiddleLeft}
        Private ReadOnly chkAll As New CheckBox With {.AutoSize = True}
        Private ReadOnly _burnFiles As New Dictionary(Of Integer, String)
        Private _cts As CancellationTokenSource
        Private _cueTrack As StreamInfo

        Public Property Result As SubtitleChoice
        Public ReadOnly Property ApplyToAll As Boolean
            Get
                Return chkAll.Checked
            End Get
        End Property

        Friend ReadOnly Property CueCountForTest As Integer
            Get
                Return lvCues.Items.Count
            End Get
        End Property
        Friend ReadOnly Property HasFrameForTest As Boolean
            Get
                Return pic.Image IsNot Nothing
            End Get
        End Property
        Friend Sub SelectBurnForTest(streamIndex As Integer)
            SelectValue(cbBurn, streamIndex)
        End Sub
        Friend Sub SelectCueForTest(i As Integer)
            If i < lvCues.Items.Count Then lvCues.Items(i).Selected = True
        End Sub

        Public Sub New(info As MediaInfo, preset As Preset, current As SubtitleChoice, otherFiles As Integer)
            _info = info
            _preset = preset
            Text = Loc.L("subs.title", Path.GetFileName(info.Path))
            StartPosition = FormStartPosition.CenterParent
            Dim wa = Screen.FromPoint(Cursor.Position).WorkingArea
            Size = New Size(Math.Min(980, wa.Width - 40), Math.Min(640, wa.Height - 40))
            MinimumSize = New Size(760, 480)
            ShowInTaskbar = False
            Icon = AppIcon()
            Font = New Font("Segoe UI", 9.0F)
            Dim cur = If(current, SubtitleChoice.FromPreset(info, preset))

            lvTracks.Columns.Add(Loc.L("subs.col.track"), 300)
            lvTracks.Columns.Add("", 150)
            cbBurn.Items.Add(New Item(Of Integer)(Loc.L("subs.burn.none"), -1))
            For Each s In info.Subtitles
                Dim flags As New List(Of String)
                flags.Add(If(s.IsImageSubtitle, Loc.L("subs.image"), Loc.L("subs.text")))
                If s.IsDefault Then flags.Add(Loc.L("subs.default"))
                If s.IsForced Then flags.Add(Loc.L("subs.forced"))
                Dim it As New ListViewItem({s.Describe(), String.Join(", ", flags)}) With {.Tag = s, .Checked = cur.Keep.Contains(s.Index)}
                lvTracks.Items.Add(it)
                cbBurn.Items.Add(New Item(Of Integer)(s.Describe(), s.Index))
            Next
            SelectValue(cbBurn, cur.BurnIn)
            If cbBurn.SelectedIndex < 0 Then cbBurn.SelectedIndex = 0
            Dim copy = preset.VideoCodec = VideoCodecKind.Copy
            cbBurn.Enabled = Not copy

            lvCues.Columns.Add("", 90)
            lvCues.Columns.Add("", 420)
            lvCues.HeaderStyle = ColumnHeaderStyle.None
            lblCues.Text = Loc.L("subs.preview.hint")

            ' --- διάταξη: αριστερά υπότιτλοι + κάψιμο, δεξιά ατάκες + καρέ ---
            Dim left As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4}
            left.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            left.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            left.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            left.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            left.Controls.Add(lvTracks, 0, 0)
            Dim burnRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0, 8, 0, 0)}
            burnRow.Controls.Add(New Label With {.Text = Loc.L("subs.burn.label"), .AutoSize = True, .Margin = New Padding(3, 8, 3, 3)})
            burnRow.Controls.Add(cbBurn)
            left.Controls.Add(burnRow, 0, 1)
            Dim note As New Label With {.AutoSize = True, .Tag = "muted", .MaximumSize = New Size(430, 0), .Margin = New Padding(3, 6, 3, 3),
                                        .Text = If(copy, Loc.L("subs.copynote"), If(preset.Container <> "mkv", Loc.L("subs.mp4note"), ""))}
            left.Controls.Add(note, 0, 2)
            chkAll.Text = Loc.L("subs.applyall")
            chkAll.Visible = otherFiles > 0
            Dim tip As New ToolTip()
            tip.SetToolTip(chkAll, Loc.L("subs.applyall.tip"))
            left.Controls.Add(chkAll, 0, 3)

            Dim right As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3}
            right.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            right.RowStyles.Add(New RowStyle(SizeType.Percent, 45))
            right.RowStyles.Add(New RowStyle(SizeType.Percent, 55))
            right.Controls.Add(lblCues, 0, 0)
            right.Controls.Add(lvCues, 0, 1)
            right.Controls.Add(pic, 0, 2)

            Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .SplitterWidth = 6}
            split.Panel1.Controls.Add(left)
            split.Panel2.Controls.Add(right)
            AddHandler Shown, Sub() split.SplitterDistance = 440

            Dim ok = Btn(Loc.L("common.ok"), Sub() DialogResult = DialogResult.OK, True)
            Dim cancel = Btn(Loc.L("common.cancel"), Sub() DialogResult = DialogResult.Cancel)
            AcceptButton = ok
            CancelButton = cancel
            Dim bottom As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Padding = New Padding(8)}
            bottom.Controls.Add(cancel)
            bottom.Controls.Add(ok)
            Dim body As New Panel With {.Dock = DockStyle.Fill, .Padding = New Padding(10)}
            body.Controls.Add(split)
            Controls.Add(body)
            Controls.Add(bottom)

            AddHandler lvTracks.SelectedIndexChanged, Sub()
                                                         If lvTracks.SelectedItems.Count = 1 Then ShowCues(DirectCast(lvTracks.SelectedItems(0).Tag, StreamInfo))
                                                     End Sub
            AddHandler cbBurn.SelectedIndexChanged, Sub()
                                                        Dim idx = SelectedValue(cbBurn, -1)
                                                        Dim s = _info.Subtitles.FirstOrDefault(Function(x) x.Index = idx)
                                                        If s IsNot Nothing Then ShowCues(s)
                                                    End Sub
            AddHandler lvCues.SelectedIndexChanged, Sub()
                                                       If lvCues.SelectedItems.Count = 1 Then ShowFrame(DirectCast(lvCues.SelectedItems(0).Tag, SubtitleCue))
                                                   End Sub
            AddHandler FormClosing, Sub(s, e)
                                        If DialogResult = DialogResult.OK Then
                                            Dim r As New SubtitleChoice With {.BurnIn = If(cbBurn.Enabled, SelectedValue(cbBurn, -1), -1)}
                                            For Each it As ListViewItem In lvTracks.Items
                                                If it.Checked Then r.Keep.Add(DirectCast(it.Tag, StreamInfo).Index)
                                            Next
                                            Result = r
                                        End If
                                        _cts?.Cancel()
                                    End Sub
            AddHandler FormClosed, Sub()
                                       For Each f In _burnFiles.Values
                                           Try
                                               File.Delete(f)
                                           Catch
                                           End Try
                                       Next
                                       pic.Image?.Dispose()
                                   End Sub
            Theme.Apply(Me)
            If lvTracks.Items.Count > 0 Then lvTracks.Items(0).Selected = True
        End Sub

        ''' <summary>Οι ατάκες του υπότιτλου (κείμενο), ή οι χρόνοι εμφάνισης (υπότιτλοι-εικόνα).</summary>
        Private Async Sub ShowCues(s As StreamInfo)
            If s Is _cueTrack Then Return
            _cueTrack = s
            _cts?.Cancel()
            _cts = New CancellationTokenSource()
            Dim ct = _cts.Token
            lvCues.Items.Clear()
            lblCues.Text = s.Describe() & " — " & Loc.L("subs.loading")
            Try
                Dim cues As List(Of SubtitleCue)
                If s.IsImageSubtitle Then
                    Dim r = Await FfmpegRunner.CaptureAsync(AppState.Tools.FfprobePath, SubtitleTracks.PacketTimesArgs(_info, s), ct, 120000)
                    cues = SubtitleTracks.ParsePacketTimes(r.StdOut)
                Else
                    Dim r = Await FfmpegRunner.CaptureAsync(AppState.Tools.FfmpegPath, SubtitleTracks.SrtToStdoutArgs(_info, s), ct, 120000)
                    cues = SubtitleTracks.ParseSrt(r.StdOut)
                End If
                If ct.IsCancellationRequested OrElse IsDisposed Then Return
                lvCues.BeginUpdate()
                For Each c In cues.Take(5000)
                    lvCues.Items.Add(New ListViewItem({TimeUtil.ToDisplay(c.Start, False), If(c.Text = "", Loc.L("subs.imagecue"), c.Text)}) With {.Tag = c})
                Next
                lvCues.EndUpdate()
                lblCues.Text = s.Describe() & " — " & If(cues.Count = 0, Loc.L("subs.nolines"), cues.Count.ToString() & " · " & Loc.L("subs.preview.hint"))
                If lvCues.Items.Count > 0 Then lvCues.Items(0).Selected = True
            Catch ex As OperationCanceledException
            Catch ex As Exception
                AppLog.Write(ex, "subtitle cues")
                lblCues.Text = s.Describe() & " — " & ex.Message
            End Try
        End Sub

        Private Async Sub ShowFrame(c As SubtitleCue)
            Dim s = _cueTrack
            If s Is Nothing Then Return
            Try
                Dim burnFile = ""
                If Not s.IsImageSubtitle Then
                    If Not _burnFiles.TryGetValue(s.Index, burnFile) Then
                        burnFile = Path.Combine(AppPaths.TempDir, "subprev_" & Guid.NewGuid().ToString("N").Substring(0, 10) & SubtitleTracks.ExtractExtension(s))
                        Directory.CreateDirectory(AppPaths.TempDir)
                        Dim r = Await FfmpegRunner.CaptureAsync(AppState.Tools.FfmpegPath, SubtitleTracks.ExtractArgs(_info, s, burnFile), CancellationToken.None, 120000)
                        _burnFiles(s.Index) = burnFile
                    End If
                End If
                Dim t = c.Start + Math.Min(0.4, Math.Max(0, (c.End - c.Start) / 2))
                Dim w = Math.Max(320, Math.Min(960, pic.Width))
                Dim bytes = Await FfmpegRunner.CaptureBytesAsync(AppState.Tools.FfmpegPath, SubtitleTracks.FrameArgs(_info, s, burnFile, t, w), CancellationToken.None, 30000)
                If bytes Is Nothing OrElse bytes.Length < 100 OrElse IsDisposed OrElse s IsNot _cueTrack Then Return
                Dim old = pic.Image
                Using ms As New MemoryStream(bytes)
                    pic.Image = New Bitmap(ms)
                End Using
                old?.Dispose()
            Catch ex As Exception
                AppLog.Write(ex, "subtitle frame")
            End Try
        End Sub
    End Class

End Namespace
