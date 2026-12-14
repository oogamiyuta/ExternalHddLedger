Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text

''' <summary>
''' ボリューム識別。ドライブ文字が変わっても同じ物理ドライブだと分かるよう、
''' ボリュームシリアルとボリュームラベルで追従する。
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

    ''' <summary>
    ''' ルートパスからボリュームシリアル(16進8桁)とラベルを取得する。
    ''' 取得できない場合は両方とも空文字を返す(例外は投げない)。
    ''' </summary>
    Public Function TryGetVolumeInfo(rootPath As String) As (Serial As String, Label As String)
        Try
            Dim root = Path.GetPathRoot(Path.GetFullPath(rootPath))
            If String.IsNullOrEmpty(root) Then Return ("", "")
            ' UNCパス(\\nas\share 等)はボリューム情報を取れないことが多い
            If root.StartsWith("\\") Then Return ("", "")

            Dim nameBuf As New StringBuilder(261)
            Dim fsBuf As New StringBuilder(261)
            Dim serial As UInteger = 0
            Dim maxComponent As UInteger = 0
            Dim flags As UInteger = 0
            Dim ok = GetVolumeInformation(root, nameBuf, nameBuf.Capacity,
                                          serial, maxComponent, flags,
                                          fsBuf, fsBuf.Capacity)
            If Not ok Then Return ("", "")
            Return (serial.ToString("X8"), nameBuf.ToString())
        Catch
            Return ("", "")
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
    ''' シリアルが一致し、ボリューム内での相対位置も同じなら、
    ''' ドライブ文字が変わっていても同じ対象とみなす。
    ''' 同じドライブ内の別フォルダは別対象として扱う。
    ''' シリアルが無い場合は、ルートパスの一致で判定する。
    ''' </summary>
    Public Function FindMatchingDrive(drives As IEnumerable(Of DriveRecord),
                                      serial As String, rootPath As String) As DriveRecord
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
        For Each d In drives
            If String.Equals(NormalizeRoot(d.LastKnownRootPath), NormalizeRoot(rootPath),
                             StringComparison.OrdinalIgnoreCase) Then
                Return d
            End If
        Next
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
