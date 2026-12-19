Option Strict On
Imports System.Drawing
Imports System.Runtime.InteropServices
Imports System.Windows.Forms

Namespace UI

    ''' <summary>Σκούρο/ανοιχτό θέμα για όλα τα controls.</summary>
    Public Module Theme

        Public Property Dark As Boolean = True

        Public ReadOnly Accent As Color = Color.FromArgb(255, 106, 61)
        Public ReadOnly Accent2 As Color = Color.FromArgb(255, 176, 32)

        ''' <summary>Δευτερεύον χρώμα για τίτλους/«σε εξέλιξη», με αρκετή αντίθεση και στα δύο θέματα.</summary>
        Public ReadOnly Property Highlight As Color
            Get
                Return If(Dark, Accent2, Color.FromArgb(180, 90, 0))
            End Get
        End Property

        Public ReadOnly Property Back As Color
            Get
                Return If(Dark, Color.FromArgb(30, 31, 34), Color.FromArgb(243, 243, 245))
            End Get
        End Property

        Public ReadOnly Property Surface As Color
            Get
                Return If(Dark, Color.FromArgb(43, 45, 49), Color.White)
            End Get
        End Property

        ''' <summary>Φόντο των «καρτών» (ενότητες του Inspector).</summary>
        Public ReadOnly Property Card As Color
            Get
                Return If(Dark, Color.FromArgb(37, 38, 42), Color.White)
            End Get
        End Property

        Private Function InCard(c As Control) As Boolean
            Dim p = c.Parent
            While p IsNot Nothing
                If TypeOf p.Tag Is String AndAlso CStr(p.Tag) = "card" Then Return True
                p = p.Parent
            End While
            Return False
        End Function

        Public ReadOnly Property Surface2 As Color
            Get
                Return If(Dark, Color.FromArgb(56, 58, 64), Color.FromArgb(228, 229, 233))
            End Get
        End Property

        Public ReadOnly Property Fore As Color
            Get
                Return If(Dark, Color.FromArgb(230, 230, 232), Color.FromArgb(28, 28, 30))
            End Get
        End Property

        Public ReadOnly Property Muted As Color
            Get
                Return If(Dark, Color.FromArgb(160, 162, 168), Color.FromArgb(100, 102, 108))
            End Get
        End Property

        Public ReadOnly Property Border As Color
            Get
                Return If(Dark, Color.FromArgb(70, 72, 78), Color.FromArgb(200, 202, 208))
            End Get
        End Property

        Public ReadOnly Property Success As Color
            Get
                Return If(Dark, Color.FromArgb(94, 201, 135), Color.FromArgb(24, 128, 64))
            End Get
        End Property

        Public ReadOnly Property Danger As Color
            Get
                Return If(Dark, Color.FromArgb(240, 100, 100), Color.FromArgb(190, 30, 30))
            End Get
        End Property

        Public Sub Apply(root As Control)
            ApplyOne(root)
            For Each c As Control In root.Controls
                Apply(c)
            Next
        End Sub

        Private Sub ApplyOne(c As Control)
            Select Case True
                Case TypeOf c Is Form
                    c.BackColor = Back : c.ForeColor = Fore
                    DarkTitleBar(DirectCast(c, Form))
                Case TypeOf c Is IconButton
                    c.Invalidate()
                Case TypeOf c Is Button
                    Dim b = DirectCast(c, Button)
                    b.FlatStyle = FlatStyle.Flat
                    b.UseVisualStyleBackColor = False
                    If TypeOf b.Tag Is String AndAlso CStr(b.Tag) = "accent" Then
                        b.BackColor = Accent : b.ForeColor = Color.White
                        b.FlatAppearance.BorderColor = Accent
                    Else
                        b.BackColor = Surface2 : b.ForeColor = Fore
                        b.FlatAppearance.BorderColor = Border
                    End If
                Case TypeOf c Is TextBox, TypeOf c Is NumericUpDown, TypeOf c Is ComboBox, TypeOf c Is ListBox
                    c.BackColor = Surface : c.ForeColor = Fore
                    If TypeOf c Is ComboBox Then
                        Dim cb = DirectCast(c, ComboBox)
                        cb.FlatStyle = FlatStyle.Flat
                        If Dark AndAlso cb.DropDownStyle = ComboBoxStyle.DropDownList AndAlso cb.DrawMode = DrawMode.Normal Then
                            ' Τα DropDownList δεν δέχονται σκούρο φόντο από μόνα τους.
                            ' Η αλλαγή του DrawMode σε έτοιμο παράθυρο το ξαναδημιουργεί και η επιλογή δεν ζωγραφίζεται
                            ' (κενό πεδίο): ξαναβάζουμε την επιλογή χωρίς συμβάντα.
                            Dim idx = cb.SelectedIndex
                            OwnerDraw(cb)
                            If cb.IsHandleCreated AndAlso idx >= 0 Then
                                SendMessage(cb.Handle, CB_SETCURSEL, New IntPtr(idx), IntPtr.Zero)
                                cb.Invalidate()
                            End If
                        End If
                    End If
                    If TypeOf c Is TextBox Then DirectCast(c, TextBox).BorderStyle = BorderStyle.FixedSingle
                    If TypeOf c Is ListBox Then
                        DirectCast(c, ListBox).BorderStyle = BorderStyle.FixedSingle
                        DarkScrollbars(c)
                    End If
                Case TypeOf c Is ListView
                    c.BackColor = Surface : c.ForeColor = Fore
                    DarkScrollbars(c)
                Case TypeOf c Is TreeView
                    c.BackColor = Surface : c.ForeColor = Fore
                    DirectCast(c, TreeView).LineColor = Border
                    DarkScrollbars(c)
                Case TypeOf c Is GroupBox
                    c.BackColor = Back : c.ForeColor = Highlight
                    For Each child As Control In c.Controls
                        ApplyOne(child)
                    Next
                Case TypeOf c Is CheckBox, TypeOf c Is RadioButton
                    c.ForeColor = Fore
                    DirectCast(c, ButtonBase).FlatStyle = FlatStyle.Standard
                Case TypeOf c Is LinkLabel
                    Dim l = DirectCast(c, LinkLabel)
                    l.LinkColor = Highlight : l.ActiveLinkColor = Accent
                Case TypeOf c Is Label
                    If Not (TypeOf c.Tag Is String AndAlso CStr(c.Tag) = "keepcolor") Then c.ForeColor = If(TypeOf c.Tag Is String AndAlso CStr(c.Tag) = "muted", Muted, Fore)
                Case TypeOf c Is ToolStrip
                    Dim ts = DirectCast(c, ToolStrip)
                    ts.Renderer = New DarkRenderer()
                    ts.BackColor = Back : ts.ForeColor = Fore
                    For Each it As ToolStripItem In ts.Items
                        ApplyItem(it)
                    Next
                Case TypeOf c Is TrackBar
                    c.BackColor = If(InCard(c), Card, Back)
                Case TypeOf c Is ProgressBar
                Case TypeOf c Is Panel, TypeOf c Is SplitContainer, TypeOf c Is TableLayoutPanel, TypeOf c Is FlowLayoutPanel, TypeOf c Is UserControl
                    If TypeOf c.Tag Is String AndAlso CStr(c.Tag) = "card" Then
                        c.BackColor = Card : c.ForeColor = Fore
                    ElseIf InCard(c) Then
                        c.BackColor = Card : c.ForeColor = Fore
                    ElseIf Not (TypeOf c.Tag Is String AndAlso CStr(c.Tag) = "keepcolor") Then
                        c.BackColor = Back : c.ForeColor = Fore
                    End If
                    If TypeOf c Is Panel AndAlso DirectCast(c, Panel).AutoScroll Then DarkScrollbars(c)
            End Select
        End Sub

        <Runtime.InteropServices.DllImport("user32.dll")>
        Private Function SendMessage(h As IntPtr, msg As Integer, w As IntPtr, l As IntPtr) As IntPtr
        End Function
        Private Const CB_SETCURSEL As Integer = &H14E

        ''' <summary>Λίστα που ζωγραφίζεται από την εφαρμογή (σκούρο/ανοιχτό θέμα). Καλύτερα πριν δημιουργηθεί το παράθυρό της.</summary>
        Public Sub OwnerDraw(cb As ComboBox)
            If cb.DrawMode <> DrawMode.Normal Then Return
            cb.DrawMode = DrawMode.OwnerDrawFixed
            cb.ItemHeight = Math.Max(cb.ItemHeight, cb.Font.Height + 4)
            AddHandler cb.DrawItem, AddressOf DrawComboItem
        End Sub

        Private Sub DrawComboItem(sender As Object, e As DrawItemEventArgs)
            Dim cb = DirectCast(sender, ComboBox)
            Dim selected = (e.State And DrawItemState.Selected) = DrawItemState.Selected AndAlso (e.State And DrawItemState.ComboBoxEdit) = 0
            Dim bg = If(selected, Surface2, Surface)
            Using b As New SolidBrush(bg)
                e.Graphics.FillRectangle(b, e.Bounds)
            End Using
            If e.Index >= 0 Then
                Dim text = cb.GetItemText(cb.Items(e.Index))
                Dim fg = If(cb.Enabled, Fore, Muted)
                TextRenderer.DrawText(e.Graphics, text, cb.Font, Rectangle.Inflate(e.Bounds, -3, 0), fg,
                                      TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
            End If
            If selected Then
                Using p As New Pen(Accent)
                    e.Graphics.DrawRectangle(p, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1)
                End Using
            End If
        End Sub

        Private Sub ApplyItem(it As ToolStripItem)
            it.ForeColor = Fore
            Dim dd = TryCast(it, ToolStripDropDownItem)
            If dd IsNot Nothing Then
                dd.DropDown.BackColor = Surface
                dd.DropDown.ForeColor = Fore
                dd.DropDown.Renderer = New DarkRenderer()
                For Each sub_ As ToolStripItem In dd.DropDownItems
                    ApplyItem(sub_)
                Next
            End If
        End Sub

        Private Sub DarkScrollbars(c As Control)
            If Not OperatingSystem.IsWindows() Then Return
            Dim apply = Sub()
                            Try
                                SetWindowTheme(c.Handle, If(Dark, "DarkMode_Explorer", "Explorer"), Nothing)
                            Catch
                            End Try
                        End Sub
            If c.IsHandleCreated Then apply() Else AddHandler c.HandleCreated, Sub(s, e) apply()
        End Sub

        Public Sub DarkTitleBar(f As Form)
            If Not OperatingSystem.IsWindows() Then Return
            Dim apply = Sub()
                            Try
                                Dim v = If(Dark, 1, 0)
                                DwmSetWindowAttribute(f.Handle, 20, v, 4)
                            Catch
                            End Try
                        End Sub
            If f.IsHandleCreated Then apply() Else AddHandler f.HandleCreated, Sub(s, e) apply()
        End Sub

        <DllImport("dwmapi.dll")>
        Private Function DwmSetWindowAttribute(hwnd As IntPtr, attr As Integer, ByRef value As Integer, size As Integer) As Integer
        End Function

        <DllImport("uxtheme.dll", CharSet:=CharSet.Unicode)>
        Private Function SetWindowTheme(hwnd As IntPtr, appName As String, idList As String) As Integer
        End Function

        Public Class DarkRenderer
            Inherits ToolStripProfessionalRenderer

            Public Sub New()
                MyBase.New(New DarkColors())
                RoundedEdges = False
            End Sub

            Protected Overrides Sub OnRenderItemText(e As ToolStripItemTextRenderEventArgs)
                Dim chk = TryCast(e.Item, ToolStripButton)
                If chk IsNot Nothing AndAlso chk.Checked Then
                    e.TextColor = Accent
                ElseIf Not e.Item.Enabled Then
                    e.TextColor = Muted
                Else
                    e.TextColor = Fore
                End If
                MyBase.OnRenderItemText(e)
            End Sub

            Protected Overrides Sub OnRenderArrow(e As ToolStripArrowRenderEventArgs)
                e.ArrowColor = Fore
                MyBase.OnRenderArrow(e)
            End Sub
        End Class

        Private Class DarkColors
            Inherits ProfessionalColorTable
            Public Overrides ReadOnly Property ToolStripGradientBegin As Color
                Get
                    Return Back
                End Get
            End Property
            Public Overrides ReadOnly Property ToolStripGradientMiddle As Color
                Get
                    Return Back
                End Get
            End Property
            Public Overrides ReadOnly Property ToolStripGradientEnd As Color
                Get
                    Return Back
                End Get
            End Property
            Public Overrides ReadOnly Property MenuStripGradientBegin As Color
                Get
                    Return Back
                End Get
            End Property
            Public Overrides ReadOnly Property MenuStripGradientEnd As Color
                Get
                    Return Back
                End Get
            End Property
            Public Overrides ReadOnly Property ToolStripDropDownBackground As Color
                Get
                    Return Surface
                End Get
            End Property
            Public Overrides ReadOnly Property ImageMarginGradientBegin As Color
                Get
                    Return Surface
                End Get
            End Property
            Public Overrides ReadOnly Property ImageMarginGradientMiddle As Color
                Get
                    Return Surface
                End Get
            End Property
            Public Overrides ReadOnly Property ImageMarginGradientEnd As Color
                Get
                    Return Surface
                End Get
            End Property
            Public Overrides ReadOnly Property MenuItemSelected As Color
                Get
                    Return Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property MenuItemSelectedGradientBegin As Color
                Get
                    Return Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property MenuItemSelectedGradientEnd As Color
                Get
                    Return Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property MenuItemPressedGradientBegin As Color
                Get
                    Return Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property MenuItemPressedGradientEnd As Color
                Get
                    Return Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property MenuItemBorder As Color
                Get
                    Return Border
                End Get
            End Property
            Public Overrides ReadOnly Property MenuBorder As Color
                Get
                    Return Border
                End Get
            End Property
            Public Overrides ReadOnly Property ButtonSelectedHighlight As Color
                Get
                    Return Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property ButtonSelectedGradientBegin As Color
                Get
                    Return Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property ButtonSelectedGradientEnd As Color
                Get
                    Return Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property ButtonCheckedGradientBegin As Color
                Get
                    Return Surface
                End Get
            End Property
            Public Overrides ReadOnly Property ButtonCheckedGradientEnd As Color
                Get
                    Return Surface
                End Get
            End Property
            Public Overrides ReadOnly Property ButtonPressedGradientBegin As Color
                Get
                    Return Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property ButtonPressedGradientEnd As Color
                Get
                    Return Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property ButtonSelectedBorder As Color
                Get
                    Return Border
                End Get
            End Property
            Public Overrides ReadOnly Property ToolStripBorder As Color
                Get
                    Return Back
                End Get
            End Property
            Public Overrides ReadOnly Property SeparatorDark As Color
                Get
                    Return Border
                End Get
            End Property
            Public Overrides ReadOnly Property SeparatorLight As Color
                Get
                    Return Back
                End Get
            End Property
            Public Overrides ReadOnly Property StatusStripGradientBegin As Color
                Get
                    Return Back
                End Get
            End Property
            Public Overrides ReadOnly Property StatusStripGradientEnd As Color
                Get
                    Return Back
                End Get
            End Property
        End Class

    End Module

End Namespace
