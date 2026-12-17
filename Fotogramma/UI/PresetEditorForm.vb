Option Strict On
Imports System.Drawing
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>Δημιουργία/επεξεργασία preset.</summary>
    Public Class PresetEditorForm
        Inherits Form

        Public ReadOnly Property Result As Preset
        ''' <summary>True αν ο χρήστης διάλεξε «μόνο για αυτή την εξαγωγή» (δεν αποθηκεύεται).</summary>
        Public ReadOnly Property IsTemporary As Boolean
        Private ReadOnly _original As String
        Private ReadOnly chkDv As New CheckBox With {.AutoSize = True}

        Private ReadOnly txtName As New TextBox With {.Width = 300}
        Private ReadOnly cbContainer As ComboBox = Combo(120)
        Private ReadOnly cbVideo As ComboBox = Combo(220)
        Private ReadOnly chkTenBit As New CheckBox With {.AutoSize = True}
        Private ReadOnly cbHw As ComboBox = Combo(220)
        Private ReadOnly rbQuality As New RadioButton With {.AutoSize = True, .Checked = True}
        Private ReadOnly rbBitrate As New RadioButton With {.AutoSize = True}
        Private ReadOnly rbSize As New RadioButton With {.AutoSize = True}
        Private ReadOnly numQuality As NumericUpDown = Num(0, 51, 22)
        Private ReadOnly numBitrate As NumericUpDown = Num(100, 100000, 2500, 0, 90)
        Private ReadOnly numSize As NumericUpDown = Num(1, 100000, 15.5D, 1, 90)
        Private ReadOnly tbSpeed As New TrackBar With {.Minimum = 1, .Maximum = 7, .Value = 4, .TickStyle = TickStyle.BottomRight, .Width = 220, .AutoSize = False, .Height = 36}
        Private ReadOnly lblSpeed As Label = Lbl("", True)
        Private ReadOnly cbRes As ComboBox = Combo(180)
        Private ReadOnly chkUpscale As New CheckBox With {.AutoSize = True}
        Private ReadOnly cbFps As ComboBox = Combo(170)
        Private ReadOnly chkCfr As New CheckBox With {.AutoSize = True}
        Private ReadOnly cbDeint As ComboBox = Combo(220)
        Private ReadOnly chkCrop As New CheckBox With {.AutoSize = True}
        Private ReadOnly chkDenoise As New CheckBox With {.AutoSize = True}
        Private ReadOnly chkSharpen As New CheckBox With {.AutoSize = True}
        Private ReadOnly chkGray As New CheckBox With {.AutoSize = True}
        Private ReadOnly cbAudio As ComboBox = Combo(160)
        Private ReadOnly numAudioBr As NumericUpDown = Num(32, 640, 160, 0, 80)
        Private ReadOnly cbChannels As ComboBox = Combo(160)
        Private ReadOnly chkCopySame As New CheckBox With {.AutoSize = True}
        Private ReadOnly cbAudioTracks As ComboBox = Combo(160)
        Private ReadOnly cbSubs As ComboBox = Combo(160)
        Private ReadOnly chkChapters As New CheckBox With {.AutoSize = True}
        Private ReadOnly chkMeta As New CheckBox With {.AutoSize = True}
        Private ReadOnly chkWeb As New CheckBox With {.AutoSize = True}

        Public Sub New(p As Preset, isNew As Boolean, Optional allowTemporary As Boolean = False)
            Text = If(isNew, Loc.L("pe.title.new"), Loc.L("pe.title.edit"))
            Icon = AppIcon()
            StartPosition = FormStartPosition.CenterParent
            FormBorderStyle = FormBorderStyle.Sizable
            MinimizeBox = False : MaximizeBox = False
            ShowInTaskbar = False
            Size = New Size(640, 760)
            MinimumSize = New Size(560, 480)
            _original = If(isNew, "", p.Name)

            For Each c In {"mp4", "mkv", "webm", "mov", "mp3", "m4a", "opus", "flac"}
                cbContainer.Items.Add(c)
            Next
            cbVideo.Items.AddRange({New Item(Of VideoCodecKind)("H.264 (AVC)", VideoCodecKind.H264),
                                    New Item(Of VideoCodecKind)("H.265 (HEVC)", VideoCodecKind.H265),
                                    New Item(Of VideoCodecKind)("AV1", VideoCodecKind.AV1),
                                    New Item(Of VideoCodecKind)("VP9", VideoCodecKind.VP9),
                                    New Item(Of VideoCodecKind)(Loc.L("pe.video.copy"), VideoCodecKind.Copy),
                                    New Item(Of VideoCodecKind)(Loc.L("pe.video.none"), VideoCodecKind.None)})
            For Each h In [Enum].GetValues(Of HardwareKind)()
                cbHw.Items.Add(New Item(Of HardwareKind)(HardwareText(h), h))
            Next
            cbRes.Items.AddRange({New Item(Of Integer)(Loc.L("pe.res.same"), 0), New Item(Of Integer)("2160p (4K)", 2160),
                                  New Item(Of Integer)("1440p", 1440), New Item(Of Integer)("1080p", 1080), New Item(Of Integer)("720p", 720),
                                  New Item(Of Integer)("576p", 576), New Item(Of Integer)("480p", 480), New Item(Of Integer)("360p", 360)})
            cbFps.Items.AddRange({New Item(Of Double)(Loc.L("pe.fps.same"), 0), New Item(Of Double)("23.976", 23.976), New Item(Of Double)("24", 24),
                                  New Item(Of Double)("25", 25), New Item(Of Double)("29.97", 29.97), New Item(Of Double)("30", 30),
                                  New Item(Of Double)("50", 50), New Item(Of Double)("60", 60)})
            cbDeint.Items.AddRange({New Item(Of DeinterlaceMode)(Loc.L("pe.deint.off"), DeinterlaceMode.Off),
                                    New Item(Of DeinterlaceMode)(Loc.L("pe.deint.auto"), DeinterlaceMode.Auto),
                                    New Item(Of DeinterlaceMode)(Loc.L("pe.deint.always"), DeinterlaceMode.Always)})
            cbAudio.Items.AddRange({New Item(Of AudioCodecKind)("AAC", AudioCodecKind.AAC), New Item(Of AudioCodecKind)("MP3", AudioCodecKind.MP3),
                                    New Item(Of AudioCodecKind)("Opus", AudioCodecKind.Opus), New Item(Of AudioCodecKind)("AC3 (Dolby Digital)", AudioCodecKind.AC3),
                                    New Item(Of AudioCodecKind)("FLAC", AudioCodecKind.FLAC), New Item(Of AudioCodecKind)(Loc.L("pe.audio.copy"), AudioCodecKind.Copy),
                                    New Item(Of AudioCodecKind)(Loc.L("pe.audio.none"), AudioCodecKind.None)})
            cbChannels.Items.AddRange({New Item(Of Integer)(Loc.L("pe.ch.same"), 0), New Item(Of Integer)("Mono", 1),
                                       New Item(Of Integer)("Stereo", 2), New Item(Of Integer)("5.1", 6), New Item(Of Integer)("7.1", 8)})
            For Each cb In {cbAudioTracks, cbSubs}
                cb.Items.AddRange({New Item(Of TrackSelection)(Loc.L("pe.tracks.none"), TrackSelection.None),
                                   New Item(Of TrackSelection)(Loc.L("pe.tracks.first"), TrackSelection.First),
                                   New Item(Of TrackSelection)(Loc.L("pe.tracks.all"), TrackSelection.All)})
            Next

            chkTenBit.Text = Loc.L("pe.tenbit")
            rbQuality.Text = Loc.L("pe.mode.quality")
            rbBitrate.Text = Loc.L("pe.mode.bitrate")
            rbSize.Text = Loc.L("pe.mode.size")
            chkUpscale.Text = Loc.L("pe.upscale")
            chkCfr.Text = Loc.L("pe.cfr")
            chkCrop.Text = Loc.L("pe.autocrop")
            chkDenoise.Text = Loc.L("pe.denoise")
            chkSharpen.Text = Loc.L("pe.sharpen")
            chkGray.Text = Loc.L("pe.gray")
            chkCopySame.Text = Loc.L("pe.copysame")
            chkChapters.Text = Loc.L("pe.chapters")
            chkMeta.Text = Loc.L("pe.metadata")
            chkWeb.Text = Loc.L("pe.web")
            chkDv.Text = Loc.L("pe.dv")

            Dim grid = UiKit.Grid()
            AddRow(grid, Loc.L("pe.name"), txtName)
            AddRow(grid, Loc.L("pe.container"), cbContainer)
            AddRow(grid, Loc.L("pe.video"), Flow(cbVideo, chkTenBit))
            AddRow(grid, Loc.L("pe.hw"), cbHw)
            AddRow(grid, "HDR", Flow(chkDv, Lbl(Loc.L("pe.dv.hint"), True)))
            AddRow(grid, Loc.L("pe.mode"), Flow(rbQuality, numQuality, Lbl(Loc.L("pe.quality.hint"), True)))
            AddRow(grid, "", Flow(rbBitrate, numBitrate, Lbl("kbps", True)))
            AddRow(grid, "", Flow(rbSize, numSize, Lbl("MB", True)))
            AddRow(grid, Loc.L("pe.speed"), Flow(tbSpeed, lblSpeed))
            AddRow(grid, Loc.L("pe.res"), Flow(cbRes, chkUpscale))
            AddRow(grid, Loc.L("pe.fps"), Flow(cbFps, chkCfr))
            AddRow(grid, Loc.L("pe.deint"), cbDeint)
            AddRow(grid, Loc.L("pe.filters"), Flow(chkCrop, chkDenoise, chkSharpen, chkGray))
            AddRow(grid, Loc.L("pe.audio"), Flow(cbAudio, numAudioBr, Lbl("kbps", True)))
            AddRow(grid, Loc.L("pe.channels"), Flow(cbChannels, chkCopySame))
            AddRow(grid, Loc.L("pe.audiotracks"), cbAudioTracks)
            AddRow(grid, Loc.L("pe.subs"), cbSubs)
            AddRow(grid, Loc.L("pe.other"), Flow(chkChapters, chkMeta, chkWeb))

            Dim scroll As New Panel With {.Dock = DockStyle.Fill, .AutoScroll = True, .Padding = New Padding(10)}
            grid.Dock = DockStyle.Top
            scroll.Controls.Add(grid)

            Dim ok = Btn(Loc.L("common.save"), AddressOf OnSave, True)
            Dim cancel = Btn(Loc.L("common.cancel"), Sub() DialogResult = DialogResult.Cancel)
            Dim bottom As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .FlowDirection = FlowDirection.RightToLeft, .AutoSize = True, .Padding = New Padding(8)}
            bottom.Controls.AddRange({cancel, ok})
            If allowTemporary Then
                Dim temp = Btn(Loc.L("pe.temp"), Sub() OnSave(Nothing, EventArgs.Empty, True), False)
                Dim tt As New ToolTip
                tt.SetToolTip(temp, Loc.L("pe.temp.tip"))
                bottom.Controls.Add(temp)
            End If
            Controls.Add(scroll)
            Controls.Add(bottom)
            AcceptButton = ok : CancelButton = cancel

            LoadPreset(p)
            If isNew Then txtName.Text = ""
            AddHandler tbSpeed.ValueChanged, Sub() UpdateSpeedLabel()
            AddHandler cbVideo.SelectedIndexChanged, Sub() UpdateEnabled()
            AddHandler cbAudio.SelectedIndexChanged, Sub() UpdateEnabled()
            AddHandler rbQuality.CheckedChanged, Sub() UpdateEnabled()
            AddHandler rbBitrate.CheckedChanged, Sub() UpdateEnabled()
            AddHandler rbSize.CheckedChanged, Sub() UpdateEnabled()
            UpdateSpeedLabel()
            UpdateEnabled()
            Theme.Apply(Me)
        End Sub

        Private Sub LoadPreset(p As Preset)
            txtName.Text = p.Name
            cbContainer.SelectedItem = p.Container.ToLowerInvariant()
            If cbContainer.SelectedIndex < 0 Then cbContainer.SelectedIndex = 0
            SelectValue(cbVideo, p.VideoCodec)
            chkTenBit.Checked = p.TenBit
            SelectValue(cbHw, p.Hardware)
            numQuality.Value = Math.Max(0, Math.Min(51, p.Quality))
            If p.TargetSizeMB > 0 Then
                rbSize.Checked = True : numSize.Value = CDec(Math.Min(100000, p.TargetSizeMB))
            ElseIf p.VideoBitrateKbps > 0 Then
                rbBitrate.Checked = True : numBitrate.Value = Math.Max(100, Math.Min(100000, p.VideoBitrateKbps))
            Else
                rbQuality.Checked = True
            End If
            tbSpeed.Value = Math.Max(1, Math.Min(7, p.Speed))
            SelectValue(cbRes, p.MaxHeight)
            If cbRes.SelectedIndex < 0 Then cbRes.SelectedIndex = 0
            chkUpscale.Checked = p.AllowUpscale
            SelectValue(cbFps, p.Fps)
            chkCfr.Checked = p.ConstantFrameRate
            SelectValue(cbDeint, p.Deinterlace)
            chkCrop.Checked = p.AutoCrop
            chkDenoise.Checked = p.Denoise
            chkSharpen.Checked = p.Sharpen
            chkGray.Checked = p.Grayscale
            SelectValue(cbAudio, p.AudioCodec)
            numAudioBr.Value = Math.Max(32, Math.Min(640, p.AudioBitrateKbps))
            SelectValue(cbChannels, p.AudioChannels)
            chkCopySame.Checked = p.AudioCopyIfSame
            SelectValue(cbAudioTracks, p.AudioTracks)
            SelectValue(cbSubs, p.SubtitleTracks)
            chkChapters.Checked = p.KeepChapters
            chkMeta.Checked = p.KeepMetadata
            chkWeb.Checked = p.WebOptimized
            chkDv.Checked = p.KeepDolbyVision
            _maxWidthFromPreset = p.MaxWidth
            _maxHeightFromPreset = p.MaxHeight
        End Sub

        Private _maxWidthFromPreset As Integer
        Private _maxHeightFromPreset As Integer

        Private Sub UpdateSpeedLabel()
            Dim keys = {"pe.speed.1", "pe.speed.2", "pe.speed.3", "pe.speed.4", "pe.speed.5", "pe.speed.6", "pe.speed.7"}
            lblSpeed.Text = Loc.L(keys(tbSpeed.Value - 1))
        End Sub

        Private Sub UpdateEnabled()
            Dim v = SelectedValue(cbVideo, VideoCodecKind.H264)
            Dim encode = v <> VideoCodecKind.Copy AndAlso v <> VideoCodecKind.None
            For Each c As Control In New Control() {chkTenBit, cbHw, rbQuality, rbBitrate, rbSize, tbSpeed, cbRes, chkUpscale, cbFps, chkCfr, cbDeint, chkCrop, chkDenoise, chkSharpen, chkGray}
                c.Enabled = encode
            Next
            numQuality.Enabled = encode AndAlso rbQuality.Checked
            numBitrate.Enabled = encode AndAlso rbBitrate.Checked
            numSize.Enabled = encode AndAlso rbSize.Checked
            cbSubs.Enabled = v <> VideoCodecKind.None
            chkDv.Enabled = v = VideoCodecKind.H265
            Dim a = SelectedValue(cbAudio, AudioCodecKind.AAC)
            Dim audioEncode = a <> AudioCodecKind.Copy AndAlso a <> AudioCodecKind.None
            numAudioBr.Enabled = audioEncode AndAlso a <> AudioCodecKind.FLAC
            cbChannels.Enabled = audioEncode
            chkCopySame.Enabled = audioEncode
            cbAudioTracks.Enabled = a <> AudioCodecKind.None
        End Sub

        Private Sub OnSave(sender As Object, e As EventArgs)
            OnSave(sender, e, False)
        End Sub

        Private Sub OnSave(sender As Object, e As EventArgs, temporary As Boolean)
            Dim name = txtName.Text.Trim()
            If temporary AndAlso name = "" Then name = Loc.L("pe.temp.name")
            Dim p As New Preset With {
                .Name = name,
                .Container = CStr(cbContainer.SelectedItem),
                .VideoCodec = SelectedValue(cbVideo, VideoCodecKind.H264),
                .TenBit = chkTenBit.Checked,
                .Hardware = SelectedValue(cbHw, HardwareKind.Auto),
                .Quality = CInt(numQuality.Value),
                .VideoBitrateKbps = If(rbBitrate.Checked, CInt(numBitrate.Value), 0),
                .TargetSizeMB = If(rbSize.Checked, CDbl(numSize.Value), 0),
                .Speed = tbSpeed.Value,
                .AllowUpscale = chkUpscale.Checked,
                .Fps = SelectedValue(cbFps, 0.0),
                .ConstantFrameRate = chkCfr.Checked,
                .Deinterlace = SelectedValue(cbDeint, DeinterlaceMode.Off),
                .AutoCrop = chkCrop.Checked, .Denoise = chkDenoise.Checked, .Sharpen = chkSharpen.Checked, .Grayscale = chkGray.Checked,
                .AudioCodec = SelectedValue(cbAudio, AudioCodecKind.AAC),
                .AudioBitrateKbps = CInt(numAudioBr.Value),
                .AudioChannels = SelectedValue(cbChannels, 0),
                .AudioCopyIfSame = chkCopySame.Checked,
                .AudioTracks = SelectedValue(cbAudioTracks, TrackSelection.First),
                .SubtitleTracks = SelectedValue(cbSubs, TrackSelection.None),
                .KeepChapters = chkChapters.Checked, .KeepMetadata = chkMeta.Checked, .WebOptimized = chkWeb.Checked,
                .KeepDolbyVision = chkDv.Checked AndAlso SelectedValue(cbVideo, VideoCodecKind.H264) = VideoCodecKind.H265
            }
            Dim h = SelectedValue(cbRes, 0)
            If h > 0 Then
                p.MaxHeight = h
                p.MaxWidth = If(h = _maxHeightFromPreset AndAlso _maxWidthFromPreset > 0, _maxWidthFromPreset, CInt(Math.Round(h * 16 / 9.0 / 2) * 2))
            End If

            Dim errs = p.Validate()
            Dim clash = AppState.Presets.Any(Function(x) String.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) AndAlso
                                                 (x.BuiltIn OrElse Not String.Equals(x.Name, _original, StringComparison.OrdinalIgnoreCase)))
            If clash AndAlso Not temporary Then errs.Insert(0, "err.preset.exists")
            If errs.Count > 0 Then
                AppState.ShowError(Me, String.Join(Environment.NewLine, errs.Select(Function(k) "• " & Loc.L(k))))
                Return
            End If
            _Result = p
            _IsTemporary = temporary
            DialogResult = DialogResult.OK
        End Sub
    End Class

End Namespace
