Option Strict On
Imports System.IO
Imports System.Text.Json
Imports System.Text.Json.Serialization

Namespace Core

    Public Module AppPaths
        ''' <summary>Για τα tests μπορεί να αλλάξει.</summary>
        Public Property OverrideDataDir As String = ""

        Public ReadOnly Property DataDir As String
            Get
                If OverrideDataDir <> "" Then Return OverrideDataDir
                Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fotogramma")
            End Get
        End Property

        ''' <summary>Για τα tests μπορεί να αλλάξει.</summary>
        Public Property OverrideToolsDir As String = ""

        ''' <summary>Φάκελος εργαλείων (ffmpeg κ.λπ.): "tools" δίπλα στο εκτελέσιμο.</summary>
        Public ReadOnly Property ToolsDir As String
            Get
                If OverrideToolsDir <> "" Then Return OverrideToolsDir
                Return Path.Combine(AppContext.BaseDirectory, "tools")
            End Get
        End Property

        Public ReadOnly Property TempDir As String
            Get
                Return Path.Combine(DataDir, "temp")
            End Get
        End Property
    End Module

    Public Class AppSettings
        Public Property Language As String = "el"
        Public Property DarkTheme As Boolean = True
        Public Property FfmpegDir As String = ""
        Public Property OutputDir As String = ""
        ''' <summary>"" = δίπλα στο αρχικό αρχείο.</summary>
        Public Property ParallelJobs As Integer = 1
        ''' <summary>Μαζική μετατροπή: κράτα HDR/Dolby Vision όταν το βίντεο το έχει.</summary>
        Public Property KeepHdr As Boolean = True
        Public Property LastPreset As String = BuiltInPresets.HandBrakeDefaultName
        Public Property OutputSuffix As String = "_fotogramma"
        Public Property CheckUpdatesOnStart As Boolean = True
        Public Property NotifyWhenDone As Boolean = True
        Public Property AutoUpdateFfmpeg As Boolean = True
        Public Property LastFolder As String = ""
        Public Property GifWidth As Integer = 480
        Public Property GifFps As Integer = 15
        ''' <summary>Τελευταίος αυτόματος έλεγχος ενημερώσεων (UTC)· γίνεται το πολύ κάθε 12 ώρες.</summary>
        Public Property LastAppCheckUtc As DateTime
        Public Property LastFfmpegCheckUtc As DateTime

        Private Shared ReadOnly Options As New JsonSerializerOptions With {.WriteIndented = True}

        Public Shared ReadOnly Property FilePath As String
            Get
                Return Path.Combine(AppPaths.DataDir, "settings.json")
            End Get
        End Property

        Public Shared Function Load() As AppSettings
            Try
                If File.Exists(FilePath) Then
                    Dim s = JsonSerializer.Deserialize(Of AppSettings)(File.ReadAllText(FilePath), Options)
                    If s IsNot Nothing Then
                        s.ParallelJobs = Math.Max(1, Math.Min(4, s.ParallelJobs))
                        If s.Language <> "en" Then s.Language = "el"
                        Return s
                    End If
                End If
            Catch
            End Try
            Return New AppSettings
        End Function

        ''' <summary>Γράφει μόνο αν άλλαξε κάτι (λιγότερες εγγραφές στον δίσκο).</summary>
        Public Sub Save()
            Try
                Directory.CreateDirectory(AppPaths.DataDir)
                Dim json = JsonSerializer.Serialize(Me, Options)
                If File.Exists(FilePath) AndAlso File.ReadAllText(FilePath) = json Then Return
                Dim tmp = FilePath & ".tmp"
                File.WriteAllText(tmp, json)
                File.Move(tmp, FilePath, True)
            Catch
            End Try
        End Sub
    End Class

    ''' <summary>Τα presets του χρήστη (τα ενσωματωμένα δεν αποθηκεύονται).</summary>
    Public Class PresetStore
        Private Shared ReadOnly Options As JsonSerializerOptions = MakeOptions()

        Private Shared Function MakeOptions() As JsonSerializerOptions
            Dim o As New JsonSerializerOptions With {.WriteIndented = True}
            o.Converters.Add(New JsonStringEnumConverter())
            Return o
        End Function

        Public Shared ReadOnly Property FilePath As String
            Get
                Return Path.Combine(AppPaths.DataDir, "presets.json")
            End Get
        End Property

        Public Shared Function LoadUser() As List(Of Preset)
            Try
                If File.Exists(FilePath) Then
                    Dim list = JsonSerializer.Deserialize(Of List(Of Preset))(File.ReadAllText(FilePath), Options)
                    If list IsNot Nothing Then
                        For Each p In list
                            p.BuiltIn = False
                        Next
                        Return list.Where(Function(p) Not String.IsNullOrWhiteSpace(p.Name)).ToList()
                    End If
                End If
            Catch
            End Try
            Return New List(Of Preset)
        End Function

        Public Shared Sub SaveUser(list As IEnumerable(Of Preset))
            Directory.CreateDirectory(AppPaths.DataDir)
            Dim json = JsonSerializer.Serialize(list.Where(Function(p) Not p.BuiltIn).ToList(), Options)
            Dim tmp = FilePath & ".tmp"
            File.WriteAllText(tmp, json)
            File.Move(tmp, FilePath, True)
        End Sub

        ''' <summary>Αρχείο εξαγωγής presets του Fotogramma (για αντίγραφο ή για άλλον υπολογιστή).</summary>
        Public Shared Function ExportJson(list As IEnumerable(Of Preset)) As String
            Dim copies = list.Select(Function(p)
                                         Dim c = p.Clone()
                                         c.Name = p.Name
                                         c.BuiltIn = False
                                         Return c
                                     End Function).ToList()
            Dim root As New Dictionary(Of String, Object) From {{"format", "fotogramma-presets"}, {"version", 1}, {"presets", copies}}
            Return JsonSerializer.Serialize(root, Options)
        End Function

        ''' <summary>Διαβάζει presets του Fotogramma: αρχείο εξαγωγής, λίστα ή ένα preset.</summary>
        Public Shared Function ImportJson(json As String) As List(Of Preset)
            Dim result As New List(Of Preset)
            Using doc = JsonDocument.Parse(json, New JsonDocumentOptions With {.AllowTrailingCommas = True, .CommentHandling = JsonCommentHandling.Skip})
                Dim root = doc.RootElement
                Dim items As New List(Of JsonElement)
                If root.ValueKind = JsonValueKind.Array Then
                    items.AddRange(root.EnumerateArray())
                ElseIf root.ValueKind = JsonValueKind.Object Then
                    Dim pr As JsonElement
                    If root.TryGetProperty("presets", pr) AndAlso pr.ValueKind = JsonValueKind.Array Then
                        items.AddRange(pr.EnumerateArray())
                    Else
                        items.Add(root)
                    End If
                End If
                For Each it In items
                    If it.ValueKind <> JsonValueKind.Object Then Continue For
                    Dim one = JsonSerializer.Deserialize(Of Preset)(it.GetRawText(), Options)
                    If one IsNot Nothing Then result.Add(one)
                Next
            End Using
            For Each p In result
                p.BuiltIn = False
            Next
            Return result.Where(Function(p) Not String.IsNullOrWhiteSpace(p.Name)).ToList()
        End Function

        ''' <summary>Αρχείο presets του HandBrake (έχει «PresetList»).</summary>
        Public Shared Function IsHandBrakeJson(json As String) As Boolean
            Return json.Contains("""PresetList""")
        End Function

        Public Shared Function ToJson(p As Preset) As String
            Return JsonSerializer.Serialize(p, Options)
        End Function

        Public Shared Function FromJson(json As String) As Preset
            Return JsonSerializer.Deserialize(Of Preset)(json, Options)
        End Function
    End Class

    Public Module OutputNaming
        ''' <summary>Όνομα εξόδου που δεν υπάρχει ήδη: "βίντεο_fotogramma.mp4", "βίντεο_fotogramma (2).mp4"...</summary>
        Public Function UniquePath(input As String, outputDir As String, suffix As String, extension As String, Optional reserved As ICollection(Of String) = Nothing) As String
            Dim dir = If(String.IsNullOrWhiteSpace(outputDir), Path.GetDirectoryName(input), outputDir)
            Dim baseName = Path.GetFileNameWithoutExtension(input) & If(suffix, "")
            Dim ext = "." & extension.TrimStart("."c)
            Dim candidate = Path.Combine(dir, baseName & ext)
            Dim n = 2
            While File.Exists(candidate) OrElse String.Equals(candidate, input, StringComparison.OrdinalIgnoreCase) OrElse
                  (reserved IsNot Nothing AndAlso reserved.Contains(candidate))
                candidate = Path.Combine(dir, baseName & " (" & n.ToString() & ")" & ext)
                n += 1
            End While
            Return candidate
        End Function

        Public ReadOnly VideoExtensions As String() = {
            ".mp4", ".mkv", ".mov", ".avi", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg", ".ts", ".m2ts", ".mts", ".flv", ".3gp", ".vob", ".ogv", ".mxf"}
        Public ReadOnly AudioExtensions As String() = {".mp3", ".m4a", ".aac", ".wav", ".flac", ".ogg", ".opus", ".wma", ".ac3"}

        Public ReadOnly ImageExtensions As String() = {".png", ".jpg", ".jpeg", ".bmp", ".webp", ".tif", ".tiff"}

        ''' <summary>Εικόνα (στον Editor μένει στην οθόνη όσο θέλουμε).</summary>
        Public Function IsImageFile(path As String) As Boolean
            Return ImageExtensions.Contains(IO.Path.GetExtension(path).ToLowerInvariant())
        End Function

        ''' <summary>Αρχείο που δέχεται ο Editor: βίντεο, ήχος ή εικόνα.</summary>
        Public Function IsEditorFile(path As String) As Boolean
            Return IsMediaFile(path) OrElse IsImageFile(path)
        End Function

        ''' <summary>Όνομα αρχείου χωρίς χαρακτήρες που δεν επιτρέπονται στα Windows.</summary>
        Public Function SafeFileName(name As String) As String
            Dim bad = IO.Path.GetInvalidFileNameChars()
            Dim s = New String(If(name, "").Select(Function(ch) If(bad.Contains(ch) OrElse ch = "&"c OrElse ch = "#"c OrElse ch = "'"c, "_"c, ch)).ToArray()).Trim()
            Return If(s = "", "presets", s)
        End Function

        Public ReadOnly SubtitleExtensions As String() = {".srt", ".ass", ".ssa", ".vtt"}
        Public Function IsSubtitleFile(path As String) As Boolean
            Return SubtitleExtensions.Contains(IO.Path.GetExtension(path).ToLowerInvariant())
        End Function

        Public Function IsMediaFile(path As String) As Boolean
            Dim e = IO.Path.GetExtension(path).ToLowerInvariant()
            Return VideoExtensions.Contains(e) OrElse AudioExtensions.Contains(e)
        End Function
    End Module

End Namespace
