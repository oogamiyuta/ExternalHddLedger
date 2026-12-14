Imports System.Globalization
Imports System.Text
Imports System.Text.RegularExpressions

''' <summary>
''' 日本語ファイル名の表記ゆれ検索用の正規化。
''' 全角/半角、半角カナ、カタカナ/ひらがな、小書きかな、長音、
''' 区切り記号、数字のゼロ埋めの違いを吸収する。
''' 索引側と検索語側の両方に同じ正規化をかけて部分一致で探す。
''' </summary>
Public Module JapaneseNormalize

    Private ReadOnly ZeroPaddedNumber As New Regex("(?<!\d)0+(\d)", RegexOptions.Compiled)

    Public Function Normalize(text As String) As String
        If String.IsNullOrEmpty(text) Then Return ""

        ' FormKC: 全角英数->半角、半角カナ->全角カナ、合字等の互換文字を統一
        Dim s = text.Normalize(NormalizationForm.FormKC)
        s = s.ToLowerInvariant()

        Dim sb As New StringBuilder(s.Length)
        For Each ch In s
            Dim c = ch
            ' カタカナ(ァ-ヶ)をひらがなへ。長音符ーは後で落とす
            If c >= "ァ"c AndAlso c <= "ヶ"c Then
                c = ChrW(AscW(c) - &H60)
            End If
            ' 小書きかなを通常かなへ
            c = ExpandSmallKana(c)
            ' 区切り・長音・空白は落とす(表記ゆれ吸収)
            If IsSeparator(c) Then Continue For
            sb.Append(c)
        Next

        Dim result = sb.ToString()
        ' 数字のゼロ埋め吸収(第01巻 -> 第1巻)。0単独は残す
        result = ZeroPaddedNumber.Replace(result, "$1")
        Return result
    End Function

    Private Function ExpandSmallKana(c As Char) As Char
        Select Case c
            Case "ぁ"c : Return "あ"c
            Case "ぃ"c : Return "い"c
            Case "ぅ"c : Return "う"c
            Case "ぇ"c : Return "え"c
            Case "ぉ"c : Return "お"c
            Case "っ"c : Return "つ"c
            Case "ゃ"c : Return "や"c
            Case "ゅ"c : Return "ゆ"c
            Case "ょ"c : Return "よ"c
            Case "ゎ"c : Return "わ"c
            Case "ゕ"c : Return "か"c
            Case "ゖ"c : Return "け"c
            Case Else : Return c
        End Select
    End Function

    Private Function IsSeparator(c As Char) As Boolean
        Select Case c
            Case " "c, "　"c, "・"c, "ー"c, "-"c, "_"c, "‐"c, "–"c, "—"c,
                 "("c, ")"c, "["c, "]"c, "{"c, "}"c, "「"c, "」"c, "『"c, "』"c,
                 "."c, ","c, "!"c, "?"c, "〜"c, "~"c, "'"c, """"c, "、"c, "。"c
                Return True
            Case Else
                Return Char.IsWhiteSpace(c)
        End Select
    End Function

    ''' <summary>容量表示(1.5TB / 320GB / 12MB 等)。</summary>
    Public Function FormatBytes(bytes As Long) As String
        If bytes <= 0 Then Return "-"
        Dim units = {"B", "KB", "MB", "GB", "TB", "PB"}
        Dim value = CDbl(bytes)
        Dim i = 0
        While value >= 1024 AndAlso i < units.Length - 1
            value /= 1024
            i += 1
        End While
        If i = 0 Then Return $"{bytes}B"
        Return value.ToString("0.0", CultureInfo.InvariantCulture) & units(i)
    End Function
End Module
