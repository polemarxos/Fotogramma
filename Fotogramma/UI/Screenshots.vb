Option Strict On
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>
    ''' "Fotogramma.exe --screenshots φάκελος": αποθηκεύει εικόνες όλων των παραθύρων σε σκούρο/ανοιχτό θέμα
    ''' και στις δύο γλώσσες. Χρησιμοποιείται στο CI για έλεγχο του GUI και για τα στιγμιότυπα του README.
    ''' Δεν αλλάζει τις αποθηκευμένες ρυθμίσεις.
    ''' </summary>
    Public Module Screenshots

        Public Sub Capture(dir As String)
            Directory.CreateDirectory(dir)
            MainForm.ScreenshotMode = True
            Dim original = AppState.Settings
            For Each lang In {"el", "en"}
                For Each isDark In {True, False}
                    AppState.Settings = New AppSettings With {.Language = lang, .DarkTheme = isDark}
                    Loc.Language = lang
                    Theme.Dark = isDark
                    AppState.ReloadPresets()
                    Dim suffix = "_" & lang & If(isDark, "_dark", "_light")
                    Shot(dir, "main" & suffix, Sub()
                    Using f As New MainForm(Array.Empty(Of String)())
                        f.StartPosition = FormStartPosition.Manual
                        f.Location = New Point(0, 0)
                        f.Size = New Size(1360, 860)
                        f.Show()
                        f.AddDemoJobs()
                        Pump()
                        f.SelectTab(True) : Pump()
                        Save(f, Path.Combine(dir, "editor_empty" & suffix & ".png"))
                        f.LoadEditorDemo() : Pump()
                        Save(f, Path.Combine(dir, "editor" & suffix & ".png"))
                        f.SelectEditorDemo(TrackKind.Text) : Pump()
                        Save(f, Path.Combine(dir, "editor_text" & suffix & ".png"))
                        f.SelectEditorDemo(TrackKind.Audio) : Pump()
                        Save(f, Path.Combine(dir, "editor_audio" & suffix & ".png"))
                        f.SelectEditorDemo(TrackKind.Effect) : f.ShowEditorFxList(True) : Pump()
                        Save(f, Path.Combine(dir, "editor_fx" & suffix & ".png"))
                        f.ShowEditorFxList(False)
                        f.SelectTab(False) : Pump()
                        Save(f, Path.Combine(dir, "batch" & suffix & ".png"))
                        f.Close()
                    End Using
                    End Sub)
                    Shot(dir, "preset" & suffix, Sub()
                    Using f As New PresetEditorForm(BuiltInPresets.QualityWithLowSize(), False, True)
                        f.StartPosition = FormStartPosition.Manual
                        f.Show() : Pump()
                        Save(f, Path.Combine(dir, "preset" & suffix & ".png"))
                        f.Close()
                    End Using
                    End Sub)
                    Shot(dir, "settings" & suffix, Sub()
                    Using f As New SettingsForm()
                        f.StartPosition = FormStartPosition.Manual
                        f.Show() : Pump()
                        Save(f, Path.Combine(dir, "settings" & suffix & ".png"))
                        f.Close()
                    End Using
                    End Sub)
                Next
            Next
            AppState.Settings = original
        End Sub

        Private Sub Pump()
            For i = 1 To 20
                Application.DoEvents()
                Threading.Thread.Sleep(25)
            Next
        End Sub

        Private Sub Shot(dir As String, name As String, action As Action)
            Try
                action()
            Catch ex As Exception
                File.AppendAllText(Path.Combine(dir, "errors.txt"), name & ": " & ex.ToString() & Environment.NewLine & Environment.NewLine)
            End Try
        End Sub

        Private Sub Save(f As Form, path As String)
            Using bmp As New Bitmap(f.Width, f.Height)
                f.DrawToBitmap(bmp, New Rectangle(0, 0, f.Width, f.Height))
                bmp.Save(path, ImageFormat.Png)
            End Using
        End Sub

    End Module

End Namespace
