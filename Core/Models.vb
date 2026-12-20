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
    ''' <summary>ボリュームGUID(\\?\Volume{...}\ 形式)。ドライブ文字が変わっても
    ''' 同じボリュームと判定して開けるよう保存する。取得できない場合は空。</summary>
    Public Property VolumeGuid As String = ""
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

''' <summary>重複候補グループ(同じ正規化名+同じサイズが複数あるもの)。無料版でも一覧できる。</summary>
Public Class DuplicateGroup
    Public Property NormalizedName As String = ""
    Public Property Size As Long
    Public Property Hits As New List(Of SearchHit)

    ''' <summary>表示用の代表ファイル名(先頭ヒットの実ファイル名)。</summary>
    Public Function DisplayName() As String
        If Hits.Count = 0 Then Return NormalizedName
        Return Hits(0).Entry.Name
    End Function

    ''' <summary>このグループがまたがるドライブ台数。</summary>
    Public Function DriveCount() As Integer
        Return Hits.Select(Function(h) h.Drive.Id).Distinct().Count()
    End Function
End Class

''' <summary>
''' HDD比較での判定。同じ正規化名+同じサイズのファイルが
''' 1台のドライブにだけあるか、複数台にまたがるかで分ける。
''' 複数台にあるものは同名・同サイズの「候補」で、内容の一致は確認していない
''' (ハッシュによる確定は有料版の機能で、無料版では行わない)。
''' </summary>
Public Enum DriveComparisonKind
    ''' <summary>このドライブにだけ存在する(他ドライブに同名・同サイズなし)。</summary>
    OnlyOnOneDrive
    ''' <summary>複数台に同名・同サイズがある重複候補(内容一致は未確認)。</summary>
    DuplicateCandidate
End Enum

''' <summary>HDD比較の結果1件(ファイル1件とその判定)。</summary>
Public Class DriveComparisonHit
    Public Property Hit As SearchHit
    Public Property Kind As DriveComparisonKind
    ''' <summary>同じ正規化名+同じサイズが存在するドライブ台数。</summary>
    Public Property DriveCount As Integer
    ''' <summary>同じ正規化名+同じサイズのファイル総数(同一ドライブ内の複数件を含む)。</summary>
    Public Property CopyCount As Integer

    ''' <summary>判定の表示文。重複は「候補」と明記する。</summary>
    Public Function Label() As String
        If Kind = DriveComparisonKind.DuplicateCandidate Then
            Return $"重複候補({DriveCount}台)"
        End If
        If CopyCount > 1 Then Return $"1台だけ(同一ドライブ内{CopyCount}件)"
        Return "1台だけ"
    End Function
End Class

''' <summary>HDD比較のドライブ別集計(件数と容量)。</summary>
Public Class DriveComparisonSummary
    Public Property Drive As DriveRecord
    Public Property TotalCount As Integer
    Public Property TotalBytes As Long
    ''' <summary>1台だけにあるファイルの件数と容量。</summary>
    Public Property OnlyCount As Integer
    Public Property OnlyBytes As Long
    ''' <summary>重複候補(同名・同サイズ、内容一致は未確認)の件数と容量。</summary>
    Public Property DuplicateCandidateCount As Integer
    Public Property DuplicateCandidateBytes As Long
End Class

''' <summary>HDD比較の結果全体(色分け表示用の一覧とドライブ別集計)。</summary>
Public Class DriveComparisonResult
    Public Property Hits As New List(Of DriveComparisonHit)
    Public Property Summaries As New List(Of DriveComparisonSummary)

    Public Function OnlyCount() As Integer
        Return Hits.Where(Function(h) h.Kind = DriveComparisonKind.OnlyOnOneDrive).Count()
    End Function

    Public Function DuplicateCandidateCount() As Integer
        Return Hits.Where(Function(h) h.Kind = DriveComparisonKind.DuplicateCandidate).Count()
    End Function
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
    Public Property Cancelled As Boolean
    ''' <summary>スキップしたファイル/フォルダと理由のログ(上限件数まで)。</summary>
    Public Property SkipLog As New List(Of String)
End Class

''' <summary>索引の進捗通知。</summary>
Public Class IndexProgress
    ''' <summary>ここまでに走査したファイル数。</summary>
    Public Property Scanned As Integer
    Public Property Skipped As Integer
    ''' <summary>いま走査中の相対パス(表示用)。</summary>
    Public Property CurrentPath As String = ""
End Class

''' <summary>
''' 絞り込み検索の条件。名前(表記ゆれ対応)に加えて
''' 拡張子・サイズ・更新日・ドライブで絞り込める。空の条件は無条件。
''' </summary>
Public Class SearchFilter
    Public Property Query As String = ""
    ''' <summary>拡張子の一覧(ドット有無・大小文字は問わない)。例: zip, .mp4</summary>
    Public Property Extensions As New List(Of String)
    Public Property MinSizeBytes As Long?
    Public Property MaxSizeBytes As Long?
    ''' <summary>更新日時(UTC)の下限・上限。両端を含む。</summary>
    Public Property ModifiedFromUtc As DateTime?
    Public Property ModifiedToUtc As DateTime?
    ''' <summary>対象ドライブのId。空なら全ドライブ。</summary>
    Public Property DriveId As String = ""
    Public Property MaxResults As Integer = 1000

    ''' <summary>名前以外の絞り込み条件が1つでもあるか(名前空欄でも検索できるか)。</summary>
    Public Function HasFilterCondition() As Boolean
        Return Extensions.Count > 0 OrElse MinSizeBytes.HasValue OrElse
               MaxSizeBytes.HasValue OrElse ModifiedFromUtc.HasValue OrElse
               ModifiedToUtc.HasValue OrElse Not String.IsNullOrEmpty(DriveId)
    End Function

    ''' <summary>
    ''' MB表記のサイズ入力をバイトへ変換する。
    ''' 空欄は未指定として True、数値でない・負・大きすぎる値は False。
    ''' </summary>
    Public Shared Function TryParseMegabytes(text As String,
                                             ByRef bytes As Long?) As Boolean
        bytes = Nothing
        If String.IsNullOrWhiteSpace(text) Then Return True
        Dim mb As Double
        If Not Double.TryParse(text.Trim(), mb) OrElse mb < 0 OrElse
           Double.IsNaN(mb) OrElse Double.IsInfinity(mb) Then Return False
        Dim value = mb * 1024 * 1024
        If value > Long.MaxValue Then Return False
        bytes = CLng(value)
        Return True
    End Function

    ''' <summary>拡張子文字列("zip, .mp4;txt"等)を一覧へ分解する。</summary>
    Public Shared Function ParseExtensions(text As String) As List(Of String)
        Dim result As New List(Of String)
        If String.IsNullOrWhiteSpace(text) Then Return result
        For Each part In text.Split({","c, ";"c, "、"c, " "c, "　"c},
                                    StringSplitOptions.RemoveEmptyEntries)
            Dim ext = part.Trim().TrimStart("."c).ToLowerInvariant()
            If ext.Length > 0 AndAlso Not result.Contains(ext) Then result.Add(ext)
        Next
        Return result
    End Function
End Class
