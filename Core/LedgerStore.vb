Imports System.IO
Imports System.Text
Imports System.Text.Json

''' <summary>
''' 台帳と設定のローカル保存(JSON、外部依存なし)。
''' 既定の保存先は %AppData%\ExternalHddLedger\ 。
''' テストでは保存先フォルダを差し替えて使う。
''' </summary>
Public Class LedgerStore

    Public ReadOnly Property DataDirectory As String

    Public Sub New(Optional dataDirectory As String = Nothing)
        If String.IsNullOrWhiteSpace(dataDirectory) Then
            Me.DataDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ExternalHddLedger")
        Else
            Me.DataDirectory = dataDirectory
        End If
    End Sub

    Public ReadOnly Property LedgerPath As String
        Get
            Return Path.Combine(DataDirectory, "ledger.json")
        End Get
    End Property

    Public ReadOnly Property SettingsPath As String
        Get
            Return Path.Combine(DataDirectory, "settings.json")
        End Get
    End Property

    Private Shared ReadOnly JsonOptions As New JsonSerializerOptions With {
        .WriteIndented = True,
        .Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    }

    Public Function LoadLedger() As LedgerData
        If Not File.Exists(LedgerPath) Then Return New LedgerData()
        Dim json = File.ReadAllText(LedgerPath, Encoding.UTF8)
        Dim data = JsonSerializer.Deserialize(Of LedgerData)(json, JsonOptions)
        If data Is Nothing Then Return New LedgerData()
        If data.Drives Is Nothing Then data.Drives = New List(Of DriveRecord)
        For Each d In data.Drives
            If d.Entries Is Nothing Then d.Entries = New List(Of FileEntry)
            ' 古い台帳や手編集で正規化済み文字列が無い場合は補う
            For Each e In d.Entries
                If String.IsNullOrEmpty(e.NormalizedName) Then
                    e.NormalizedName = JapaneseNormalize.Normalize(e.Name)
                End If
                If String.IsNullOrEmpty(e.NormalizedPath) Then
                    e.NormalizedPath = JapaneseNormalize.Normalize(e.RelativePath)
                End If
            Next
        Next
        Return data
    End Function

    Public Sub SaveLedger(data As LedgerData)
        Directory.CreateDirectory(DataDirectory)
        WriteAtomically(LedgerPath, JsonSerializer.Serialize(data, JsonOptions))
    End Sub

    Public Function LoadSettings() As AppSettings
        If Not File.Exists(SettingsPath) Then Return New AppSettings()
        Try
            Dim json = File.ReadAllText(SettingsPath, Encoding.UTF8)
            Dim settings = JsonSerializer.Deserialize(Of AppSettings)(json, JsonOptions)
            Return If(settings, New AppSettings())
        Catch
            Return New AppSettings()
        End Try
    End Function

    Public Sub SaveSettings(settings As AppSettings)
        Directory.CreateDirectory(DataDirectory)
        WriteAtomically(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions))
    End Sub

    ''' <summary>一時ファイルへ書いてから置き換える(書き込み途中の破損防止)。</summary>
    Private Shared Sub WriteAtomically(path As String, contents As String)
        Dim tempPath = path & ".tmp"
        File.WriteAllText(tempPath, contents, New UTF8Encoding(False))
        If File.Exists(path) Then
            File.Replace(tempPath, path, Nothing)
        Else
            File.Move(tempPath, path)
        End If
    End Sub
End Class
