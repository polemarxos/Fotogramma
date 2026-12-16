Option Strict On
Imports System.Drawing
Imports System.Threading
Imports System.Windows.Forms
Imports Fotogramma.Core

Namespace UI

    ''' <summary>Παράθυρο προόδου για λήψεις (ffmpeg, ενημέρωση εφαρμογής).</summary>
    Public Class ProgressDialog
        Inherits Form

        Private ReadOnly _work As Func(Of Action(Of Double), CancellationToken, Task)
        Private ReadOnly _cts As New CancellationTokenSource()
        Private ReadOnly pb As New ProgressBar With {.Dock = DockStyle.Top, .Height = 20, .Maximum = 1000}
        Private ReadOnly lbl As New Label With {.Dock = DockStyle.Top, .AutoSize = False, .Height = 40, .TextAlign = ContentAlignment.MiddleLeft}
        Public Property ErrorMessage As String = ""

        Public Sub New(title As String, message As String, work As Func(Of Action(Of Double), CancellationToken, Task))
            _work = work
            Text = title
            Icon = AppIcon()
            FormBorderStyle = FormBorderStyle.FixedDialog
            MinimizeBox = False : MaximizeBox = False
            StartPosition = FormStartPosition.CenterParent
            ShowInTaskbar = False
            ClientSize = New Size(440, 130)
            Padding = New Padding(14)
            lbl.Text = message
            Dim cancel = Btn(Loc.L("common.cancel"), Sub() _cts.Cancel())
            Dim bottom As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .FlowDirection = FlowDirection.RightToLeft, .AutoSize = True}
            bottom.Controls.Add(cancel)
            Controls.Add(bottom)
            Controls.Add(pb)
            Controls.Add(lbl)
            CancelButton = cancel
            Theme.Apply(Me)
        End Sub

        Protected Overrides Async Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            Try
                Await _work(Sub(f) BeginInvoke(Sub() pb.Value = CInt(Math.Max(0, Math.Min(1000, f * 1000)))), _cts.Token)
                DialogResult = DialogResult.OK
            Catch ex As OperationCanceledException
                DialogResult = DialogResult.Cancel
            Catch ex As Exception
                ErrorMessage = ex.Message
                DialogResult = DialogResult.Abort
            End Try
        End Sub

        Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
            If DialogResult = DialogResult.None Then
                _cts.Cancel()
                e.Cancel = True
            End If
            MyBase.OnFormClosing(e)
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then _cts.Dispose()
            MyBase.Dispose(disposing)
        End Sub
    End Class

End Namespace
