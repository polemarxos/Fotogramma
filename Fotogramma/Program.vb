Option Strict On
Imports System.Windows.Forms
Imports Fotogramma.UI

Module Program

    <STAThread>
    Sub Main(args As String())
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        AddHandler Application.ThreadException, Sub(s, e) ShowCrash(e.Exception)
        AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(s, e) ShowCrash(TryCast(e.ExceptionObject, Exception))
        ' Αρχεία .old της προηγούμενης ενημέρωσης (η εφαρμογή ενημερώνεται στη θέση της).
        Core.AppUpdater.CleanupOldFiles(AppContext.BaseDirectory)
        Try
            LibVLCSharp.Shared.Core.Initialize()
        Catch
            ' Χωρίς LibVLC η εφαρμογή δουλεύει, απλώς χωρίς προεπισκόπηση.
        End Try
        AppState.Init()
        If args.Length >= 2 AndAlso args(0) = "--screenshots" Then
            MainForm.ScreenshotMode = True
            Screenshots.Capture(args(1))
            Return
        End If
        If args.Length >= 2 AndAlso args(0) = "--uitest" Then
            MainForm.ScreenshotMode = True
            UI.UiTests.Run(args(1))
            Return
        End If
        Application.Run(New MainForm(args))
    End Sub

    Private Sub ShowCrash(ex As Exception)
        If ex Is Nothing Then Return
        Core.AppLog.Write(ex, "unhandled")
        Try
            Dim log = IO.Path.Combine(Core.AppPaths.DataDir, "error.log")
            IO.Directory.CreateDirectory(Core.AppPaths.DataDir)
            IO.File.AppendAllText(log, DateTime.Now.ToString("s") & "  " & ex.ToString() & Environment.NewLine & Environment.NewLine)
        Catch
        End Try
        If UI.MainForm.ScreenshotMode Then
            Console.Error.WriteLine(ex.ToString())
            Environment.Exit(3)
        End If
        MessageBox.Show(Core.Loc.L("err.unexpected") & Environment.NewLine & Environment.NewLine & ex.Message, "Fotogramma",
                        MessageBoxButtons.OK, MessageBoxIcon.Error)
    End Sub

End Module
