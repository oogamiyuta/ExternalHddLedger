Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text

''' <summary>接続中ボリューム1件分の識別情報(ドライブ文字変更の追従判定用)。</summary>
Public Class VolumeCandidate
    ''' <summary>ボリュームのルートパス(例: F:\)。</summary>
    Public Property RootPath As String = ""
    Public Property Serial As String = ""
    Public Property Guid As String = ""
End Class

''' <summary>
''' ボリューム識別。ドライブ文字が変わっても同じ物理ドライブだと分かるよう、
''' ボリュームGUID・シリアル・ラベルを台帳に保存して追従する。
''' NASのUNCパス等で取得できない場合は、ルートパス自体を識別キーにする。
''' </summary>
Public Module VolumeIdentity

    <DllImport("kernel32.dll", CharSet:=CharSet.Auto, SetLastError:=True)>
    Private Function GetVolumeInformation(
        rootPathName As String,
        volumeNameBuffer As StringBuilder,
        volumeNameSize As Integer,
        ByRef volumeSerialNumber As UInteger,
        ByRef maximumComponentLength As UInteger,
        ByRef fileSystemFlags As UInteger,
        fileSystemNameBuffer As StringBuilder,
        fileSystemNameSize As Integer) As Boolean
    End Function

    <DllImport("kernel32.dll", CharSet:=CharSet.Auto, SetLastError:=True)>
    Private Function GetVolumeNameForVolumeMountPoint(
        volumeMountPoint As String,
        volumeNameBuffer As StringBuilder,
        bufferLength As Integer) As Boolean
    End Function

    ''' <summary>
    ''' ルートパスからボリュームシリアル(16進8桁)・ラベル・GUIDを取得する。
    ''' 取得できない項目は空文字を返す(例外は投げない)。
    ''' </summary>
    Public Function TryGetVolumeInfo(rootPath As String) As (Serial As String, Label As String, Guid As String)
        Try
            Dim root = Path.GetPathRoot(Path.GetFullPath(rootPath))
            If String.IsNullOrEmpty(root) Then Return ("", "", "")
            ' UNCパス(\\nas\share 等)はボリューム情報を取れないことが多い
            If root.StartsWith("\\") Then Return ("", "", "")

            Dim guid = TryGetVolumeGuid(root)
            Dim nameBuf As New StringBuilder(261)
            Dim fsBuf As New StringBuilder(261)
            Dim serial As UInteger = 0
            Dim maxComponent As UInteger = 0
            Dim flags As UInteger = 0
            Dim ok = GetVolumeInformation(root, nameBuf, nameBuf.Capacity,
                                          serial, maxComponent, flags,
                                          fsBuf, fsBuf.Capacity)
            If Not ok Then Return ("", "", guid)
            Return (serial.ToString("X8"), nameBuf.ToString(), guid)
        Catch
            Return ("", "", "")
        End Try
    End Function

    ''' <summary>
    ''' ボリュームGUID(\\?\Volume{...}\ 形式)を取得する。
    ''' ドライブ文字に依存しない識別子で、台帳に保存して追従に使う。
    ''' 取得できない場合は空文字。
    ''' </summary>
    Public Function TryGetVolumeGuid(rootPath As String) As String
        Try
            Dim root = Path.GetPathRoot(Path.GetFullPath(rootPath))
            If String.IsNullOrEmpty(root) OrElse root.StartsWith("\\") Then Return ""
            If Not root.EndsWith("\") Then root &= "\"
            Dim buffer As New StringBuilder(64)
            If Not GetVolumeNameForVolumeMountPoint(root, buffer, buffer.Capacity) Then
                Return ""
            End If
            Return buffer.ToString()
        Catch
            Return ""
        End Try
    End Function

    ''' <summary>容量(全体/空き)を取得する。取得できない場合は(0,0)。</summary>
    Public Function TryGetCapacity(rootPath As String) As (Total As Long, Free As Long)
        Try
            Dim root = Path.GetPathRoot(Path.GetFullPath(rootPath))
            If String.IsNullOrEmpty(root) OrElse root.StartsWith("\\") Then Return (0, 0)
            Dim drive As New DriveInfo(root)
            If Not drive.IsReady Then Return (0, 0)
            Return (drive.TotalSize, drive.AvailableFreeSpace)
        Catch
            Return (0, 0)
        End Try
    End Function

    ''' <summary>
    ''' 登録済み台帳から、同じ索引対象の記録を探す。
    ''' GUID→シリアルの順に照合し、ボリューム内での相対位置も同じなら、
    ''' ドライブ文字が変わっていても同じ対象とみなす。
    ''' 同じドライブ内の別フォルダは別対象として扱う。
    ''' 識別子が無い場合は、ルートパスの一致で判定する。
    ''' </summary>
    Public Function FindMatchingDrive(drives As IEnumerable(Of DriveRecord),
                                      serial As String, rootPath As String,
                                      Optional guid As String = "") As DriveRecord
        If Not String.IsNullOrEmpty(guid) Then
            For Each d In drives
                If String.Equals(d.VolumeGuid, guid, StringComparison.OrdinalIgnoreCase) AndAlso
                   String.Equals(RootSubPath(d.LastKnownRootPath), RootSubPath(rootPath),
                                 StringComparison.OrdinalIgnoreCase) Then
                    Return d
                End If
            Next
        End If
        If Not String.IsNullOrEmpty(serial) Then
            For Each d In drives
                If String.Equals(d.VolumeSerial, serial, StringComparison.OrdinalIgnoreCase) AndAlso
                   String.Equals(RootSubPath(d.LastKnownRootPath), RootSubPath(rootPath),
                                 StringComparison.OrdinalIgnoreCase) Then
                    Return d
                End If
            Next
            Return Nothing
        End If
        If Not String.IsNullOrEmpty(guid) Then Return Nothing
        For Each d In drives
            If String.Equals(NormalizeRoot(d.LastKnownRootPath), NormalizeRoot(rootPath),
                             StringComparison.OrdinalIgnoreCase) Then
                Return d
            End If
        Next
        Return Nothing
    End Function

    ''' <summary>
    ''' 保存済み識別子(GUID/シリアル)で、接続中ボリューム候補から
    ''' このドライブの現在のルートパスを探す。文字が変わっていても開けるようにする。
    ''' 見つからなければ Nothing。候補の実在確認は呼び出し側で行う。
    ''' </summary>
    Public Function FindRootAmongCandidates(drive As DriveRecord,
                                            candidates As IEnumerable(Of VolumeCandidate)) As String
        If drive Is Nothing OrElse candidates Is Nothing Then Return Nothing
        If String.IsNullOrEmpty(drive.VolumeGuid) AndAlso
           String.IsNullOrEmpty(drive.VolumeSerial) Then Return Nothing
        Dim subPath = RootSubPath(drive.LastKnownRootPath)
        ' シリアルが重複する別ボリュームを取り違えないよう、
        ' まず全候補からGUID一致を探し、無ければシリアル一致に落とす
        If Not String.IsNullOrEmpty(drive.VolumeGuid) Then
            For Each candidate In candidates
                If String.Equals(candidate.Guid, drive.VolumeGuid,
                                 StringComparison.OrdinalIgnoreCase) Then
                    If subPath.Length = 0 Then Return candidate.RootPath
                    Return Path.Combine(candidate.RootPath, subPath)
                End If
            Next
        End If
        If Not String.IsNullOrEmpty(drive.VolumeSerial) Then
            For Each candidate In candidates
                If String.Equals(candidate.Serial, drive.VolumeSerial,
                                 StringComparison.OrdinalIgnoreCase) Then
                    If subPath.Length = 0 Then Return candidate.RootPath
                    Return Path.Combine(candidate.RootPath, subPath)
                End If
            Next
        End If
        Return Nothing
    End Function

    ''' <summary>
    ''' 未接続に見えるドライブを、保存済み識別子で接続中ボリュームから探し直す。
    ''' 見つかって実在すれば新しいルートパスを返す。見つからなければ Nothing。
    ''' </summary>
    Public Function TryResolveRoot(drive As DriveRecord) As String
        If drive Is Nothing Then Return Nothing
        If drive.IsConnected() Then Return drive.LastKnownRootPath
        Try
            Dim candidates As New List(Of VolumeCandidate)
            For Each info In DriveInfo.GetDrives()
                Try
                    If Not info.IsReady Then Continue For
                    Dim volume = TryGetVolumeInfo(info.RootDirectory.FullName)
                    candidates.Add(New VolumeCandidate With {
                        .RootPath = info.RootDirectory.FullName,
                        .Serial = volume.Serial, .Guid = volume.Guid})
                Catch
                    ' 読めないドライブは候補から外す
                End Try
            Next
            Dim resolved = FindRootAmongCandidates(drive, candidates)
            If resolved IsNot Nothing AndAlso Directory.Exists(resolved) Then
                Return resolved
            End If
        Catch
            ' 追従に失敗しても台帳はそのまま
        End Try
        Return Nothing
    End Function

    ''' <summary>
    ''' ボリュームルートからの相対位置。ドライブルート自体なら空文字。
    ''' E:\漫画 と F:\漫画 はどちらも「漫画」になり、文字変更に追従できる。
    ''' </summary>
    Public Function RootSubPath(rootPath As String) As String
        If String.IsNullOrWhiteSpace(rootPath) Then Return ""
        Try
            Dim full = Path.GetFullPath(rootPath)
            Dim root = Path.GetPathRoot(full)
            If String.IsNullOrEmpty(root) Then Return NormalizeRoot(full)
            Dim relative = Path.GetRelativePath(root, full)
            If relative = "." Then Return ""
            Return NormalizeRoot(relative)
        Catch
            Return NormalizeRoot(rootPath)
        End Try
    End Function

    Private Function NormalizeRoot(path As String) As String
        If String.IsNullOrWhiteSpace(path) Then Return ""
        Return path.TrimEnd("\"c, "/"c)
    End Function
End Module
