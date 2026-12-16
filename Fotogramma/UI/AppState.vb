Option Strict On
Imports System.Net.Http
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>Κοινή κατάσταση της εφαρμογής (ρυθμίσεις, ffmpeg, presets).</summary>
    Public NotInheritable Class AppState
        Private Sub New()
        End Sub

        Public Shared Property Settings As AppSettings = New AppSettings
        Public Shared ReadOnly Property Tools As New FfmpegTools
        Public Shared Property AvailableEncoders As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Public Shared Property Presets As New List(Of Preset)
        Private Shared _http As HttpClient

        ''' <summary>Αριθμός εργασιών που χρησιμοποιούν το ffmpeg αυτή τη στιγμή (για να μη γίνει ενημέρωση εν ώρα χρήσης).</summary>
        Public Shared Property BusyCount As Integer

        Public Shared Event PresetsChanged As EventHandler
        Public Shared Event EncodersChanged As EventHandler

        Public Shared ReadOnly Property Http As HttpClient
            Get
                If _http Is Nothing Then _http = AppUpdater.CreateHttp()
                Return _http
            End Get
        End Property

        Public Shared Sub Init()
            Settings = AppSettings.Load()
            Loc.Language = Settings.Language
            Theme.Dark = Settings.DarkTheme
            Tools.Locate(Settings.FfmpegDir)
            ReloadPresets()
            CleanTemp()
        End Sub

        Public Shared Sub ReloadPresets()
            Dim list = BuiltInPresets.All(Loc.Language = "el")
            Dim names As New HashSet(Of String)(list.Select(Function(p) p.Name), StringComparer.OrdinalIgnoreCase)
            For Each p In PresetStore.LoadUser()
                ' Δεν επιτρέπουμε διπλό όνομα με ενσωματωμένο preset.
                Dim name = p.Name
                Dim n = 2
                While names.Contains(name)
                    name = p.Name & " (" & n.ToString() & ")" : n += 1
                End While
                p.Name = name
                names.Add(name)
                list.Add(p)
            Next
            Presets = list
            RaiseEvent PresetsChanged(Nothing, EventArgs.Empty)
        End Sub

        Public Shared Sub SaveUserPresets()
            PresetStore.SaveUser(Presets)
            RaiseEvent PresetsChanged(Nothing, EventArgs.Empty)
        End Sub

        Public Shared Function FindPreset(name As String) As Preset
            Return Presets.FirstOrDefault(Function(p) String.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
        End Function

        Public Shared Async Function RefreshEncodersAsync() As Task
            If Not Tools.IsAvailable Then
                AvailableEncoders = New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Else
                Try
                    AvailableEncoders = Await Tools.DetectEncodersAsync(Threading.CancellationToken.None)
                Catch
                    AvailableEncoders = New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                End Try
            End If
            RaiseEvent EncodersChanged(Nothing, EventArgs.Empty)
        End Function

        Public Shared Function GpuSummary() As String
            Dim parts As New List(Of String)
            If AvailableEncoders.Any(Function(e) e.EndsWith("_nvenc")) Then parts.Add("NVIDIA")
            If AvailableEncoders.Any(Function(e) e.EndsWith("_amf")) Then parts.Add("AMD")
            If AvailableEncoders.Any(Function(e) e.EndsWith("_qsv")) Then parts.Add("Intel")
            Return If(parts.Count = 0, Loc.L("gpu.none"), String.Join(", ", parts))
        End Function

        Private Shared Sub CleanTemp()
            Try
                If IO.Directory.Exists(AppPaths.TempDir) Then
                    For Each f In IO.Directory.GetFiles(AppPaths.TempDir)
                        Try
                            IO.File.Delete(f)
                        Catch
                        End Try
                    Next
                End If
            Catch
            End Try
        End Sub

        Public Shared Sub ShowError(owner As IWin32Window, text As String)
            MessageBox.Show(owner, text, "Fotogramma", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Sub

        Public Shared Sub ShowInfo(owner As IWin32Window, text As String)
            MessageBox.Show(owner, text, "Fotogramma", MessageBoxButtons.OK, MessageBoxIcon.Information)
        End Sub

        Public Shared Function Confirm(owner As IWin32Window, text As String) As Boolean
            Return MessageBox.Show(owner, text, "Fotogramma", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes
        End Function
    End Class

End Namespace
