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

Windows PowerShell 5.1 を新しく開いて実行します。Pester（3.4.0 で確認）と、ビューアのテスト用に Edge または Chrome が必要です。

```powershell
powershell.exe -NoProfile -STA -File tests/build-check.ps1
Invoke-Pester -Script 'tests/PowerShot.Tests.ps1','tests/ViewerSearch.Tests.ps1'
```

- 本体と単独ビューアのコンパイル対象は `src/CompilerOptions.ps1` で管理します。`tests/build-check.ps1` は本体と同じソースと参照アセンブリを使います。テスト用の .NET 8 では利用できても、Windows PowerShell の C# コンパイラで使えない構文があります。
- ビューアのテストは `-Viewer` で必要なソースだけを読み込み、専用の一時プロファイルで検索範囲、並べ替え、画像の移動、ブラウザの「戻る」を確認します。
- バッチ起動テストは常駐処理をテスト用の処理に置き換えます。実際のキー登録やクリップボードへの書き込みは含みません。DLL の再利用テストでは、ファイルの長さと更新日時を保ってソースを書き換え、変更後と再起動後の出力を調べます。

`Add-Type` によるコンパイルはその PC に入っている .NET Framework を使います。4.6 の API に収まっているか調べる場合は、本体と単独ビューアをそれぞれ 4.6 の参照アセンブリだけでコンパイルし、C# の言語バージョンを 5 に指定します。

## 編集と保存で確認すること

- 通常の撮影と「画像を開いて編集」で、切り抜き・文字・注釈がプレビュー、コピー、保存に反映されること。選択枠やハンドルは出力に含めません。
- 保存先の一覧が更新されても手入力した名前を保ち、差し替えられたファイルや再編集中の元画像を誤ってごみ箱に移せないこと。
- 保存に失敗した場合も既存ファイルを維持し、同じ画面からやり直せること。コピーだけではファイルや連番を増やしません。
