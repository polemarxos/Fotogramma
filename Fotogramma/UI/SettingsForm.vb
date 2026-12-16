Option Strict On
Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    Public Class SettingsForm
        Inherits Form

        Private ReadOnly cbLang As ComboBox = Combo(160)
        Private ReadOnly cbTheme As ComboBox = Combo(160)
        Private ReadOnly txtFfmpeg As New TextBox With {.Width = 300, .Margin = New Padding(3, 5, 3, 3)}
        Private ReadOnly txtOut As New TextBox With {.Width = 300, .Margin = New Padding(3, 5, 3, 3)}
        Private ReadOnly txtSuffix As New TextBox With {.Width = 160, .Margin = New Padding(3, 5, 3, 3)}
        Private ReadOnly numParallel As NumericUpDown = Num(1, 4, 1, 0, 50)
        Private ReadOnly chkUpdates As New CheckBox With {.AutoSize = True}
        Private ReadOnly chkFfUpdates As New CheckBox With {.AutoSize = True}
        Private ReadOnly chkNotify As New CheckBox With {.AutoSize = True}

        ''' <summary>Άλλαξε γλώσσα ή θέμα → χρειάζεται επανεκκίνηση.</summary>
        Public Property NeedsRestart As Boolean
        Public Property FfmpegChanged As Boolean

        Public Sub New()
            Text = Loc.L("set.title")
            Icon = AppIcon()
            StartPosition = FormStartPosition.CenterParent
            FormBorderStyle = FormBorderStyle.FixedDialog
            MinimizeBox = False : MaximizeBox = False
            ShowInTaskbar = False
            AutoSize = True
            AutoSizeMode = AutoSizeMode.GrowAndShrink
            Padding = New Padding(12)

            Dim s = AppState.Settings
            cbLang.Items.AddRange({New Item(Of String)("Ελληνικά", "el"), New Item(Of String)("English", "en")})
            SelectValue(cbLang, s.Language)
            cbTheme.Items.AddRange({New Item(Of Boolean)(Loc.L("set.theme.dark"), True), New Item(Of Boolean)(Loc.L("set.theme.light"), False)})
            SelectValue(cbTheme, s.DarkTheme)
            txtFfmpeg.Text = s.FfmpegDir
            txtFfmpeg.PlaceholderText = Loc.L("set.ffmpeg.placeholder")
            txtOut.Text = s.OutputDir
            txtOut.PlaceholderText = Loc.L("batch.out.placeholder")
            txtSuffix.Text = s.OutputSuffix
            numParallel.Value = Math.Max(1, Math.Min(4, s.ParallelJobs))
            chkUpdates.Text = Loc.L("set.checkupdates") : chkUpdates.Checked = s.CheckUpdatesOnStart
            chkFfUpdates.Text = Loc.L("set.ffupdates") : chkFfUpdates.Checked = s.AutoUpdateFfmpeg
            chkNotify.Text = Loc.L("set.notify") : chkNotify.Checked = s.NotifyWhenDone

            Dim g = UiKit.Grid()
            g.Dock = DockStyle.Top
            AddRow(g, Loc.L("set.language"), cbLang)
            AddRow(g, Loc.L("set.theme"), cbTheme)
            AddRow(g, Loc.L("set.ffmpeg"), Flow(txtFfmpeg, Btn("…", AddressOf BrowseFfmpeg)))
            AddRow(g, Loc.L("set.outdir"), Flow(txtOut, Btn("…", AddressOf BrowseOut)))
            AddRow(g, Loc.L("set.suffix"), txtSuffix)
            AddRow(g, Loc.L("batch.parallel"), numParallel)
            AddRow(g, "", chkUpdates)
            AddRow(g, "", chkFfUpdates)
            AddRow(g, "", chkNotify)

            Dim ok = Btn(Loc.L("common.save"), AddressOf OnSave, True)
            Dim cancel = Btn(Loc.L("common.cancel"), Sub() DialogResult = DialogResult.Cancel)
            Dim bottom As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .FlowDirection = FlowDirection.RightToLeft, .AutoSize = True, .Padding = New Padding(0, 10, 0, 0)}
            bottom.Controls.AddRange({cancel, ok})
            Controls.Add(g)
            Controls.Add(bottom)
            AcceptButton = ok : CancelButton = cancel
            Theme.Apply(Me)
        End Sub

        Private Sub BrowseFfmpeg(sender As Object, e As EventArgs)
            Using dlg As New FolderBrowserDialog With {.Description = Loc.L("set.ffmpeg"), .UseDescriptionForTitle = True}
                If dlg.ShowDialog(Me) = DialogResult.OK Then txtFfmpeg.Text = dlg.SelectedPath
            End Using
        End Sub

        Private Sub BrowseOut(sender As Object, e As EventArgs)
            Using dlg As New FolderBrowserDialog With {.Description = Loc.L("set.outdir"), .UseDescriptionForTitle = True}
                If dlg.ShowDialog(Me) = DialogResult.OK Then txtOut.Text = dlg.SelectedPath
            End Using
        End Sub

        Private Sub OnSave(sender As Object, e As EventArgs)
            Dim s = AppState.Settings
            Dim ff = txtFfmpeg.Text.Trim()
            If ff <> "" AndAlso Not (File.Exists(Path.Combine(ff, "ffmpeg.exe")) AndAlso File.Exists(Path.Combine(ff, "ffprobe.exe"))) Then
                AppState.ShowError(Me, Loc.L("set.ffmpeg.invalid"))
                Return
            End If
            Dim suffix = txtSuffix.Text
            If suffix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 Then
                AppState.ShowError(Me, Loc.L("set.suffix.invalid"))
                Return
            End If
            Dim lang = SelectedValue(cbLang, "el")
            Dim dark = SelectedValue(cbTheme, True)
            NeedsRestart = lang <> s.Language OrElse dark <> s.DarkTheme
            FfmpegChanged = Not String.Equals(ff, s.FfmpegDir, StringComparison.OrdinalIgnoreCase)
            s.Language = lang
            s.DarkTheme = dark
            s.FfmpegDir = ff
            s.OutputDir = txtOut.Text.Trim()
            s.OutputSuffix = suffix
            s.ParallelJobs = CInt(numParallel.Value)
            s.CheckUpdatesOnStart = chkUpdates.Checked
            s.AutoUpdateFfmpeg = chkFfUpdates.Checked
            s.NotifyWhenDone = chkNotify.Checked
            s.Save()
            DialogResult = DialogResult.OK
        End Sub
    End Class

End Namespace
