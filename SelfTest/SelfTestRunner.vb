Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Threading

''' <summary>
''' 自動検証(--selftest)。一時フォルダだけを使い、実ドライブは走査しない。
''' 索引作成、未接続状態での検索、表記ゆれ検索、保存/読み込み、ボリューム追従と、
''' 無料版では3台制限、有料版では重複検出・差分索引等を機械判定する。
''' 有料版のテスト本体は有料版側の SelfTestPro.vb にある。
''' 全合格なら終了コード0、1件でも不合格なら1。
''' </summary>
Partial Public Module SelfTestRunner

    Private Class Result
        Public Name As String
        Public Passed As Boolean
        Public Detail As String
    End Class

    Private ReadOnly _results As New List(Of Result)
    Private _outputDir As String
    Private _workDir As String

    Public Function Run(outputDir As String) As Integer
        _outputDir = Path.GetFullPath(outputDir)
        _workDir = Path.Combine(_outputDir, "work")
        Directory.CreateDirectory(_outputDir)
        _results.Clear()
        Try
            PrepareWorkFolders()
            TestNormalize()
            TestEditionGates()
            TestIndexAndSearch()
#If Not PRO Then
            TestFreeDriveLimit()
#End If
            TestSaveLoadRoundTrip()
            TestOfflineSearch()
#If PRO Then
            TestProFeatures()
            TestDifferentialIndex()
#End If
            TestVolumeMatching()
            TestFilteredSearch()
            TestDuplicateCandidatesFree()
            TestDriveComparison()
            TestIncrementalIndex()
            TestRemoveDrive()
        Catch ex As Exception
            Record("selftest全体の実行", False,
                   $"予期しない例外: {ex.GetType().Name}: {ex.Message}")
        End Try

        Dim passed = _results.Where(Function(r) r.Passed).Count()
        Dim failed = _results.Count - passed
        Dim sb As New StringBuilder()
        sb.AppendLine($"外付けHDD索引台帳({EditionGate.DisplayName()}) selftest {DateTime.Now:yyyy-MM-dd HH:mm:ss}")
        sb.AppendLine($"出力先: {_outputDir}")
        sb.AppendLine(New String("-"c, 60))
        For Each r In _results
            sb.AppendLine($"[{If(r.Passed, "PASS", "FAIL")}] {r.Name}" &
                          If(String.IsNullOrEmpty(r.Detail), "", $" - {r.Detail}"))
        Next
        sb.AppendLine(New String("-"c, 60))
        sb.AppendLine($"合格 {passed} / 全{_results.Count} 件、不合格 {failed} 件")
        sb.AppendLine(If(failed = 0, "結果: 全項目合格", "結果: 不合格あり"))

        Dim logText = sb.ToString()
        File.WriteAllText(Path.Combine(_outputDir, "selftest.log"),
                          logText, New UTF8Encoding(False))
        Try
            Console.WriteLine(logText)
        Catch
            ' GUIアプリのためコンソールが無い場合はログファイルのみ
        End Try
        Return If(failed = 0, 0, 1)
    End Function

    ' ---------------- 判定ヘルパー ----------------

    Private Sub Record(name As String, passed As Boolean, Optional detail As String = "")
        _results.Add(New Result With {.Name = name, .Passed = passed, .Detail = detail})
    End Sub

    Private Sub Check(name As String, condition As Boolean, Optional detail As String = "")
        Record(name, condition, detail)
    End Sub

    Private Sub CheckEqual(Of T)(name As String, expected As T, actual As T)
        Dim ok = EqualityComparer(Of T).Default.Equals(expected, actual)
        Record(name, ok, If(ok, "", $"期待=[{expected}] 実際=[{actual}]"))
    End Sub

    ' ---------------- テストデータ ----------------

    Private _driveA As String
    Private _driveB As String
    Private _driveC As String
    Private _driveD As String
    Private _service As LedgerService

    Private Sub PrepareWorkFolders()
        If Directory.Exists(_workDir) Then Directory.Delete(_workDir, True)
        _driveA = Path.Combine(_workDir, "driveA")
        _driveB = Path.Combine(_workDir, "driveB")
        _driveC = Path.Combine(_workDir, "driveC")
        _driveD = Path.Combine(_workDir, "driveD")

        ' A: ゼロ埋め巻数、半角カナ、重複候補
        WriteFile(_driveA, "漫画\テスト作品 第01巻.zip", New String("a"c, 100))
        WriteFile(_driveA, "写真\ｶﾀｶﾅ写真.jpg", New String("b"c, 50))
        WriteFile(_driveA, "readme.txt", "hello")
        WriteFile(_driveA, "共通\重複ファイル.bin", New String("x"c, 64))

        ' B: ひらがな表記+ゼロ埋めなし(表記ゆれでAと同名扱い)、重複候補
        WriteFile(_driveB, "漫画\てすと作品 第1巻.zip", New String("c"c, 100))
        WriteFile(_driveB, "共通\重複ファイル.bin", New String("y"c, 64))
        WriteFile(_driveB, "動画\サンプル動画.mp4", New String("d"c, 200))

        ' C: 長音・中点、全角英数
        WriteFile(_driveC, "音楽\サンプル・ソング.mp3", New String("e"c, 80))
        WriteFile(_driveC, "ＡＢＣファイル.txt", "abc")

        ' D: 無料版の4台目用
        WriteFile(_driveD, "その他\四台目.txt", "fourth")

        _service = New LedgerService(New LedgerData())
    End Sub

    Private Sub WriteFile(root As String, relativePath As String, contents As String)
        Dim fullPath = Path.Combine(root, relativePath)
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath))
        File.WriteAllText(fullPath, contents, New UTF8Encoding(False))
    End Sub

    ' ---------------- 1. 表記ゆれ正規化 ----------------

    Private Sub TestNormalize()
        CheckEqual("正規化: カタカナとひらがな",
                   JapaneseNormalize.Normalize("テスト作品"),
                   JapaneseNormalize.Normalize("てすと作品"))
        CheckEqual("正規化: 半角カナと全角カナ",
                   JapaneseNormalize.Normalize("ｶﾀｶﾅ"),
                   JapaneseNormalize.Normalize("カタカナ"))
        CheckEqual("正規化: 全角英数と半角英数",
                   JapaneseNormalize.Normalize("ＡＢＣ１２３"),
                   JapaneseNormalize.Normalize("abc123"))
        CheckEqual("正規化: 小書きかな",
                   JapaneseNormalize.Normalize("きょう"),
                   JapaneseNormalize.Normalize("きよう"))
        CheckEqual("正規化: 長音と中点",
                   JapaneseNormalize.Normalize("サンプル・ソング"),
                   JapaneseNormalize.Normalize("さんぷるそんぐ"))
        CheckEqual("正規化: 数字のゼロ埋め",
                   JapaneseNormalize.Normalize("第01巻"),
                   JapaneseNormalize.Normalize("第1巻"))
        CheckEqual("正規化: 空白と区切り記号",
                   JapaneseNormalize.Normalize("My File-Name_test"),
                   JapaneseNormalize.Normalize("myfilename test"))
        CheckEqual("容量表示: GB", "1.5GB",
                   JapaneseNormalize.FormatBytes(CLng(1.5 * 1024 * 1024 * 1024)))
        CheckEqual("容量表示: 0はハイフン", "-",
                   JapaneseNormalize.FormatBytes(0))
    End Sub

    ' ---------------- 2. 無料版/有料版の制限 ----------------

    Private Sub TestEditionGates()
#If PRO Then
        Check("有料版: IsProが真", EditionGate.IsPro)
        CheckEqual("有料版: 上限は無制限(-1)", -1, EditionGate.MaxDrives)
        Check("有料版: 100台登録済みでも追加可", EditionGate.CanAddDrive(100))
        Check("有料版: 重複候補一覧が使える", EditionGate.CanListDuplicateCandidates)
        Check("有料版: 増分再スキャンが使える", EditionGate.CanIncrementalIndex)
        Check("有料版: 横断重複・回収提示が使える", EditionGate.CanCrossDriveDuplicateAnalysis)
        Check("有料版: コピー予約が使える", EditionGate.CanCopyQueue)
        Check("有料版: ラベル印刷が使える", EditionGate.CanPrintLabels)
        Check("有料版: Discord通知が使える", EditionGate.CanDiscordNotify)
#Else
        Check("無料版: IsProが偽", Not EditionGate.IsPro)
        CheckEqual("無料版: 上限は3台", 3, EditionGate.MaxDrives)
        Check("無料版: 2台登録済みなら追加可", EditionGate.CanAddDrive(2))
        Check("無料版: 3台登録済みなら追加不可", Not EditionGate.CanAddDrive(3))
        Check("無料版: 重複候補一覧は使える", EditionGate.CanListDuplicateCandidates)
        Check("無料版: 増分再スキャンは使える", EditionGate.CanIncrementalIndex)
        Check("無料版: 横断重複・回収提示は不可", Not EditionGate.CanCrossDriveDuplicateAnalysis)
        Check("無料版: コピー予約は不可", Not EditionGate.CanCopyQueue)
        Check("無料版: ラベル印刷は不可", Not EditionGate.CanPrintLabels)
        Check("無料版: Discord通知は不可", Not EditionGate.CanDiscordNotify)
        Check("無料版: 案内文に有料版と価格が入る",
              EditionGate.ProOnlyMessage("コピー予約").Contains("有料版(980円)"))
#End If
        Check("HDD比較(色分け・集計)は無料版でも使える", EditionGate.CanCompareDrives)
    End Sub

    ' ---------------- 3. 索引作成と検索 ----------------

    Private Sub TestIndexAndSearch()
        Dim resultA = _service.AddOrRefreshDrive(_driveA, "棚1-ケースA")
        Dim resultB = _service.AddOrRefreshDrive(_driveB, "棚1-ケースB")
        Dim resultC = _service.AddOrRefreshDrive(_driveC, "棚2-ケースC")

        Check("索引: A登録成功", resultA.Success, resultA.Message)
        Check("索引: B登録成功", resultB.Success, resultB.Message)
        Check("索引: C登録成功", resultC.Success, resultC.Message)
        CheckEqual("索引: Aのファイル数", 4, resultA.Drive.Entries.Count)
        CheckEqual("索引: Bのファイル数", 3, resultB.Drive.Entries.Count)
        CheckEqual("索引: Cのファイル数", 2, resultC.Drive.Entries.Count)
        Check("索引: 物理ラベルを保持", resultA.Drive.PhysicalLabel = "棚1-ケースA")
        Check("索引: 最終索引日時が入る", resultA.Drive.LastIndexedAt.HasValue)
        Check("索引: 初回索引は差分索引にならない",
              resultA.Index IsNot Nothing AndAlso Not resultA.Index.WasDifferential)

        Dim hits = _service.Search("てすと作品")
        CheckEqual("検索: ひらがな検索でA/B両方ヒット", 2, hits.Count)
        Check("検索: 結果に物理ラベルが付く",
              hits.Any(Function(h) h.Drive.PhysicalLabel = "棚1-ケースA") AndAlso
              hits.Any(Function(h) h.Drive.PhysicalLabel = "棚1-ケースB"))

        CheckEqual("検索: 全角カナで半角カナのファイルがヒット",
                   1, _service.Search("カタカナ写真").Count)
        CheckEqual("検索: 半角英字で全角英数のファイルがヒット",
                   1, _service.Search("abc").Count)
        CheckEqual("検索: 長音なし表記でヒット",
                   1, _service.Search("さんぷるそんぐ").Count)
        CheckEqual("検索: ゼロ埋めなし巻数で両方ヒット",
                   2, _service.Search("第1巻").Count)
        CheckEqual("検索: フォルダ名でもヒット",
                   2, _service.Search("漫画").Count)
        CheckEqual("検索: 無い名前は0件",
                   0, _service.Search("存在しないファイル名xyz").Count)
        CheckEqual("検索: 空の検索語は0件", 0, _service.Search("").Count)
    End Sub

#If Not PRO Then
    ' ---------------- 4. 無料版3台制限 ----------------

    Private Sub TestFreeDriveLimit()
        CheckEqual("制限: 登録済みは3台", 3, _service.Data.Drives.Count)
        Dim resultD = _service.AddOrRefreshDrive(_driveD, "棚3-ケースD")
        Check("制限: 無料版の4台目は拒否", Not resultD.Success, resultD.Message)
        Check("制限: 拒否理由に上限が書かれている",
              resultD.Message.Contains("3台"))
        CheckEqual("制限: 拒否後も3台のまま", 3, _service.Data.Drives.Count)

        ' 登録済みドライブの再索引は上限に達していても可能
        Dim refresh = _service.RefreshDrive(_service.Data.Drives(0))
        Check("制限: 登録済みの再索引は可能", refresh.Success, refresh.Message)
    End Sub

#End If

    ' ---------------- 5. 保存/読み込み ----------------

    Private Sub TestSaveLoadRoundTrip()
        Dim storeDir = Path.Combine(_workDir, "store")
        Dim store As New LedgerStore(storeDir)
        store.SaveLedger(_service.Data)
        Check("保存: ledger.jsonが作られる", File.Exists(store.LedgerPath))

        Dim loaded = store.LoadLedger()
        CheckEqual("保存: 読み込み後の台数", 3, loaded.Drives.Count)
        Dim loadedA = loaded.Drives.First(Function(d) d.PhysicalLabel = "棚1-ケースA")
        CheckEqual("保存: 読み込み後のファイル数", 4, loadedA.Entries.Count)
        Check("保存: 正規化済み名前も保持",
              loadedA.Entries.All(Function(e) e.NormalizedName.Length > 0))

        Check("保存: ボリューム識別子欄が往復する",
              loadedA.VolumeGuid IsNot Nothing AndAlso loadedA.VolumeSerial IsNot Nothing)
        Dim loadedService As New LedgerService(loaded)
        CheckEqual("保存: 読み込み直後でも検索できる",
                   2, loadedService.Search("てすと作品").Count)

        Dim settings As New AppSettings With {
            .DiscordWebhookUrl = "https://example.invalid/webhook",
            .NotifyOnIndexComplete = True}
        store.SaveSettings(settings)
        Dim loadedSettings = store.LoadSettings()
        Check("保存: 設定の往復",
              loadedSettings.DiscordWebhookUrl = settings.DiscordWebhookUrl AndAlso
              loadedSettings.NotifyOnIndexComplete)
    End Sub

    ' ---------------- 6. 未接続状態での検索 ----------------

    Private Sub TestOfflineSearch()
        Dim offlinePath = _driveB & "_offline"
        Directory.Move(_driveB, offlinePath)
        Try
            Dim driveB = _service.Data.Drives.First(
                Function(d) d.PhysicalLabel = "棚1-ケースB")
            Check("未接続: 接続状態が未接続になる", Not driveB.IsConnected())

            Dim hits = _service.Search("サンプル動画")
            CheckEqual("未接続: 未接続ドライブの索引から検索できる", 1, hits.Count)
            Check("未接続: 結果が未接続として返る",
                  hits.Count = 1 AndAlso Not hits(0).IsConnected)
            Check("未接続: どのドライブか分かる",
                  hits.Count = 1 AndAlso hits(0).Drive.PhysicalLabel = "棚1-ケースB")

            Dim refresh = _service.RefreshDrive(driveB)
            Check("未接続: 再索引は失敗を返す(台帳は消えない)",
                  Not refresh.Success AndAlso driveB.Entries.Count = 3)
        Finally
            Directory.Move(offlinePath, _driveB)
        End Try
    End Sub

    ' ---------------- 9. ボリューム追従 ----------------

    Private Sub TestVolumeMatching()
        Dim drives As New List(Of DriveRecord) From {
            New DriveRecord With {
                .PhysicalLabel = "棚9", .VolumeSerial = "1A2B3C4D",
                .VolumeLabel = "BACKUP", .LastKnownRootPath = "E:\"},
            New DriveRecord With {
                .PhysicalLabel = "NAS共有", .VolumeSerial = "",
                .LastKnownRootPath = "\\nas\share"}
        }

        Dim matched = VolumeIdentity.FindMatchingDrive(drives, "1a2b3c4d", "F:\")
        Check("ボリューム追従: 文字が変わってもシリアルで一致",
              matched IsNot Nothing AndAlso matched.PhysicalLabel = "棚9")
        Check("ボリューム追従: 未知のシリアルは不一致",
              VolumeIdentity.FindMatchingDrive(drives, "FFFFFFFF", "G:\") Is Nothing)
        Dim uncMatched = VolumeIdentity.FindMatchingDrive(
            drives, "", "\\nas\share\")
        Check("ボリューム追従: UNCはパスで一致",
              uncMatched IsNot Nothing AndAlso uncMatched.PhysicalLabel = "NAS共有")
        Check("ボリューム追従: 別のUNCは不一致",
              VolumeIdentity.FindMatchingDrive(drives, "", "\\nas\other") Is Nothing)

        Dim folderDrives As New List(Of DriveRecord) From {
            New DriveRecord With {
                .PhysicalLabel = "漫画フォルダ", .VolumeSerial = "1A2B3C4D",
                .LastKnownRootPath = "E:\漫画"}
        }
        Dim folderMatched = VolumeIdentity.FindMatchingDrive(
            folderDrives, "1A2B3C4D", "F:\漫画")
        Check("ボリューム追従: 同じフォルダは文字変更に追従",
              folderMatched IsNot Nothing AndAlso
              folderMatched.PhysicalLabel = "漫画フォルダ")
        Check("ボリューム追従: 同じドライブ内の別フォルダは別対象",
              VolumeIdentity.FindMatchingDrive(
                  folderDrives, "1A2B3C4D", "E:\写真") Is Nothing)

        Dim guidDrives As New List(Of DriveRecord) From {
            New DriveRecord With {
                .PhysicalLabel = "棚10", .VolumeSerial = "",
                .VolumeGuid = "\\?\Volume{11111111-2222-3333-4444-555555555555}\",
                .LastKnownRootPath = "E:\漫画"}
        }
        Dim guidMatched = VolumeIdentity.FindMatchingDrive(
            guidDrives, "", "F:\漫画",
            "\\?\volume{11111111-2222-3333-4444-555555555555}\")
        Check("ボリューム識別子: GUIDで文字変更に追従",
              guidMatched IsNot Nothing AndAlso guidMatched.PhysicalLabel = "棚10")
        Check("ボリューム識別子: 別GUIDは不一致",
              VolumeIdentity.FindMatchingDrive(
                  guidDrives, "", "F:\漫画",
                  "\\?\Volume{99999999-8888-7777-6666-555555555555}\") Is Nothing)

        Dim candidates As New List(Of VolumeCandidate) From {
            New VolumeCandidate With {.RootPath = "G:\", .Serial = "DEADBEEF",
                                      .Guid = "\\?\Volume{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}\"},
            New VolumeCandidate With {.RootPath = "F:\", .Serial = "",
                                      .Guid = "\\?\Volume{11111111-2222-3333-4444-555555555555}\"}
        }
        CheckEqual("ボリューム識別子: 候補から現在のルートを開ける",
                   "F:\漫画",
                   VolumeIdentity.FindRootAmongCandidates(guidDrives(0), candidates))
        Dim dupSerialCandidates As New List(Of VolumeCandidate) From {
            New VolumeCandidate With {.RootPath = "G:\", .Serial = "1A2B3C4D",
                                      .Guid = "\\?\Volume{99999999-8888-7777-6666-555555555555}\"},
            New VolumeCandidate With {.RootPath = "F:\", .Serial = "1A2B3C4D",
                                      .Guid = "\\?\Volume{11111111-2222-3333-4444-555555555555}\"}
        }
        Dim guidDrive As New DriveRecord With {
            .VolumeSerial = "1A2B3C4D",
            .VolumeGuid = "\\?\Volume{11111111-2222-3333-4444-555555555555}\",
            .LastKnownRootPath = "E:\漫画"}
        CheckEqual("ボリューム識別子: シリアル重複時はGUID一致を優先",
                   "F:\漫画",
                   VolumeIdentity.FindRootAmongCandidates(guidDrive, dupSerialCandidates))
        Check("ボリューム識別子: 識別子なしは候補から探せない",
              VolumeIdentity.FindRootAmongCandidates(
                  New DriveRecord With {.LastKnownRootPath = "E:\"}, candidates) Is Nothing)
    End Sub

    ' ---------------- 10. 台帳から削除 ----------------

    Private Sub TestRemoveDrive()
        Dim service As New LedgerService(New LedgerData())
        Dim added = service.AddOrRefreshDrive(_driveD, "棚3-ケースD")
        Check("削除: 削除用に登録できる", added.Success, added.Message)
        Dim result = service.RemoveDrive(added.Drive)
        Check("削除: 台帳から削除できる", result.Success, result.Message)
        CheckEqual("削除: 残り0台", 0, service.Data.Drives.Count)
        Check("削除: 実ファイルは消えていない",
              File.Exists(Path.Combine(_driveD, "その他\四台目.txt")))
    End Sub

    ' ---------------- 11. 絞り込み検索 ----------------

    Private Sub TestFilteredSearch()
        Dim byExt = _service.Search(New SearchFilter With {
            .Extensions = SearchFilter.ParseExtensions("zip")})
        CheckEqual("絞り込み: 拡張子zipで2件", 2, byExt.Count)
        CheckEqual("絞り込み: 拡張子はドット・大小文字を問わない",
                   1, _service.Search(New SearchFilter With {
                       .Extensions = SearchFilter.ParseExtensions(".MP4")}).Count)
        CheckEqual("絞り込み: 複数拡張子",
                   3, _service.Search(New SearchFilter With {
                       .Extensions = SearchFilter.ParseExtensions("zip,mp4")}).Count)
        CheckEqual("絞り込み: 名前+拡張子",
                   1, _service.Search(New SearchFilter With {
                       .Query = "サンプル",
                       .Extensions = SearchFilter.ParseExtensions("mp4")}).Count)
        Dim allEntries = _service.Data.Drives.SelectMany(Function(d) d.Entries).ToList()
        CheckEqual("絞り込み: サイズ下限(90バイト以上)",
                   allEntries.Where(Function(e) e.Size >= 90).Count(),
                   _service.Search(New SearchFilter With {
                       .MinSizeBytes = 90}).Count)
        CheckEqual("絞り込み: サイズ上限(10バイト以下)",
                   allEntries.Where(Function(e) e.Size <= 10).Count(),
                   _service.Search(New SearchFilter With {
                       .MaxSizeBytes = 10}).Count)
        CheckEqual("絞り込み: サイズ範囲(60〜90バイト)",
                   allEntries.Where(Function(e) e.Size >= 60 AndAlso e.Size <= 90).Count(),
                   _service.Search(New SearchFilter With {
                       .MinSizeBytes = 60, .MaxSizeBytes = 90}).Count)

        Dim driveA = _service.Data.Drives.First(
            Function(d) d.PhysicalLabel = "棚1-ケースA")
        CheckEqual("絞り込み: ドライブ指定でAの全件",
                   driveA.Entries.Count,
                   _service.Search(New SearchFilter With {
                       .DriveId = driveA.Id}).Count)
        CheckEqual("絞り込み: ドライブ指定+拡張子",
                   1, _service.Search(New SearchFilter With {
                       .DriveId = driveA.Id,
                       .Extensions = SearchFilter.ParseExtensions("zip")}).Count)

        Dim oldUtc = New DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        Dim readme = driveA.Entries.First(Function(e) e.Name = "readme.txt")
        Dim originalWrite = readme.LastWriteTimeUtc
        readme.LastWriteTimeUtc = oldUtc
        Try
            CheckEqual("絞り込み: 更新日上限で古い1件だけ",
                       1, _service.Search(New SearchFilter With {
                           .ModifiedToUtc = oldUtc.AddDays(1)}).Count)
            CheckEqual("絞り込み: 更新日下限で古い1件を除く",
                       _service.Data.Drives.Sum(Function(d) d.Entries.Count) - 1,
                       _service.Search(New SearchFilter With {
                           .ModifiedFromUtc = oldUtc.AddDays(1)}).Count)
        Finally
            readme.LastWriteTimeUtc = originalWrite
        End Try
        Dim parsedBytes As Long?
        Check("絞り込み: サイズMB変換(1.5MB)",
              SearchFilter.TryParseMegabytes("1.5", parsedBytes) AndAlso
              parsedBytes.HasValue AndAlso parsedBytes.Value = 1572864L)
        Check("絞り込み: サイズ空欄は未指定",
              SearchFilter.TryParseMegabytes("", parsedBytes) AndAlso
              Not parsedBytes.HasValue)
        Check("絞り込み: 大きすぎるサイズは拒否(オーバーフロー防止)",
              Not SearchFilter.TryParseMegabytes("1e20", parsedBytes))
        Check("絞り込み: 負のサイズは拒否",
              Not SearchFilter.TryParseMegabytes("-1", parsedBytes))
        CheckEqual("絞り込み: 条件なし・名前空は0件",
                   0, _service.Search(New SearchFilter()).Count)
    End Sub

    ' ---------------- 12. 重複候補一覧(無料版) ----------------

    Private Sub TestDuplicateCandidatesFree()
        Dim groups = _service.FindDuplicateCandidates()
        CheckEqual("重複候補: 2グループ(巻数表記ゆれ+同名同サイズ)", 2, groups.Count)
        Check("重複候補: 各グループ2件",
              groups.All(Function(g) g.Hits.Count = 2))
        Check("重複候補: 複数HDD間にまたがる",
              groups.All(Function(g) g.DriveCount() = 2))
        Check("重複候補: 代表名が取れる",
              groups.All(Function(g) g.DisplayName().Length > 0))
    End Sub

    ' ---------------- 12b. HDD比較(1台だけ/重複候補の色分け+ドライブ別集計) ----------------

    Private Sub TestDriveComparison()
        ' A/B/Cの索引済みデータで判定する。
        ' 重複候補: テスト作品 第01巻.zip(A 100B)とてすと作品 第1巻.zip(B 100B)、
        '           重複ファイル.bin(A/B 64B)。それ以外は1台だけ。
        Dim result = _service.CompareDrives()
        CheckEqual("HDD比較: 全件が判定される", 9, result.Hits.Count)
        CheckEqual("HDD比較: 1台だけは5件", 5, result.OnlyCount())
        CheckEqual("HDD比較: 重複候補は4件", 4, result.DuplicateCandidateCount())
        Check("HDD比較: 重複候補は複数台にまたがる",
              result.Hits.Where(Function(h) h.Kind = DriveComparisonKind.DuplicateCandidate).
                  All(Function(h) h.DriveCount = 2 AndAlso h.CopyCount = 2))
        Check("HDD比較: 1台だけは1台にしかない",
              result.Hits.Where(Function(h) h.Kind = DriveComparisonKind.OnlyOnOneDrive).
                  All(Function(h) h.DriveCount = 1))
        Check("HDD比較: 重複は候補と明記される",
              result.Hits.Where(Function(h) h.Kind = DriveComparisonKind.DuplicateCandidate).
                  All(Function(h) h.Label().Contains("重複候補") AndAlso
                                  h.Label().Contains("(2台)")))
        Check("HDD比較: 1台だけの表示文",
              result.Hits.Where(Function(h) h.Kind = DriveComparisonKind.OnlyOnOneDrive).
                  All(Function(h) h.Label() = "1台だけ"))
        Check("HDD比較: 重複候補が先に並ぶ",
              result.Hits(0).Kind = DriveComparisonKind.DuplicateCandidate AndAlso
              result.Hits(0).Hit.Entry.Size = 100)

        ' ドライブ別集計(件数と容量)
        CheckEqual("HDD比較: 集計は3台分", 3, result.Summaries.Count)
        Dim summaryA = result.Summaries.First(
            Function(x) x.Drive.PhysicalLabel = "棚1-ケースA")
        CheckEqual("HDD比較: Aの全件数", 4, summaryA.TotalCount)
        CheckEqual("HDD比較: Aの全容量", 219L, summaryA.TotalBytes)
        CheckEqual("HDD比較: Aの1台だけ件数", 2, summaryA.OnlyCount)
        CheckEqual("HDD比較: Aの1台だけ容量", 55L, summaryA.OnlyBytes)
        CheckEqual("HDD比較: Aの重複候補件数", 2, summaryA.DuplicateCandidateCount)
        CheckEqual("HDD比較: Aの重複候補容量", 164L, summaryA.DuplicateCandidateBytes)
        Dim summaryB = result.Summaries.First(
            Function(x) x.Drive.PhysicalLabel = "棚1-ケースB")
        CheckEqual("HDD比較: Bの1台だけ件数", 1, summaryB.OnlyCount)
        CheckEqual("HDD比較: Bの1台だけ容量", 200L, summaryB.OnlyBytes)
        CheckEqual("HDD比較: Bの重複候補容量", 164L, summaryB.DuplicateCandidateBytes)
        Dim summaryC = result.Summaries.First(
            Function(x) x.Drive.PhysicalLabel = "棚2-ケースC")
        CheckEqual("HDD比較: Cは全件1台だけ", 2, summaryC.OnlyCount)
        CheckEqual("HDD比較: Cの重複候補は0件", 0, summaryC.DuplicateCandidateCount)
        CheckEqual("HDD比較: Cの重複候補容量は0", 0L, summaryC.DuplicateCandidateBytes)
        Check("HDD比較: 集計の内訳が合計と合う",
              result.Summaries.All(
                  Function(x) x.OnlyCount + x.DuplicateCandidateCount = x.TotalCount AndAlso
                              x.OnlyBytes + x.DuplicateCandidateBytes = x.TotalBytes))

        ' 同一ドライブ内にだけ複数ある場合・0バイト・同名でサイズ違い
        Dim driveX As New DriveRecord With {.PhysicalLabel = "棚X"}
        driveX.Entries.Add(MakeEntry("a\same.txt", 10))
        driveX.Entries.Add(MakeEntry("b\same.txt", 10))
        driveX.Entries.Add(MakeEntry("zero.dat", 0))
        driveX.Entries.Add(MakeEntry("diff.bin", 10))
        Dim driveY As New DriveRecord With {.PhysicalLabel = "棚Y"}
        driveY.Entries.Add(MakeEntry("zero.dat", 0))
        driveY.Entries.Add(MakeEntry("diff.bin", 20))
        Dim synthetic As New LedgerService(New LedgerData With {
            .Drives = New List(Of DriveRecord) From {driveX, driveY}})
        Dim syntheticResult = synthetic.CompareDrives()
        Dim sameHits = syntheticResult.Hits.Where(
            Function(h) h.Hit.Entry.Name = "same.txt").ToList()
        Check("HDD比較: 同一ドライブ内だけの複数は1台だけ",
              sameHits.Count = 2 AndAlso
              sameHits.All(Function(h) h.Kind = DriveComparisonKind.OnlyOnOneDrive AndAlso
                                       h.DriveCount = 1 AndAlso h.CopyCount = 2))
        Check("HDD比較: 同一ドライブ内の件数が併記される",
              sameHits.All(Function(h) h.Label().Contains("同一ドライブ内2件")))
        Check("HDD比較: 0バイトでも複数台にあれば重複候補",
              syntheticResult.Hits.Where(Function(h) h.Hit.Entry.Name = "zero.dat").
                  All(Function(h) h.Kind = DriveComparisonKind.DuplicateCandidate))
        Check("HDD比較: 同名でもサイズが違えば1台だけ",
              syntheticResult.Hits.Where(Function(h) h.Hit.Entry.Name = "diff.bin").
                  All(Function(h) h.Kind = DriveComparisonKind.OnlyOnOneDrive))
        Dim summaryX = syntheticResult.Summaries.First(
            Function(x) x.Drive.PhysicalLabel = "棚X")
        CheckEqual("HDD比較: Xの全容量", 30L, summaryX.TotalBytes)
        CheckEqual("HDD比較: Xの重複候補は0バイト1件", 1, summaryX.DuplicateCandidateCount)
        CheckEqual("HDD比較: Xの重複候補容量は0", 0L, summaryX.DuplicateCandidateBytes)

        ' ドライブ未登録でも落ちない
        Dim emptyResult = New LedgerService(New LedgerData()).CompareDrives()
        Check("HDD比較: 未登録なら0件",
              emptyResult.Hits.Count = 0 AndAlso emptyResult.Summaries.Count = 0)
    End Sub

    Private Function MakeEntry(relativePath As String, size As Long) As FileEntry
        Dim name = Path.GetFileName(relativePath)
        Return New FileEntry With {
            .RelativePath = relativePath, .Name = name, .Size = size,
            .NormalizedName = JapaneseNormalize.Normalize(name),
            .NormalizedPath = JapaneseNormalize.Normalize(relativePath)}
    End Function

    ' ---------------- 13. 増分再スキャン(進捗・キャンセル・スキップ理由) ----------------

    Private Sub TestIncrementalIndex()
        Dim rootE = Path.Combine(_workDir, "driveE")
        WriteFile(rootE, "a.txt", "aaaa")
        WriteFile(rootE, "sub\b.txt", "bbbbbb")
        WriteFile(rootE, "c.txt", "cc")
        Dim service As New LedgerService(New LedgerData())
        Dim progressCount = 0
        Dim first = service.AddOrRefreshDrive(
            rootE, "棚E", Sub(p) progressCount += 1)
        Check("増分: 初回登録成功", first.Success, first.Message)
        Check("増分: 進捗が通知される", progressCount > 0)
        Check("増分: 初回はフル走査",
              first.Index IsNot Nothing AndAlso Not first.Index.WasDifferential)

        ' 追加1、更新1、削除1、不変1、システムファイル1(スキップ)
        WriteFile(rootE, "d.txt", "dddd")
        WriteFile(rootE, "a.txt", "aaaa-changed")
        File.Delete(Path.Combine(rootE, "c.txt"))
        Dim systemPath = Path.Combine(rootE, "system.dat")
        File.WriteAllText(systemPath, "sys")
        File.SetAttributes(systemPath, FileAttributes.System)

        Dim second = service.RefreshDrive(first.Drive)
        Check("増分: 再索引成功", second.Success, second.Message)
        Check("増分: 差分として実行される",
              second.Index IsNot Nothing AndAlso second.Index.WasDifferential)
        CheckEqual("増分: 追加1件", 1, second.Index.Added)
        CheckEqual("増分: 更新1件", 1, second.Index.Updated)
        CheckEqual("増分: 削除1件", 1, second.Index.Removed)
        CheckEqual("増分: 不変1件", 1, second.Index.Unchanged)
        CheckEqual("増分: スキップ1件", 1, second.Index.Skipped)
        Check("増分: スキップ理由ログが残る",
              second.Index.SkipLog.Any(
                  Function(line) line.Contains("system.dat") AndAlso
                                 line.Contains("システムファイル")))
        CheckEqual("増分: 合計3件", 3, second.Index.TotalFiles)

        ' キャンセル: 前回索引が残る
        Using cts As New CancellationTokenSource()
            cts.Cancel()
            Dim cancelled = service.RefreshDrive(first.Drive, Nothing, cts.Token)
            Check("キャンセル: 失敗として返る", Not cancelled.Success)
            Check("キャンセル: 理由にキャンセルと書かれている",
                  cancelled.Message.Contains("キャンセル"))
            CheckEqual("キャンセル: 前回索引が残る", 3, first.Drive.Entries.Count)
        End Using

        ' キャンセル: 新規登録は台帳に残らない
        Dim rootF = Path.Combine(_workDir, "driveF")
        WriteFile(rootF, "x.txt", "x")
        Dim service2 As New LedgerService(New LedgerData())
        Using cts As New CancellationTokenSource()
            cts.Cancel()
            Dim cancelledNew = service2.AddOrRefreshDrive(
                rootF, "棚F", Nothing, cts.Token)
            Check("キャンセル: 新規登録も失敗として返る", Not cancelledNew.Success)
            CheckEqual("キャンセル: 新規登録は台帳に残らない",
                       0, service2.Data.Drives.Count)
        End Using

        File.SetAttributes(systemPath, FileAttributes.Normal)

        ' 読めなかったサブツリー配下の前回索引は保持される(Codex指摘P1)
        Dim previous As New List(Of FileEntry) From {
            New FileEntry With {.RelativePath = "sub\keep.txt", .Name = "keep.txt"},
            New FileEntry With {.RelativePath = "gone.txt", .Name = "gone.txt"},
            New FileEntry With {.RelativePath = "seen.txt", .Name = "seen.txt"}}
        Dim seenSet As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {"seen.txt"}
        Dim retained = Indexer.RetainInaccessible(
            previous, seenSet, New List(Of String) From {"sub"})
        CheckEqual("増分: 読めない配下の前回索引だけ保持",
                   1, retained.Count)
        Check("増分: 保持対象は読めない配下のファイル",
              retained.Count = 1 AndAlso retained(0).RelativePath = "sub\keep.txt")
    End Sub
End Module
