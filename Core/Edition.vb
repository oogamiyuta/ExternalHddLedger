''' <summary>
''' 無料版/有料版の出し分け。
''' 無料版(公開リポジトリ ExternalHddLedger)はPRO定数なしでビルドされ、
''' 有料版(非公開リポジトリ ExternalHddLedger_Pro)は無料版をサブモジュール参照し、
''' PRO定数と有料版専用コードを加えてビルドされる。
''' 実行時の切り替え(--edition等)は存在しない。
''' 無料版: 索引3台まで、名前検索。
''' 有料版(980円): 台数無制限、重複検出、差分索引、ラベル印刷、Discord通知。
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

    Public ReadOnly Property CanDetectDuplicates As Boolean
        Get
            Return IsPro
        End Get
    End Property

    Public ReadOnly Property CanDifferentialIndex As Boolean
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
               $"無料版では索引{FreeMaxDrives}台までと名前検索が使えます。"
    End Function
End Module
