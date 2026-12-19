Option Strict On
Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Windows.Forms
Imports Fotogramma.Core
Imports Vlc = LibVLCSharp.Shared

Namespace UI

    ''' <summary>Κοινά: μήνυμα όταν δεν υπάρχει επιλεγμένο αρχείο / κανάλια, και το «σώμα» της καρτέλας.</summary>
    Public MustInherit Class TrackPanelBase
        Inherits UserControl

        Protected ReadOnly lblEmpty As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .Tag = "muted"}
        Protected ReadOnly body As New Panel With {.Dock = DockStyle.Fill}
        Protected _job As BatchJob
        Protected _preset As Preset
        Protected _loading As Boolean

        ''' <summary>Η επιλογή του αρχείου άλλαξε (για να ανανεωθεί η λίστα).</summary>
        Public Event Changed(job As BatchJob)
        ''' <summary>«Ίδια επιλογή σε όλα τα αρχεία».</summary>
        Public Event ApplyAllRequested(job As BatchJob)

        Protected Sub New()
            Controls.Add(body)
            Controls.Add(lblEmpty)
        End Sub

        Protected Sub RaiseChanged()
            If Not _loading AndAlso _job IsNot Nothing Then RaiseEvent Changed(_job)
        End Sub

        Protected Sub RaiseApplyAll()
            If _job IsNot Nothing Then RaiseEvent ApplyAllRequested(_job)
        End Sub

        ''' <summary>Η πρώτη στήλη παίρνει ό,τι περισσεύει, η δεύτερη σταθερό πλάτος.</summary>
        Protected Shared Sub FitColumns(lv As ListView, second As Integer)
            If lv.Columns.Count < 2 OrElse lv.ClientSize.Width < 100 Then Return
            lv.Columns(1).Width = second
            lv.Columns(0).Width = Math.Max(120, lv.ClientSize.Width - second - 4)
        End Sub

        Protected Sub ShowEmpty(text As String)
            lblEmpty.Text = text
            lblEmpty.Visible = True
            body.Visible = False
        End Sub

        Protected Sub ShowBody()
            lblEmpty.Visible = False
            body.Visible = True
        End Sub

        ''' <summary>Δείχνει το αρχείο (ή «διάλεξε αρχείο»). editable = όχι όσο μετατρέπεται.</summary>
        Public MustOverride Sub Bind(job As BatchJob, preset As Preset, editable As Boolean)
    End Class

    ''' <summary>Καρτέλα «Υπότιτλοι»: ποιοι μένουν, ποιος καίγεται, ατάκες και καρέ με τον υπότιτλο καμένο.</summary>
    Public Class SubtitlePanel
        Inherits TrackPanelBase

        Private ReadOnly lvTracks As New ListView With {.View = View.Details, .CheckBoxes = True, .FullRowSelect = True, .Dock = DockStyle.Fill, .HideSelection = False, .MultiSelect = False, .HeaderStyle = ColumnHeaderStyle.None}
        Private ReadOnly cbBurn As ComboBox = Combo(260)
        Private ReadOnly lvCues As New ListView With {.View = View.Details, .FullRowSelect = True, .Dock = DockStyle.Fill, .HideSelection = False, .MultiSelect = False, .HeaderStyle = ColumnHeaderStyle.None}
        Private ReadOnly pic As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.Black}
        Private ReadOnly lblCues As New Label With {.AutoSize = False, .Dock = DockStyle.Fill, .AutoEllipsis = True, .Tag = "muted", .TextAlign = ContentAlignment.MiddleLeft}
        Private ReadOnly lblNote As New Label With {.AutoSize = True, .Tag = "muted", .Margin = New Padding(3, 6, 3, 3)}
        Private ReadOnly btnAll As Button
        Private ReadOnly btnAddFile As Button
        Private ReadOnly btnRemoveFile As Button
        Private _editable As Boolean
        Private ReadOnly _burnFiles As New Dictionary(Of String, String)
        Private _cts As CancellationTokenSource
        Private _cueTrack As StreamInfo

        Public Sub New()
            lvTracks.Columns.Add("", 330)
            lvTracks.Columns.Add("", 160)
            lvCues.Columns.Add("", 80)
            lvCues.Columns.Add("", 600)
            btnAll = Btn(Loc.L("subs.applyall"), Sub() RaiseApplyAll())
            btnAddFile = Btn(Loc.L("subs.addfile"), Sub() AddFiles(), False, Nothing, "", Icons.Add)
            btnRemoveFile = Btn(Loc.L("subs.removefile"), Sub() RemoveFile())
            Dim tip As New ToolTip()
            tip.SetToolTip(btnAll, Loc.L("subs.applyall.tip"))
            tip.SetToolTip(btnAddFile, Loc.L("subs.addfile.tip"))

            Dim left As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4}
            left.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            left.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            left.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            left.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            left.Controls.Add(lvTracks, 0, 0)
            left.Controls.Add(Flow(Lbl(Loc.L("subs.burn.label")), cbBurn), 0, 1)
            left.Controls.Add(Flow(btnAddFile, btnRemoveFile, btnAll), 0, 2)
            left.Controls.Add(lblNote, 0, 3)
            ' Η σημείωση αναδιπλώνεται στο πλάτος της στήλης· οι στήλες της λίστας γεμίζουν το πλάτος.
            AddHandler left.SizeChanged, Sub()
                                             lblNote.MaximumSize = New Size(Math.Max(100, left.Width - 12), 0)
                                             FitColumns(lvTracks, 150)
                                         End Sub

            Dim right As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 2}
            right.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
            right.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
            right.RowStyles.Add(New RowStyle(SizeType.Absolute, 24))
            right.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            right.Controls.Add(lblCues, 0, 0)
            right.SetColumnSpan(lblCues, 2)
            right.Controls.Add(lvCues, 0, 1)
            right.Controls.Add(pic, 1, 1)

            Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .SplitterWidth = 6}
            split.Panel1.Controls.Add(left)
            split.Panel2.Controls.Add(right)
            AddHandler split.SizeChanged, Sub()
                                              Try
                                                  If split.Width > 200 Then split.SplitterDistance = Math.Max(200, Math.Min(560, split.Width * 2 \ 5))
                                              Catch
                                              End Try
                                          End Sub
            body.Controls.Add(split)

            AddHandler lvTracks.ItemChecked, Sub() Save()
            AddHandler cbBurn.SelectedIndexChanged, Sub()
                                                        Save()
                                                        Dim s = _job?.AllSubs().FirstOrDefault(Function(x) x.Index = SelectedValue(cbBurn, -1))
                                                        If s IsNot Nothing AndAlso Not _loading Then ShowCues(s)
                                                    End Sub
            AddHandler lvTracks.SelectedIndexChanged, Sub()
                                                         If lvTracks.SelectedItems.Count = 1 Then ShowCues(DirectCast(lvTracks.SelectedItems(0).Tag, StreamInfo))
                                                         UpdateFileButtons()
                                                     End Sub
            AddHandler lvCues.SelectedIndexChanged, Sub()
                                                       If lvCues.SelectedItems.Count = 1 Then ShowFrame(DirectCast(lvCues.SelectedItems(0).Tag, SubtitleCue))
                                                   End Sub
            ShowEmpty(Loc.L("tracks.pick"))
        End Sub

        Public Overrides Sub Bind(job As BatchJob, preset As Preset, editable As Boolean)
            FitColumns(lvTracks, 150)
            _cts?.Cancel()
            _job = job
            _preset = preset
            _cueTrack = Nothing
            lvCues.Items.Clear()
            pic.Image?.Dispose() : pic.Image = Nothing
            lblCues.Text = ""
            If job Is Nothing OrElse preset Is Nothing Then ShowEmpty(Loc.L("tracks.pick")) : Return
            If job.Info Is Nothing Then ShowEmpty(Loc.L("subs.loading")) : Return
            If Not job.Info.HasVideo Then ShowEmpty(Loc.L("subs.nosubs")) : Return
            ShowBody()
            _editable = editable
            _loading = True
            Try
                Dim cur = job.EffectiveSubs(preset)
                lvTracks.BeginUpdate()
                lvTracks.Items.Clear()
                cbBurn.Items.Clear()
                cbBurn.Items.Add(New Item(Of Integer)(Loc.L("subs.burn.none"), -1))
                For Each s In job.AllSubs()
                    Dim flags As New List(Of String) From {If(s.IsExternal, Loc.L("subs.external"), If(s.IsImageSubtitle, Loc.L("subs.image"), Loc.L("subs.text")))}
                    If s.IsDefault Then flags.Add(Loc.L("subs.default"))
                    If s.IsForced Then flags.Add(Loc.L("subs.forced"))
                    lvTracks.Items.Add(New ListViewItem({s.Describe(), String.Join(", ", flags)}) With {.Tag = s, .Checked = cur.Keep.Contains(s.Index)})
                    cbBurn.Items.Add(New Item(Of Integer)(s.Describe(), s.Index))
                Next
                lvTracks.EndUpdate()
                SelectValue(cbBurn, cur.BurnIn)
                If cbBurn.SelectedIndex < 0 Then cbBurn.SelectedIndex = 0
                Dim copy = preset.VideoCodec = VideoCodecKind.Copy
                cbBurn.Enabled = editable AndAlso Not copy
                lvTracks.Enabled = editable
                btnAll.Enabled = editable
                btnAddFile.Enabled = editable
                lblNote.Text = If(copy, Loc.L("subs.copynote"), If(preset.Container <> "mkv", Loc.L("subs.mp4note"), ""))
                If lvTracks.Items.Count = 0 Then lblCues.Text = Loc.L("subs.nosubs") & " " & Loc.L("subs.addfile.tip")
            Finally
                _loading = False
            End Try
            If lvTracks.Items.Count > 0 Then lvTracks.Items(0).Selected = True
            UpdateFileButtons()
        End Sub

        Private Sub UpdateFileButtons()
            Dim sel = If(lvTracks.SelectedItems.Count = 1, DirectCast(lvTracks.SelectedItems(0).Tag, StreamInfo), Nothing)
            btnRemoveFile.Visible = sel IsNot Nothing AndAlso sel.IsExternal
            btnRemoveFile.Enabled = _editable
        End Sub

        ''' <summary>Εξωτερικά αρχεία υποτίτλων για το επιλεγμένο βίντεο (μένουν ως track· μπορούν και να καούν).</summary>
        Private Sub AddFiles()
            If _job?.Info Is Nothing Then Return
            Using dlg As New OpenFileDialog With {.Filter = Loc.L("filter.subs"), .Multiselect = True, .Title = Loc.L("subs.addfile")}
                Try
                    dlg.InitialDirectory = Path.GetDirectoryName(_job.Path)
                Catch
                End Try
                If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
                AddExternal(dlg.FileNames)
            End Using
        End Sub

        Friend Sub AddExternal(files As IEnumerable(Of String))
            Dim cur = _job.EffectiveSubs(_preset)
            Dim stem = Path.GetFileNameWithoutExtension(_job.Path)
            For Each f In files
                If _job.ExternalSubs.Any(Function(x) String.Equals(x.Path, f, StringComparison.OrdinalIgnoreCase)) Then Continue For
                _job.ExternalSubs.Add(New ExternalSubtitle With {.Path = f, .Language = SubtitleChoice.LanguageFromFileName(f, stem)})
                cur.Keep.Add(SubtitleChoice.ExternalBase + _job.ExternalSubs.Count - 1)
            Next
            _job.Subs = cur
            RaiseChanged()
            Bind(_job, _preset, _editable)
        End Sub

        Private Sub RemoveFile()
            If lvTracks.SelectedItems.Count <> 1 Then Return
            Dim s = DirectCast(lvTracks.SelectedItems(0).Tag, StreamInfo)
            If Not s.IsExternal Then Return
            Dim cur = _job.EffectiveSubs(_preset)
            Dim i = s.Index - SubtitleChoice.ExternalBase
            ' Τα αναγνωριστικά των επόμενων αρχείων μετακινούνται κατά ένα.
            Dim remap = Function(id As Integer) If(id < SubtitleChoice.ExternalBase, id, If(id = s.Index, -1, If(id > s.Index, id - 1, id)))
            Dim r As New SubtitleChoice With {.BurnIn = remap(cur.BurnIn)}
            r.Keep.AddRange(cur.Keep.Select(remap).Where(Function(x) x >= 0))
            _job.ExternalSubs.RemoveAt(i)
            r.External = _job.ExternalSubs
            _job.Subs = r
            RaiseChanged()
            Bind(_job, _preset, _editable)
        End Sub

        Private Sub Save()

            If _loading OrElse _job?.Info Is Nothing Then Return
            Dim r As New SubtitleChoice With {.BurnIn = If(cbBurn.Enabled, SelectedValue(cbBurn, -1), -1), .External = _job.ExternalSubs}
            For Each it As ListViewItem In lvTracks.Items
                If it.Checked Then r.Keep.Add(DirectCast(it.Tag, StreamInfo).Index)
            Next
            _job.Subs = r
            RaiseChanged()
        End Sub

        ''' <summary>Οι ατάκες (κείμενο) ή οι χρόνοι εμφάνισης (υπότιτλοι-εικόνα).</summary>
        Private Async Sub ShowCues(s As StreamInfo)
            If s Is _cueTrack OrElse _job?.Info Is Nothing Then Return
            _cueTrack = s
            _cts?.Cancel()
            _cts = New CancellationTokenSource()
            Dim ct = _cts.Token
            Dim info = _job.Info
            lvCues.Items.Clear()
            lblCues.Text = s.Describe() & " — " & Loc.L("subs.loading")
            Try
                Dim cues As List(Of SubtitleCue)
                If s.IsExternal Then
                    Dim f = PreparedExternal(s)
                    Dim r = Await FfmpegRunner.CaptureAsync(AppState.Tools.FfmpegPath, New List(Of String) From {"-hide_banner", "-nostdin", "-loglevel", "error", "-i", f, "-c:s", "srt", "-f", "srt", "-"}, ct, 120000)
                    cues = SubtitleTracks.ParseSrt(r.StdOut)
                ElseIf s.IsImageSubtitle Then
                    Dim r = Await FfmpegRunner.CaptureAsync(AppState.Tools.FfprobePath, SubtitleTracks.PacketTimesArgs(info, s), ct, 120000)
                    cues = SubtitleTracks.ParsePacketTimes(r.StdOut)
                Else
                    Dim r = Await FfmpegRunner.CaptureAsync(AppState.Tools.FfmpegPath, SubtitleTracks.SrtToStdoutArgs(info, s), ct, 120000)
                    cues = SubtitleTracks.ParseSrt(r.StdOut)
                End If
                If ct.IsCancellationRequested OrElse IsDisposed Then Return
                lvCues.BeginUpdate()
                For Each c In cues.Take(5000)
                    lvCues.Items.Add(New ListViewItem({TimeUtil.ToDisplay(c.Start, False), If(c.Text = "", Loc.L("subs.imagecue"), c.Text)}) With {.Tag = c})
                Next
                lvCues.EndUpdate()
                lblCues.Text = s.Describe() & " — " & If(cues.Count = 0, Loc.L("subs.nolines"), Loc.L("subs.lines", cues.Count))
                If lvCues.Items.Count > 0 Then lvCues.Items(Math.Min(lvCues.Items.Count - 1, 2)).Selected = True
            Catch ex As OperationCanceledException
            Catch ex As Exception
                AppLog.Write(ex, "subtitle cues")
                lblCues.Text = s.Describe() & " — " & ex.Message
            End Try
        End Sub

        Private Async Sub ShowFrame(c As SubtitleCue)
            Dim s = _cueTrack
            Dim info = _job?.Info
            If s Is Nothing OrElse info Is Nothing Then Return
            Try
                Dim burnFile = ""
                If s.IsExternal Then
                    burnFile = PreparedExternal(s)
                ElseIf Not s.IsImageSubtitle Then
                    Dim key = info.Path & "|" & s.Index.ToString()
                    If Not _burnFiles.TryGetValue(key, burnFile) Then
                        Directory.CreateDirectory(AppPaths.TempDir)
                        burnFile = Path.Combine(AppPaths.TempDir, "subprev_" & Guid.NewGuid().ToString("N").Substring(0, 10) & SubtitleTracks.ExtractExtension(s))
                        Await FfmpegRunner.CaptureAsync(AppState.Tools.FfmpegPath, SubtitleTracks.ExtractArgs(info, s, burnFile), CancellationToken.None, 120000)
                        _burnFiles(key) = burnFile
                    End If
                End If
                Dim t = c.Start + Math.Min(0.4, Math.Max(0, (c.End - c.Start) / 2))
                Dim w = Math.Max(320, Math.Min(960, pic.Width))
                Dim bytes = Await FfmpegRunner.CaptureBytesAsync(AppState.Tools.FfmpegPath, SubtitleTracks.FrameArgs(info, s, burnFile, t, w), CancellationToken.None, 30000)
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

        ''' <summary>Αντίγραφο UTF-8 του εξωτερικού αρχείου (μία φορά ανά αρχείο) για προβολή.</summary>
        Private Function PreparedExternal(s As StreamInfo) As String
            Dim x = _job.ExternalSubs(s.Index - SubtitleChoice.ExternalBase)
            Dim key = "ext|" & x.Path
            Dim f As String = Nothing
            If Not _burnFiles.TryGetValue(key, f) OrElse Not File.Exists(f) Then
                f = SubtitleUtil.PrepareForFfmpeg(x.Path, AppPaths.TempDir)
                _burnFiles(key) = f
            End If
            Return f
        End Function

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                _cts?.Cancel()

                For Each f In _burnFiles.Values
                    Try
                        File.Delete(f)
                    Catch
                    End Try
                Next
            End If
            MyBase.Dispose(disposing)
        End Sub

        ' ---------- αυτόματος έλεγχος GUI ----------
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
        Friend Sub AddExternalForTest(files As String())
            AddExternal(files)
        End Sub
        Friend Sub SelectTrackForTest(i As Integer)
            lvTracks.Items(i).Selected = True
        End Sub
        Friend Sub SetForTest(keepFirst As Boolean, burnStream As Integer)
            lvTracks.Items(0).Checked = keepFirst
            SelectValue(cbBurn, burnStream)
        End Sub
    End Class

    ''' <summary>
    ''' Καρτέλα «Ήχος»: τα κανάλια ήχου του αρχείου (γλώσσες). Τσεκάρεις ποια μένουν· η σειρά αλλάζει με ▲▼ και
    ''' το πρώτο τσεκαρισμένο γίνεται ο προεπιλεγμένος ήχος. «Άκουσε» παίζει λίγα δευτερόλεπτα από το κανάλι.
    ''' </summary>
    Public Class AudioPanel
        Inherits TrackPanelBase

        Private ReadOnly lvTracks As New ListView With {.View = View.Details, .CheckBoxes = True, .FullRowSelect = True, .Dock = DockStyle.Fill, .HideSelection = False, .MultiSelect = False, .HeaderStyle = ColumnHeaderStyle.None}
        Private ReadOnly btnUp As Button
        Private ReadOnly btnDown As Button
        Private ReadOnly btnPlay As Button
        Private ReadOnly btnAll As Button
        Private ReadOnly lblNote As New Label With {.AutoSize = True, .Tag = "muted", .Margin = New Padding(3, 6, 3, 3)}
        Private _vlc As Vlc.LibVLC
        Private _player As Vlc.MediaPlayer
        Private _playing As StreamInfo

        Public Sub New()
            lvTracks.Columns.Add("", 420)
            lvTracks.Columns.Add("", 200)
            btnUp = Btn("▲", Sub() Move(-1))
            btnDown = Btn("▼", Sub() Move(1))
            btnPlay = Btn(Loc.L("audio.listen"), Sub() TogglePlay())
            btnAll = Btn(Loc.L("subs.applyall"), Sub() RaiseApplyAll())
            Dim tip As New ToolTip()
            tip.SetToolTip(btnUp, Loc.L("audio.up"))
            tip.SetToolTip(btnDown, Loc.L("audio.down"))
            tip.SetToolTip(btnPlay, Loc.L("audio.listen.tip"))
            tip.SetToolTip(btnAll, Loc.L("audio.applyall.tip"))
            Dim t As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3}
            t.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            t.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            t.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            t.Controls.Add(lvTracks, 0, 0)
            t.Controls.Add(Flow(btnUp, btnDown, btnPlay, btnAll), 0, 1)
            t.Controls.Add(lblNote, 0, 2)
            body.Controls.Add(t)
            AddHandler lvTracks.SizeChanged, Sub() FitColumns(lvTracks, 200)
            AddHandler lvTracks.ItemChecked, Sub() Save()
            AddHandler lvTracks.SelectedIndexChanged, Sub() UpdateButtons()
            AddHandler lvTracks.DoubleClick, Sub() TogglePlay()
            ShowEmpty(Loc.L("tracks.pick"))
        End Sub

        Public Overrides Sub Bind(job As BatchJob, preset As Preset, editable As Boolean)
            StopPlay()
            _job = job
            _preset = preset
            If job Is Nothing OrElse preset Is Nothing Then ShowEmpty(Loc.L("tracks.pick")) : Return
            If job.Info Is Nothing Then ShowEmpty(Loc.L("subs.loading")) : Return
            If job.Info.AudioStreams.Count = 0 Then ShowEmpty(Loc.L("audio.none")) : Return
            ShowBody()
            _loading = True
            Try
                Dim cur = If(job.Audio, AudioChoice.FromPreset(job.Info, preset))
                ' Σειρά: πρώτα τα τσεκαρισμένα με τη σειρά τους, μετά τα υπόλοιπα.
                Dim order = cur.Keep.Select(Function(i) job.Info.AudioStreams.FirstOrDefault(Function(x) x.Index = i)).Where(Function(x) x IsNot Nothing).ToList()
                order.AddRange(job.Info.AudioStreams.Where(Function(x) Not order.Contains(x)))
                lvTracks.BeginUpdate()
                lvTracks.Items.Clear()
                For Each s In order
                    lvTracks.Items.Add(New ListViewItem({Describe(s), ""}) With {.Tag = s, .Checked = cur.Keep.Contains(s.Index)})
                Next
                lvTracks.EndUpdate()
                lvTracks.Enabled = editable
                btnAll.Enabled = editable
                lblNote.Text = If(preset.AudioCodec = AudioCodecKind.None, Loc.L("audio.presetnone"), Loc.L("audio.note"))
            Finally
                _loading = False
            End Try
            MarkDefault()
            If lvTracks.Items.Count > 0 Then lvTracks.Items(0).Selected = True
            UpdateButtons()
        End Sub

        Private Shared Function Describe(s As StreamInfo) As String
            Dim parts As New List(Of String) From {"#" & (s.KindIndex + 1).ToString()}
            If s.Language <> "" AndAlso s.Language <> "und" Then
                Dim n = StreamInfo.LanguageName(s.Language)
                parts.Add(If(n <> "", n & " (" & s.Language & ")", s.Language))
            End If
            If s.Title <> "" Then parts.Add(s.Title)
            parts.Add(s.Codec & If(s.Channels > 0, " " & ChannelText(s.Channels), ""))
            Return String.Join(" · ", parts)
        End Function

        Private Shared Function ChannelText(ch As Integer) As String
            Select Case ch
                Case 1 : Return "mono"
                Case 2 : Return "stereo"
                Case 6 : Return "5.1"
                Case 8 : Return "7.1"
            End Select
            Return ch.ToString() & "ch"
        End Function

        ''' <summary>Δεύτερη στήλη: «προεπιλογή» στο πρώτο τσεκαρισμένο, και αν ήταν προεπιλογή στο αρχικό αρχείο.</summary>
        Private Sub MarkDefault()
            Dim first = True
            For Each it As ListViewItem In lvTracks.Items
                Dim s = DirectCast(it.Tag, StreamInfo)
                Dim t As New List(Of String)
                If it.Checked AndAlso first Then t.Add(Loc.L("audio.default.new")) : first = False
                If s Is _playing Then t.Insert(0, "♪")
                it.SubItems(1).Text = String.Join("  ", t)
            Next
        End Sub

        Private Sub Save()
            MarkDefault()
            If _loading OrElse _job?.Info Is Nothing Then Return
            Dim r As New AudioChoice
            For Each it As ListViewItem In lvTracks.Items
                If it.Checked Then r.Keep.Add(DirectCast(it.Tag, StreamInfo).Index)
            Next
            _job.Audio = r
            RaiseChanged()
        End Sub

        Private Sub Move(dir As Integer)
            If lvTracks.SelectedItems.Count <> 1 Then Return
            Dim it = lvTracks.SelectedItems(0)
            Dim i = it.Index, j = i + dir
            If j < 0 OrElse j >= lvTracks.Items.Count Then Return
            _loading = True
            lvTracks.Items.RemoveAt(i)
            lvTracks.Items.Insert(j, it)
            _loading = False
            it.Selected = True
            Save()
            UpdateButtons()
        End Sub

        Private Sub UpdateButtons()
            Dim sel = If(lvTracks.SelectedItems.Count = 1, lvTracks.SelectedItems(0), Nothing)
            btnUp.Enabled = lvTracks.Enabled AndAlso sel IsNot Nothing AndAlso sel.Index > 0
            btnDown.Enabled = lvTracks.Enabled AndAlso sel IsNot Nothing AndAlso sel.Index < lvTracks.Items.Count - 1
            btnPlay.Enabled = sel IsNot Nothing
            btnPlay.Text = If(_playing IsNot Nothing, Loc.L("audio.stop"), Loc.L("audio.listen"))
        End Sub

        ''' <summary>Παίζει 20″ από το επιλεγμένο κανάλι (από το 10% του βίντεο), μόνο ήχο.</summary>
        Private Sub TogglePlay()
            If _playing IsNot Nothing Then
                StopPlay()
                Return
            End If
            If lvTracks.SelectedItems.Count <> 1 OrElse _job?.Info Is Nothing Then Return
            Dim s = DirectCast(lvTracks.SelectedItems(0).Tag, StreamInfo)
            Try
                If _vlc Is Nothing Then
                    _vlc = New Vlc.LibVLC("--no-video", "--quiet")
                    _player = New Vlc.MediaPlayer(_vlc)
                    AddHandler _player.EndReached, Sub() BeginInvoke(Sub() StopPlay())
                End If
                Dim from = Math.Max(0, _job.Info.Duration * 0.1)
                Dim inv = Globalization.CultureInfo.InvariantCulture
                Using m As New Vlc.Media(_vlc, New Uri(_job.Info.Path), ":no-video", ":audio-track=" & s.KindIndex.ToString(inv),
                                         ":start-time=" & from.ToString("0.0", inv), ":stop-time=" & (from + 20).ToString("0.0", inv))
                    _player.Play(m)
                End Using
                _playing = s
                AppLog.Write("audio preview: " & Path.GetFileName(_job.Info.Path) & " track " & s.KindIndex)
            Catch ex As Exception
                AppLog.Write(ex, "audio preview")
                _playing = Nothing
            End Try
            MarkDefault()
            UpdateButtons()
        End Sub

        Private Sub StopPlay()
            Try
                If _player IsNot Nothing AndAlso _player.IsPlaying Then _player.Stop()
            Catch
            End Try
            _playing = Nothing
            If Not IsDisposed AndAlso lvTracks.Items.Count > 0 Then MarkDefault()
            If Not IsDisposed Then UpdateButtons()
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                Try
                    _player?.Stop()
                    _player?.Dispose()
                    _vlc?.Dispose()
                Catch
                End Try
            End If
            MyBase.Dispose(disposing)
        End Sub

        ' ---------- αυτόματος έλεγχος GUI ----------
        Friend ReadOnly Property TrackCountForTest As Integer
            Get
                Return lvTracks.Items.Count
            End Get
        End Property
    End Class

End Namespace
