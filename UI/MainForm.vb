Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' メイン画面。台帳一覧、索引、横断検索。
''' 重複検出・ラベル印刷・Discord設定(いずれも有料版)のハンドラは
''' 無料版では MainForm.Free.vb の案内表示、有料版では有料版側の
''' MainForm.Pro.vb の実処理になる。
''' ロジックはCore側(LedgerService等)に置き、ここは表示と操作だけ。
''' </summary>
Partial Public Class MainForm
    Inherits Form

    Private ReadOnly _store As New LedgerStore()
    Private ReadOnly _service As LedgerService
    Private _settings As AppSettings

    Private ReadOnly _driveList As New ListView()
    Private ReadOnly _resultList As New ListView()
    Private ReadOnly _searchBox As New TextBox()
    Private ReadOnly _statusLabel As New Label()
    Private ReadOnly _addButton As New Button()
    Private ReadOnly _refreshButton As New Button()
    Private ReadOnly _removeButton As New Button()
    Private ReadOnly _duplicateButton As New Button()
    Private ReadOnly _labelButton As New Button()
    Private ReadOnly _discordButton As New Button()

    Public Sub New()
        _service = New LedgerService(_store.LoadLedger())
        _settings = _store.LoadSettings()
        BuildUi()
        RefreshDriveList()
        SetStatus($"台帳 {_service.Data.Drives.Count}台を読み込みました({EditionGate.DisplayName()})。" &
                  If(EditionGate.IsPro, "", $"無料版は索引{EditionGate.FreeMaxDrives}台までです。"))
    End Sub

    Private Sub BuildUi()
        Text = $"外付けHDD索引台帳({EditionGate.DisplayName()})"
        Width = 980
        Height = 680
        StartPosition = FormStartPosition.CenterScreen
        Font = New Font("Yu Gothic UI", 9.5F)

        Dim topPanel As New FlowLayoutPanel With {
            .Dock = DockStyle.Top, .Height = 42, .Padding = New Padding(6),
            .WrapContents = False}
        SetupButton(_addButton, "フォルダを追加して索引", AddressOf OnAddDrive)
        SetupButton(_refreshButton, "選択を再索引", AddressOf OnRefreshDrive)
        SetupButton(_removeButton, "台帳から削除", AddressOf OnRemoveDrive)
        SetupButton(_duplicateButton, ProButtonText("重複候補を検出"), AddressOf OnFindDuplicates)
        SetupButton(_labelButton, ProButtonText("ラベル印刷"), AddressOf OnPrintLabels)
        SetupButton(_discordButton, ProButtonText("Discord設定"), AddressOf OnDiscordSettings)
        topPanel.Controls.AddRange({_addButton, _refreshButton, _removeButton,
                                    _duplicateButton, _labelButton, _discordButton})
        ' 無料版でもボタンは押せる。押すと有料版の案内を表示する(MainForm.Free.vb)。

        _driveList.Dock = DockStyle.Top
        _driveList.Height = 190
        _driveList.View = View.Details
        _driveList.FullRowSelect = True
        _driveList.GridLines = True
        _driveList.Columns.Add("物理ラベル", 150)
        _driveList.Columns.Add("ボリューム", 130)
        _driveList.Columns.Add("最後のパス", 230)
        _driveList.Columns.Add("接続", 70)
        _driveList.Columns.Add("容量", 90)
        _driveList.Columns.Add("空き", 90)
        _driveList.Columns.Add("ファイル数", 90)
        _driveList.Columns.Add("最終索引", 130)

        Dim searchPanel As New Panel With {.Dock = DockStyle.Top, .Height = 42}
        Dim searchLabel As New Label With {
            .Text = "名前検索(未接続でも探せます):", .Left = 8, .Top = 12, .AutoSize = True}
        _searchBox.Left = 230
        _searchBox.Top = 8
        _searchBox.Width = 480
        _searchBox.Anchor = AnchorStyles.Left Or AnchorStyles.Right Or AnchorStyles.Top
        AddHandler _searchBox.KeyDown,
            Sub(sender, e)
                If e.KeyCode = Keys.Enter Then
                    e.SuppressKeyPress = True
                    RunSearch()
                End If
            End Sub
        Dim searchButton As New Button With {
            .Text = "検索", .Left = 720, .Top = 7, .Width = 90, .Height = 28,
            .Anchor = AnchorStyles.Right Or AnchorStyles.Top}
        AddHandler searchButton.Click, Sub(sender, e) RunSearch()
        searchPanel.Controls.AddRange({searchLabel, _searchBox, searchButton})

        _resultList.Dock = DockStyle.Fill
        _resultList.View = View.Details
        _resultList.FullRowSelect = True
        _resultList.GridLines = True
        _resultList.Columns.Add("ファイル名", 300)
        _resultList.Columns.Add("ドライブ(物理ラベル)", 160)
        _resultList.Columns.Add("相対パス", 340)
        _resultList.Columns.Add("サイズ", 90)
        _resultList.Columns.Add("接続", 80)
        AddHandler _resultList.DoubleClick, AddressOf OnResultDoubleClick

        _statusLabel.Dock = DockStyle.Bottom
        _statusLabel.Height = 26
        _statusLabel.Padding = New Padding(6, 4, 6, 0)

        Controls.Add(_resultList)
        Controls.Add(searchPanel)
        Controls.Add(_driveList)
        Controls.Add(topPanel)
        Controls.Add(_statusLabel)
    End Sub

    Private Shared Function ProButtonText(text As String) As String
        Return If(EditionGate.IsPro, text, text & "(有料版)")
    End Function

    Private Shared Sub SetupButton(button As Button, text As String, handler As EventHandler)
        button.Text = text
        button.AutoSize = True
        button.Height = 30
        button.Margin = New Padding(3)
        AddHandler button.Click, handler
    End Sub

    Private Sub SetStatus(message As String)
        _statusLabel.Text = message
    End Sub

    Private Sub RefreshDriveList()
        _driveList.BeginUpdate()
        _driveList.Items.Clear()
        For Each drive In _service.Data.Drives
            Dim item As New ListViewItem(drive.DisplayName()) With {.Tag = drive}
            item.SubItems.Add(If(String.IsNullOrEmpty(drive.VolumeLabel), "-", drive.VolumeLabel))
            item.SubItems.Add(drive.LastKnownRootPath)
            item.SubItems.Add(If(drive.IsConnected(), "接続中", "未接続"))
            item.SubItems.Add(JapaneseNormalize.FormatBytes(drive.TotalBytes))
            item.SubItems.Add(JapaneseNormalize.FormatBytes(drive.FreeBytes))
            item.SubItems.Add(drive.Entries.Count.ToString("N0"))
            item.SubItems.Add(If(drive.LastIndexedAt.HasValue,
                                 drive.LastIndexedAt.Value.ToString("yyyy-MM-dd HH:mm"), "-"))
            If Not drive.IsConnected() Then item.ForeColor = Color.Gray
            _driveList.Items.Add(item)
        Next
        _driveList.EndUpdate()
    End Sub

    Private Function SelectedDrive() As DriveRecord
        If _driveList.SelectedItems.Count = 0 Then Return Nothing
        Return TryCast(_driveList.SelectedItems(0).Tag, DriveRecord)
    End Function

    Private Sub SetBusy(busy As Boolean)
        _addButton.Enabled = Not busy
        _refreshButton.Enabled = Not busy
        _removeButton.Enabled = Not busy
        _duplicateButton.Enabled = Not busy
        _labelButton.Enabled = Not busy
        _discordButton.Enabled = Not busy
        UseWaitCursor = busy
    End Sub

    Private Async Sub OnAddDrive(sender As Object, e As EventArgs)
        Using dialog As New FolderBrowserDialog With {
            .Description = "索引するドライブまたはフォルダを選んでください(NASの共有フォルダも選べます)"}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Dim rootPath = dialog.SelectedPath
            Dim physicalLabel = InputDialog.Prompt(Me, "物理ラベル",
                "物理ラベル名を入力してください(棚・ケース番号等)。空欄でも構いません。", "")
            If physicalLabel Is Nothing Then Return

            SetBusy(True)
            SetStatus($"索引中: {rootPath}")
            Dim result = Await Task.Run(
                Function() _service.AddOrRefreshDrive(rootPath, physicalLabel,
                    Sub(count) BeginInvoke(Sub() SetStatus($"索引中: {rootPath} / {count:N0}件"))))
            SetBusy(False)

            If result.Success Then
                _store.SaveLedger(_service.Data)
                RefreshDriveList()
                Await NotifyIndexCompleteAsync(result)
            End If
            SetStatus(result.Message)
            If Not result.Success Then
                MessageBox.Show(result.Message, "索引", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End If
        End Using
    End Sub

    Private Async Sub OnRefreshDrive(sender As Object, e As EventArgs)
        Dim drive = SelectedDrive()
        If drive Is Nothing Then
            MessageBox.Show("再索引するドライブを一覧から選んでください。", "再索引",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        SetBusy(True)
        SetStatus($"再索引中: {drive.DisplayName()}")
        Dim result = Await Task.Run(Function() _service.RefreshDrive(drive))
        SetBusy(False)
        If result.Success Then
            _store.SaveLedger(_service.Data)
            RefreshDriveList()
            Await NotifyIndexCompleteAsync(result)
        End If
        SetStatus(result.Message)
        If Not result.Success Then
            MessageBox.Show(result.Message, "再索引", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
    End Sub

    Private Sub OnRemoveDrive(sender As Object, e As EventArgs)
        Dim drive = SelectedDrive()
        If drive Is Nothing Then Return
        Dim answer = MessageBox.Show(
            $"{drive.DisplayName()} を台帳から削除しますか?{vbLf}ドライブ内のファイルは削除されません。",
            "台帳から削除", MessageBoxButtons.YesNo, MessageBoxIcon.Question)
        If answer <> DialogResult.Yes Then Return
        Dim result = _service.RemoveDrive(drive)
        If result.Success Then
            _store.SaveLedger(_service.Data)
            RefreshDriveList()
        End If
        SetStatus(result.Message)
    End Sub

    Private Sub RunSearch()
        Dim query = _searchBox.Text.Trim()
        If query.Length = 0 Then
            SetStatus("検索語を入力してください。")
            Return
        End If
        Dim hits = _service.Search(query)
        _resultList.BeginUpdate()
        _resultList.Items.Clear()
        For Each hit In hits
            Dim item As New ListViewItem(hit.Entry.Name) With {.Tag = hit}
            item.SubItems.Add(hit.Drive.DisplayName())
            item.SubItems.Add(hit.Entry.RelativePath)
            item.SubItems.Add(JapaneseNormalize.FormatBytes(hit.Entry.Size))
            item.SubItems.Add(If(hit.IsConnected, "接続中", "未接続"))
            If Not hit.IsConnected Then item.ForeColor = Color.Gray
            _resultList.Items.Add(item)
        Next
        _resultList.EndUpdate()
        SetStatus($"検索結果: {hits.Count}件(未接続ドライブの索引も含みます)")
    End Sub

    Private Sub OnResultDoubleClick(sender As Object, e As EventArgs)
        If _resultList.SelectedItems.Count = 0 Then Return
        Dim hit = TryCast(_resultList.SelectedItems(0).Tag, SearchHit)
        If hit Is Nothing Then Return
        If Not hit.IsConnected Then
            MessageBox.Show(
                $"このファイルは {hit.Drive.DisplayName()} にあります。{vbLf}" &
                $"ドライブを接続してから開いてください。{vbLf}{hit.FullPath()}",
                "未接続ドライブ", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If File.Exists(hit.FullPath()) Then
            Process.Start("explorer.exe", $"/select,""{hit.FullPath()}""")
        Else
            MessageBox.Show("ファイルが見つかりません。再索引してください。",
                            "検索結果", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
    End Sub
    ' OnFindDuplicates / OnPrintLabels / OnDiscordSettings / NotifyIndexCompleteAsync は
    ' 無料版(MainForm.Free.vb)と有料版(MainForm.Pro.vb)で実装が分かれる。
End Class
