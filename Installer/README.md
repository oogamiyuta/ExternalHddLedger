# インストーラー(無料版)

`ExternalHddLedgerSetup.vdproj` はVisual Studioセットアッププロジェクト
(Microsoft Visual Studio Installer Projects拡張)です。

- ProductName: 外付けHDD索引台帳(無料版)
- Manufacturer: 大狼ユタ
- ProductVersion: 0.1.0
- 前提条件: .NETデスクトップランタイム 10.0 (x64)(ブートストラッパーで案内)
- インストール先: `[ProgramFiles64Folder]大狼ユタ\外付けHDD索引台帳(無料版)`
- スタートメニューに「大狼ユタ\外付けHDD索引台帳(無料版)」ショートカットを作成
- 無料版と有料版はProductCode/UpgradeCodeが別で、並行インストールできる。
  台帳データ(`%AppData%\ExternalHddLedger\`)は共通なので、無料版から有料版へ移っても引き継がれる。

## ビルド手順(Visual Studio上のみ)

vdprojは `dotnet build` ではビルドできません。Visual Studio(最新版)でビルドしてください。

1. 先に本体を発行する: `dotnet publish ExternalHddLedger.vbproj -p:PublishProfile=win-x64`
   (単一ファイル `publish\win-x64\ExternalHddLedger.exe` ができる)
2. Visual Studioでソリューションを開き、Release構成で
   `ExternalHddLedgerSetup` プロジェクトをビルドする。
3. `Installer\Release\` に生成された `setup.exe` / `.msi` を、
   クリーンな環境でインストール→起動→アンインストールまで確認する。

## バージョンアップ時

- ProductVersionを上げたらProductCodeを新規生成する(UpgradeCodeは変えない)。
- RemovePreviousVersions / DetectNewerInstalledVersion は有効にしてある。
