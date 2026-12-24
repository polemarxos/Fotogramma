Option Strict On
Imports System.Drawing
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>
    ''' "Fotogramma.exe --uitest φάκελος": αυτόματος έλεγχος του GUI με ΠΡΑΓΜΑΤΙΚΟ ποντίκι (διπλό κλικ, σύρσιμο)
    ''' στο CI των Windows. Γράφει uitest.txt και, αν κάτι αποτύχει, uitest_failed.txt.
    ''' </summary>
    Public Module UiTests

        <DllImport("user32.dll")> Private Function SetCursorPos(x As Integer, y As Integer) As Boolean
        End Function
        <DllImport("user32.dll")> Private Sub mouse_event(flags As Integer, dx As Integer, dy As Integer, data As Integer, extra As IntPtr)
        End Sub
        <DllImport("user32.dll")> Private Function SetForegroundWindow(h As IntPtr) As Boolean
        End Function
        Private Const LEFTDOWN = &H2, LEFTUP = &H4, MOVE = &H1

        Private _log As New List(Of String)
        Private _fails As Integer

        Public Sub Run(dir As String)
            Directory.CreateDirectory(dir)
            ' Χωρίς Application.Run δεν υπάρχει το «νήμα του UI» για τα Await: το ορίζουμε όπως στην κανονική εφαρμογή.
            SynchronizationContext.SetSynchronizationContext(New WindowsFormsSynchronizationContext())
            MainForm.ScreenshotMode = True
            AppState.Settings = New AppSettings With {.Language = "el", .DarkTheme = True}   ' ελληνικά: μεγαλύτερα ονόματα
            Loc.Language = "el"
            Theme.Dark = True
            Using f As New MainForm(Array.Empty(Of String)())
                Dim wa = Screen.PrimaryScreen.WorkingArea
                f.StartPosition = FormStartPosition.Manual
                f.Location = wa.Location
                f.Size = New Size(Math.Min(1360, wa.Width), Math.Min(860, wa.Height))
                f.TopMost = True
                f.Show()
                f.SelectTab(True)
                Pump(f)
                Dim ed = f.EditorForTest
                _log.Add("screen " & wa.ToString())
                Dim okImp = ed.BinImportVisibleForTest
                _log.Add(If(okImp, "PASS", "FAIL") & " empty media list shows Import buttons")
                If Not okImp Then _fails += 1
                ScreenShot(f, dir, "uitest_bin_import")

                ' 0. Δείγματα εφέ (αν υπάρχει ffmpeg στο tools).
                f.ShowEditorFxList(True)
                Dim sw0 = Diagnostics.Stopwatch.StartNew()
                While AppState.Tools.IsAvailable AndAlso Not ed.FxDebug().Contains("previews=" & Effects.All.Count) AndAlso sw0.Elapsed.TotalSeconds < 120
                    Application.DoEvents() : Thread.Sleep(50)
                End While
                _log.Add("ffmpeg: " & AppState.Tools.IsAvailable & " · " & ed.FxDebug() & " · " & sw0.Elapsed.TotalSeconds.ToString("0.0") & " s")
                If AppState.Tools.IsAvailable AndAlso Not ed.FxDebug().Contains("previews=" & Effects.All.Count) Then
                    _fails += 1 : _log.Add("FAIL fx previews")
                End If
                Dim ov = ed.FxLabelOverlaps()
                _log.Add(If(ov = 0, "PASS", "FAIL") & " fx names do not overlap tiles (" & ov & ")")
                If ov > 0 Then _fails += 1
                ed.FxNodeScreenPoint("temperature")
                Pump(f)
                ScreenShot(f, dir, "uitest_fxnames")
                Dim hp = ed.FxNodeScreenPoint("wipe")
                SetCursorPos(hp.X, hp.Y)
                For i = 1 To 3
                    Pump(f)
                    ScreenShot(f, dir, "uitest_hover" & i)
                Next

                ' 1. Ένα βίντεο χωρίς κοπές (η περίπτωση του χρήστη): διπλό κλικ σε εφέ.
                ed.LoadSingleClipForTest() : Pump(f)
                ed.TestTimeline.Playhead = 3
                Check(f, ed, dir, "single: double-click vignette", 1, Function()
                                                                      Dim pt = ed.FxNodeScreenPoint("vignette")
                                                                      Return Sub() DoubleClick(pt)
                                                                  End Function)
                ' 2. Σύρσιμο εφέ στο FX1.
                Check(f, ed, dir, "single: drag sepia to FX1", 1, Function()
                                                                      Dim a = ed.FxNodeScreenPoint("sepia"), b = TimelinePoint(ed, 30, TrackKind.Effect)
                                                                      Return Sub() Drag(a, b)
                                                                  End Function)
                ' 3. Σύρσιμο εφέ πάνω στο V1 (εκεί το αφήνουν συνήθως).
                Check(f, ed, dir, "single: drag blurfx onto V1", 1, Function()
                                                                      Dim a = ed.FxNodeScreenPoint("blurfx"), b = TimelinePoint(ed, 50, TrackKind.Video)
                                                                      Return Sub() Drag(a, b)
                                                                  End Function)
                ' 4. Μετάβαση χωρίς κοπή: δεν μπαίνει, αλλά λέει γιατί.
                Check(f, ed, dir, "single: double-click crossfade (no cut -> fade in at start)", 1, Function()
                                                                      Dim pt = ed.FxNodeScreenPoint("crossfade")
                                                                      Return Sub() DoubleClick(pt)
                                                                  End Function)
                _log.Add("    status: " & ed.TestStatus)

                ' 5. Με κοπές (demo): μετάβαση με σύρσιμο πάνω στην κοπή.
                f.LoadEditorDemo() : Pump(f)
                Check(f, ed, dir, "demo: drag dipblack onto cut at 8s", 1, Function()
                                                                      Dim a = ed.FxNodeScreenPoint("dipblack"), b = TimelinePoint(ed, 8, TrackKind.Video)
                                                                      Return Sub() Drag(a, b)
                                                                  End Function)
                ed.TestTimeline.Playhead = 25
                Check(f, ed, dir, "demo: double-click glow", 1, Function()
                                                                      Dim pt = ed.FxNodeScreenPoint("glow")
                                                                      Return Sub() DoubleClick(pt)
                                                                  End Function)
                ' 6. Μαζική μετατροπή: υπότιτλοι αρχείου (προβολή, ατάκες, καρέ με καμένο υπότιτλο).
                If AppState.Tools.IsAvailable Then SubtitleTest(f, dir)
                f.TopMost = False
                f.Close()
            End Using
            _log.Add(If(_fails = 0, "ALL PASSED", _fails.ToString() & " FAILED"))
            File.WriteAllLines(Path.Combine(dir, "uitest.txt"), _log)
            File.WriteAllText(Path.Combine(dir, "applog.txt"), AppLog.Snapshot())
            If _fails > 0 Then File.WriteAllLines(Path.Combine(dir, "uitest_failed.txt"), _log)
        End Sub

        Private Function TimelinePoint(ed As EditorPanel, t As Double, kind As TrackKind) As Point
            Dim tl = ed.TestTimeline
            Dim tr = ed.TestProject.TracksOf(kind).First()
            Return tl.PointToScreen(tl.PointFor(t, tr))
        End Function

        Private Sub Check(f As Form, ed As EditorPanel, dir As String, name As String, expectAdded As Integer, prepare As Func(Of Action))
            Dim before = ed.TestProject.AllClips.Count(Function(c) c.Kind = TrackKind.Effect)
            SetForegroundWindow(f.Handle)
            Pump(f)
            Dim input = prepare()   ' οι θέσεις υπολογίζονται στο νήμα του UI
            Pump(f)
            ' Το ποντίκι κινείται από άλλο νήμα, ώστε το DoDragDrop (που μπλοκάρει το νήμα του UI) να δουλεύει κανονικά.
            Dim th As New Thread(Sub()
                                     Try
                                         input()
                                     Catch ex As Exception
                                         _log.Add("    input error: " & ex.Message)
                                     End Try
                                 End Sub)
            th.Start()
            Dim sw = Diagnostics.Stopwatch.StartNew()
            While th.IsAlive AndAlso sw.ElapsedMilliseconds < 15000
                Application.DoEvents()
                Thread.Sleep(10)
            End While
            Pump(f)
            _log.Add("    " & ed.FxDebug())
            _log.Add("    inspector: " & ed.TestInspector.DumpCombos())
            ' Η λίστα του inspector πρέπει να δείχνει κείμενο στην οθόνη (όχι κενό πεδίο).
            Dim cbx = ed.TestInspector.FirstCombo()
            If cbx IsNot Nothing AndAlso cbx.SelectedIndex >= 0 Then
                Dim bright = TextPixels(cbx)
                _log.Add("    combo text pixels: " & bright)
                If bright < 15 Then
                    _fails += 1
                    _log.Add("FAIL inspector list shows no text")
                End If
            End If
            Dim after = ed.TestProject.AllClips.Count(Function(c) c.Kind = TrackKind.Effect)
            Dim ok = after - before = expectAdded
            If Not ok Then _fails += 1
            _log.Add(If(ok, "PASS ", "FAIL ") & name & " (FX clips " & before & " -> " & after & ")  status: " & ed.TestStatus)
            ScreenShot(f, dir, "uitest_" & _log.Count.ToString("00"))
        End Sub

        Private Sub ScreenShot(f As Form, dir As String, name As String)
            Try
                Using bmp As New Bitmap(f.Width, f.Height)
                    Using g = Graphics.FromImage(bmp)
                        g.CopyFromScreen(f.Location, Point.Empty, f.Size)
                    End Using
                    bmp.Save(Path.Combine(dir, name & ".png"), Imaging.ImageFormat.Png)
                End Using
            Catch
            End Try
        End Sub

        Private Sub SubtitleTest(f As MainForm, dir As String)
            Try
                Dim el = Path.Combine(dir, "el.srt"), en = Path.Combine(dir, "en.srt"), mkv = Path.Combine(dir, "subs_test.mkv")
                File.WriteAllText(el, "1" & vbLf & "00:00:01,000 --> 00:00:04,000" & vbLf & "ΓΕΙΑ ΣΟΥ ΚΟΣΜΕ" & vbLf & vbLf & "2" & vbLf & "00:00:05,000 --> 00:00:07,000" & vbLf & "Δεύτερη ατάκα" & vbLf & vbLf, New System.Text.UTF8Encoding(False))
                File.WriteAllText(en, "1" & vbLf & "00:00:01,000 --> 00:00:04,000" & vbLf & "HELLO WORLD" & vbLf & vbLf, New System.Text.UTF8Encoding(False))
                Dim r = FfmpegRunner.CaptureAsync(AppState.Tools.FfmpegPath, New List(Of String) From {"-y", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=25:d=8", "-i", el, "-i", en,
                        "-f", "lavfi", "-i", "sine=f=440:d=8", "-f", "lavfi", "-i", "sine=f=660:d=8",
                        "-map", "0", "-map", "1", "-map", "2", "-map", "3", "-map", "4", "-c:v", "libx264", "-preset", "ultrafast", "-c:s", "srt", "-c:a", "aac",
                        "-metadata:s:s:0", "language=ell", "-metadata:s:s:1", "language=eng", "-metadata:s:a:0", "language=eng", "-metadata:s:a:1", "language=ell", mkv},
                        Threading.CancellationToken.None).GetAwaiter().GetResult()
                ' Εξωτερικός υπότιτλος δίπλα στο βίντεο (μπαίνει αυτόματα)
                File.WriteAllText(Path.Combine(dir, "subs_test.fr.srt"), "1" & vbLf & "00:00:02,000 --> 00:00:05,000" & vbLf & "BONJOUR" & vbLf & vbLf)
                f.SelectTab(False)
                Dim b = f.BatchForTest
                b.AddPathsForTest({mkv})
                Dim job = b.JobsForTest.Last()
                Dim sw = Diagnostics.Stopwatch.StartNew()
                While job.Info Is Nothing AndAlso sw.Elapsed.TotalSeconds < 30
                    Application.DoEvents() : Thread.Sleep(50)
                End While
                Pump(f)
                Dim cell = b.SubsCellForTest(job)
                _log.Add(If(job.Info IsNot Nothing AndAlso job.Info.Subtitles.Count = 2 AndAlso cell <> "", "PASS", "FAIL") & " batch subtitles column: " & cell)
                If job.Info Is Nothing OrElse job.Info.Subtitles.Count <> 2 Then _fails += 1 : Return
                Dim okSide = job.ExternalSubs.Count = 1 AndAlso job.ExternalSubs(0).Language = "fra" AndAlso job.AllSubs().Count = 3
                _log.Add(If(okSide, "PASS", "FAIL") & " sidecar subtitle detected: " & job.ExternalSubs.Count & " · " & String.Join(",", job.ExternalSubs.Select(Function(x) x.Language)))
                If Not okSide Then _fails += 1
                ScreenShot(f, dir, "uitest_batch_subs")
                ' Καρτέλα «Υπότιτλοι» στις ρυθμίσεις μετατροπής
                b.SelectJobForTest(job)
                b.ShowSettingsTab(1)
                Dim sp = b.SubsPanelForTest
                sw.Restart()
                While Not sp.HasFrameForTest AndAlso sw.Elapsed.TotalSeconds < 40
                    Application.DoEvents() : Thread.Sleep(50)
                End While
                Pump(f)
                Dim okS = sp.CueCountForTest = 2 AndAlso sp.HasFrameForTest
                _log.Add(If(okS, "PASS", "FAIL") & " subtitles tab: cues=" & sp.CueCountForTest & " frame=" & sp.HasFrameForTest)
                If Not okS Then _fails += 1
                sp.SetForTest(False, job.Info.Subtitles(0).Index)
                Pump(f)
                _log.Add("    subs cell after change: " & b.SubsCellForTest(job))
                ScreenShot(f, dir, "uitest_batch_subs_tab")
                ' Ατάκες του εξωτερικού αρχείου
                sp.SelectTrackForTest(2)
                sw.Restart()
                While sp.CueCountForTest <> 1 AndAlso sw.Elapsed.TotalSeconds < 20
                    Application.DoEvents() : Thread.Sleep(50)
                End While
                _log.Add(If(sp.CueCountForTest = 1, "PASS", "FAIL") & " external subtitle lines: " & sp.CueCountForTest)
                If sp.CueCountForTest <> 1 Then _fails += 1
                ' Καρτέλα «Ήχος»
                b.ShowSettingsTab(2)
                Pump(f)
                Dim okA = b.AudioPanelForTest.TrackCountForTest = 2 AndAlso b.AudioCellForTest(job) <> ""
                _log.Add(If(okA, "PASS", "FAIL") & " audio tab: tracks=" & b.AudioPanelForTest.TrackCountForTest & " cell=" & b.AudioCellForTest(job))
                If Not okA Then _fails += 1
                ScreenShot(f, dir, "uitest_batch_audio_tab")
                b.ShowSettingsTab(0)

                ' Editor: υπότιτλος μέσα στο βίντεο → αρχείο υποτίτλων που ακολουθεί τα κλιπ, και φαίνεται στη λίστα του Inspector.
                f.SelectTab(True)
                Dim ed = f.EditorForTest
                ' Το σύρσιμο (OLE) πιο πάνω αφαιρεί το SynchronizationContext του νήματος· το ξαναβάζουμε.
                SynchronizationContext.SetSynchronizationContext(New WindowsFormsSynchronizationContext())
                ed.AddFiles({mkv})
                sw.Restart()
                While Not ed.TestProject.AllClips.Any(Function(c) c.Kind = TrackKind.Video AndAlso c.Info IsNot Nothing) AndAlso sw.Elapsed.TotalSeconds < 30
                    Application.DoEvents() : Thread.Sleep(50)
                End While
                ed.UseInternalSubtitleForTest(mkv, job.Info.Subtitles(0).Index)
                sw.Restart()
                While (ed.TestProject.SubtitlePath = "" OrElse Not File.Exists(ed.TestProject.SubtitlePath)) AndAlso sw.Elapsed.TotalSeconds < 30
                    Application.DoEvents() : Thread.Sleep(50)
                End While
                Dim srtText = If(ed.TestProject.SubtitlePath <> "" AndAlso File.Exists(ed.TestProject.SubtitlePath), File.ReadAllText(ed.TestProject.SubtitlePath), "")
                Dim okE = srtText.Contains("ΓΕΙΑ ΣΟΥ ΚΟΣΜΕ")
                _log.Add(If(okE, "PASS", "FAIL") & " editor internal subtitle linked: " & srtText.Length & " chars")
                If Not okE Then _fails += 1
                ed.ShowProjectInspectorForTest()
                Pump(f)
                Dim dump = ed.TestInspector.DumpCombos()
                _log.Add("    inspector: " & dump)
                ScreenShot(f, dir, "uitest_editor_subs")
                ' Περικοπή πάνω στην προεπισκόπηση: σύρσιμο της κάτω-δεξιάς γωνίας με πραγματικό ποντίκι, Enter.
                Dim vclip = ed.TestProject.AllClips.First(Function(c) c.Kind = TrackKind.Video AndAlso c.Info IsNot Nothing AndAlso c.SourcePath = mkv)
                ed.TestTimeline.Playhead = vclip.Start + 1
                Dim mon = ed.TestMonitor
                mon.BeginCrop(vclip)
                sw.Restart()
                While Not mon.CropStateForTest().EndsWith("img=True") AndAlso sw.Elapsed.TotalSeconds < 30
                    Application.DoEvents() : Thread.Sleep(50)
                End While
                Pump(f)
                ' Πάνω-αριστερή γωνία (στο CI το δεξί μέρος της προεπισκόπησης κρύβεται κάτω από τον Inspector).
                Dim fromPt = mon.CropScreenPoint(0, 0), toPt = mon.CropScreenPoint(320, 180)
                _log.Add("    crop drag " & fromPt.ToString() & " -> " & toPt.ToString())
                Dim th As New Thread(Sub() Drag(fromPt, toPt))
                th.Start()
                While th.IsAlive
                    Application.DoEvents() : Thread.Sleep(10)
                End While
                Pump(f)
                Dim during = mon.CropStateForTest()
                ScreenShot(f, dir, "uitest_crop")
                SetForegroundWindow(f.Handle)
                SendKeys.SendWait("{ENTER}")
                Pump(f)
                Dim cr = vclip.Crop
                Dim okC = Not mon.IsCropping AndAlso cr.IsSet AndAlso Math.Abs(cr.Width - 960) <= 24 AndAlso Math.Abs(cr.Height - 540) <= 24 AndAlso Math.Abs(cr.X - 320) <= 24 AndAlso Math.Abs(cr.Y - 180) <= 24
                _log.Add(If(okC, "PASS", "FAIL") & " crop on preview: during " & during & " -> clip crop " & cr.Width & "x" & cr.Height & "+" & cr.X & "+" & cr.Y & " cropping=" & mon.IsCropping)
                If Not okC Then _fails += 1
                Dim cut = ed.TestInspector.CutComboItems()
                _log.Add(If(cut = 0, "PASS", "FAIL") & " inspector lists show full names when opened (" & cut & " cut)")
                If cut > 0 Then _fails += 1
            Catch ex As Exception
                _fails += 1
                _log.Add("FAIL subtitle test: " & ex.ToString())
            End Try
        End Sub

        Private Function TextPixels(cb As ComboBox) As Integer
            Dim r = cb.RectangleToScreen(New Rectangle(3, 3, Math.Max(10, cb.Width - 30), cb.Height - 6))
            Using bmp As New Bitmap(r.Width, r.Height)
                Using g = Graphics.FromImage(bmp)
                    g.CopyFromScreen(r.Location, Point.Empty, r.Size)
                End Using
                Dim bg = bmp.GetPixel(1, r.Height \ 2)
                Dim n = 0
                For y = 0 To r.Height - 1
                    For x = 0 To r.Width - 1
                        Dim c = bmp.GetPixel(x, y)
                        If Math.Abs(CInt(c.R) - bg.R) + Math.Abs(CInt(c.G) - bg.G) + Math.Abs(CInt(c.B) - bg.B) > 150 Then n += 1
                    Next
                Next
                Return n
            End Using
        End Function

        Private Sub DoubleClick(p As Point)
            _log.Add("    double-click at " & p.ToString())
            SetCursorPos(p.X, p.Y) : Thread.Sleep(150)
            For i = 1 To 2
                mouse_event(LEFTDOWN, 0, 0, 0, IntPtr.Zero) : Thread.Sleep(20)
                mouse_event(LEFTUP, 0, 0, 0, IntPtr.Zero) : Thread.Sleep(60)
            Next
            Thread.Sleep(400)
        End Sub

        Private Sub Drag(a As Point, b As Point)
            _log.Add("    drag " & a.ToString() & " -> " & b.ToString())
            SetCursorPos(a.X, a.Y) : Thread.Sleep(200)
            mouse_event(LEFTDOWN, 0, 0, 0, IntPtr.Zero) : Thread.Sleep(100)
            Const steps = 30
            For i = 1 To steps
                SetCursorPos(a.X + (b.X - a.X) * i \ steps, a.Y + (b.Y - a.Y) * i \ steps)
                mouse_event(MOVE, 0, 0, 0, IntPtr.Zero)
                Thread.Sleep(25)
            Next
            Thread.Sleep(300)
            mouse_event(LEFTUP, 0, 0, 0, IntPtr.Zero)
            Thread.Sleep(600)
        End Sub

        Private Sub Pump(f As Form)
            For i = 1 To 20
                Application.DoEvents()
                Thread.Sleep(25)
            Next
        End Sub
    End Module

End Namespace
