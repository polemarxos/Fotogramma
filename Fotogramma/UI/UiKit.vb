Option Strict On
Imports System.Drawing
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>Μικρές βοηθητικές για τη δημιουργία controls με κώδικα.</summary>
    Public Module UiKit

        Public Function Btn(text As String, handler As EventHandler, Optional accent As Boolean = False, Optional tip As ToolTip = Nothing, Optional tipText As String = "", Optional glyph As String = "") As Button
            Dim b As New IconButton With {.Text = text, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
                                          .Margin = New Padding(3), .Accent = accent, .Glyph = glyph}
            If accent Then b.Tag = "accent"
            If handler IsNot Nothing Then AddHandler b.Click, handler
            If tip IsNot Nothing AndAlso tipText <> "" Then tip.SetToolTip(b, tipText)
            Return b
        End Function

        ''' <summary>Κουμπί μόνο με εικονίδιο (εργαλειοθήκες). Το tooltip δείχνει όνομα και συντόμευση.</summary>
        Public Function IconBtn(glyph As String, tipText As String, handler As EventHandler, tip As ToolTip, Optional size As Single = 16) As IconButton
            Dim b As New IconButton With {.Glyph = glyph, .IconOnly = True, .GlyphSize = size, .Margin = New Padding(1), .Size = New Size(34, 32), .AccessibleName = tipText}
            If handler IsNot Nothing Then AddHandler b.Click, handler
            If tip IsNot Nothing Then tip.SetToolTip(b, tipText)
            Return b
        End Function

        Public Function Lbl(text As String, Optional muted As Boolean = False) As Label
            Dim l As New Label With {.Text = text, .AutoSize = True, .Margin = New Padding(3, 8, 3, 3)}
            If muted Then l.Tag = "muted"
            Return l
        End Function

        Public Function Num(min As Decimal, max As Decimal, value As Decimal, Optional decimals As Integer = 0, Optional width As Integer = 80) As NumericUpDown
            Dim n As New NumericUpDown With {.Minimum = min, .Maximum = max, .DecimalPlaces = decimals, .Width = width, .Margin = New Padding(3, 4, 3, 3)}
            n.Value = Math.Max(min, Math.Min(max, value))
            If decimals > 0 Then n.Increment = CDec(Math.Pow(10, -decimals))
            Return n
        End Function

        Public Function Combo(Optional width As Integer = 220) As ComboBox
            Dim cb As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = width, .Margin = New Padding(3, 4, 3, 3)}
            Theme.OwnerDraw(cb)   ' από την αρχή, ώστε να μη χρειαστεί αλλαγή μετά (έδειχνε κενό πεδίο)
            ' Η λίστα ανοίγει όσο φαρδιά χρειάζεται για τα πλήρη ονόματα (π.χ. μεγάλα ονόματα αρχείων υποτίτλων),
            ' και η επιλογή που δεν χωρά φαίνεται ολόκληρη σε tooltip.
            AddHandler cb.DropDown, Sub() FitDropDown(cb)
            AddHandler cb.MouseEnter, Sub() ShowFullText(cb)
            AddHandler cb.SelectedIndexChanged, Sub() ShowFullText(cb)
            Return cb
        End Function

        Private ReadOnly _comboTip As New ToolTip()

        Public Sub FitDropDown(cb As ComboBox)
            Dim w = cb.Width
            For Each it In cb.Items
                w = Math.Max(w, TextRenderer.MeasureText(cb.GetItemText(it), cb.Font).Width + 24)
            Next
            Dim scr = Screen.FromControl(cb).WorkingArea
            Dim left = cb.PointToScreen(Drawing.Point.Empty).X
            cb.DropDownWidth = Math.Max(cb.Width, Math.Min(w, scr.Right - left - 8))
        End Sub

        Private Sub ShowFullText(cb As ComboBox)
            Dim t = cb.Text
            Dim fits = TextRenderer.MeasureText(t, cb.Font).Width + 24 <= cb.Width
            _comboTip.SetToolTip(cb, If(fits, Nothing, t))
        End Sub

        Public Function Flow(ParamArray controls As Control()) As FlowLayoutPanel
            Dim f As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = True,
                                               .Margin = New Padding(0), .Padding = New Padding(0), .Dock = DockStyle.Fill}
            f.Controls.AddRange(controls)
            Return f
        End Function

        Public Function Group(title As String, content As Control) As SectionPanel
            Return New SectionPanel(title, content) With {.Dock = DockStyle.Top}
        End Function

        ''' <summary>Πίνακας δύο στηλών (ετικέτα | control).</summary>
        Public Function Grid() As TableLayoutPanel
            Dim t As New TableLayoutPanel With {.ColumnCount = 2, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Dock = DockStyle.Fill}
            t.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
            t.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
            Return t
        End Function

        Public Sub AddRow(t As TableLayoutPanel, label As String, c As Control)
            Dim r = t.RowCount
            t.RowCount += 1
            t.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            If label IsNot Nothing Then
                t.Controls.Add(Lbl(label), 0, r)
                t.Controls.Add(c, 1, r)
            Else
                t.Controls.Add(c, 0, r)
                t.SetColumnSpan(c, 2)
            End If
        End Sub

        Public Function AppIcon() As Icon
            Try
                Dim ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath)
                Return ico
            Catch
                Return Nothing
            End Try
        End Function

        ''' <summary>Τίτλος για κάθε hardware επιλογή.</summary>
        Public Function HardwareText(h As HardwareKind) As String
            Select Case h
                Case HardwareKind.Auto : Return Loc.L("hw.auto")
                Case HardwareKind.Cpu : Return Loc.L("hw.cpu")
                Case HardwareKind.Nvidia : Return "NVIDIA (NVENC)"
                Case HardwareKind.Amd : Return "AMD (AMF)"
                Case HardwareKind.Intel : Return "Intel (Quick Sync)"
            End Select
            Return h.ToString()
        End Function

        ''' <summary>Αντικείμενο για ComboBox με κείμενο και τιμή.</summary>
        Public Class Item(Of T)
            Public Property Text As String
            Public Property Value As T
            Public Sub New(text As String, value As T)
                Me.Text = text : Me.Value = value
            End Sub
            Public Overrides Function ToString() As String
                Return Text
            End Function
        End Class

        Public Function SelectedValue(Of T)(cb As ComboBox, def As T) As T
            Dim it = TryCast(cb.SelectedItem, Item(Of T))
            Return If(it Is Nothing, def, it.Value)
        End Function

        Public Sub SelectValue(Of T)(cb As ComboBox, value As T)
            For i = 0 To cb.Items.Count - 1
                Dim it = TryCast(cb.Items(i), Item(Of T))
                If it IsNot Nothing AndAlso EqualityComparer(Of T).Default.Equals(it.Value, value) Then
                    cb.SelectedIndex = i
                    Return
                End If
            Next
            If cb.Items.Count > 0 AndAlso cb.SelectedIndex < 0 Then cb.SelectedIndex = 0
        End Sub

    End Module

End Namespace
