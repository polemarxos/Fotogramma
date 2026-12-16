Option Strict On
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>Γραμμή χρόνου με θέση αναπαραγωγής και σημάδια Αρχής/Τέλους (In/Out).</summary>
    Public Class TimelineBar
        Inherits Control

        Private _duration As Double
        Private _position As Double
        Private _in As Double
        Private _out As Double
        Private _dragging As Boolean

        ''' <summary>Ο χρήστης ζήτησε μετακίνηση (σε δευτερόλεπτα).</summary>
        Public Event Seek As EventHandler(Of Double)

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.UserPaint Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
            Height = 44
            Cursor = Cursors.Hand
            TabStop = True
        End Sub

        Public Property Duration As Double
            Get
                Return _duration
            End Get
            Set(value As Double)
                _duration = Math.Max(0, value)
                Invalidate()
            End Set
        End Property

        Public Property Position As Double
            Get
                Return _position
            End Get
            Set(value As Double)
                If Math.Abs(value - _position) < 0.01 Then Return
                _position = Math.Max(0, value)
                Invalidate()
            End Set
        End Property

        Public Sub SetRange(inPoint As Double, outPoint As Double)
            _in = inPoint : _out = outPoint
            Invalidate()
        End Sub

        Private ReadOnly Property TrackRect As Rectangle
            Get
                Return New Rectangle(8, 16, Math.Max(1, Width - 16), Math.Max(4, Height - 26))
            End Get
        End Property

        Private Function XOf(t As Double) As Integer
            Dim r = TrackRect
            If _duration <= 0 Then Return r.Left
            Return r.Left + CInt(Math.Round(r.Width * Math.Max(0, Math.Min(1, t / _duration))))
        End Function

        Private Function TimeOf(x As Integer) As Double
            Dim r = TrackRect
            If _duration <= 0 Then Return 0
            Return Math.Max(0, Math.Min(_duration, (x - r.Left) / CDbl(r.Width) * _duration))
        End Function

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.Clear(Theme.Back)
            Dim r = TrackRect
            Using b As New SolidBrush(Theme.Surface2)
                g.FillRectangle(b, r)
            End Using
            If _duration > 0 Then
                Dim outT = If(_out > 0, _out, _duration)
                Dim x1 = XOf(_in), x2 = XOf(outT)
                Using b As New SolidBrush(Color.FromArgb(110, Theme.Highlight))
                    g.FillRectangle(b, x1, r.Top, Math.Max(1, x2 - x1), r.Height)
                End Using
                Using p As New Pen(Theme.Highlight, 2)
                    g.DrawLine(p, x1, r.Top - 4, x1, r.Bottom + 4)
                    g.DrawLine(p, x2, r.Top - 4, x2, r.Bottom + 4)
                End Using
                ' Σημάδια ανά διάστημα
                Dim stepSec = NiceStep(_duration, r.Width)
                Using p As New Pen(Theme.Border), f As New Font(Font.FontFamily, 7.5F), tb As New SolidBrush(Theme.Muted)
                    Dim t = 0.0
                    While t <= _duration + 0.001
                        Dim x = XOf(t)
                        g.DrawLine(p, x, r.Bottom, x, r.Bottom + 4)
                        If x < r.Right - 20 Then g.DrawString(TimeUtil.ToDisplay(t, False), f, tb, x + 2, r.Bottom + 1)
                        t += stepSec
                    End While
                End Using
                Dim px = XOf(_position)
                Using p As New Pen(Theme.Accent, 2)
                    g.DrawLine(p, px, 2, px, r.Bottom)
                End Using
                Using b As New SolidBrush(Theme.Accent)
                    g.FillPolygon(b, {New Point(px - 6, 2), New Point(px + 6, 2), New Point(px, 12)})
                End Using
            End If
            If Focused Then ControlPaint.DrawFocusRectangle(g, ClientRectangle)
        End Sub

        Private Shared Function NiceStep(duration As Double, width As Integer) As Double
            Dim maxTicks = Math.Max(2, width \ 70)
            For Each s In {1.0, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200}
                If duration / s <= maxTicks Then Return s
            Next
            Return 14400
        End Function

        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            MyBase.OnMouseDown(e)
            Focus()
            If e.Button = MouseButtons.Left AndAlso _duration > 0 Then
                _dragging = True
                _position = TimeOf(e.X) : Invalidate()
                RaiseEvent Seek(Me, _position)
            End If
        End Sub

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            MyBase.OnMouseMove(e)
            If _dragging Then
                _position = TimeOf(e.X) : Invalidate()
                RaiseEvent Seek(Me, _position)
            End If
        End Sub

        Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
            MyBase.OnMouseUp(e)
            _dragging = False
        End Sub

        Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
            If keyData = Keys.Left OrElse keyData = Keys.Right Then Return True
            Return MyBase.IsInputKey(keyData)
        End Function

        Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
            MyBase.OnKeyDown(e)
            If _duration <= 0 Then Return
            Dim stepSec = If(e.Shift, 10.0, 1.0)
            If e.KeyCode = Keys.Left Then
                RaiseEvent Seek(Me, Math.Max(0, _position - stepSec)) : e.Handled = True
            ElseIf e.KeyCode = Keys.Right Then
                RaiseEvent Seek(Me, Math.Min(_duration, _position + stepSec)) : e.Handled = True
            End If
        End Sub

        Protected Overrides Sub OnGotFocus(e As EventArgs)
            MyBase.OnGotFocus(e) : Invalidate()
        End Sub

        Protected Overrides Sub OnLostFocus(e As EventArgs)
            MyBase.OnLostFocus(e) : Invalidate()
        End Sub
    End Class

End Namespace
