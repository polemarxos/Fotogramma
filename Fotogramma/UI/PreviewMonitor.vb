Option Strict On
Imports System.Diagnostics
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Threading
Imports System.Windows.Forms
Imports Fotogramma.Core
Imports Vlc = LibVLCSharp.Shared

Namespace UI

    ''' <summary>
    ''' Η οθόνη του Editor: δείχνει πάντα το τελικό αποτέλεσμα (καρέ σε παύση, ζωντανή ροή στην αναπαραγωγή).
    ''' Σε παύση, τα κείμενα, τα βίντεο/εικόνες και οι περιοχές θολώματος μετακινούνται, αλλάζουν μέγεθος και περιστρέφονται με το ποντίκι.
    ''' </summary>
    Partial Public Class PreviewMonitor
        Inherits Panel

        ' ---------- σύνδεση με τον Editor ----------
        Public Property Project As Project
        ''' <summary>Αυξάνεται σε κάθε αλλαγή του έργου (για την προσωρινή μνήμη της προεπισκόπησης).</summary>
        Public Property Revision As Integer
        Public Property Playhead As Double
        Public Property SelectionProvider As Func(Of IEnumerable(Of TimelineClip))

        ''' <summary>Πριν από μια αλλαγή με το ποντίκι (για αναίρεση).</summary>
        Public Event EditStarting As EventHandler
        ''' <summary>Μετά από μια αλλαγή με το ποντίκι.</summary>
        Public Event EditFinished As EventHandler
        ''' <summary>Κλικ σε κάτι στην εικόνα (Nothing = σε κενό σημείο).</summary>
        Public Event ClipPicked As EventHandler(Of TimelineClip)
        Public Event StatusChanged As EventHandler(Of String)

        ' ---------- εμφάνιση ----------
        Private ReadOnly canvas As New FrameCanvas With {.Dock = DockStyle.Fill}
        Private ReadOnly cover As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Color.Gray,
                                                  .BackColor = Color.Black, .Tag = "keepcolor", .AllowDrop = True}
        Private ReadOnly editBox As New TextBox With {.Multiline = True, .Visible = False, .BorderStyle = BorderStyle.FixedSingle,
                                                      .BackColor = Color.FromArgb(30, 30, 30), .ForeColor = Color.White, .Tag = "keepcolor"}
        Private _frame As Bitmap
        Private _frameSize As Size
        Private _background As Bitmap
        Private _sprite As Bitmap
        Private _spriteRect As RectangleF

        ' ---------- απόδοση ----------
        Private ReadOnly frameTimer As New System.Windows.Forms.Timer With {.Interval = 110}
        Private _frameCts As CancellationTokenSource
        Private _frameReq As Integer
        Private _pvProject As Project
        Private _pvRevision As Integer = -1
        Private _pvSource As Project

        ' ---------- ζωντανή αναπαραγωγή ----------
        Private _libVlc As Vlc.LibVLC
        Private _player As Vlc.MediaPlayer
        Private _view As LibVLCSharp.WinForms.VideoView
        Private _vlcFailed As Boolean
        Private _liveProc As Process
        Private _liveRelay As LiveRelay
        Private _liveMedia As Vlc.Media
        Private _live As Boolean
        Private _liveFrom As Double
        Private _lastLive As Double
        ' Ρολόι της αναπαραγωγής: τρέχει μόνο όσο το VLC παίζει πραγματικά.
        Private ReadOnly _liveClock As New Stopwatch()
        Private ReadOnly _liveErr As New System.Text.StringBuilder()
        Private _liveError As String = ""

        ' ---------- επεξεργασία με το ποντίκι ----------
        Private Enum DragKind
            None
            Move
            Resize
            Rotate
            RegionCorner
        End Enum

        Private Class Target
            Public Clip As TimelineClip
            ''' <summary>Κέντρο, μέγεθος (καμβά) και γωνία.</summary>
            Public Center As PointF
            Public Size As SizeF
            Public Angle As Single
            Public IsRegion As Boolean
        End Class

        Private _drag As DragKind
        Private _dragTarget As Target
        Private _down As PointF
        Private _corner As Integer
        Private _changed As Boolean
        Private _orig As (PosX As Double, PosY As Double, Scale As Double, Angle As Double, FontSize As Integer, Position As TextPosition, Region As RegionRect)
        Private _guideX As Single = -1, _guideY As Single = -1
        Private _dragDelta As (DX As Single, DY As Single, K As Single, A As Single)
        Private _waitingCommit As Boolean

        Public Sub New()
            BackColor = Color.Black
            Tag = "keepcolor"
            Controls.Add(editBox)
            Controls.Add(canvas)
            Controls.Add(cover)
            cover.BringToFront()
            editBox.BringToFront()
            canvas.Owner = Me
            canvas.AllowDrop = True
            AddHandler frameTimer.Tick, Sub()
                                            frameTimer.Stop()
                                            RenderFrame()
                                        End Sub
            AddHandler Resize, Sub()
                                   If Not _live Then RequestFrame()
                               End Sub
            AddHandler editBox.KeyDown, AddressOf OnEditKey
            AddHandler editBox.LostFocus, Sub() CommitEdit(True)
        End Sub

        Public ReadOnly Property DropTarget As Control
            Get
                Return cover
            End Get
        End Property

        ''' <summary>Ο έλεγχος της εικόνας (για να δέχεται κι αυτός αρχεία που σέρνονται).</summary>
        Public ReadOnly Property FrameControl As Control
            Get
                Return canvas
            End Get
        End Property

        Public ReadOnly Property IsLive As Boolean
            Get
                Return _live
            End Get
        End Property

        Public Sub ShowMessage(text As String)
            cover.Text = text
            cover.Visible = True
            cover.BringToFront()
            canvas.Visible = False
            RaiseEvent StatusChanged(Me, "")
        End Sub

        Private Sub ShowCanvas()
            cover.Visible = False
            canvas.Visible = True
            canvas.BringToFront()
            If editBox.Visible Then editBox.BringToFront()
        End Sub

        ' ================= Καρέ σε παύση =================

        ''' <summary>Αντίγραφο του έργου για την προεπισκόπηση (μία φορά ανά αλλαγή). Nothing αν λείπουν αρχεία.</summary>
        Private Function PreviewProject() As Project
            If _pvProject IsNot Nothing AndAlso _pvRevision = Revision AndAlso _pvSource Is Project Then Return _pvProject
            Dim missing = Project.AllClips.Any(Function(c) c.HasSource AndAlso (c.Info Is Nothing OrElse Not File.Exists(c.SourcePath)))
            If missing Then
                ShowMessage(Loc.L("ed.pg.missing"))
                Return Nothing
            End If
            Dim p = Project.Clone()
            If p.SubtitlePath <> "" Then
                Try
                    p.SubtitlePath = If(File.Exists(p.SubtitlePath), SubtitleUtil.PrepareForFfmpeg(p.SubtitlePath, AppPaths.TempDir), "")
                Catch
                    p.SubtitlePath = ""
                End Try
            End If
            _pvProject = p : _pvRevision = Revision : _pvSource = Project
            Return p
        End Function

        Private Function RenderSize(live As Boolean) As Integer
            Dim w = Math.Max(Width, CInt(Height * 16 / 9.0))
            If Not live Then Return Math.Max(320, Math.Min(1600, w))
            ' Ζωντανά: μικρότερη εικόνα ώστε να προλαβαίνει· με HDR (tone mapping στον επεξεργαστή) ακόμη μικρότερη.
            Dim hdr = Project IsNot Nothing AndAlso Project.AllClips.Any(Function(c) c.Info IsNot Nothing AndAlso c.Info.IsHdr)
            Return Math.Max(320, Math.Min(If(hdr, 640, 854), w))
        End Function

        ''' <summary>Νέο καρέ (με μικρή καθυστέρηση, ώστε το σύρσιμο της κεφαλής να μη φορτώνει τον υπολογιστή).</summary>
        Public Sub RequestFrame()
            If _live OrElse IsDisposed Then Return
            frameTimer.Stop()
            frameTimer.Start()
        End Sub

        Public Sub RenderNow()
            _pvRevision = -1
            RenderFrame()
        End Sub

        Private Async Function RenderBitmapAsync(exclude As HashSet(Of String), ct As CancellationToken) As Task(Of Bitmap)
            Dim p = PreviewProject()
            If p Is Nothing Then Return Nothing
            Dim err As String = Nothing
            Dim b = TimelineRenderer.Build(p, BuiltInPresets.QualityWithLowSize(), "", Array.Empty(Of String)(),
                                           New RenderOptions With {.Preview = True, .FrameAt = Playhead, .FrameToStdout = True, .TempDir = AppPaths.TempDir,
                                                                   .HwDecode = True, .PreviewSize = RenderSize(False), .Exclude = exclude}, err)
            If b Is Nothing Then Throw New InvalidOperationException(Loc.L(err))
            Dim bytes = Await FfmpegRunner.CaptureBytesAsync(AppState.Tools.FfmpegPath, b.Args, ct, 30000)
            Using ms As New MemoryStream(bytes), img = Image.FromStream(ms)
                Return New Bitmap(img)
            End Using
        End Function

        Private Async Sub RenderFrame()
            If _live OrElse IsDisposed OrElse MainForm.ScreenshotMode OrElse Project Is Nothing Then Return
            If Not Project.AllClips.Any() Then
                ShowMessage(Loc.L("ed.drop"))
                Return
            End If
            If Not AppState.Tools.IsAvailable Then
                ShowMessage(Loc.L("ed.pg.noffmpeg"))
                Return
            End If
            _frameCts?.Cancel()
            Dim cts As New CancellationTokenSource()
            _frameCts = cts
            _frameReq += 1
            Dim req = _frameReq
            RaiseEvent StatusChanged(Me, Loc.L("ed.pg.rendering"))
            Try
                Dim bmp = Await RenderBitmapAsync(Nothing, cts.Token)
                If bmp Is Nothing Then Return
                If req <> _frameReq OrElse IsDisposed OrElse _live Then
                    bmp.Dispose()
                    Return
                End If
                SetFrame(bmp)
                _waitingCommit = False
                DisposeSprite()
                ShowCanvas()
                RaiseEvent StatusChanged(Me, "")
            Catch ex As OperationCanceledException
            Catch ex As Exception
                If req = _frameReq AndAlso Not IsDisposed Then ShowMessage(Loc.L("ed.pg.error") & Environment.NewLine & ex.Message)
            Finally
                If _frameCts Is cts Then _frameCts = Nothing
                cts.Dispose()
            End Try
        End Sub

        Private Sub SetFrame(bmp As Bitmap)
            Dim old = _frame
            _frame = bmp
            _frameSize = bmp.Size
            old?.Dispose()
            canvas.Invalidate()
        End Sub

        ''' <summary>Για τα στιγμιότυπα του CI: δείγμα εικόνας χωρίς ffmpeg.</summary>
        Friend Sub ShowDemoFrame(bmp As Bitmap)
            SetFrame(bmp)
            ShowCanvas()
        End Sub

        ' ================= Ζωντανή αναπαραγωγή =================

        Private Function EnsurePlayer() As Boolean
            If _player IsNot Nothing Then Return True
            If _vlcFailed Then Return False
            Try
                _libVlc = New Vlc.LibVLC("--no-video-title-show", "--quiet")
                _player = New Vlc.MediaPlayer(_libVlc) With {.EnableHardwareDecoding = True}
                _view = New LibVLCSharp.WinForms.VideoView With {.Dock = DockStyle.Fill, .BackColor = Color.Black, .MediaPlayer = _player, .Visible = False}
                Controls.Add(_view)
                Return True
            Catch ex As Exception
                _vlcFailed = True
                ShowMessage(Loc.L("ed.nopreview") & Environment.NewLine & ex.Message)
                Return False
            End Try
        End Function

        ''' <summary>Ζωντανή απόδοση από τη θέση t: ffmpeg σε MPEG-TS, απευθείας στην οθόνη (με ήχο).</summary>
        Public Function StartLive(t As Double) As Boolean
            If _cropClip IsNot Nothing Then EndCrop(False)
            StopLive()
            CommitEdit(True)
            If MainForm.ScreenshotMode OrElse Project Is Nothing Then Return False
            If Not AppState.Tools.IsAvailable Then
                ShowMessage(Loc.L("ed.pg.noffmpeg"))
                Return False
            End If
            Dim p = PreviewProject()
            If p Is Nothing Then Return False
            If Not EnsurePlayer() Then Return False
            Dim err As String = Nothing
            Dim b = TimelineRenderer.Build(p, BuiltInPresets.QualityWithLowSize(), "", Array.Empty(Of String)(),
                                           New RenderOptions With {.Preview = True, .LiveStream = True, .LiveFrom = t, .TempDir = AppPaths.TempDir,
                                                                   .HwDecode = True, .PreviewSize = RenderSize(True)}, err)
            If b Is Nothing Then
                ShowMessage(Loc.L(err))
                Return False
            End If
            frameTimer.Stop()
            _frameCts?.Cancel()
            _frameReq += 1
            Try
                Dim psi As New ProcessStartInfo(AppState.Tools.FfmpegPath) With {.UseShellExecute = False, .CreateNoWindow = True,
                                                                                .RedirectStandardOutput = True, .RedirectStandardError = True}
                For Each a In b.Args
                    psi.ArgumentList.Add(a)
                Next
                AppLog.Write("live: " & AppLog.CommandLine(AppState.Tools.FfmpegPath, b.Args))
                SyncLock _liveErr
                    _liveErr.Clear()
                End SyncLock
                _liveError = ""
                _liveClock.Reset()
                Dim proc = Process.Start(psi)
                AddHandler proc.ErrorDataReceived, Sub(s, e)
                                                       If e.Data Is Nothing Then Return
                                                       SyncLock _liveErr
                                                           If _liveErr.Length < 20000 Then _liveErr.AppendLine(e.Data)
                                                       End SyncLock
                                                   End Sub
                proc.BeginErrorReadLine()
                _liveProc = proc
                _liveRelay = New LiveRelay(proc.StandardOutput.BaseStream)
                _liveMedia = New Vlc.Media(_libVlc, New Uri(_liveRelay.Url), ":demux=ts", ":network-caching=700")
                _liveFrom = Math.Max(0, Math.Min(t, Project.Duration - 0.25))
                _lastLive = _liveFrom
                _live = True
                _player.Mute = False
                _player.Volume = 100
                _player.Play(_liveMedia)
                _view.Visible = True
                _view.BringToFront()
                cover.Visible = False
                RaiseEvent StatusChanged(Me, Loc.L("ed.pg.starting"))
                Return True
            Catch ex As Exception
                StopLive()
                ShowMessage(Loc.L("ed.pg.error") & Environment.NewLine & ex.Message)
                Return False
            End Try
        End Function

        Public Sub StopLive()
            If Not _live AndAlso _liveProc Is Nothing AndAlso _liveMedia Is Nothing Then Return
            _live = False
            Dim proc = _liveProc
            _liveProc = Nothing
            Try
                If proc IsNot Nothing AndAlso Not proc.HasExited Then proc.Kill(True)
            Catch
            End Try
            Try
                _player?.Stop()
            Catch
            End Try
            _liveMedia?.Dispose() : _liveMedia = Nothing
            _liveRelay?.Dispose() : _liveRelay = Nothing
            proc?.Dispose()
            If _view IsNot Nothing Then _view.Visible = False
            If Not IsDisposed Then RaiseEvent StatusChanged(Me, "")
        End Sub

        ''' <summary>Γιατί σταμάτησε η ζωντανή αναπαραγωγή (για μήνυμα), αν απέτυχε.</summary>
        Public ReadOnly Property LiveError As String
            Get
                Return _liveError
            End Get
        End Property

        ''' <summary>
        ''' Η θέση της ζωντανής αναπαραγωγής (δευτ.), -2 αν απέτυχε, -1 αν ακόμη ξεκινά.
        ''' Χρόνος του VLC (ακολουθεί την εικόνα, και όταν το ffmpeg είναι πιο αργό από τον πραγματικό χρόνο),
        ''' αλλά ποτέ μπροστά από το ρολόι αναπαραγωγής και ποτέ προς τα πίσω, ώστε να μην πηδά.
        ''' </summary>
        Public Function LiveTime(ByRef ended As Boolean) As Double
            ended = False
            If Not _live OrElse _player Is Nothing Then Return -1
            Dim st = _player.State
            Dim procFailed = False
            Dim code = 0
            Try
                If _liveProc IsNot Nothing AndAlso _liveProc.HasExited Then
                    code = _liveProc.ExitCode
                    procFailed = code <> 0
                End If
            Catch
            End Try
            If st = Vlc.VLCState.Error OrElse procFailed Then
                FailLive(If(procFailed, "ffmpeg exit " & code.ToString(), "VLC error"))
                Return -2
            End If
            If st = Vlc.VLCState.Ended Then
                Dim pos = Math.Max(_lastLive, _liveFrom + Math.Max(0, _player.Time) / 1000.0)
                If Project.Duration - pos > 1.5 Then
                    ' Τελείωσε πολύ νωρίς: κάτι πήγε στραβά, όχι «τέλος της γραμμής».
                    FailLive("ended early at " & pos.ToString("0.00", Globalization.CultureInfo.InvariantCulture))
                    Return -2
                End If
                ended = True
                Return Project.Duration
            End If
            If _player.IsPlaying Then
                If Not _liveClock.IsRunning Then _liveClock.Start()
                RaiseEvent StatusChanged(Me, "● " & Loc.L("ed.pg.live"))
            ElseIf _liveClock.IsRunning Then
                _liveClock.Stop()
            End If
            Dim clockPos = _liveFrom + _liveClock.Elapsed.TotalSeconds
            Dim vlcPos = _liveFrom + Math.Max(0, _player.Time) / 1000.0
            _lastLive = Math.Min(Project.Duration, Math.Max(_lastLive, Math.Min(vlcPos, clockPos + 0.3)))
            Return _lastLive
        End Function

        Private Sub FailLive(reason As String)
            Dim errText As String
            SyncLock _liveErr
                errText = _liveErr.ToString()
            End SyncLock
            _liveError = AppLog.Tail(errText, 4)
            AppLog.Write("live failed: " & reason & " · sent " & If(_liveRelay Is Nothing, "?", (_liveRelay.BytesSent \ 1024).ToString() & " KB") &
                         If(_liveRelay IsNot Nothing AndAlso _liveRelay.LastError <> "", " · relay: " & _liveRelay.LastError, "") & Environment.NewLine & "    " & AppLog.Tail(errText, 25))
        End Sub

        ' ================= Αντιστοίχιση καμβά / οθόνης =================

        Private ReadOnly Property CanvasW As Integer
            Get
                Return Math.Max(16, If(Project?.Width, 1920))
            End Get
        End Property

        Private ReadOnly Property CanvasH As Integer
            Get
                Return Math.Max(16, If(Project?.Height, 1080))
            End Get
        End Property

        ''' <summary>Το ορθογώνιο της εικόνας μέσα στον έλεγχο (σε αναλογία με τον καμβά).</summary>
        Friend Function ImageRect() As RectangleF
            Dim cw = canvas.ClientSize.Width, ch = canvas.ClientSize.Height
            Dim k = Math.Min(cw / CDbl(CanvasW), ch / CDbl(CanvasH))
            Dim w = CSng(CanvasW * k), h = CSng(CanvasH * k)
            Return New RectangleF((cw - w) / 2, (ch - h) / 2, w, h)
        End Function

        Private Function ToScreen(p As PointF) As PointF
            Dim r = ImageRect()
            Return New PointF(r.X + p.X / CanvasW * r.Width, r.Y + p.Y / CanvasH * r.Height)
        End Function

        Private Function ToCanvas(p As PointF) As PointF
            Dim r = ImageRect()
            Return New PointF(CSng((p.X - r.X) / r.Width * CanvasW), CSng((p.Y - r.Y) / r.Height * CanvasH))
        End Function

        Private ReadOnly Property ScreenScale As Single
            Get
                Return ImageRect().Width / CanvasW
            End Get
        End Property

        ' ================= Στόχοι (τι μπορεί να πιαστεί) =================

        Private Shared ReadOnly MeasureFontFamily As String = "Segoe UI"

        ''' <summary>Μέγεθος κειμένου σε pixels του καμβά (περίπου όπως το drawtext).</summary>
        Private Function TextSize(c As TimelineClip) As SizeF
            Dim px = Math.Max(8, c.FontSize * CanvasH / 1080.0F)
            Dim lines = If(c.Text, "").Replace(vbCrLf, vbLf).Split(ChrW(10))
            Dim w = 0.0F
            Using f As New Font(MeasureFontFamily, px, FontStyle.Bold, GraphicsUnit.Pixel)
                For Each ln In lines
                    w = Math.Max(w, TextRenderer.MeasureText(If(ln = "", " ", ln), f, Size.Empty, TextFormatFlags.NoPadding).Width)
                Next
            End Using
            Dim h = px * (lines.Length + (lines.Length - 1) * 0.2F) * 1.05F
            Dim pad = If(c.Box, px * 0.35F * 2, 0)
            Return New SizeF(w + pad, h + pad)
        End Function

        Private Function TextTarget(c As TimelineClip) As Target
            Dim sz = TextSize(c)
            Dim cx = CanvasW / 2.0F, cy As Single
            If Math.Abs(c.Angle) > 0.01 OrElse c.Position = TextPosition.Custom Then
                cx = CSng(c.PosX * CanvasW) : cy = CSng(c.PosY * CanvasH)
            Else
                Dim inner = sz.Height - If(c.Box, Math.Max(8, c.FontSize * CanvasH / 1080.0F) * 0.7F, 0)
                Select Case c.Position
                    Case TextPosition.Top : cy = CanvasH * 0.07F + inner / 2
                    Case TextPosition.Center : cy = CanvasH / 2.0F
                    Case Else : cy = CanvasH - CanvasH * 0.08F - inner / 2
                End Select
            End If
            Return New Target With {.Clip = c, .Center = New PointF(cx, cy), .Size = sz, .Angle = CSng(c.Angle)}
        End Function

        Private Function VideoTarget(c As TimelineClip) As Target
            Dim b = TimelineOps.VideoBox(c, CanvasW, CanvasH)
            Return New Target With {.Clip = c, .Center = New PointF(CSng(b.CX), CSng(b.CY)), .Size = New SizeF(b.W, b.H), .Angle = CSng(b.Angle)}
        End Function

        Private Function RegionTarget(c As TimelineClip) As Target
            Dim r = c.Region
            Return New Target With {.Clip = c, .IsRegion = True,
                                    .Center = New PointF(CSng((r.X + r.Width / 2) * CanvasW), CSng((r.Y + r.Height / 2) * CanvasH)),
                                    .Size = New SizeF(CSng(r.Width * CanvasW), CSng(r.Height * CanvasH))}
        End Function

        Private Shared Function HasRegion(c As TimelineClip) As Boolean
            Dim d = Effects.Find(c.Effect)
            Return d IsNot Nothing AndAlso d.HasRegion
        End Function

        ''' <summary>Ό,τι φαίνεται στην κεφαλή, από το πάνω προς το κάτω.</summary>
        Private Function Targets() As List(Of Target)
            Dim list As New List(Of Target)
            If Project Is Nothing Then Return list
            Dim t = Playhead
            Dim sel = If(SelectionProvider?.Invoke(), Enumerable.Empty(Of TimelineClip)()).ToList()
            ' Περιοχές θολώματος/pixelate (όσες είναι επιλεγμένες πρώτα)
            For Each ft In Project.TracksOf(TrackKind.Effect).Where(Function(x) Not x.Hidden)
                For Each c In ft.Clips.Where(Function(x) x.Contains(t) AndAlso HasRegion(x))
                    list.Add(RegionTarget(c))
                Next
            Next
            list = list.OrderByDescending(Function(x) sel.Contains(x.Clip)).ToList()
            Dim tt = Project.TracksOf(TrackKind.Text).FirstOrDefault()
            If tt IsNot Nothing AndAlso Not tt.Hidden Then
                For Each c In tt.Clips.Where(Function(x) x.Contains(t) AndAlso Not String.IsNullOrWhiteSpace(x.Text)).OrderByDescending(Function(x) x.Start)
                    list.Add(TextTarget(c))
                Next
            End If
            Dim vts = Project.TracksOf(TrackKind.Video)
            For i = vts.Count - 1 To 0 Step -1
                If vts(i).Hidden Then Continue For
                For Each c In vts(i).Clips.Where(Function(x) x.Contains(t)).OrderByDescending(Function(x) x.Start)
                    list.Add(VideoTarget(c))
                Next
            Next
            Return list
        End Function

        ''' <summary>Οι 4 γωνίες (στον καμβά) του περιστραμμένου ορθογωνίου.</summary>
        Private Shared Function Corners(tg As Target) As PointF()
            Dim hw = tg.Size.Width / 2, hh = tg.Size.Height / 2
            Dim rad = tg.Angle * Math.PI / 180
            Dim cs = CSng(Math.Cos(rad)), sn = CSng(Math.Sin(rad))
            Dim pts = {New PointF(-hw, -hh), New PointF(hw, -hh), New PointF(hw, hh), New PointF(-hw, hh)}
            Return pts.Select(Function(p) New PointF(tg.Center.X + p.X * cs - p.Y * sn, tg.Center.Y + p.X * sn + p.Y * cs)).ToArray()
        End Function

        Private Shared Function Inside(tg As Target, p As PointF) As Boolean
            Dim rad = -tg.Angle * Math.PI / 180
            Dim dx = p.X - tg.Center.X, dy = p.Y - tg.Center.Y
            Dim x = dx * Math.Cos(rad) - dy * Math.Sin(rad), y = dx * Math.Sin(rad) + dy * Math.Cos(rad)
            Return Math.Abs(x) <= tg.Size.Width / 2 AndAlso Math.Abs(y) <= tg.Size.Height / 2
        End Function

        Private Function SelectedTarget() As Target
            Dim sel = If(SelectionProvider?.Invoke(), Enumerable.Empty(Of TimelineClip)()).ToList()
            If sel.Count <> 1 Then Return Nothing
            Return Targets().FirstOrDefault(Function(x) x.Clip Is sel(0))
        End Function

        ''' <summary>Η λαβή περιστροφής (στην οθόνη): πάνω από το μέσο της πάνω πλευράς.</summary>
        Private Function RotateHandle(tg As Target) As PointF
            Dim c = Corners(tg).Select(Function(p) ToScreen(p)).ToArray()
            Dim mid = New PointF((c(0).X + c(1).X) / 2, (c(0).Y + c(1).Y) / 2)
            Dim cen = ToScreen(tg.Center)
            Dim dx = mid.X - cen.X, dy = mid.Y - cen.Y
            Dim len = CSng(Math.Max(1, Math.Sqrt(dx * dx + dy * dy)))
            Return New PointF(mid.X + dx / len * 24, mid.Y + dy / len * 24)
        End Function

        ' ================= Ζωγραφική =================

        ''' <summary>Ο πίνακας ζωγραφικής (double buffered) με το καρέ και τις λαβές.</summary>
        Friend Class FrameCanvas
            Inherits Control
            Public Owner As PreviewMonitor

            Public Sub New()
                SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.UserPaint Or ControlStyles.ResizeRedraw, True)
                BackColor = Color.Black
                Tag = "keepcolor"
            End Sub

            Protected Overrides Sub OnPaint(e As PaintEventArgs)
                Owner?.PaintCanvas(e.Graphics)
            End Sub

            Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
                MyBase.OnMouseDown(e)
                Owner?.OnCanvasDown(e)
            End Sub

            Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
                MyBase.OnMouseMove(e)
                Owner?.OnCanvasMove(e)
            End Sub

            Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
                MyBase.OnMouseUp(e)
                Owner?.OnCanvasUp(e)
            End Sub

            Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
                MyBase.OnMouseDoubleClick(e)
                Owner?.OnCanvasDoubleClick(e)
            End Sub
        End Class

        Friend Sub PaintCanvas(g As Graphics)
            If _cropClip IsNot Nothing Then PaintCrop(g) : Return
            g.Clear(Color.Black)
            Dim r = ImageRect()
            g.InterpolationMode = InterpolationMode.HighQualityBilinear
            Dim img = If(_drag <> DragKind.None OrElse _waitingCommit, If(_background, _frame), _frame)
            If img IsNot Nothing Then g.DrawImage(img, r)
            ' Το κομμάτι που σέρνεται, στη νέα του θέση
            If _sprite IsNot Nothing AndAlso _dragTarget IsNot Nothing AndAlso (_drag <> DragKind.None OrElse _waitingCommit) Then DrawSprite(g)
            g.SmoothingMode = SmoothingMode.AntiAlias
            ' Οδηγοί έλξης
            Using p As New Pen(Color.FromArgb(220, 255, 80, 200), 1) With {.DashStyle = DashStyle.Dash}
                If _guideX >= 0 Then
                    Dim x = ToScreen(New PointF(_guideX, 0)).X
                    g.DrawLine(p, x, r.Top, x, r.Bottom)
                End If
                If _guideY >= 0 Then
                    Dim y = ToScreen(New PointF(0, _guideY)).Y
                    g.DrawLine(p, r.Left, y, r.Right, y)
                End If
            End Using
            If _live OrElse editBox.Visible Then Return
            Dim tg = If(_drag <> DragKind.None, CurrentDragTarget(), SelectedTarget())
            If tg Is Nothing Then Return
            Dim pts = Corners(tg).Select(Function(p) ToScreen(p)).ToArray()
            Using pen As New Pen(Theme.Accent, 1.5F)
                g.DrawPolygon(pen, pts)
                For Each p In pts
                    Dim hr As New RectangleF(p.X - 5, p.Y - 5, 10, 10)
                    g.FillRectangle(Brushes.White, hr)
                    g.DrawRectangle(pen, hr.X, hr.Y, hr.Width, hr.Height)
                Next
                If Not tg.IsRegion Then
                    Dim rh = RotateHandle(tg)
                    Dim mid = New PointF((pts(0).X + pts(1).X) / 2, (pts(0).Y + pts(1).Y) / 2)
                    g.DrawLine(pen, mid, rh)
                    g.FillEllipse(Brushes.White, rh.X - 6, rh.Y - 6, 12, 12)
                    g.DrawEllipse(pen, rh.X - 6, rh.Y - 6, 12, 12)
                End If
            End Using
        End Sub

        Private Sub DrawSprite(g As Graphics)
            Dim tg = CurrentDragTarget()
            If tg Is Nothing Then Return
            Dim st = g.Save()
            Dim origCenter = ToScreen(_dragTarget.Center)
            Dim newCenter = ToScreen(tg.Center)
            Dim kx = If(_dragTarget.Size.Width > 0, tg.Size.Width / _dragTarget.Size.Width, 1.0F)
            Dim ky = If(_dragTarget.Size.Height > 0, tg.Size.Height / _dragTarget.Size.Height, 1.0F)
            Using clip As New GraphicsPath()
                clip.AddPolygon(Corners(tg).Select(Function(p) ToScreen(p)).ToArray())
                g.SetClip(clip)
            End Using
            g.TranslateTransform(newCenter.X, newCenter.Y)
            g.RotateTransform(tg.Angle - _dragTarget.Angle)
            g.ScaleTransform(kx, ky)
            g.TranslateTransform(-origCenter.X, -origCenter.Y)
            g.DrawImage(_sprite, _spriteRect)
            g.Restore(st)
        End Sub

        ''' <summary>Ο στόχος όπως είναι αυτή τη στιγμή (στη διάρκεια του συρσίματος, από το μοντέλο).</summary>
        Private Function CurrentDragTarget() As Target
            If _dragTarget Is Nothing Then Return Nothing
            Dim c = _dragTarget.Clip
            If _dragTarget.IsRegion Then Return RegionTarget(c)
            If c.Kind = TrackKind.Text Then Return TextTarget(c)
            Return VideoTarget(c)
        End Function

        ' ================= Ποντίκι =================

        Private Sub OnCanvasDown(e As MouseEventArgs)
            If _cropClip IsNot Nothing Then CropMouseDown(e) : Return
            If _live OrElse Project Is Nothing OrElse e.Button <> MouseButtons.Left Then Return
            CommitEdit(True)
            Dim pc = ToCanvas(e.Location)
            Dim sel = SelectedTarget()
            _drag = DragKind.None
            If sel IsNot Nothing Then
                ' Λαβές του επιλεγμένου
                If Not sel.IsRegion Then
                    Dim rh = RotateHandle(sel)
                    If Dist(rh, e.Location) <= 9 Then StartDrag(sel, DragKind.Rotate, pc) : Return
                End If
                Dim cs = Corners(sel).Select(Function(p) ToScreen(p)).ToArray()
                For i = 0 To 3
                    If Dist(cs(i), e.Location) <= 8 Then
                        _corner = i
                        StartDrag(sel, If(sel.IsRegion, DragKind.RegionCorner, DragKind.Resize), pc)
                        Return
                    End If
                Next
                If Inside(sel, pc) Then StartDrag(sel, DragKind.Move, pc) : Return
            End If
            Dim hit = Targets().FirstOrDefault(Function(x) Inside(x, pc))
            RaiseEvent ClipPicked(Me, hit?.Clip)
            canvas.Invalidate()
            If hit IsNot Nothing Then StartDrag(hit, DragKind.Move, pc)
        End Sub

        Private Shared Function Dist(a As PointF, b As PointF) As Single
            Return CSng(Math.Sqrt((a.X - b.X) ^ 2 + (a.Y - b.Y) ^ 2))
        End Function

        Private Sub StartDrag(tg As Target, kind As DragKind, pc As PointF)
            _drag = kind
            _dragTarget = tg
            _down = pc
            _changed = False
            Dim c = tg.Clip
            _orig = (c.PosX, c.PosY, c.Scale, c.Angle, c.FontSize, c.Position, c.Region.Copy())
        End Sub

        ''' <summary>Στην πρώτη κίνηση: ιστορικό, εικόνα χωρίς το κομμάτι από κάτω και «αυτοκόλλητο» του κομματιού.</summary>
        Private Sub BeginRealDrag()
            _changed = True
            RaiseEvent EditStarting(Me, EventArgs.Empty)
            Dim c = _dragTarget.Clip
            ' Κείμενο σε σταθερή θέση: γίνεται ελεύθερης θέσης (με το ίδιο κέντρο).
            If c.Kind = TrackKind.Text AndAlso c.Position <> TextPosition.Custom Then
                c.PosX = _dragTarget.Center.X / CanvasW
                c.PosY = _dragTarget.Center.Y / CanvasH
                c.Position = TextPosition.Custom
                _orig = (c.PosX, c.PosY, c.Scale, c.Angle, c.FontSize, c.Position, c.Region.Copy())
            End If
            CaptureSprite()
            RequestBackground(c)
        End Sub

        Private Sub CaptureSprite()
            DisposeSprite()
            If _frame Is Nothing Then Return
            Dim pts = Corners(_dragTarget).Select(Function(p) ToScreen(p)).ToArray()
            Dim bounds = RectangleF.FromLTRB(pts.Min(Function(p) p.X), pts.Min(Function(p) p.Y), pts.Max(Function(p) p.X), pts.Max(Function(p) p.Y))
            Dim r = ImageRect()
            bounds.Intersect(r)
            If bounds.Width < 2 OrElse bounds.Height < 2 Then Return
            ' Από οθόνη σε pixels του καρέ
            Dim kx = _frameSize.Width / r.Width, ky = _frameSize.Height / r.Height
            Dim src As New Rectangle(CInt((bounds.X - r.X) * kx), CInt((bounds.Y - r.Y) * ky), Math.Max(1, CInt(bounds.Width * kx)), Math.Max(1, CInt(bounds.Height * ky)))
            src.Intersect(New Rectangle(Point.Empty, _frameSize))
            If src.Width < 1 OrElse src.Height < 1 Then Return
            _sprite = _frame.Clone(src, _frame.PixelFormat)
            _spriteRect = bounds
        End Sub

        Private Sub DisposeSprite()
            _sprite?.Dispose() : _sprite = Nothing
            _background?.Dispose() : _background = Nothing
        End Sub

        Private Async Sub RequestBackground(c As TimelineClip)
            If Not AppState.Tools.IsAvailable OrElse MainForm.ScreenshotMode Then Return
            Try
                Dim bmp = Await RenderBitmapAsync(New HashSet(Of String) From {c.Id}, CancellationToken.None)
                If bmp Is Nothing Then Return
                If _drag = DragKind.None AndAlso Not _waitingCommit Then
                    bmp.Dispose()
                    Return
                End If
                _background?.Dispose()
                _background = bmp
                canvas.Invalidate()
            Catch
            End Try
        End Sub

        Private Sub OnCanvasMove(e As MouseEventArgs)
            If _cropClip IsNot Nothing Then CropMouseMove(e) : Return
            If _drag = DragKind.None Then
                UpdateCursor(e.Location)
                Return
            End If
            Dim pc = ToCanvas(e.Location)
            If Not _changed Then
                If Dist(ToScreen(_down), e.Location) < 3 Then Return
                BeginRealDrag()
            End If
            Dim c = _dragTarget.Clip
            Dim snapTol = 8 / Math.Max(0.01F, ScreenScale)
            Dim snap = (ModifierKeys And Keys.Alt) = 0
            _guideX = -1 : _guideY = -1
            Select Case _drag
                Case DragKind.Move
                    Dim nx = _dragTarget.Center.X + (pc.X - _down.X), ny = _dragTarget.Center.Y + (pc.Y - _down.Y)
                    If snap Then
                        Dim hw = _dragTarget.Size.Width / 2, hh = _dragTarget.Size.Height / 2
                        Dim mx = CanvasW * 0.05F, my = CanvasH * 0.05F
                        For Each cand In {(CanvasW / 2.0F, nx, CanvasW / 2.0F), (mx + hw, nx - hw, mx), (CanvasW - mx - hw, nx + hw, CanvasW - mx)}
                            If Math.Abs(cand.Item1 - nx) < snapTol AndAlso _guideX < 0 Then nx = cand.Item1 : _guideX = cand.Item3
                        Next
                        For Each cand In {(CanvasH / 2.0F, ny, CanvasH / 2.0F), (my + hh, ny - hh, my), (CanvasH - my - hh, ny + hh, CanvasH - my)}
                            If Math.Abs(cand.Item1 - ny) < snapTol AndAlso _guideY < 0 Then ny = cand.Item1 : _guideY = cand.Item3
                        Next
                    End If
                    If _dragTarget.IsRegion Then
                        Dim r = _orig.Region
                        c.Region.X = Math.Max(0, Math.Min(1 - r.Width, nx / CanvasW - r.Width / 2))
                        c.Region.Y = Math.Max(0, Math.Min(1 - r.Height, ny / CanvasH - r.Height / 2))
                    Else
                        c.PosX = nx / CanvasW
                        c.PosY = ny / CanvasH
                    End If
                Case DragKind.Resize
                    Dim d0 = Dist(_dragTarget.Center, _down), d1 = Dist(_dragTarget.Center, pc)
                    Dim k = If(d0 > 1, d1 / d0, 1.0F)
                    If c.Kind = TrackKind.Text Then
                        c.FontSize = CInt(Math.Max(8, Math.Min(400, Math.Round(_orig.FontSize * k))))
                    Else
                        Dim s = Math.Max(0.05, Math.Min(5, _orig.Scale * k))
                        If snap AndAlso Math.Abs(s - 1) < 0.03 Then s = 1
                        c.Scale = Math.Round(s, 3)
                    End If
                Case DragKind.Rotate
                    Dim a0 = Math.Atan2(_down.Y - _dragTarget.Center.Y, _down.X - _dragTarget.Center.X)
                    Dim a1 = Math.Atan2(pc.Y - _dragTarget.Center.Y, pc.X - _dragTarget.Center.X)
                    Dim ang = _orig.Angle + (a1 - a0) * 180 / Math.PI
                    ang = ((ang + 180) Mod 360 + 360) Mod 360 - 180
                    If snap Then
                        Dim nearest = Math.Round(ang / 45) * 45
                        If Math.Abs(ang - nearest) < 4 Then ang = nearest
                    End If
                    If (ModifierKeys And Keys.Shift) <> 0 Then ang = Math.Round(ang / 15) * 15
                    c.Angle = Math.Round(ang, 1)
                    If c.Kind = TrackKind.Text AndAlso c.Position <> TextPosition.Custom Then c.Position = TextPosition.Custom
                Case DragKind.RegionCorner
                    Dim r0 = _orig.Region
                    Dim x1 = r0.X, y1 = r0.Y, x2 = r0.X + r0.Width, y2 = r0.Y + r0.Height
                    Dim px = Math.Max(0, Math.Min(1, pc.X / CanvasW)), py = Math.Max(0, Math.Min(1, pc.Y / CanvasH))
                    Select Case _corner
                        Case 0 : x1 = px : y1 = py
                        Case 1 : x2 = px : y1 = py
                        Case 2 : x2 = px : y2 = py
                        Case Else : x1 = px : y2 = py
                    End Select
                    c.Region.X = Math.Min(x1, x2) : c.Region.Y = Math.Min(y1, y2)
                    c.Region.Width = Math.Max(0.02, Math.Abs(x2 - x1)) : c.Region.Height = Math.Max(0.02, Math.Abs(y2 - y1))
            End Select
            canvas.Invalidate()
        End Sub

        Private Sub OnCanvasUp(e As MouseEventArgs)
            If _cropClip IsNot Nothing Then CropMouseUp(e) : Return
            If _drag = DragKind.None Then Return
            Dim changed = _changed
            _drag = DragKind.None
            _guideX = -1 : _guideY = -1
            If changed Then
                ' Το «αυτοκόλλητο» μένει ως το νέο καρέ, για να μην αναβοσβήνει.
                _waitingCommit = True
                RaiseEvent EditFinished(Me, EventArgs.Empty)
            End If
            canvas.Invalidate()
        End Sub

        Private Sub UpdateCursor(p As Point)
            If _live OrElse Project Is Nothing Then canvas.Cursor = Cursors.Default : Return
            Dim sel = SelectedTarget()
            If sel IsNot Nothing Then
                If Not sel.IsRegion AndAlso Dist(RotateHandle(sel), p) <= 9 Then canvas.Cursor = Cursors.Hand : Return
                If Corners(sel).Select(Function(x) ToScreen(x)).Any(Function(x) Dist(x, p) <= 8) Then canvas.Cursor = Cursors.SizeNWSE : Return
            End If
            Dim pc = ToCanvas(p)
            canvas.Cursor = If(Targets().Any(Function(x) Inside(x, pc)), Cursors.SizeAll, Cursors.Default)
        End Sub

        ' ================= Επεξεργασία κειμένου στην εικόνα =================

        Private _editClip As TimelineClip

        Private Sub OnCanvasDoubleClick(e As MouseEventArgs)
            If _cropClip IsNot Nothing Then Return
            If _live OrElse Project Is Nothing Then Return
            Dim pc = ToCanvas(e.Location)
            Dim hit = Targets().FirstOrDefault(Function(x) Inside(x, pc) AndAlso x.Clip.Kind = TrackKind.Text)
            If hit Is Nothing Then Return
            _drag = DragKind.None
            _editClip = hit.Clip
            Dim pts = Corners(hit).Select(Function(p) ToScreen(p)).ToArray()
            Dim b = Rectangle.Round(RectangleF.FromLTRB(pts.Min(Function(p) p.X), pts.Min(Function(p) p.Y), pts.Max(Function(p) p.X), pts.Max(Function(p) p.Y)))
            b.Inflate(8, 6)
            b.Width = Math.Max(160, b.Width) : b.Height = Math.Max(40, b.Height)
            b.Intersect(New Rectangle(Point.Empty, ClientSize))
            Dim fontPx = Math.Max(10, Math.Min(36, hit.Clip.FontSize * CanvasH / 1080.0F * ScreenScale))
            editBox.Font = New Font(MeasureFontFamily, fontPx, FontStyle.Bold, GraphicsUnit.Pixel)
            editBox.Text = hit.Clip.Text.Replace(vbLf, vbCrLf)
            editBox.Bounds = b
            editBox.Visible = True
            editBox.BringToFront()
            editBox.Focus()
            editBox.SelectAll()
            canvas.Invalidate()
        End Sub

        Private Sub OnEditKey(sender As Object, e As KeyEventArgs)
            If e.KeyCode = Keys.Escape Then
                e.SuppressKeyPress = True
                CommitEdit(False)
            ElseIf e.KeyCode = Keys.Enter AndAlso Not e.Shift Then
                e.SuppressKeyPress = True
                CommitEdit(True)
            End If
        End Sub

        Private Sub CommitEdit(save As Boolean)
            If Not editBox.Visible OrElse _editClip Is Nothing Then Return
            Dim c = _editClip
            _editClip = Nothing
            editBox.Visible = False
            Dim text = editBox.Text.Replace(vbCrLf, vbLf)
            If save AndAlso text.Trim() <> "" AndAlso text <> c.Text Then
                RaiseEvent EditStarting(Me, EventArgs.Empty)
                c.Text = text
                RaiseEvent EditFinished(Me, EventArgs.Empty)
            End If
            canvas.Invalidate()
            Parent?.Focus()
        End Sub

        Public ReadOnly Property IsEditingText As Boolean
            Get
                Return editBox.Visible
            End Get
        End Property

        Public Sub InvalidateOverlay()
            canvas.Invalidate()
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                frameTimer.Stop()
                _frameCts?.Cancel()
                StopLive()
                _view?.Dispose()
                _player?.Dispose()
                _libVlc?.Dispose()
                _frame?.Dispose()
                DisposeSprite()
            End If
            MyBase.Dispose(disposing)
        End Sub
    End Class

End Namespace
