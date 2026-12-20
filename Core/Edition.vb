''' <summary>
''' 無料版/有料版の出し分け。
''' 無料版(公開リポジトリ ExternalHddLedger)はPRO定数なしでビルドされ、
''' 有料版(非公開リポジトリ ExternalHddLedger_Pro)は無料版をサブモジュール参照し、
''' PRO定数と有料版専用コードを加えてビルドされる。
''' 実行時の切り替え(--edition等)は存在しない。
''' 無料版: 索引3台まで、名前検索+絞り込み検索、重複候補(同名・同サイズ)一覧、
'''         HDD比較(1台だけ/重複候補の色分け+ドライブ別集計、同名・同サイズの候補判定まで)、
'''         増分再スキャン(進捗・キャンセル・スキップ理由ログ)、ボリューム識別子の追従。
''' 有料版(980円): 台数無制限、複数HDD横断の重複検出+容量回収候補の提示、
'''         未接続HDDからのコピー予約キュー、ラベル印刷、Discord通知。
''' </summary>
Public Module EditionGate

#If PRO Then
    Public Const IsPro As Boolean = True
#Else
    Public Const IsPro As Boolean = False
#End If

    Public Const FreeMaxDrives As Integer = 3

    ''' <summary>索引できる台数の上限。有料版は無制限(-1)。</summary>
    Public ReadOnly Property MaxDrives As Integer
        Get
            Return If(IsPro, -1, FreeMaxDrives)
        End Get
    End Property

    ''' <summary>現在の登録台数から、もう1台追加できるか。</summary>
    Public Function CanAddDrive(currentCount As Integer) As Boolean
        Return IsPro OrElse currentCount < FreeMaxDrives
    End Function

    ''' <summary>重複候補(同名・同サイズ)一覧。無料版でも使える。</summary>
    Public ReadOnly Property CanListDuplicateCandidates As Boolean
        Get
            Return True
        End Get
    End Property

    ''' <summary>
    ''' HDD比較(1台だけにあるファイルと重複候補の色分け+ドライブ別集計)。
    ''' 同名・同サイズの候補判定までで、ハッシュによる確定は有料版の機能。
    ''' 無料版でも使える。
    ''' </summary>
    Public ReadOnly Property CanCompareDrives As Boolean
        Get
            Return True
        End Get
    End Property

    ''' <summary>差分だけ更新する増分再スキャン。無料版でも使える。</summary>
    Public ReadOnly Property CanIncrementalIndex As Boolean
        Get
            Return True
        End Get
    End Property

    ''' <summary>複数HDD横断の重複検出と容量回収候補の提示。有料版のみ。</summary>
    Public ReadOnly Property CanCrossDriveDuplicateAnalysis As Boolean
        Get
            Return IsPro
        End Get
    End Property

    ''' <summary>未接続HDDからのコピー予約キューと接続時の自動実行。有料版のみ。</summary>
    Public ReadOnly Property CanCopyQueue As Boolean
        Get
            Return IsPro
        End Get
    End Property

    Public ReadOnly Property CanPrintLabels As Boolean
        Get
            Return IsPro
        End Get
    End Property

    Public ReadOnly Property CanDiscordNotify As Boolean
        Get
            Return IsPro
        End Get
    End Property

    Public Function DisplayName() As String
        Return If(IsPro, "有料版", "無料版")
    End Function

    ''' <summary>有料版機能を無料版で呼んだときの案内文。</summary>
    Public Function ProOnlyMessage(featureName As String) As String
        Return $"{featureName}は有料版(980円)の機能です。" &
               $"無料版では索引{FreeMaxDrives}台まで、絞り込み検索、重複候補一覧、HDD比較(色分け・集計)、増分再スキャンが使えます。"
    End Function
End Module
