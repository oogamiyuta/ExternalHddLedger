Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' 無料版の有料機能ボタン。実処理は持たず、有料版の案内だけを表示する。
''' 有料版ではこのファイルの代わりに有料版側の MainForm.Pro.vb が使われる。
''' </summary>
Partial Public Class MainForm

    Private Sub OnCrossDuplicates(sender As Object, e As EventArgs)
        ShowProGuide("複数HDD横断の重複検出と容量回収候補の提示")
    End Sub

    Private Sub OnCopyQueue(sender As Object, e As EventArgs)
        ShowProGuide("未接続HDDからのコピー予約キュー")
    End Sub

    Private Sub OnPrintLabels(sender As Object, e As EventArgs)
        ShowProGuide("ラベル印刷")
    End Sub

    Private Sub OnDiscordSettings(sender As Object, e As EventArgs)
        ShowProGuide("Discord通知")
    End Sub

    Private Sub ShowProGuide(featureName As String)
        MessageBox.Show(
            EditionGate.ProOnlyMessage(featureName) & vbLf &
            "有料版(980円)では、台数無制限・横断重複と容量回収候補・コピー予約・" &
            "ラベル印刷・Discord通知が使えます。",
            "有料版の機能", MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub

    ''' <summary>無料版ではDiscord通知を行わない。</summary>
    Private Function NotifyIndexCompleteAsync(result As ServiceResult) As Task
        Return Task.CompletedTask
    End Function

    ''' <summary>無料版ではコピー予約の自動実行を行わない。</summary>
    Private Function AfterDriveConnectedAsync(result As ServiceResult) As Task
        Return Task.CompletedTask
    End Function

    ''' <summary>無料版では起動時のコピー予約確認を行わない。</summary>
    Private Function CheckCopyQueueOnStartupAsync() As Task
        Return Task.CompletedTask
    End Function
End Class
