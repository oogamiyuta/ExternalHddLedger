Imports System.IO

''' <summary>
''' フォルダ走査による索引作成。実ドライブでも一時フォルダでも同じ処理を使う。
''' 無料版は毎回フル走査する。差分索引(有料版)は有料版側の
''' DifferentialIndexer が EnumerateEntries の結果と前回索引を比べて行う。
''' </summary>
Public Module Indexer

    ''' <summary>フル走査で索引を作る。</summary>
    Public Function Scan(rootPath As String,
                         Optional progress As Action(Of Integer) = Nothing) As (Entries As List(Of FileEntry), Result As IndexResult)
        Dim enumerated = EnumerateEntries(rootPath, progress)
        Dim result As New IndexResult With {
            .TotalFiles = enumerated.Entries.Count,
            .Skipped = enumerated.Skipped,
            .WasDifferential = False}
        Return (enumerated.Entries, result)
    End Function

    ''' <summary>
    ''' rootPath以下を再帰走査してエントリ一覧を作る。
    ''' アクセスできないフォルダは飛ばして数える(例外で止めない)。
    ''' </summary>
    Friend Function EnumerateEntries(rootPath As String,
                                     progress As Action(Of Integer)) As (Entries As List(Of FileEntry), Skipped As Integer)
        If Not Directory.Exists(rootPath) Then
            Throw New DirectoryNotFoundException($"索引対象が見つかりません: {rootPath}")
        End If

        Dim entries As New List(Of FileEntry)
        Dim skipped = 0
        Dim options As New EnumerationOptions With {
            .RecurseSubdirectories = True,
            .IgnoreInaccessible = True,
            .AttributesToSkip = FileAttributes.System
        }

        Dim count = 0
        For Each fullPath In Directory.EnumerateFiles(rootPath, "*", options)
            Try
                Dim info As New FileInfo(fullPath)
                Dim relative = Path.GetRelativePath(rootPath, fullPath)
                entries.Add(New FileEntry With {
                    .RelativePath = relative,
                    .Name = info.Name,
                    .Size = info.Length,
                    .LastWriteTimeUtc = info.LastWriteTimeUtc,
                    .NormalizedName = JapaneseNormalize.Normalize(info.Name),
                    .NormalizedPath = JapaneseNormalize.Normalize(relative)
                })
            Catch
                skipped += 1
            End Try

            count += 1
            If progress IsNot Nothing AndAlso count Mod 500 = 0 Then progress(count)
        Next

        If progress IsNot Nothing Then progress(count)
        Return (entries, skipped)
    End Function
End Module
