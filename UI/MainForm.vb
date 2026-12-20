Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' メイン画面。台帳一覧、索引(進捗・キャンセル)、絞り込み検索、重複候補一覧、
''' HDD比較(1台だけ/重複候補の色分け+ドライブ別集計)。
''' 横断重複・回収候補、コピー予約、ラベル印刷、Discord設定(いずれも有料版)の
''' ハンドラは無料版では MainForm.Free.vb の案内表示、有料版では有料版側の
''' MainForm.Pro.vb の実処理になる。
''' ロジックはCore側(LedgerService等)に置き、ここは表示と操作だけ。
''' </summary>
Partial Public Class MainForm
    Inherits Form

    Private ReadOnly _store As New LedgerStore()
    Private ReadOnly _service As LedgerService
    Private _settings As AppSettings
    Private _indexCts As CancellationTokenSource
    Private _startupChecked As Boolean
    ''' <summary>直近のHDD比較のドライブ別集計(Drive Id -> 集計)。索引が変わったら破棄する。</summary>
    Private _comparisonSummaries As Dictionary(Of String, DriveComparisonSummary)
    ''' <summary>結果一覧にHDD比較を表示中か(台帳変更時に古い判定行を消すため)。</summary>
    Private _showingComparison As Boolean

    Private ReadOnly _driveList As New ListView()
    Private ReadOnly _resultList As New ListView()
    Private ReadOnly _searchBox As New TextBox()
    Private ReadOnly _extBox As New TextBox()
    Private ReadOnly _minSizeBox As New TextBox()
    Private ReadOnly _maxSizeBox As New TextBox()
    Private ReadOnly _fromDate As New DateTimePicker()
    Private ReadOnly _toDate As New DateTimePicker()
    Private ReadOnly _driveCombo As New ComboBox()
    Private ReadOnly _statusLabel As New Label()
    Private ReadOnly _addButton As New Button()
    Private ReadOnly _refreshButton As New Button()
    Private ReadOnly _removeButton As New Button()
    Private ReadOnly _duplicateButton As New Button()
    Private ReadOnly _compareButton As New Button()
    Private ReadOnly _crossDuplicateButton As New Button()
    Private ReadOnly _copyQueueButton As New Button()
    Private ReadOnly _labelButton As New Button()
    Private ReadOnly _discordButton As New Button()
    Private ReadOnly _cancelButton As New Button()

    Public Sub New()
        _service = New LedgerService(_store.LoadLedger())
        _settings = _store.LoadSettings()
        BuildUi()
        ' ドライブ文字が変わったドライブを保存済み識別子で追従する
        Dim followed = _service.RefreshConnections()
        If followed > 0 Then _store.SaveLedger(_service.Data)
        RefreshDriveList()
        SetStatus($"台帳 {_service.Data.Drives.Count}台を読み込みました({EditionGate.DisplayName()})。" &
                  If(followed > 0, $"ドライブ文字の変更を{followed}台追従しました。", "") &
                  If(EditionGate.IsPro, "", $"無料版は索引{EditionGate.FreeMaxDrives}台までです。"))
        AddHandler Me.Shown, AddressOf OnShownOnce
    End Sub

    Private Async Sub OnShownOnce(sender As Object, e As EventArgs)
        If _startupChecked Then Return
        _startupChecked = True
        Await CheckCopyQueueOnStartupAsync()
    End Sub

    Private Sub BuildUi()
        Text = $"外付けHDD索引台帳({EditionGate.DisplayName()})"
        Width = 1080
        Height = 720
        StartPosition = FormStartPosition.CenterScreen
        Font = New Font("Yu Gothic UI", 9.5F)

        Dim topPanel As New FlowLayoutPanel With {
            .Dock = DockStyle.Top, .Height = 84, .Padding = New Padding(6),
            .WrapContents = True}
        SetupButton(_addButton, "フォルダを追加して索引", AddressOf OnAddDrive)
        SetupButton(_refreshButton, "選択を再索引", AddressOf OnRefreshDrive)
        SetupButton(_removeButton, "台帳から削除", AddressOf OnRemoveDrive)
        SetupButton(_duplicateButton, "重複候補一覧", AddressOf OnFindDuplicateCandidates)
        SetupButton(_compareButton, "HDD比較(色分け)", AddressOf OnCompareDrives)
        SetupButton(_crossDuplicateButton, ProButtonText("横断重複・回収候補"),
                    AddressOf OnCrossDuplicates)
        SetupButton(_copyQueueButton, ProButtonText("コピー予約"),
                    AddressOf OnCopyQueue)
        SetupButton(_labelButton, ProButtonText("ラベル印刷"), AddressOf OnPrintLabels)
        SetupButton(_discordButton, ProButtonText("Discord設定"), AddressOf OnDiscordSettings)
        SetupButton(_cancelButton, "索引をキャンセル", AddressOf OnCancelIndex)
        _cancelButton.Enabled = False
        topPanel.Controls.AddRange({_addButton, _refreshButton, _removeButton,
                                    _duplicateButton, _compareButton, _crossDuplicateButton,
                                    _copyQueueButton, _labelButton,
                                    _discordButton, _cancelButton})
        ' 無料版でも有料機能ボタンは押せる。押すと有料版の案内を表示する(MainForm.Free.vb)。

        _driveList.Dock = DockStyle.Top
        _driveList.Height = 180
        _driveList.View = View.Details
        _driveList.FullRowSelect = True
        _driveList.GridLines = True
        _driveList.Columns.Add("物理ラベル", 130)
        _driveList.Columns.Add("ボリューム", 130)
        _driveList.Columns.Add("最後のパス", 200)
        _driveList.Columns.Add("接続", 70)
        _driveList.Columns.Add("容量", 90)
        _driveList.Columns.Add("空き", 90)
        _driveList.Columns.Add("ファイル数", 80)
        _driveList.Columns.Add("比較:1台だけ", 130)
        _driveList.Columns.Add("比較:重複候補", 130)
        _driveList.Columns.Add("最終索引", 120)

        Dim searchPanel As New FlowLayoutPanel With {
            .Dock = DockStyle.Top, .Height = 76, .Padding = New Padding(6),
            .WrapContents = True}
        _searchBox.Width = 300
        AddHandler _searchBox.KeyDown,
            Sub(sender, e)
                If e.KeyCode = Keys.Enter Then
                    e.SuppressKeyPress = True
                    RunSearch()
                End If
            End Sub
        Dim searchButton As New Button With {
            .Text = "検索", .Width = 90, .Height = 28}
        AddHandler searchButton.Click, Sub(sender, e) RunSearch()
        _extBox.Width = 110
        _minSizeBox.Width = 70
        _maxSizeBox.Width = 70
        For Each picker In {_fromDate, _toDate}
            picker.Format = DateTimePickerFormat.Short
            picker.ShowCheckBox = True
            picker.Checked = False
            picker.Width = 125
        Next
        _driveCombo.DropDownStyle = ComboBoxStyle.DropDownList
        _driveCombo.Width = 170
        searchPanel.Controls.AddRange({
            MakeLabel("名前(未接続でも探せます):"), _searchBox, searchButton,
            MakeLabel("拡張子(例 zip,mp4):"), _extBox,
            MakeLabel("サイズMB:"), _minSizeBox, MakeLabel("〜"), _maxSizeBox,
            MakeLabel("更新日:"), _fromDate, MakeLabel("〜"), _toDate,
            MakeLabel("ドライブ:"), _driveCombo})

        _resultList.Dock = DockStyle.Fill
        _resultList.View = View.Details
        _resultList.FullRowSelect = True
        _resultList.GridLines = True
        _resultList.Columns.Add("判定", 150)
        _resultList.Columns.Add("ファイル名", 260)
        _resultList.Columns.Add("ドライブ(物理ラベル)", 160)
        _resultList.Columns.Add("相対パス", 300)
        _resultList.Columns.Add("サイズ", 90)
        _resultList.Columns.Add("更新日", 120)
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

    Private Shared Function MakeLabel(text As String) As Label
        Return New Label With {.Text = text, .AutoSize = True,
                               .Margin = New Padding(6, 7, 2, 0)}
    End Function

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
            Dim summary As DriveComparisonSummary = Nothing
            If _comparisonSummaries IsNot Nothing Then
                _comparisonSummaries.TryGetValue(drive.Id, summary)
            End If
            item.SubItems.Add(If(summary Is Nothing, "-",
                                 FormatCountBytes(summary.OnlyCount, summary.OnlyBytes)))
            item.SubItems.Add(If(summary Is Nothing, "-",
                                 FormatCountBytes(summary.DuplicateCandidateCount,
                                                  summary.DuplicateCandidateBytes)))
            item.SubItems.Add(If(drive.LastIndexedAt.HasValue,
                                 drive.LastIndexedAt.Value.ToString("yyyy-MM-dd HH:mm"), "-"))
            If Not drive.IsConnected() Then item.ForeColor = Color.Gray
            _driveList.Items.Add(item)
        Next
        _driveList.EndUpdate()

        Dim selectedId = TryCast(_driveCombo.SelectedItem, DriveComboItem)?.DriveId
        _driveCombo.Items.Clear()
        _driveCombo.Items.Add(New DriveComboItem With {
            .DriveId = "", .Text = "全ドライブ"})
        For Each drive In _service.Data.Drives
            _driveCombo.Items.Add(New DriveComboItem With {
                .DriveId = drive.Id, .Text = drive.DisplayName()})
        Next
        _driveCombo.SelectedIndex = 0
        If Not String.IsNullOrEmpty(selectedId) Then
            For i = 0 To _driveCombo.Items.Count - 1
                If DirectCast(_driveCombo.Items(i), DriveComboItem).DriveId = selectedId Then
                    _driveCombo.SelectedIndex = i
                    Exit For
                End If
            Next
        End If
    End Sub

    Private Class DriveComboItem
        Public Property DriveId As String = ""
        Public Property Text As String = ""
        Public Overrides Function ToString() As String
            Return Text
        End Function
    End Class

    Private Function SelectedDrive() As DriveRecord
        If _driveList.SelectedItems.Count = 0 Then Return Nothing
        Return TryCast(_driveList.SelectedItems(0).Tag, DriveRecord)
    End Function

    Private Function SelectedHit() As SearchHit
        If _resultList.SelectedItems.Count = 0 Then Return Nothing
        Return TryCast(_resultList.SelectedItems(0).Tag, SearchHit)
    End Function

    Private Sub SetBusy(busy As Boolean)
        _addButton.Enabled = Not busy
        _refreshButton.Enabled = Not busy
        _removeButton.Enabled = Not busy
        _duplicateButton.Enabled = Not busy
        _compareButton.Enabled = Not busy
        _crossDuplicateButton.Enabled = Not busy
        _copyQueueButton.Enabled = Not busy
        _labelButton.Enabled = Not busy
        _discordButton.Enabled = Not busy
        _cancelButton.Enabled = busy
        UseWaitCursor = busy
    End Sub

    Private Sub OnCancelIndex(sender As Object, e As EventArgs)
        If _indexCts IsNot Nothing Then
            _indexCts.Cancel()
            SetStatus("キャンセル中...")
        End If
    End Sub

    Private Function ProgressReporter(label As String) As Action(Of IndexProgress)
        Return Sub(p) BeginInvoke(Sub()
                                      Dim current = If(p.CurrentPath.Length > 60,
                                                       "..." & p.CurrentPath.Substring(p.CurrentPath.Length - 60),
                                                       p.CurrentPath)
                                      SetStatus($"{label}: {p.Scanned:N0}件走査" &
                                                If(p.Skipped > 0, $" / スキップ{p.Skipped}件", "") &
                                                If(current.Length > 0, $" / {current}", ""))
                                  End Sub)
    End Function

    Private Async Sub OnAddDrive(sender As Object, e As EventArgs)
        Using dialog As New FolderBrowserDialog With {
            .Description = "索引するドライブまたはフォルダを選んでください(NASの共有フォルダも選べます)"}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Dim rootPath = dialog.SelectedPath
            Dim physicalLabel = InputDialog.Prompt(Me, "物理ラベル",
                "物理ラベル名を入力してください(棚・ケース番号等)。空欄でも構いません。", "")
            If physicalLabel Is Nothing Then Return

            SetBusy(True)
            _indexCts = New CancellationTokenSource()
            SetStatus($"索引中: {rootPath}")
            Dim token = _indexCts.Token
            Dim result = Await Task.Run(
                Function() _service.AddOrRefreshDrive(
                    rootPath, physicalLabel, ProgressReporter($"索引中: {rootPath}"), token))
            _indexCts.Dispose()
            _indexCts = Nothing
            SetBusy(False)

            If result.Success Then
                InvalidateComparison()
                _store.SaveLedger(_service.Data)
                RefreshDriveList()
                ShowSkipLogIfAny(result)
                Await NotifyIndexCompleteAsync(result)
                Await AfterDriveConnectedAsync(result)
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
        _indexCts = New CancellationTokenSource()
        SetStatus($"再索引中: {drive.DisplayName()}")
        Dim token = _indexCts.Token
        Dim result = Await Task.Run(
            Function() _service.RefreshDrive(
                drive, ProgressReporter($"再索引中: {drive.DisplayName()}"), token))
        _indexCts.Dispose()
        _indexCts = Nothing
        SetBusy(False)
        If result.Success Then
            InvalidateComparison()
            _store.SaveLedger(_service.Data)
            RefreshDriveList()
            ShowSkipLogIfAny(result)
            Await NotifyIndexCompleteAsync(result)
            Await AfterDriveConnectedAsync(result)
        End If
        SetStatus(result.Message)
        If Not result.Success Then
            MessageBox.Show(result.Message, "再索引", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
    End Sub

    ''' <summary>スキップがあったら理由ログの先頭を表示する。</summary>
    Private Sub ShowSkipLogIfAny(result As ServiceResult)
        If result.Index Is Nothing OrElse result.Index.SkipLog.Count = 0 Then Return
        Dim preview = String.Join(vbLf, result.Index.SkipLog.Take(15))
        If result.Index.SkipLog.Count > 15 Then
            preview &= $"{vbLf}...(ほか{result.Index.SkipLog.Count - 15}件)"
        End If
        MessageBox.Show($"スキップした項目と理由:{vbLf}{preview}",
                        "索引スキップログ", MessageBoxButtons.OK,
                        MessageBoxIcon.Information)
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
            InvalidateComparison()
            _store.SaveLedger(_service.Data)
            RefreshDriveList()
        End If
        SetStatus(result.Message)
    End Sub

    ''' <summary>絞り込み検索(名前・拡張子・サイズ・更新日・ドライブ)。</summary>
    Private Sub RunSearch()
        Dim filter As New SearchFilter With {
            .Query = _searchBox.Text.Trim(),
            .Extensions = SearchFilter.ParseExtensions(_extBox.Text)}
        If Not SearchFilter.TryParseMegabytes(_minSizeBox.Text,
                                              filter.MinSizeBytes) OrElse
           Not SearchFilter.TryParseMegabytes(_maxSizeBox.Text,
                                              filter.MaxSizeBytes) Then
            SetStatus("サイズ(MB)の入力が正しくありません。0以上の数値を入れてください。")
            Return
        End If
        If _fromDate.Checked Then
            filter.ModifiedFromUtc = _fromDate.Value.Date.ToUniversalTime()
        End If
        If _toDate.Checked Then
            filter.ModifiedToUtc = _toDate.Value.Date.AddDays(1).AddTicks(-1).ToUniversalTime()
        End If
        Dim comboItem = TryCast(_driveCombo.SelectedItem, DriveComboItem)
        If comboItem IsNot Nothing Then filter.DriveId = comboItem.DriveId

        If filter.Query.Length = 0 AndAlso Not filter.HasFilterCondition() Then
            SetStatus("検索語か絞り込み条件(拡張子・サイズ・更新日・ドライブ)を入力してください。")
            Return
        End If
        Dim hits = _service.Search(filter)
        ShowHits(hits)
        SetStatus($"検索結果: {hits.Count}件(未接続ドライブの索引も含みます)")
    End Sub

    Private Sub ShowHits(hits As IEnumerable(Of SearchHit))
        _showingComparison = False
        _resultList.BeginUpdate()
        _resultList.Items.Clear()
        For Each hit In hits
            Dim item As New ListViewItem("-") With {.Tag = hit}
            item.SubItems.Add(hit.Entry.Name)
            item.SubItems.Add(hit.Drive.DisplayName())
            item.SubItems.Add(hit.Entry.RelativePath)
            item.SubItems.Add(JapaneseNormalize.FormatBytes(hit.Entry.Size))
            item.SubItems.Add(hit.Entry.LastWriteTimeUtc.ToLocalTime().
                              ToString("yyyy-MM-dd HH:mm"))
            item.SubItems.Add(If(hit.IsConnected, "接続中", "未接続"))
            If Not hit.IsConnected Then item.ForeColor = Color.Gray
            _resultList.Items.Add(item)
        Next
        _resultList.EndUpdate()
    End Sub

    ''' <summary>重複候補(同名・同サイズ)一覧。無料版でも使える。削除はしない。</summary>
    Private Sub OnFindDuplicateCandidates(sender As Object, e As EventArgs)
        Dim groups = _service.FindDuplicateCandidates()
        Dim hits As New List(Of SearchHit)
        For Each group In groups
            hits.AddRange(group.Hits)
        Next
        ShowHits(hits)
        SetStatus($"重複候補: {groups.Count}グループ / {hits.Count}件" &
                  "(同名・同サイズ)。削除は行いません。")
    End Sub

    ''' <summary>
    ''' HDD比較。索引済みの全ドライブを突き合わせ、1台だけにあるファイル(青)と
    ''' 複数台にまたがる重複候補(橙)を色分け表示し、ドライブ別の件数と容量を
    ''' 台帳一覧の比較列へ集計する。重複候補は同名・同サイズの候補で、
    ''' 内容の一致は確認していない(ハッシュ確定は有料版の機能)。
    ''' </summary>
    Private Sub OnCompareDrives(sender As Object, e As EventArgs)
        If _service.Data.Drives.Count = 0 Then
            SetStatus("台帳にドライブが登録されていません。先にフォルダを追加して索引してください。")
            Return
        End If
        Dim result = _service.CompareDrives()
        _comparisonSummaries = result.Summaries.ToDictionary(
            Function(summary) summary.Drive.Id)
        RefreshDriveList()
        ShowComparisonHits(result.Hits)
        SetStatus($"HDD比較: 1台だけ {result.OnlyCount():N0}件(青) / " &
                  $"重複候補 {result.DuplicateCandidateCount():N0}件(橙)" &
                  "(同名・同サイズの候補、内容の一致は未確認)。" &
                  "ドライブ別の件数と容量は台帳一覧の比較列に表示しています。")
    End Sub

    Private Sub ShowComparisonHits(hits As IEnumerable(Of DriveComparisonHit))
        _showingComparison = True
        _resultList.BeginUpdate()
        _resultList.Items.Clear()
        For Each comparisonHit In hits
            Dim hit = comparisonHit.Hit
            Dim item As New ListViewItem(comparisonHit.Label()) With {.Tag = hit}
            item.SubItems.Add(hit.Entry.Name)
            item.SubItems.Add(hit.Drive.DisplayName())
            item.SubItems.Add(hit.Entry.RelativePath)
            item.SubItems.Add(JapaneseNormalize.FormatBytes(hit.Entry.Size))
            item.SubItems.Add(hit.Entry.LastWriteTimeUtc.ToLocalTime().
                              ToString("yyyy-MM-dd HH:mm"))
            item.SubItems.Add(If(hit.IsConnected, "接続中", "未接続"))
            item.BackColor = If(
                comparisonHit.Kind = DriveComparisonKind.DuplicateCandidate,
                Color.FromArgb(254, 226, 199), Color.FromArgb(219, 234, 254))
            If Not hit.IsConnected Then item.ForeColor = Color.Gray
            _resultList.Items.Add(item)
        Next
        _resultList.EndUpdate()
    End Sub

    ''' <summary>
    ''' 台帳が変わったら比較集計を破棄し、比較表示中の結果行も消す
    ''' (削除したドライブの行や古い判定が残らないようにする)。
    ''' </summary>
    Private Sub InvalidateComparison()
        _comparisonSummaries = Nothing
        If _showingComparison Then
            _resultList.Items.Clear()
            _showingComparison = False
        End If
    End Sub

    ''' <summary>件数と容量の表示(例: 3件 / 1.2MB)。0バイトは0Bと書く。</summary>
    Private Shared Function FormatCountBytes(count As Integer, bytes As Long) As String
        Return $"{count:N0}件 / {If(bytes = 0, "0B", JapaneseNormalize.FormatBytes(bytes))}"
    End Function

    Private Sub OnResultDoubleClick(sender As Object, e As EventArgs)
        Dim hit = SelectedHit()
        If hit Is Nothing Then Return
        If Not hit.IsConnected Then
            ' 文字が変わっただけなら識別子で探し直して開く
            Dim resolved = VolumeIdentity.TryResolveRoot(hit.Drive)
            If resolved IsNot Nothing Then
                hit.Drive.LastKnownRootPath = resolved
                _store.SaveLedger(_service.Data)
                RefreshDriveList()
                hit.IsConnected = True
            End If
        End If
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
    ' OnCrossDuplicates / OnCopyQueue / OnPrintLabels / OnDiscordSettings /
    ' NotifyIndexCompleteAsync / AfterDriveConnectedAsync /
    ' CheckCopyQueueOnStartupAsync は無料版(MainForm.Free.vb)と
    ' 有料版(MainForm.Pro.vb)で実装が分かれる。
End Class
