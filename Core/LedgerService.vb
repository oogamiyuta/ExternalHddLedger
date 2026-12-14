Imports System.IO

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
''' 台帳への登録・再索引・横断検索。
''' 無料版/有料版の制限はここで判定する(UIだけに頼らない)。
''' 重複検出(有料版)は有料版側の LedgerService.Pro.vb にある。
''' </summary>
Partial Public Class LedgerService

    Public Property Data As LedgerData

    Public Sub New(data As LedgerData)
        Me.Data = If(data, New LedgerData())
    End Sub

    ''' <summary>
    ''' フォルダを台帳へ登録して索引する。
    ''' 同じボリュームが登録済みなら新規追加せず、ドライブ文字の追従と再索引を行う。
    ''' 無料版で3台を超える新規登録は拒否する。
    ''' </summary>
    Public Function AddOrRefreshDrive(rootPath As String, physicalLabel As String,
                                      Optional progress As Action(Of Integer) = Nothing) As ServiceResult
        If String.IsNullOrWhiteSpace(rootPath) OrElse Not Directory.Exists(rootPath) Then
            Return ServiceResult.Fail($"フォルダが見つかりません: {rootPath}")
        End If

        Dim volume = VolumeIdentity.TryGetVolumeInfo(rootPath)
        Dim existing = VolumeIdentity.FindMatchingDrive(Data.Drives, volume.Serial, rootPath)

        If existing Is Nothing Then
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
        existing.LastKnownRootPath = rootPath

        Dim capacity = VolumeIdentity.TryGetCapacity(rootPath)
        If capacity.Total > 0 Then
            existing.TotalBytes = capacity.Total
            existing.FreeBytes = capacity.Free
        End If

        Dim indexResult = RunIndex(existing, progress)
        Dim message = If(letterChanged,
                         $"ドライブ文字の変更を追従しました({rootPath})。索引 {indexResult.TotalFiles}件。",
                         $"索引しました: {existing.DisplayName()} / {indexResult.TotalFiles}件。")
        Return ServiceResult.Ok(message, existing, indexResult)
    End Function

    ''' <summary>登録済みドライブを再索引する。未接続なら失敗を返す(台帳は消さない)。</summary>
    Public Function RefreshDrive(drive As DriveRecord,
                                 Optional progress As Action(Of Integer) = Nothing) As ServiceResult
        If drive Is Nothing Then Return ServiceResult.Fail("ドライブが選択されていません。")
        If Not drive.IsConnected() Then
            Return ServiceResult.Fail(
                $"{drive.DisplayName()} は未接続のため再索引できません。台帳の索引はそのまま残ります。")
        End If
        Dim capacity = VolumeIdentity.TryGetCapacity(drive.LastKnownRootPath)
        If capacity.Total > 0 Then
            drive.TotalBytes = capacity.Total
            drive.FreeBytes = capacity.Free
        End If
        Dim indexResult = RunIndex(drive, progress)
        Return ServiceResult.Ok($"再索引しました: {drive.DisplayName()} / {indexResult.TotalFiles}件。",
                                drive, indexResult)
    End Function

    ''' <summary>
    ''' 索引実行。有料版は前回索引との差分索引、無料版は毎回フル走査。
    ''' </summary>
    Private Function RunIndex(drive As DriveRecord,
                              progress As Action(Of Integer)) As IndexResult
        Dim scanned As (Entries As List(Of FileEntry), Result As IndexResult)
#If PRO Then
        If drive.Entries.Count > 0 Then
            scanned = DifferentialIndexer.Scan(drive.LastKnownRootPath, drive.Entries, progress)
        Else
            scanned = Indexer.Scan(drive.LastKnownRootPath, progress)
        End If
#Else
        scanned = Indexer.Scan(drive.LastKnownRootPath, progress)
#End If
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
    ''' 全ドライブ横断の名前検索。未接続ドライブの索引も対象になる。
    ''' 検索語とファイル名の両方を正規化して部分一致で探す(表記ゆれ対応)。
    ''' </summary>
    Public Function Search(query As String, Optional maxResults As Integer = 1000) As List(Of SearchHit)
        Dim hits As New List(Of SearchHit)
        Dim normalizedQuery = JapaneseNormalize.Normalize(query)
        If normalizedQuery.Length = 0 Then Return hits

        For Each drive In Data.Drives
            Dim connected = drive.IsConnected()
            For Each entry In drive.Entries
                If entry.NormalizedName.Contains(normalizedQuery) OrElse
                   entry.NormalizedPath.Contains(normalizedQuery) Then
                    hits.Add(New SearchHit With {
                        .Drive = drive, .Entry = entry, .IsConnected = connected})
                    If hits.Count >= maxResults Then Return hits
                End If
            Next
        Next
        Return hits
    End Function

End Class
