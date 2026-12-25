# PowerShot の動作確認

リポジトリのルートから実行します。アプリ本体は Windows PowerShell 5.1 と .NET Framework 4.6 以降を使います。C# の自動テストは .NET 8 向けです。

## 開発中のテスト

Windows で .NET 8 SDK を使い、本体と文字描画の両方を実行します。

```powershell
dotnet test tests/PowerShot.Tests/PowerShot.Tests.csproj
dotnet test tests/OverlayRendererTests/OverlayRendererTests.csproj
```

本体のテストは実際の XAML を読み込み、合成画像で編集画面の操作や出力を確認します。コピー先はテスト用に差し替えています。

## 配布時の起動経路

Windows PowerShell 5.1 で次のコマンドを実行します。Pester と、ビューアのテスト用に Edge または Chrome が必要です。

```powershell
powershell.exe -NoProfile -STA -File tests/build-check.ps1
Invoke-Pester -Script 'tests/PowerShot.Tests.ps1','tests/ViewerSearch.Tests.ps1'
```

- 本体は `src` 配下の C# をまとめてコンパイルします。テスト用の .NET 8 では利用できても、Windows PowerShell の C# コンパイラで使えない構文があります。
- 単独ビューアは必要なソースだけを読み込みます。トレイから起動する場合と同じ画像一覧や検索結果になることを確認します。
- バッチ起動テストは常駐処理をテスト用の処理に置き換えます。実際のキー登録やクリップボードへの書き込みは含みません。

## 編集と保存で確認すること

- 通常の撮影と「画像を開いて編集」で、切り抜き・文字・注釈がプレビュー、コピー、保存に反映されること。選択枠やハンドルは出力に含めません。
- 保存先の一覧が更新されても手入力した名前を保ち、差し替えられたファイルや再編集中の元画像を誤ってごみ箱に移せないこと。
- 保存に失敗した場合も既存ファイルを維持し、同じ画面からやり直せること。コピーだけではファイルや連番を増やしません。
