Option Strict On
Imports System.IO
Imports System.IO.Compression
Imports Fotogramma.Core
Imports Xunit

''' <summary>Ενημέρωση στη θέση της: μόνο το zip, αντικατάσταση αρχείων δίπλα στο exe, .old για καθάρισμα.</summary>
Public Class UpdaterTests

    Private Shared Function NewDir() As String
        Dim d = Path.Combine(Path.GetTempPath(), "fg_upd_" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Directory.CreateDirectory(d)
        Return d
    End Function

    Private Shared Sub Write(path As String, text As String)
        Directory.CreateDirectory(IO.Path.GetDirectoryName(path))
        File.WriteAllText(path, text)
    End Sub

    Private Shared Function MakeZip(dir As String, files As Dictionary(Of String, String)) As String
        Dim src = Path.Combine(dir, "zipsrc")
        For Each kv In files
            Write(Path.Combine(src, kv.Key), kv.Value)
        Next
        Dim zip = Path.Combine(dir, "Fotogramma-win-x64-9.9.9.zip")
        ZipFile.CreateFromDirectory(src, zip)
        Return zip
    End Function

    <Fact>
    Public Sub ReplacesFilesKeepsToolsAndCleansUp()
        Dim work = NewDir(), app = NewDir()
        Try
            Write(Path.Combine(app, "Fotogramma.exe"), "old exe")
            Write(Path.Combine(app, "Lib.dll"), "old lib")
            Write(Path.Combine(app, "tools", "ffmpeg.exe"), "ffmpeg")
            Write(Path.Combine(app, "libvlc", "win-x64", "plugins", "gone.dll"), "stale plugin")
            Write(Path.Combine(app, "libvlc", "win-x64", "libvlc.dll"), "old vlc")
            Dim zip = MakeZip(work, New Dictionary(Of String, String) From {
                {"Fotogramma.exe", "new exe"}, {"Lib.dll", "new lib"}, {"New.dll", "added"},
                {Path.Combine("libvlc", "win-x64", "libvlc.dll"), "new vlc"}, {Path.Combine("tools", "ffmpeg.exe"), "must not replace"}})
            Dim n = AppUpdater.InstallZip(zip, app, "Fotogramma.exe")
            Assert.Equal("new exe", File.ReadAllText(Path.Combine(app, "Fotogramma.exe")))
            Assert.Equal("new lib", File.ReadAllText(Path.Combine(app, "Lib.dll")))
            Assert.Equal("added", File.ReadAllText(Path.Combine(app, "New.dll")))
            Assert.Equal("new vlc", File.ReadAllText(Path.Combine(app, "libvlc", "win-x64", "libvlc.dll")))
            Assert.Equal("ffmpeg", File.ReadAllText(Path.Combine(app, "tools", "ffmpeg.exe")))
            Assert.False(File.Exists(Path.Combine(app, "libvlc", "win-x64", "plugins", "gone.dll")))
            Assert.True(File.Exists(Path.Combine(app, "Fotogramma.exe.old")))
            Assert.False(Directory.Exists(Path.Combine(app, "_update")))
            ' Επόμενη εκκίνηση: τα .old σβήνονται
            AppUpdater.CleanupOldFiles(app)
            Assert.Empty(Directory.EnumerateFiles(app, "*.old", SearchOption.AllDirectories))
            Assert.True(File.Exists(Path.Combine(app, "tools", "ffmpeg.exe")))
        Finally
            Directory.Delete(work, True) : Directory.Delete(app, True)
        End Try
    End Sub

    <Fact>
    Public Sub ZipWithoutExeChangesNothing()
        Dim work = NewDir(), app = NewDir()
        Try
            Write(Path.Combine(app, "Fotogramma.exe"), "old exe")
            Dim zip = MakeZip(work, New Dictionary(Of String, String) From {{"Other.exe", "x"}})
            Assert.Throws(Of InvalidDataException)(Sub() AppUpdater.InstallZip(zip, app, "Fotogramma.exe"))
            Assert.Equal("old exe", File.ReadAllText(Path.Combine(app, "Fotogramma.exe")))
            Assert.False(File.Exists(Path.Combine(app, "Other.exe")))
        Finally
            Directory.Delete(work, True) : Directory.Delete(app, True)
        End Try
    End Sub

    <Fact>
    Public Sub ReleaseUrlsUseZipByExactName()
        Dim r = AppUpdater.FromTagUrl("https://github.com/polemarxos/Fotogramma/releases/tag/2.9.0")
        Assert.Equal("Fotogramma-win-x64-2.9.0.zip", r.ZipName)
        Assert.EndsWith("/releases/download/2.9.0/Fotogramma-win-x64-2.9.0.zip", r.ZipUrl)
    End Sub
End Class
