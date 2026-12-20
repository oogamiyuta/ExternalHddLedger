Imports System.IO
Imports System.Threading

''' <summary>台帳操作の結果。失敗理由は日本語メッセージで返す。</summary>
Public Class ServiceResult
    Public Property Success As Boolean
    Public Property Message As String = ""
    Public Property Drive As DriveRecord
    Public Property Index As IndexResult

    Public Shared Function Ok(message As String,
                              Optional drive As DriveRecord = Nothing,
                              Optional index As IndexResult = Nothing) As ServiceResult
        Return New ServiceResult With {
            .Success = True, .Message = message, .Drive = drive, .Index = index}
    End Function

    Public Shared Function Fail(message As String) As ServiceResult
        Return New ServiceResult With {.Success = False, .Message = message}
    End Function
End Class

''' <summary>
''' 台帳への登録・再索引・横断検索・重複候補一覧・HDD比較(色分け・ドライブ別集計)。
''' 無料版/有料版の制限はここで判定する(UIだけに頼らない)。
''' 横断重複の容量回収提示とコピー予約(有料版)は有料版側のコードにある。
''' </summary>
Partial Public Class LedgerService

    Public Property Data As LedgerData

    Public Sub New(data As LedgerData)
        Me.Data = If(data, New LedgerData())
    End Sub

    ''' <summary>
    ''' フォルダを台帳へ登録して索引する。
    ''' 同じボリューム(GUID/シリアル)が登録済みなら新規追加せず、
    ''' ドライブ文字の追従と増分再スキャンを行う。
    ''' 無料版で3台を超える新規登録は拒否する。
    ''' キャンセル時は前回索引を残し、新規登録分は台帳へ残さない。
    ''' </summary>
    Public Function AddOrRefreshDrive(rootPath As String, physicalLabel As String,
                                      Optional progress As Action(Of IndexProgress) = Nothing,
                                      Optional cancellationToken As CancellationToken = Nothing) As ServiceResult
        If String.IsNullOrWhiteSpace(rootPath) OrElse Not Directory.Exists(rootPath) Then
            Return ServiceResult.Fail($"フォルダが見つかりません: {rootPath}")
        End If

        Dim volume = VolumeIdentity.TryGetVolumeInfo(rootPath)
        Dim existing = VolumeIdentity.FindMatchingDrive(
            Data.Drives, volume.Serial, rootPath, volume.Guid)
        Dim isNew = existing Is Nothing

        If isNew Then
            If Not EditionGate.CanAddDrive(Data.Drives.Count) Then
                Return ServiceResult.Fail(
                    $"無料版で索引できるのは{EditionGate.FreeMaxDrives}台までです。有料版(980円)では台数無制限になります。")
            End If
            existing = New DriveRecord()
            Data.Drives.Add(existing)
        End If

        Dim letterChanged = Not String.Equals(existing.LastKnownRootPath, rootPath,
                                              StringComparison.OrdinalIgnoreCase) AndAlso
                            Not String.IsNullOrEmpty(existing.LastKnownRootPath)

        If Not String.IsNullOrWhiteSpace(physicalLabel) Then
            existing.PhysicalLabel = physicalLabel.Trim()
        End If
        If Not String.IsNullOrEmpty(volume.Serial) Then existing.VolumeSerial = volume.Serial
        If Not String.IsNullOrEmpty(volume.Label) Then existing.VolumeLabel = volume.Label
        If Not String.IsNullOrEmpty(volume.Guid) Then existing.VolumeGuid = volume.Guid
        existing.LastKnownRootPath = rootPath

        Dim capacity = VolumeIdentity.TryGetCapacity(rootPath)
        If capacity.Total > 0 Then
            existing.TotalBytes = capacity.Total
            existing.FreeBytes = capacity.Free
        End If

        Try
            Dim indexResult = RunIndex(existing, progress, cancellationToken)
            Dim message = If(letterChanged,
                             $"ドライブ文字の変更を追従しました({rootPath})。{DescribeIndex(indexResult)}",
                             $"索引しました: {existing.DisplayName()} / {DescribeIndex(indexResult)}")
            Return ServiceResult.Ok(message, existing, indexResult)
        Catch ex As OperationCanceledException
            If isNew Then Data.Drives.Remove(existing)
            Return ServiceResult.Fail(
                "索引をキャンセルしました。前回の索引はそのまま残っています。")
        End Try
    End Function

    ''' <summary>登録済みドライブを増分再スキャンする。未接続なら失敗を返す(台帳は消さない)。</summary>
    Public Function RefreshDrive(drive As DriveRecord,
                                 Optional progress As Action(Of IndexProgress) = Nothing,
                                 Optional cancellationToken As CancellationToken = Nothing) As ServiceResult
        If drive Is Nothing Then Return ServiceResult.Fail("ドライブが選択されていません。")
        If Not drive.IsConnected() Then
            ' ドライブ文字が変わっているだけなら識別子で探し直す
            Dim resolved = VolumeIdentity.TryResolveRoot(drive)
            If resolved IsNot Nothing Then drive.LastKnownRootPath = resolved
        End If
        If Not drive.IsConnected() Then
            Return ServiceResult.Fail(
                $"{drive.DisplayName()} は未接続のため再索引できません。台帳の索引はそのまま残ります。")
        End If
        Dim volume = VolumeIdentity.TryGetVolumeInfo(drive.LastKnownRootPath)
        If Not String.IsNullOrEmpty(volume.Serial) Then drive.VolumeSerial = volume.Serial
        If Not String.IsNullOrEmpty(volume.Label) Then drive.VolumeLabel = volume.Label
        If Not String.IsNullOrEmpty(volume.Guid) Then drive.VolumeGuid = volume.Guid
        Dim capacity = VolumeIdentity.TryGetCapacity(drive.LastKnownRootPath)
        If capacity.Total > 0 Then
            drive.TotalBytes = capacity.Total
            drive.FreeBytes = capacity.Free
        End If
        Try
            Dim indexResult = RunIndex(drive, progress, cancellationToken)
            Return ServiceResult.Ok(
                $"再索引しました: {drive.DisplayName()} / {DescribeIndex(indexResult)}",
                drive, indexResult)
        Catch ex As OperationCanceledException
            Return ServiceResult.Fail(
                "再索引をキャンセルしました。前回の索引はそのまま残っています。")
        End Try
    End Function

    ''' <summary>索引結果の要約文(差分件数とスキップ件数を含む)。</summary>
    Public Shared Function DescribeIndex(result As IndexResult) As String
        If result Is Nothing Then Return ""
        Dim text = $"索引 {result.TotalFiles:N0}件"
        If result.WasDifferential Then
            text &= $"(追加{result.Added} / 更新{result.Updated} / " &
                    $"削除{result.Removed} / 不変{result.Unchanged})"
        End If
        If result.Skipped > 0 Then text &= $"、スキップ{result.Skipped}件"
        Return text & "。"
    End Function

    ''' <summary>
    ''' 索引実行。前回索引があれば差分だけ更新する増分再スキャン、
    ''' 無ければフル走査。無料版・有料版共通。
    ''' </summary>
    Private Function RunIndex(drive As DriveRecord,
                              progress As Action(Of IndexProgress),
                              cancellationToken As CancellationToken) As IndexResult
        Dim scanned As (Entries As List(Of FileEntry), Result As IndexResult)
        If drive.Entries.Count > 0 Then
            scanned = Indexer.ScanIncremental(
                drive.LastKnownRootPath, drive.Entries, progress, cancellationToken)
        Else
            scanned = Indexer.Scan(drive.LastKnownRootPath, progress, cancellationToken)
        End If
        drive.Entries = scanned.Entries
        drive.LastIndexedAt = DateTime.Now
        Return scanned.Result
    End Function

    Public Function RemoveDrive(drive As DriveRecord) As ServiceResult
        If drive Is Nothing OrElse Not Data.Drives.Remove(drive) Then
            Return ServiceResult.Fail("削除対象が見つかりません。")
        End If
        Return ServiceResult.Ok($"台帳から削除しました: {drive.DisplayName()}")
    End Function

    ''' <summary>
    ''' 保存済みボリューム識別子で、ドライブ文字が変わったドライブを探し直して
    ''' ルートパスを追従更新する。更新した台数を返す。
    ''' </summary>
    Public Function RefreshConnections() As Integer
        Dim changed = 0
        For Each drive In Data.Drives
            If drive.IsConnected() Then Continue For
            Dim resolved = VolumeIdentity.TryResolveRoot(drive)
            If resolved IsNot Nothing AndAlso
               Not String.Equals(resolved, drive.LastKnownRootPath,
                                 StringComparison.OrdinalIgnoreCase) Then
                drive.LastKnownRootPath = resolved
                changed += 1
            End If
        Next
        Return changed
    End Function

    ''' <summary>
    ''' 全ドライブ横断の名前検索。未接続ドライブの索引も対象になる。
    ''' 検索語とファイル名の両方を正規化して部分一致で探す(表記ゆれ対応)。
    ''' </summary>
    Public Function Search(query As String, Optional maxResults As Integer = 1000) As List(Of SearchHit)
        Return Search(New SearchFilter With {.Query = If(query, ""), .MaxResults = maxResults})
    End Function

    ''' <summary>
    ''' 絞り込み検索。名前(表記ゆれ対応)に加えて拡張子・サイズ・更新日・
    ''' ドライブで絞り込める。名前が空でも絞り込み条件があれば検索できる。
    ''' </summary>
    Public Function Search(filter As SearchFilter) As List(Of SearchHit)
        Dim hits As New List(Of SearchHit)
        If filter Is Nothing Then Return hits
        Dim normalizedQuery = JapaneseNormalize.Normalize(filter.Query)
        If normalizedQuery.Length = 0 AndAlso Not filter.HasFilterCondition() Then
            Return hits
        End If
        Dim extensions As New HashSet(Of String)(
            filter.Extensions.Select(
                Function(e) e.Trim().TrimStart("."c).ToLowerInvariant()).
                Where(Function(e) e.Length > 0))
        Dim maxResults = If(filter.MaxResults > 0, filter.MaxResults, 1000)

        For Each drive In Data.Drives
            If Not String.IsNullOrEmpty(filter.DriveId) AndAlso
               drive.Id <> filter.DriveId Then Continue For
            Dim connected = drive.IsConnected()
            For Each entry In drive.Entries
                If normalizedQuery.Length > 0 AndAlso
                   Not entry.NormalizedName.Contains(normalizedQuery) AndAlso
                   Not entry.NormalizedPath.Contains(normalizedQuery) Then Continue For
                If extensions.Count > 0 Then
                    Dim ext = Path.GetExtension(entry.Name).
                        TrimStart("."c).ToLowerInvariant()
                    If Not extensions.Contains(ext) Then Continue For
                End If
                If filter.MinSizeBytes.HasValue AndAlso
                   entry.Size < filter.MinSizeBytes.Value Then Continue For
                If filter.MaxSizeBytes.HasValue AndAlso
                   entry.Size > filter.MaxSizeBytes.Value Then Continue For
                If filter.ModifiedFromUtc.HasValue AndAlso
                   entry.LastWriteTimeUtc < filter.ModifiedFromUtc.Value Then Continue For
                If filter.ModifiedToUtc.HasValue AndAlso
                   entry.LastWriteTimeUtc > filter.ModifiedToUtc.Value Then Continue For
                hits.Add(New SearchHit With {
                    .Drive = drive, .Entry = entry, .IsConnected = connected})
                If hits.Count >= maxResults Then Return hits
            Next
        Next
        Return hits
    End Function

    ''' <summary>
    ''' 重複候補(同名・同サイズ)一覧。複数HDD間・同一HDD内を問わず、
    ''' 同じ正規化名+同じサイズが複数あるグループを返す。無料版でも使える。
    ''' 削除はしない。一覧化だけ。
    ''' </summary>
    Public Function FindDuplicateCandidates() As List(Of DuplicateGroup)
        Dim byKey As New Dictionary(Of String, DuplicateGroup)
        For Each drive In Data.Drives
            Dim connected = drive.IsConnected()
            For Each entry In drive.Entries
                If entry.Size <= 0 Then Continue For
                Dim key = entry.NormalizedName & "|" & entry.Size.ToString()
                Dim group As DuplicateGroup = Nothing
                If Not byKey.TryGetValue(key, group) Then
                    group = New DuplicateGroup With {
                        .NormalizedName = entry.NormalizedName, .Size = entry.Size}
                    byKey(key) = group
                End If
                group.Hits.Add(New SearchHit With {
                    .Drive = drive, .Entry = entry, .IsConnected = connected})
            Next
        Next

        Return byKey.Values.
            Where(Function(g) g.Hits.Count > 1).
            OrderByDescending(Function(g) g.Size).
            ThenBy(Function(g) g.DisplayName()).
            ToList()
    End Function

    ''' <summary>
    ''' HDD比較。索引済みの全ドライブ(NASフォルダ含む)を突き合わせ、
    ''' 同じ正規化名+同じサイズが1台のドライブにだけあるファイルを「1台だけ」、
    ''' 複数台にまたがるものを「重複候補」と判定し、ドライブ別の件数と容量を集計する。
    ''' 重複候補は同名・同サイズの候補にすぎず、内容の一致は確認していない
    ''' (ハッシュによる確定は有料版の機能で、ここでは接続中ドライブの
    ''' ハッシュ確認も行わない)。削除も容量回収の提示もしない。無料版でも使える。
    ''' 同じドライブ内にだけ複数ある場合は「1台だけ」として扱い、件数を併記する。
    ''' 0バイトのファイルも比較対象に含める(同名・同サイズの判定は同じ)。
    ''' </summary>
    Public Function CompareDrives() As DriveComparisonResult
        ' まず正規化名+サイズごとに、存在するドライブと総件数を数える
        Dim driveIdsByKey As New Dictionary(Of String, HashSet(Of String))
        Dim copyCountByKey As New Dictionary(Of String, Integer)
        For Each drive In Data.Drives
            For Each entry In drive.Entries
                Dim key = entry.NormalizedName & "|" & entry.Size.ToString()
                Dim driveIds As HashSet(Of String) = Nothing
                If Not driveIdsByKey.TryGetValue(key, driveIds) Then
                    driveIds = New HashSet(Of String)()
                    driveIdsByKey(key) = driveIds
                End If
                driveIds.Add(drive.Id)
                Dim copies As Integer
                copyCountByKey.TryGetValue(key, copies)
                copyCountByKey(key) = copies + 1
            Next
        Next

        Dim result As New DriveComparisonResult()
        For Each drive In Data.Drives
            Dim connected = drive.IsConnected()
            Dim summary As New DriveComparisonSummary With {.Drive = drive}
            For Each entry In drive.Entries
                Dim key = entry.NormalizedName & "|" & entry.Size.ToString()
                Dim driveCount = driveIdsByKey(key).Count
                Dim kind = If(driveCount >= 2,
                              DriveComparisonKind.DuplicateCandidate,
                              DriveComparisonKind.OnlyOnOneDrive)
                result.Hits.Add(New DriveComparisonHit With {
                    .Hit = New SearchHit With {
                        .Drive = drive, .Entry = entry, .IsConnected = connected},
                    .Kind = kind,
                    .DriveCount = driveCount,
                    .CopyCount = copyCountByKey(key)})
                summary.TotalCount += 1
                summary.TotalBytes += entry.Size
                If kind = DriveComparisonKind.DuplicateCandidate Then
                    summary.DuplicateCandidateCount += 1
                    summary.DuplicateCandidateBytes += entry.Size
                Else
                    summary.OnlyCount += 1
                    summary.OnlyBytes += entry.Size
                End If
            Next
            result.Summaries.Add(summary)
        Next

        ' 重複候補を先に、次に1台だけを、どちらもサイズの大きい順に並べる
        result.Hits = result.Hits.
            OrderByDescending(Function(h) h.Kind).
            ThenByDescending(Function(h) h.Hit.Entry.Size).
            ThenBy(Function(h) h.Hit.Entry.Name).
            ThenBy(Function(h) h.Hit.Drive.DisplayName()).
            ThenBy(Function(h) h.Hit.Entry.RelativePath).
            ToList()
        Return result
    End Function

End Class
