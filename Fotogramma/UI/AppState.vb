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
            Dim greek = Loc.Language = "el"
            Dim list = BuiltInPresets.All(greek)
            Dim user = PresetStore.LoadUser()
            Dim migrated = False
            For Each p In user
                ' Παλιά ονόματα (π.χ. "Quality with low size (Dolby Vision)") → νέα, στη γλώσσα της εφαρμογής.
                Dim legacy = p.Name.Replace(BuiltInPresets.LegacyName, BuiltInPresets.BestName(greek))
                If p.Name.StartsWith(BuiltInPresets.LegacyName, StringComparison.OrdinalIgnoreCase) AndAlso
                   Not p.Name.StartsWith(BuiltInPresets.HandBrakeDefaultName, StringComparison.OrdinalIgnoreCase) AndAlso legacy <> p.Name Then
                    p.Name = legacy
                    migrated = True
                End If
                ' Ένα δικό σου preset με το ίδιο όνομα με ενσωματωμένο το αντικαθιστά (κρατάμε τις δικές σου ρυθμίσεις).
                Dim canon = BuiltInPresets.CanonicalName(p.Name, greek)
                If canon IsNot Nothing Then
                    list.RemoveAll(Function(x) String.Equals(x.Name, canon, StringComparison.OrdinalIgnoreCase))
                    If p.Name <> canon Then p.Name = canon : migrated = True
                End If
            Next
            Dim names As New HashSet(Of String)(list.Select(Function(p) p.Name), StringComparer.OrdinalIgnoreCase)
            For Each p In user
                ' Δεν επιτρέπουμε διπλό όνομα.
                Dim name = p.Name
                Dim n = 2
                While names.Contains(name)
                    name = p.Name & " (" & n.ToString() & ")" : n += 1
                End While
                p.Name = name
                names.Add(name)
                list.Add(p)
            Next
            ' Αλφαβητικά, όπως στη γλώσσα της εφαρμογής.
            Dim cmp = StringComparer.Create(Globalization.CultureInfo.GetCultureInfo(If(greek, "el-GR", "en-US")), True)
            Presets = list.OrderBy(Function(p) p.Name, cmp).ToList()
            If migrated Then
                Try
                    PresetStore.SaveUser(Presets)
                Catch
                End Try
            End If
            RaiseEvent PresetsChanged(Nothing, EventArgs.Empty)
        End Sub

        Public Shared Sub SaveUserPresets()
            PresetStore.SaveUser(Presets)
            RaiseEvent PresetsChanged(Nothing, EventArgs.Empty)
        End Sub

        ''' <summary>Το preset με αυτό το όνομα, αλλιώς το «Καλύτερη ποιότητα με μικρό μέγεθος».</summary>
        Public Shared Function ResolvePreset(name As String) As Preset
            Return If(FindPreset(name), If(FindPreset(BuiltInPresets.HandBrakeDefaultName), Presets.FirstOrDefault()))
        End Function

        Public Shared Function FindPreset(name As String) As Preset
            Dim f = Presets.FirstOrDefault(Function(p) String.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            If f IsNot Nothing Then Return f
            ' Ενσωματωμένο με το όνομα της άλλης γλώσσας ή το παλιό όνομα
            Dim canon = BuiltInPresets.CanonicalName(name, Loc.Language = "el")
            Return If(canon Is Nothing, Nothing, Presets.FirstOrDefault(Function(p) String.Equals(p.Name, canon, StringComparison.OrdinalIgnoreCase)))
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
            AppLog.Write("message (error): " & text)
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
