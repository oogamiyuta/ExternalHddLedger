Imports System.Drawing
Imports System.Windows.Forms

''' <summary>1行入力ダイアログ。キャンセル時はNothingを返す。</summary>
Public Class InputDialog
    Inherits Form

    Private ReadOnly _textBox As New TextBox()

    Private Sub New(title As String, prompt As String, initialValue As String)
        Text = title
        Width = 460
        Height = 170
        FormBorderStyle = FormBorderStyle.FixedDialog
        StartPosition = FormStartPosition.CenterParent
        MaximizeBox = False
        MinimizeBox = False
        Font = New Font("Yu Gothic UI", 9.5F)

        Dim label As New Label With {
            .Text = prompt, .Left = 12, .Top = 12, .Width = 420, .Height = 40}
        _textBox.Left = 12
        _textBox.Top = 56
        _textBox.Width = 420
        _textBox.Text = initialValue
        Dim okButton As New Button With {
            .Text = "OK", .Left = 256, .Top = 92, .Width = 84, .Height = 30,
            .DialogResult = DialogResult.OK}
        Dim cancelButton As New Button With {
            .Text = "キャンセル", .Left = 348, .Top = 92, .Width = 84, .Height = 30,
            .DialogResult = DialogResult.Cancel}
        AcceptButton = okButton
        CancelButton = cancelButton
        Controls.AddRange({label, _textBox, okButton, cancelButton})
    End Sub

    Public Shared Function Prompt(owner As IWin32Window, title As String,
                                promptText As String, initialValue As String) As String
        Using dialog As New InputDialog(title, promptText, initialValue)
            If dialog.ShowDialog(owner) = DialogResult.OK Then
                Return dialog._textBox.Text
            End If
            Return Nothing
        End Using
    End Function
End Class
