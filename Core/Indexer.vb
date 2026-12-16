Imports System.IO
Imports System.Threading

''' <summary>
''' フォルダ走査による索引作成。実ドライブでも一時フォルダでも同じ処理を使う。
''' 初回はフル走査、2回目以降は前回索引と比べて差分だけ更新する増分再スキャン
''' (追加/更新/削除/不変を判定し、不変エントリはそのまま引き継ぐ)。
''' 進捗通知、キャンセル、スキップ理由ログに対応する。無料版・有料版共通。
''' </summary>
Public Module Indexer

    ''' <summary>スキップ理由ログに残す最大件数(件数自体は全数数える)。</summary>
    Public Const MaxSkipLogEntries As Integer = 500

    ''' <summary>フル走査で索引を作る。</summary>
    Public Function Scan(rootPath As String,
                         Optional progress As Action(Of IndexProgress) = Nothing,
                         Optional cancellationToken As CancellationToken = Nothing) As (Entries As List(Of FileEntry), Result As IndexResult)
        Dim enumerated = EnumerateEntries(rootPath, progress, cancellationToken)
        Dim result As New IndexResult With {
            .TotalFiles = enumerated.Entries.Count,
            .Added = enumerated.Entries.Count,
            .Skipped = enumerated.Skipped,
            .SkipLog = enumerated.SkipLog,
            .WasDifferential = False}
        Return (enumerated.Entries, result)
    End Function

    ''' <summary>
    ''' 増分再スキャン。前回索引(previous)と比べて差分だけ更新する。
    ''' キャンセルされた場合は OperationCanceledException を投げ、
    ''' 呼び出し側は前回索引をそのまま残すこと。
    ''' </summary>
    Public Function ScanIncremental(rootPath As String,
                                    previous As List(Of FileEntry),
                                    Optional progress As Action(Of IndexProgress) = Nothing,
                                    Optional cancellationToken As CancellationToken = Nothing) As (Entries As List(Of FileEntry), Result As IndexResult)
        Dim enumerated = EnumerateEntries(rootPath, progress, cancellationToken)
        cancellationToken.ThrowIfCancellationRequested()
        Dim result As New IndexResult With {
            .WasDifferential = True,
            .Skipped = enumerated.Skipped,
            .SkipLog = enumerated.SkipLog}

        Dim previousByPath As New Dictionary(Of String, FileEntry)(StringComparer.OrdinalIgnoreCase)
        If previous IsNot Nothing Then
            For Each e In previous
                previousByPath(e.RelativePath) = e
            Next
        End If

        Dim entries As New List(Of FileEntry)
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each fresh In enumerated.Entries
            cancellationToken.ThrowIfCancellationRequested()
            seen.Add(fresh.RelativePath)
            Dim old As FileEntry = Nothing
            Dim hasOld = previousByPath.TryGetValue(fresh.RelativePath, old)
            If hasOld AndAlso old.Size = fresh.Size AndAlso
               old.LastWriteTimeUtc = fresh.LastWriteTimeUtc Then
                entries.Add(old)
                result.Unchanged += 1
            Else
                entries.Add(fresh)
                If hasOld Then result.Updated += 1 Else result.Added += 1
            End If
        Next

        If previous IsNot Nothing Then
            ' 読めなかったサブツリー配下の前回索引は、削除とみなさず保持する
            ' (一時的なアクセス不可で未接続検索用の索引を失わないため)
            Dim retained = RetainInaccessible(previous, seen,
                                              enumerated.InaccessiblePaths)
            For Each e In retained
                entries.Add(e)
                result.Unchanged += 1
            Next
            If retained.Count > 0 Then
                result.SkipLog.Add(
                    $"読めなかった場所の前回索引を{retained.Count}件保持しました。")
            End If
            Dim retainedPaths As New HashSet(Of String)(
                retained.Select(Function(e) e.RelativePath),
                StringComparer.OrdinalIgnoreCase)
            For Each e In previous
                If Not seen.Contains(e.RelativePath) AndAlso
                   Not retainedPaths.Contains(e.RelativePath) Then
                    result.Removed += 1
                End If
            Next
        End If

        cancellationToken.ThrowIfCancellationRequested()
        result.TotalFiles = entries.Count
        Return (entries, result)
    End Function

    ''' <summary>
    ''' rootPath以下を再帰走査してエントリ一覧を作る。
    ''' アクセスできないフォルダ/ファイル、システムファイル、
    ''' ジャンクション等の再解析ポイントは理由をログに残して飛ばす(例外で止めない)。
    ''' </summary>
    ''' <summary>
    ''' 読めなかった場所(inaccessiblePaths: 相対パスの前方一致)配下にある
    ''' 前回索引エントリのうち、今回見えなかったものを保持対象として返す。
    ''' </summary>
    Friend Function RetainInaccessible(previous As List(Of FileEntry),
                                       seen As HashSet(Of String),
                                       inaccessiblePaths As List(Of String)) As List(Of FileEntry)
        Dim retained As New List(Of FileEntry)
        If previous Is Nothing OrElse inaccessiblePaths Is Nothing OrElse
           inaccessiblePaths.Count = 0 Then Return retained
        For Each e In previous
            If seen.Contains(e.RelativePath) Then Continue For
            For Each prefix In inaccessiblePaths
                If prefix.Length = 0 OrElse
                   e.RelativePath.Equals(prefix, StringComparison.OrdinalIgnoreCase) OrElse
                   e.RelativePath.StartsWith(prefix & "\",
                                             StringComparison.OrdinalIgnoreCase) Then
                    retained.Add(e)
                    Exit For
                End If
            Next
        Next
        Return retained
    End Function

    Friend Function EnumerateEntries(rootPath As String,
                                     progress As Action(Of IndexProgress),
                                     cancellationToken As CancellationToken) As (Entries As List(Of FileEntry), Skipped As Integer, SkipLog As List(Of String), InaccessiblePaths As List(Of String))
        If Not Directory.Exists(rootPath) Then
            Throw New DirectoryNotFoundException($"索引対象が見つかりません: {rootPath}")
        End If

        Dim entries As New List(Of FileEntry)
        Dim skipLog As New List(Of String)
        Dim inaccessiblePaths As New List(Of String)
        Dim skipped = 0
        Dim scanned = 0

        Dim logSkip As Action(Of String, String) =
            Sub(relativePath, reason)
                skipped += 1
                If skipLog.Count < MaxSkipLogEntries Then
                    skipLog.Add($"{relativePath}: {reason}")
                End If
            End Sub

        Dim pending As New Stack(Of String)
        pending.Push(rootPath)
        While pending.Count > 0
            cancellationToken.ThrowIfCancellationRequested()
            Dim currentDir = pending.Pop()

            ' 大量ファイルでもメモリに全パスを溜めないようストリーム列挙する
            Try
            For Each fullPath In Directory.EnumerateFiles(currentDir)
                cancellationToken.ThrowIfCancellationRequested()
                Dim relative = Path.GetRelativePath(rootPath, fullPath)
                Try
                    Dim info As New FileInfo(fullPath)
                    If (info.Attributes And FileAttributes.System) = FileAttributes.System Then
                        logSkip(relative, "システムファイルのためスキップ")
                        Continue For
                    End If
                    entries.Add(New FileEntry With {
                        .RelativePath = relative,
                        .Name = info.Name,
                        .Size = info.Length,
                        .LastWriteTimeUtc = info.LastWriteTimeUtc,
                        .NormalizedName = JapaneseNormalize.Normalize(info.Name),
                        .NormalizedPath = JapaneseNormalize.Normalize(relative)
                    })
                Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse
                                           TypeOf ex Is IOException
                    logSkip(relative, $"ファイル情報を読めません({ex.GetType().Name})")
                    inaccessiblePaths.Add(relative)
                End Try

                scanned += 1
                If progress IsNot Nothing AndAlso scanned Mod 200 = 0 Then
                    progress(New IndexProgress With {
                        .Scanned = scanned, .Skipped = skipped,
                        .CurrentPath = relative})
                End If
            Next

            Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse
                                       TypeOf ex Is IOException
                logSkip(RelativeOrSelf(rootPath, currentDir),
                        $"フォルダを読めません({ex.GetType().Name})")
                inaccessiblePaths.Add(RelativePrefix(rootPath, currentDir))
                Continue While
            End Try

            Try
            For Each subDir In Directory.EnumerateDirectories(currentDir)
                Try
                    Dim dirInfo As New DirectoryInfo(subDir)
                    If (dirInfo.Attributes And FileAttributes.ReparsePoint) =
                       FileAttributes.ReparsePoint Then
                        logSkip(Path.GetRelativePath(rootPath, subDir),
                                "ジャンクション/シンボリックリンクのためスキップ(循環防止)")
                        Continue For
                    End If
                    If (dirInfo.Attributes And FileAttributes.System) =
                       FileAttributes.System Then
                        logSkip(Path.GetRelativePath(rootPath, subDir),
                                "システムフォルダのためスキップ")
                        Continue For
                    End If
                    pending.Push(subDir)
                Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse
                                           TypeOf ex Is IOException
                    logSkip(Path.GetRelativePath(rootPath, subDir),
                            $"フォルダ情報を読めません({ex.GetType().Name})")
                    inaccessiblePaths.Add(Path.GetRelativePath(rootPath, subDir))
                End Try
            Next
            Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse
                                       TypeOf ex Is IOException
                logSkip(RelativeOrSelf(rootPath, currentDir),
                        $"サブフォルダ一覧を読めません({ex.GetType().Name})")
                inaccessiblePaths.Add(RelativePrefix(rootPath, currentDir))
            End Try
        End While

        If skipped > skipLog.Count Then
            skipLog.Add($"(スキップ理由ログは先頭{MaxSkipLogEntries}件まで表示。全{skipped}件)")
        End If
        If progress IsNot Nothing Then
            progress(New IndexProgress With {
                .Scanned = scanned, .Skipped = skipped, .CurrentPath = ""})
        End If
        Return (entries, skipped, skipLog, inaccessiblePaths)
    End Function

    ''' <summary>保持判定用の相対プレフィックス。ルート自体なら空文字(全体が対象)。</summary>
    Private Function RelativePrefix(rootPath As String, fullPath As String) As String
        Dim relative = Path.GetRelativePath(rootPath, fullPath)
        Return If(relative = ".", "", relative)
    End Function

    Private Function RelativeOrSelf(rootPath As String, fullPath As String) As String
        Dim relative = Path.GetRelativePath(rootPath, fullPath)
        Return If(relative = ".", fullPath, relative)
    End Function
End Module
