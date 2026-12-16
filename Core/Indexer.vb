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
            For Each e In previous
                If Not seen.Contains(e.RelativePath) Then result.Removed += 1
            Next
        End If

        result.TotalFiles = entries.Count
        Return (entries, result)
    End Function

    ''' <summary>
    ''' rootPath以下を再帰走査してエントリ一覧を作る。
    ''' アクセスできないフォルダ/ファイル、システムファイル、
    ''' ジャンクション等の再解析ポイントは理由をログに残して飛ばす(例外で止めない)。
    ''' </summary>
    Friend Function EnumerateEntries(rootPath As String,
                                     progress As Action(Of IndexProgress),
                                     cancellationToken As CancellationToken) As (Entries As List(Of FileEntry), Skipped As Integer, SkipLog As List(Of String))
        If Not Directory.Exists(rootPath) Then
            Throw New DirectoryNotFoundException($"索引対象が見つかりません: {rootPath}")
        End If

        Dim entries As New List(Of FileEntry)
        Dim skipLog As New List(Of String)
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

            Dim files As String() = Nothing
            Try
                files = Directory.GetFiles(currentDir)
            Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse
                                       TypeOf ex Is IOException
                logSkip(RelativeOrSelf(rootPath, currentDir),
                        $"フォルダを読めません({ex.GetType().Name})")
                Continue While
            End Try

            For Each fullPath In files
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
                End Try

                scanned += 1
                If progress IsNot Nothing AndAlso scanned Mod 200 = 0 Then
                    progress(New IndexProgress With {
                        .Scanned = scanned, .Skipped = skipped,
                        .CurrentPath = relative})
                End If
            Next

            Dim subDirs As String() = Nothing
            Try
                subDirs = Directory.GetDirectories(currentDir)
            Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse
                                       TypeOf ex Is IOException
                logSkip(RelativeOrSelf(rootPath, currentDir),
                        $"サブフォルダ一覧を読めません({ex.GetType().Name})")
                Continue While
            End Try

            For Each subDir In subDirs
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
                End Try
            Next
        End While

        If skipped > skipLog.Count Then
            skipLog.Add($"(スキップ理由ログは先頭{MaxSkipLogEntries}件まで表示。全{skipped}件)")
        End If
        If progress IsNot Nothing Then
            progress(New IndexProgress With {
                .Scanned = scanned, .Skipped = skipped, .CurrentPath = ""})
        End If
        Return (entries, skipped, skipLog)
    End Function

    Private Function RelativeOrSelf(rootPath As String, fullPath As String) As String
        Dim relative = Path.GetRelativePath(rootPath, fullPath)
        Return If(relative = ".", fullPath, relative)
    End Function
End Module
