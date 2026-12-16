Option Strict On
Imports System.Globalization

Namespace Core

    ''' <summary>Μετατροπές χρόνου για το UI και το ffmpeg.</summary>
    Public Module TimeUtil

        ''' <summary>Μορφή για το ffmpeg: 00:01:02.345 (πάντα με τελεία).</summary>
        Public Function ToFfmpeg(seconds As Double) As String
            If seconds < 0 OrElse Double.IsNaN(seconds) Then seconds = 0
            Return seconds.ToString("0.###", CultureInfo.InvariantCulture)
        End Function

        ''' <summary>Μορφή για εμφάνιση: 1:02:03.4 ή 02:03.4</summary>
        Public Function ToDisplay(seconds As Double, Optional withTenths As Boolean = True) As String
            If seconds < 0 OrElse Double.IsNaN(seconds) OrElse Double.IsInfinity(seconds) Then seconds = 0
            Dim ts = TimeSpan.FromSeconds(seconds)
            Dim tenths = ts.Milliseconds \ 100
            Dim core As String
            If ts.TotalHours >= 1 Then
                core = String.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", CInt(Math.Floor(ts.TotalHours)), ts.Minutes, ts.Seconds)
            Else
                core = String.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", ts.Minutes, ts.Seconds)
            End If
            If withTenths Then core &= "." & tenths.ToString(CultureInfo.InvariantCulture)
            Return core
        End Function

        ''' <summary>Διαβάζει "1:02:03.5", "02:03", "123.5" ή "123,5". Επιστρέφει False αν δεν είναι έγκυρο.</summary>
        Public Function TryParse(text As String, ByRef seconds As Double) As Boolean
            seconds = 0
            If String.IsNullOrWhiteSpace(text) Then Return False
            Dim t = text.Trim().Replace(","c, "."c)
            Dim parts = t.Split(":"c)
            If parts.Length > 3 Then Return False
            Dim total As Double = 0
            For i = 0 To parts.Length - 1
                Dim v As Double
                If Not Double.TryParse(parts(i), NumberStyles.Float, CultureInfo.InvariantCulture, v) OrElse v < 0 Then Return False
                If i < parts.Length - 1 AndAlso v <> Math.Floor(v) Then Return False
                If i > 0 AndAlso v >= 60 Then Return False
                total = total * 60 + v
            Next
            seconds = total
            Return True
        End Function

    End Module

End Namespace
