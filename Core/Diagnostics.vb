Imports System.IO
Imports System.Text

''' <summary>クラッシュログと診断情報の保存。</summary>
Public Module Diagnostics

    Public Function SaveCrashLog(ex As Exception) As String
        Try
            Dim dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ExternalHddLedger", "logs")
            Directory.CreateDirectory(dir)
            Dim logPath = Path.Combine(dir,
                $"crash-{DateTime.Now:yyyyMMdd-HHmmss}.log")
            Dim sb As New StringBuilder()
            sb.AppendLine($"日時: {DateTime.Now:yyyy-MM-dd HH:mm:ss}")
            sb.AppendLine($"エディション: {EditionGate.DisplayName()}")
            sb.AppendLine($"OS: {Environment.OSVersion}")
            sb.AppendLine()
            sb.AppendLine(ex.ToString())
            File.WriteAllText(logPath, sb.ToString(), New UTF8Encoding(False))
            Return logPath
        Catch
            Return ""
        End Try
    End Function
End Module
