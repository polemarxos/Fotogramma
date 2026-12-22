Option Strict On
Imports System.Drawing
Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    Public Class MainForm
        Inherits Form

        Private ReadOnly mainMenu As New MenuStrip
        Private ReadOnly tabs As New ToolStrip With {.GripStyle = ToolStripGripStyle.Hidden, .Padding = New Padding(8, 4, 8, 4),
                                                     .ImageScalingSize = New Size(20, 20), .AutoSize = True}
        Private ReadOnly status As New StatusStrip With {.SizingGrip = True}
        Private ReadOnly lblFfmpeg As New ToolStripStatusLabel With {.Spring = False}
        Private ReadOnly lblGpu As New ToolStripStatusLabel
        Private ReadOnly lblUpdate As New ToolStripStatusLabel With {.IsLink = True, .Visible = False}
        Private ReadOnly host As New Panel With {.Dock = DockStyle.Fill}
        Private ReadOnly editor As EditorPanel
        Private ReadOnly batch As BatchPanel
        Private ReadOnly tabEditor As New ToolStripButton With {.CheckOnClick = False, .Font = New Font("Segoe UI", 10.5F, FontStyle.Bold)}
        Private ReadOnly tabBatch As New ToolStripButton With {.CheckOnClick = False, .Font = New Font("Segoe UI", 10.5F, FontStyle.Bold)}
        Private ReadOnly tray As New NotifyIcon
        Private ReadOnly _startupFiles As String()
        Private _latest As AppUpdater.ReleaseInfo
        Private ReadOnly _encodersHandler As EventHandler

        Public Sub New(args As String())
            _startupFiles = If(args, Array.Empty(Of String)())
            Text = "Fotogramma " & AppVersion()
            Icon = AppIcon()
            Size = New Size(1360, 860)
            MinimumSize = New Size(1000, 640)
            StartPosition = FormStartPosition.CenterScreen
            Font = New Font("Segoe UI", 9.5F)
            KeyPreview = True

            editor = New EditorPanel()
            batch = New BatchPanel()
            AddHandler editor.Finished, Sub(s, msg) Notify(msg)
            AddHandler batch.Finished, Sub(s, msg) Notify(msg)
            AddHandler editor.TitleChanged, Sub() UpdateTitle()

            BuildMenu()

            tabEditor.Text = "  " & Loc.L("tab.editor") & "  "
            tabBatch.Text = "  " & Loc.L("tab.batch") & "  "
            AddHandler tabEditor.Click, Sub() ShowTab(True)
            AddHandler tabBatch.Click, Sub() ShowTab(False)
            tabs.Items.AddRange({tabEditor, tabBatch})

            lblFfmpeg.Text = "ffmpeg: …"
            lblGpu.Text = Loc.L("gpu.detecting")
            AddHandler lblUpdate.Click, Sub() UpdateLabelClicked()
            status.Items.AddRange({lblFfmpeg, New ToolStripStatusLabel("|") With {.ForeColor = Color.Gray}, lblGpu,
                                   New ToolStripStatusLabel With {.Spring = True}, lblUpdate})

            host.Controls.Add(editor)
            host.Controls.Add(batch)
            Controls.Add(host)
            Controls.Add(tabs)
            Controls.Add(mainMenu)
            Controls.Add(status)
            MainMenuStrip = mainMenu

            tray.Icon = Icon
            tray.Text = "Fotogramma"
            AddHandler tray.BalloonTipClicked, Sub()
                                                   If WindowState = FormWindowState.Minimized Then WindowState = FormWindowState.Normal
                                                   Activate()
                                               End Sub
            _encodersHandler = Sub(s, e) If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub() UpdateStatus())
            AddHandler AppState.EncodersChanged, _encodersHandler

            ShowTab(True)
            Theme.Apply(Me)
        End Sub

        Public Shared Function AppVersion() As String
            Dim v = Reflection.Assembly.GetExecutingAssembly().GetName().Version
            If v Is Nothing Then Return ""
            Return v.Major.ToString() & "." & v.Minor.ToString() & "." & Math.Max(0, v.Build).ToString()
        End Function

        Private Sub BuildMenu()
            Dim mFile As New ToolStripMenuItem(Loc.L("menu.file"))
            Dim miImport = DirectCast(mFile.DropDownItems.Add(Loc.L("menu.import.editor"), Nothing, Sub()
                                                                                                ShowTab(True)
                                                                                                editor.ImportMedia()
                                                                                            End Sub), ToolStripMenuItem)
            miImport.ShortcutKeys = Keys.Control Or Keys.I
            mFile.DropDownItems.Add(Loc.L("menu.open.batch"), Nothing, Sub()
                                                                           ShowTab(False)
                                                                           OpenForBatch()
                                                                       End Sub)
            mFile.DropDownItems.Add(New ToolStripSeparator())
            mFile.DropDownItems.Add(Loc.L("menu.exit"), Nothing, Sub() Close())

            Dim mTools As New ToolStripMenuItem(Loc.L("menu.tools"))
            mTools.DropDownItems.Add(Loc.L("menu.presets.import"), Nothing, Sub() BatchPanel.ImportPresets(Me))
            mTools.DropDownItems.Add(Loc.L("menu.presets.export"), Nothing, Sub() BatchPanel.ExportPresets(Me, Nothing))
            mTools.DropDownItems.Add(Loc.L("menu.ffmpeg.update"), Nothing, Async Sub() Await UpdateFfmpegAsync(True))
            mTools.DropDownItems.Add(Loc.L("menu.gpu.redetect"), Nothing, Async Sub()
                                                                              lblGpu.Text = Loc.L("gpu.detecting")
                                                                              AppState.Tools.Locate(AppState.Settings.FfmpegDir)
                                                                              Await AppState.RefreshEncodersAsync()
                                                                          End Sub)
            mTools.DropDownItems.Add(Loc.L("menu.datafolder"), Nothing, Sub()
                                                                            Try
                                                                                IO.Directory.CreateDirectory(AppPaths.DataDir)
                                                                                Process.Start("explorer.exe", """" & AppPaths.DataDir & """")
                                                                            Catch
                                                                            End Try
                                                                        End Sub)
            mTools.DropDownItems.Add(New ToolStripSeparator())
            mTools.DropDownItems.Add(Loc.L("menu.settings"), Nothing, Sub() ShowSettings())

            Dim mHelp As New ToolStripMenuItem(Loc.L("menu.help"))
            mHelp.DropDownItems.Add(Loc.L("menu.shortcuts"), Nothing, Sub() AppState.ShowInfo(Me, Loc.L("help.shortcuts")))
            mHelp.DropDownItems.Add(Loc.L("menu.checkupdates"), Nothing, Async Sub() Await CheckAppUpdateAsync(True))
            mHelp.DropDownItems.Add(Loc.L("menu.github"), Nothing, Sub() OpenUrl("https://github.com/" & AppUpdater.Repo))
            mHelp.DropDownItems.Add(New ToolStripSeparator())
            mHelp.DropDownItems.Add(Loc.L("menu.copylog"), Nothing, Async Sub() Await CopyDebugLogAsync())
            mHelp.DropDownItems.Add(Loc.L("menu.about"), Nothing, Sub() ShowAbout())

            mainMenu.Items.AddRange({mFile, mTools, mHelp})
        End Sub

        Private Sub ShowTab(editorTab As Boolean)
            editor.Visible = editorTab
            batch.Visible = Not editorTab
            tabEditor.Checked = editorTab
            tabBatch.Checked = Not editorTab
            tabs.Invalidate()
        End Sub

        Private Sub OpenForBatch()
            Using dlg As New OpenFileDialog With {.Multiselect = True, .Filter = Loc.L("filter.media")}
                If dlg.ShowDialog(Me) = DialogResult.OK Then batch.AddPaths(dlg.FileNames)
            End Using
        End Sub

        ''' <summary>Λειτουργία στιγμιότυπων (έλεγχος GUI στο CI): χωρίς δίκτυο/λήψεις/διάλογους.</summary>
        Public Shared Property ScreenshotMode As Boolean

        Public Sub SelectTab(editorTab As Boolean)
            ShowTab(editorTab)
        End Sub

        Friend Sub LoadEditorDemo()
            editor.LoadDemo()
        End Sub

        Friend Sub SelectEditorDemo(kind As TrackKind)
            editor.SelectForDemo(kind)
        End Sub

        Friend ReadOnly Property BatchForTest As BatchPanel
            Get
                Return batch
            End Get
        End Property

        Friend ReadOnly Property EditorForTest As EditorPanel
            Get
                Return editor
            End Get
        End Property

        Friend Sub ShowEditorFxList(show As Boolean)
            editor.ShowFxListForDemo(show)
            If show AndAlso ScreenshotMode AndAlso AppState.Tools.IsAvailable Then
                ' Περιμένουμε τα δείγματα των εφέ (μόνο όταν υπάρχει ffmpeg, π.χ. στο CI).
                Dim sw = Diagnostics.Stopwatch.StartNew()
                While Not editor.FxPreviewsReady AndAlso sw.Elapsed.TotalSeconds < 90
                    Application.DoEvents()
                    Threading.Thread.Sleep(30)
                End While
            End If
        End Sub

        Private Sub UpdateTitle()
            Text = "Fotogramma " & AppVersion() & "  —  " & editor.DocumentTitle
        End Sub

        Friend Sub AddDemoJobs()
            batch.AddDemoJobs()
        End Sub

        Protected Overrides Async Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            If ScreenshotMode Then Return
            UpdateStatus()
            If Not AppState.Tools.IsAvailable Then
                If AppState.Confirm(Me, Loc.L("ffmpeg.missing.q")) Then
                    Await UpdateFfmpegAsync(True)
                End If
            ElseIf AppState.Settings.AutoUpdateFfmpeg AndAlso AppState.Tools.IsManaged AndAlso DueForCheck(AppState.Settings.LastFfmpegCheckUtc) Then
                AppState.Settings.LastFfmpegCheckUtc = DateTime.UtcNow
                AppState.Settings.Save()
                Await UpdateFfmpegAsync(False)
            End If
            UpdateStatus()
            ' Έλεγχος για νέα έκδοση σε ΚΑΘΕ εκκίνηση (χωρίς το API του GitHub, άρα χωρίς όριο κλήσεων),
            ' παράλληλα με τον έλεγχο της κάρτας γραφικών.
            Dim updTask = If(AppState.Settings.CheckUpdatesOnStart, CheckAppUpdateAsync(False), Task.CompletedTask)
            Dim encTask = AppState.RefreshEncodersAsync()
            If _startupFiles.Length > 0 Then
                Dim files = _startupFiles.Where(Function(f) IO.File.Exists(f) OrElse IO.Directory.Exists(f)).ToList()
                If files.Count = 1 AndAlso IO.File.Exists(files(0)) Then
                    editor.AddFiles(files)
                ElseIf files.Count > 0 Then
                    ShowTab(False)
                    batch.AddPaths(files)
                End If
            End If
            Await encTask
            Await updTask
            ' Νέα έκδοση: όπου γίνεται, εγκαθίσταται μόνη της στο παρασκήνιο (μόνο το zip, όχι το setup) και
            ' ανοίγει στην επόμενη εκκίνηση· αλλιώς (φάκελος χωρίς δικαίωμα εγγραφής) ερώτηση για το setup.
            If _latest IsNot Nothing Then
                If CanInstallInPlace(_latest) Then
                    Await InstallInPlaceAsync(_latest, False)
                ElseIf AppState.BusyCount = 0 Then
                    InstallUpdate()
                End If
            End If
        End Sub

        ''' <summary>Αναφορά για αποσφαλμάτωση στο πρόχειρο: έκδοση, σύστημα, ffmpeg, κάρτα γραφικών και οι τελευταίες εντολές/σφάλματα.</summary>
        Private Async Function CopyDebugLogAsync() As Task
            Dim sb As New System.Text.StringBuilder()
            sb.AppendLine("Fotogramma " & AppVersion())
            sb.AppendLine("OS: " & Environment.OSVersion.VersionString & If(Environment.Is64BitOperatingSystem, " x64", "") & " · .NET " & Environment.Version.ToString())
            sb.AppendLine("Culture: " & Globalization.CultureInfo.CurrentCulture.Name & " · UI: " & Loc.Language & " · " & If(Theme.Dark, "dark", "light"))
            sb.AppendLine("App folder: " & AppContext.BaseDirectory)
            sb.AppendLine("Admin: " & IsElevated().ToString())
            If AppState.Tools.IsAvailable Then
                Dim v = ""
                Try
                    v = Await AppState.Tools.VersionAsync(CancellationToken.None)
                Catch
                End Try
                sb.AppendLine("ffmpeg: " & v & " · " & AppState.Tools.FfmpegPath)
            Else
                sb.AppendLine("ffmpeg: not found")
            End If
            sb.AppendLine("Encoders: " & If(AppState.AvailableEncoders.Count = 0, "(none)", String.Join(", ", AppState.AvailableEncoders.OrderBy(Function(x) x))))
            sb.AppendLine("Presets: " & AppState.Presets.Count.ToString() & " · last: " & AppState.Settings.LastPreset)
            sb.AppendLine(New String("-"c, 60))
            sb.AppendLine(AppLog.Snapshot())
            Try
                Clipboard.SetText(sb.ToString())
                AppState.ShowInfo(Me, Loc.L("log.copied"))
            Catch ex As Exception
                AppState.ShowError(Me, ex.Message)
            End Try
        End Function

        Private Shared Function IsElevated() As Boolean
            Try
                Using id = Security.Principal.WindowsIdentity.GetCurrent()
                    Return New Security.Principal.WindowsPrincipal(id).IsInRole(Security.Principal.WindowsBuiltInRole.Administrator)
                End Using
            Catch
                Return False
            End Try
        End Function

        ''' <summary>Αυτόματοι έλεγχοι το πολύ κάθε 12 ώρες (λιγότερες κλήσεις στο GitHub, λιγότερες εγγραφές).</summary>
        Private Shared Function DueForCheck(lastUtc As DateTime) As Boolean
            Return (DateTime.UtcNow - lastUtc).TotalHours >= 12 OrElse lastUtc > DateTime.UtcNow
        End Function

        Private Shared Function NetError(ex As Exception) As String
            Return If(AppUpdater.IsRateLimit(ex), Loc.L("net.ratelimit"), ex.Message)
        End Function

        Private Async Sub UpdateStatus()
            If AppState.Tools.IsAvailable Then
                Dim v = Await AppState.Tools.VersionAsync(CancellationToken.None)
                lblFfmpeg.Text = "ffmpeg " & If(v = "", "✓", v)
                lblFfmpeg.ForeColor = Theme.Fore
                lblGpu.Text = Loc.L("gpu.label", AppState.GpuSummary())
            Else
                lblFfmpeg.Text = Loc.L("ffmpeg.notfound")
                lblFfmpeg.ForeColor = Theme.Danger
                lblGpu.Text = ""
            End If
        End Sub

        ''' <summary>Λήψη/ενημέρωση του ffmpeg. Με interactive=False ενημερώνει σιωπηλά μόνο αν υπάρχει νεότερο.</summary>
        Private Async Function UpdateFfmpegAsync(interactive As Boolean) As Task
            If AppState.BusyCount > 0 Then
                If interactive Then AppState.ShowInfo(Me, Loc.L("ffmpeg.busy"))
                Return
            End If
            If interactive AndAlso AppState.Tools.IsAvailable AndAlso Not AppState.Tools.IsManaged Then
                If Not AppState.Confirm(Me, Loc.L("ffmpeg.custom.q", AppState.Tools.FfmpegPath)) Then Return
            End If
            Dim info As FfmpegTools.DownloadInfo
            Try
                info = Await FfmpegTools.GetLatestBuildAsync(AppState.Http, CancellationToken.None)
            Catch ex As Exception
                If interactive Then AppState.ShowError(Me, Loc.L("ffmpeg.checkfail") & Environment.NewLine & NetError(ex))
                Return
            End Try
            If info Is Nothing Then
                If interactive Then AppState.ShowError(Me, Loc.L("ffmpeg.checkfail"))
                Return
            End If
            Dim installed = FfmpegTools.InstalledBuildStamp()
            If installed = FfmpegTools.StampOf(info) AndAlso IO.File.Exists(IO.Path.Combine(FfmpegTools.ManagedDir, "ffmpeg.exe")) Then
                If Not interactive Then Return
                If Not AppState.Confirm(Me, Loc.L("ffmpeg.uptodate.q", info.Version)) Then
                    AppState.Settings.FfmpegDir = ""
                    AppState.Settings.Save()
                    AppState.Tools.Locate("")
                    UpdateStatus()
                    Return
                End If
            End If
            If Not interactive Then
                ' Σιωπηλή ενημέρωση μόνο αν ο χρήστης έχει ήδη το ffmpeg της εφαρμογής.
                lblFfmpeg.Text = Loc.L("ffmpeg.updating")
            End If
            If Not FfmpegTools.CanWriteManagedDir() Then
                If interactive Then AppState.ShowError(Me, Loc.L("ffmpeg.toolsreadonly", FfmpegTools.ManagedDir))
                Return
            End If
            Dim msg = If(info.Size > 0, Loc.L("ffmpeg.download.msg", info.Version, (info.Size / 1048576.0).ToString("0")), Loc.L("ffmpeg.download.msg2", info.Version))
            Using dlg As New ProgressDialog(Loc.L("ffmpeg.download.title"), msg,
                                            Function(progress, ct) FfmpegTools.DownloadAsync(AppState.Http, info, progress, ct))
                Dim r = dlg.ShowDialog(Me)
                If r = DialogResult.Abort Then
                    AppState.ShowError(Me, Loc.L("ffmpeg.downloadfail") & Environment.NewLine & dlg.ErrorMessage)
                    Return
                End If
                If r <> DialogResult.OK Then Return
            End Using
            AppState.Settings.FfmpegDir = ""
            AppState.Settings.Save()
            AppState.Tools.Locate("")
            UpdateStatus()
            Await AppState.RefreshEncodersAsync()
            If interactive Then AppState.ShowInfo(Me, Loc.L("ffmpeg.installed", info.Version))
        End Function

        Private Async Function CheckAppUpdateAsync(interactive As Boolean) As Task
            Try
                Dim r = Await AppUpdater.GetLatestAsync(AppState.Http, CancellationToken.None)
                Dim current = AppUpdater.ParseVersion(AppVersion())
                AppLog.Write("update check: latest " & r.Version.ToString(3) & ", this " & AppVersion() & If(r.SetupUrl = "", " (no setup file)", ""))
                AppState.Settings.LastAppCheckUtc = DateTime.UtcNow
                If _installedVersion IsNot Nothing AndAlso Not AppUpdater.IsNewer(r.Version, _installedVersion) Then
                    ' Η νέα έκδοση είναι ήδη εγκατεστημένη· περιμένει επανεκκίνηση.
                    If interactive Then RestartForUpdate()
                ElseIf AppUpdater.IsNewer(r.Version, current) AndAlso (r.SetupUrl <> "" OrElse r.ZipUrl <> "") Then
                    _latest = r
                    lblUpdate.Text = Loc.L("update.available", r.Version.ToString(3))
                    lblUpdate.Visible = True
                    If interactive Then
                        If CanInstallInPlace(r) Then Await InstallInPlaceAsync(r, True) Else InstallUpdate()
                    End If
                ElseIf interactive Then
                    AppState.ShowInfo(Me, Loc.L("update.none", AppVersion()))
                End If
            Catch ex As Exception
                AppLog.Write("update check failed: " & ex.Message)
                If interactive Then AppState.ShowError(Me, Loc.L("update.fail") & Environment.NewLine & NetError(ex))
            End Try
        End Function

        Private _installedVersion As Version
        Private _installing As Boolean

        Private Function CanInstallInPlace(r As ReleaseInfo) As Boolean
            Return r.ZipUrl <> "" AndAlso r.SumsUrl <> "" AndAlso Not ScreenshotMode AndAlso
                   AppUpdater.CanWriteAppDir(AppContext.BaseDirectory)
        End Function

        ''' <summary>
        ''' Κατεβάζει το φορητό zip της νέας έκδοσης και αντικαθιστά τα αρχεία της εφαρμογής (όπως το LocalMind).
        ''' Η νέα έκδοση ανοίγει στην επόμενη εκκίνηση· το «Επανεκκίνηση για ενημέρωση» την ανοίγει αμέσως.
        ''' </summary>
        Private Async Function InstallInPlaceAsync(r As ReleaseInfo, interactive As Boolean) As Task
            If _installing Then Return
            _installing = True
            Try
                If interactive Then
                    Dim notes = If(r.Notes, "").Trim()
                    If notes.Length > 1200 Then notes = notes.Substring(0, 1200) & "…"
                    If Not AppState.Confirm(Me, Loc.L("update.q2", r.Version.ToString(3), AppVersion()) & If(notes <> "", Environment.NewLine & Environment.NewLine & notes, "")) Then Return
                End If
                lblUpdate.Text = Loc.L("update.downloading", r.Version.ToString(3))
                lblUpdate.Visible = True
                Dim zip = Await AppUpdater.DownloadAssetAsync(AppState.Http, r, r.ZipName, r.ZipUrl,
                                                                Sub(pr) BeginInvoke(Sub() lblUpdate.Text = Loc.L("update.downloading.pct", r.Version.ToString(3), CInt(pr * 100))),
                                                                CancellationToken.None)
                lblUpdate.Text = Loc.L("update.installing", r.Version.ToString(3))
                Dim n = Await Task.Run(Function() AppUpdater.InstallZip(zip, AppContext.BaseDirectory, "Fotogramma.exe"))
                Try
                    IO.File.Delete(zip)
                Catch
                End Try
                _installedVersion = r.Version
                AppLog.Write("update installed in place: " & r.Version.ToString(3) & " (" & n & " files)")
                lblUpdate.Text = Loc.L("update.restart", r.Version.ToString(3))
                lblUpdate.Visible = True
                Notify(Loc.L("update.ready", r.Version.ToString(3)))
                If interactive Then RestartForUpdate()
            Catch ex As Exception
                AppLog.Write("in-place update failed: " & ex.Message)
                lblUpdate.Text = Loc.L("update.available", r.Version.ToString(3))
                If interactive Then AppState.ShowError(Me, Loc.L("update.fail") & Environment.NewLine & NetError(ex))
            Finally
                _installing = False
            End Try
        End Function

        ''' <summary>Ανοίγει τη νέα έκδοση (ρωτά αν τρέχουν εργασίες).</summary>
        Private Sub RestartForUpdate()
            If _installedVersion Is Nothing Then Return
            If AppState.BusyCount > 0 AndAlso Not AppState.Confirm(Me, Loc.L("update.restart.busy")) Then Return
            If AppState.BusyCount = 0 AndAlso Not AppState.Confirm(Me, Loc.L("update.restart.q", _installedVersion.ToString(3))) Then Return
            Try
                Process.Start(New ProcessStartInfo(IO.Path.Combine(AppContext.BaseDirectory, "Fotogramma.exe")) With {.UseShellExecute = True})
                Application.Exit()
            Catch ex As Exception
                AppState.ShowError(Me, ex.Message)
            End Try
        End Sub

        ''' <summary>Κλικ στην ένδειξη ενημέρωσης: επανεκκίνηση, εγκατάσταση στη θέση της, ή setup.</summary>
        Private Async Sub UpdateLabelClicked()
            If _installedVersion IsNot Nothing Then
                RestartForUpdate()
            ElseIf _latest IsNot Nothing AndAlso CanInstallInPlace(_latest) Then
                Await InstallInPlaceAsync(_latest, True)
            Else
                InstallUpdate()
            End If
        End Sub

        Private Sub InstallUpdate()
            Dim r = _latest
            If r Is Nothing Then Return
            If AppState.BusyCount > 0 Then
                AppState.ShowInfo(Me, Loc.L("update.busy"))
                Return
            End If
            Dim notes = If(r.Notes, "").Trim()
            If notes.Length > 1200 Then notes = notes.Substring(0, 1200) & "…"
            If Not AppState.Confirm(Me, Loc.L("update.q", r.Version.ToString(3), AppVersion()) & If(notes <> "", Environment.NewLine & Environment.NewLine & notes, "")) Then Return
            Dim setupPath As String = Nothing
            Using dlg As New ProgressDialog(Loc.L("update.title"), Loc.L("update.downloading", r.Version.ToString(3)),
                                            Async Function(progress, ct)
                                                setupPath = Await AppUpdater.DownloadSetupAsync(AppState.Http, r, progress, ct)
                                            End Function)
                Dim res = dlg.ShowDialog(Me)
                If res = DialogResult.Abort Then
                    AppState.ShowError(Me, Loc.L("update.fail") & Environment.NewLine & dlg.ErrorMessage)
                    Return
                End If
                If res <> DialogResult.OK OrElse setupPath Is Nothing Then Return
            End Using
            Try
                Process.Start(New ProcessStartInfo(setupPath) With {.UseShellExecute = True, .Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /RESTARTAPP"})
                Application.Exit()
            Catch ex As Exception
                AppState.ShowError(Me, Loc.L("update.fail") & Environment.NewLine & ex.Message)
            End Try
        End Sub

        Private Sub ShowSettings()
            Using f As New SettingsForm()
                If f.ShowDialog(Me) <> DialogResult.OK Then Return
                batch.ApplySettings()
                If f.FfmpegChanged Then
                    AppState.Tools.Locate(AppState.Settings.FfmpegDir)
                    UpdateStatus()
                    Dim t = AppState.RefreshEncodersAsync()
                End If
                If f.NeedsRestart Then
                    If AppState.BusyCount = 0 AndAlso AppState.Confirm(Me, Loc.L("set.restart.q")) Then
                        Application.Restart()
                    Else
                        AppState.ShowInfo(Me, Loc.L("set.restart.later"))
                    End If
                End If
            End Using
        End Sub

        Private Sub ShowAbout()
            AppState.ShowInfo(Me, Loc.L("about.text", AppVersion(), "https://github.com/" & AppUpdater.Repo))
        End Sub

        Public Shared Sub OpenUrl(url As String)
            Try
                Process.Start(New ProcessStartInfo(url) With {.UseShellExecute = True})
            Catch
            End Try
        End Sub

        Private Sub Notify(message As String)
            If Not AppState.Settings.NotifyWhenDone Then Return
            Media.SystemSounds.Asterisk.Play()
            If Not ContainsFocus OrElse WindowState = FormWindowState.Minimized Then
                tray.Visible = True
                tray.ShowBalloonTip(5000, "Fotogramma", message, ToolTipIcon.Info)
                FlashTaskbar()
            End If
        End Sub

        Private Sub FlashTaskbar()
            If Not OperatingSystem.IsWindows() Then Return
            Try
                Dim fi As New FLASHWINFO With {.cbSize = CUInt(Marshal.SizeOf(GetType(FLASHWINFO))), .hwnd = Handle, .dwFlags = 3 Or 12, .uCount = 5, .dwTimeout = 0}
                FlashWindowEx(fi)
            Catch
            End Try
        End Sub

        <StructLayout(LayoutKind.Sequential)>
        Private Structure FLASHWINFO
            Public cbSize As UInteger
            Public hwnd As IntPtr
            Public dwFlags As UInteger
            Public uCount As UInteger
            Public dwTimeout As UInteger
        End Structure

        <DllImport("user32.dll")>
        Private Shared Function FlashWindowEx(ByRef pwfi As FLASHWINFO) As <MarshalAs(UnmanagedType.Bool)> Boolean
        End Function

        Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
            If (batch.IsRunning OrElse editor.IsBusy) AndAlso e.CloseReason = CloseReason.UserClosing Then
                If Not AppState.Confirm(Me, Loc.L("exit.busy.q")) Then
                    e.Cancel = True
                    Return
                End If
            End If
            If e.CloseReason = CloseReason.UserClosing AndAlso Not editor.ConfirmDiscard() Then
                e.Cancel = True
                Return
            End If
            batch.CancelAll()
            editor.CancelWork()
            tray.Visible = False
            MyBase.OnFormClosing(e)
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                RemoveHandler AppState.EncodersChanged, _encodersHandler
                tray.Dispose()
            End If
            MyBase.Dispose(disposing)
        End Sub
    End Class

End Namespace
