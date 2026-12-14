Imports System.IO

''' <summary>索引したファイル1件。ドライブ未接続でも検索できるよう台帳側に保持する。</summary>
Public Class FileEntry
    ''' <summary>索引ルートからの相対パス。</summary>
    Public Property RelativePath As String = ""
    Public Property Name As String = ""
    Public Property Size As Long
    Public Property LastWriteTimeUtc As DateTime
    ''' <summary>表記ゆれ検索用の正規化済み名前。保存時に一緒に入れる。</summary>
    Public Property NormalizedName As String = ""
    ''' <summary>表記ゆれ検索用の正規化済み相対パス。</summary>
    Public Property NormalizedPath As String = ""
End Class

''' <summary>台帳に登録したドライブ(NASフォルダ含む)1台分。</summary>
Public Class DriveRecord
    Public Property Id As String = Guid.NewGuid().ToString("N")
    ''' <summary>物理ラベル名(棚・ケース番号等)。ユーザーが付ける。</summary>
    Public Property PhysicalLabel As String = ""
    ''' <summary>ボリュームシリアル(16進文字列)。取得できない場合は空。</summary>
    Public Property VolumeSerial As String = ""
    ''' <summary>ボリュームラベル。取得できない場合は空。</summary>
    Public Property VolumeLabel As String = ""
    ''' <summary>最後に確認した索引ルート(E:\ や \\nas\share 等)。ドライブ文字が変わったら追従更新する。</summary>
    Public Property LastKnownRootPath As String = ""
    Public Property TotalBytes As Long
    Public Property FreeBytes As Long
    Public Property LastIndexedAt As DateTime?
    Public Property Entries As New List(Of FileEntry)

    ''' <summary>いま索引ルートにアクセスできるか(接続中か)。</summary>
    Public Function IsConnected() As Boolean
        If String.IsNullOrWhiteSpace(LastKnownRootPath) Then Return False
        Try
            Return Directory.Exists(LastKnownRootPath)
        Catch
            Return False
        End Try
    End Function

    Public Function DisplayName() As String
        If Not String.IsNullOrWhiteSpace(PhysicalLabel) Then Return PhysicalLabel
        If Not String.IsNullOrWhiteSpace(VolumeLabel) Then Return VolumeLabel
        Return LastKnownRootPath
    End Function
End Class

''' <summary>台帳全体。JSONでローカル保存する。</summary>
Public Class LedgerData
    Public Property Version As Integer = 1
    Public Property Drives As New List(Of DriveRecord)
End Class

''' <summary>アプリ設定。台帳とは別ファイルに保存する(Webhook URLを含むため)。</summary>
Public Class AppSettings
    Public Property DiscordWebhookUrl As String = ""
    ''' <summary>索引完了時にDiscordへ通知するか(有料版で使用)。</summary>
    Public Property NotifyOnIndexComplete As Boolean = False
End Class

''' <summary>検索結果1件。</summary>
Public Class SearchHit
    Public Property Drive As DriveRecord
    Public Property Entry As FileEntry
    Public Property IsConnected As Boolean

    ''' <summary>接続中なら開けるフルパス、未接続なら最後に確認したパス。</summary>
    Public Function FullPath() As String
        Return Path.Combine(Drive.LastKnownRootPath, Entry.RelativePath)
    End Function
End Class

''' <summary>重複候補グループ(同じ正規化名+同じサイズが複数あるもの)。</summary>
Public Class DuplicateGroup
    Public Property NormalizedName As String = ""
    Public Property Size As Long
    Public Property Hits As New List(Of SearchHit)
End Class

''' <summary>索引実行の結果統計。</summary>
Public Class IndexResult
    Public Property TotalFiles As Integer
    Public Property Added As Integer
    Public Property Updated As Integer
    Public Property Removed As Integer
    Public Property Unchanged As Integer
    Public Property Skipped As Integer
    Public Property WasDifferential As Boolean
End Class
