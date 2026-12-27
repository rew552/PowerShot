# Project Dependencies & Architecture

PowerShot v4.1.1 は Windows PowerShell で C# をコンパイルし、WPF で編集画面を、Windows Forms でタスクトレイのアイコンとメニューを表示します。

## 1. 全体構成図

```mermaid
graph TD
    Bat[powershot.bat] --> PS1[PowerShot.ps1]
    PS1 --> Inputs[CompilerOptions.ps1]
    Inputs --> Compile{Add-Type}
    Compile --> Program[Program.cs]

    subgraph Core
        Program --> SettingsMgr[SettingsManager.cs]
        SettingsMgr --> Settings[AppSettings.cs]
        Program --> Watcher[ClipboardWatcher.cs]
        Program --> Tray[TrayIcon.cs]
        Tray --> Watcher
        Tray --> FileDialog[OpenFileDialog]
        Watcher --> SettingsMgr
        Source --> Decoder[PNG / JPEG BitmapDecoder]
        Program --> Viewer[ViewerController.cs]
        Watcher --> MainCtrl[MainWindowController.cs]
    end

    subgraph ViewerLaunch
        ViewerBat[powershot-viewer.bat] --> ViewerPS[Viewer.ps1]
        ViewerPS --> PS1
        Viewer --> SettingsMgr
        Viewer --> MainCtrl
        Viewer --> Files[ViewerFiles.cs]
        Viewer --> Viewport[ViewerViewport.cs]
        Viewer --> Source
        Viewer --> PrevLaunch
    end

    subgraph Controllers
        MainCtrl --> CropCtrl[CropController.cs]
        MainCtrl --> AnnotationCtrl[AnnotationController.cs]
        MainCtrl --> OverlayCtrl[OverlayController.cs]
        MainCtrl --> Dest[SaveDestinationController.cs]
        Dest --> NameCtrl[FileNameComposer.cs]
        Dest --> SettingsMgr
        MainCtrl --> SettingsCtrl[SettingsWindowController.cs]
        Program --> SettingsCtrl
        SettingsCtrl --> SettingsMgr
        MainCtrl --> SettingsMgr
        Dest --> PrevLaunch[PreviewLauncher.cs]
        PrevLaunch --> Files
    end

    subgraph Utils
        Program --> Native[NativeMethods.cs]
        Tray --> Native
        Watcher --> Native
        MainCtrl --> FM[FileManager.cs]
        Dest --> FM
        Watcher --> BitmapIO[BitmapInterop.cs]
        MainCtrl --> BitmapIO
        Dest --> Recycle[RecycleBin.cs]
        Recycle --> Shell[Windows IFileOperation]
        FM --> FNL[FileNamingLogic.cs]
        FM --> Staged[StagedFile.cs]
        SettingsMgr --> Staged
        NameCtrl --> FNL
        NameCtrl --> Sequence[SequenceManager.cs]
        Dest --> Sequence
        Files --> Sequence
        Files --> FNL
        Sequence --> FNL
        ExplItem --> Icon[IconHelper.cs]
        ExplItem --> Native
        MainCtrl --> Xaml[XamlLoader.cs]
        NameCtrl --> FM
        MainCtrl --> Renderer[OverlayRenderer.cs]
        MainCtrl --> AnnotationRenderer[AnnotationRenderer.cs]
        AnnotationCtrl --> AnnotationPreview[AnnotationPreview.cs]
        AnnotationPreview --> AnnotationRenderer
        OverlayCtrl --> ComboHelper[ComboBoxHelper.cs]
        PrevLaunch --> Xaml
    end

    subgraph Models
        Program --> Session[SessionState.cs]
        Watcher --> Session
        Dest --> ExplItem[ExplorerItem.cs]
        Dest --> Session
        MainCtrl --> Session
        Watcher --> Source[SavedImageSource.cs]
        MainCtrl --> Source
        Dest --> Source
        Dest --> Folder[SaveFolder.cs]
        Source --> Folder
        Folder --> Native
        Source --> FNL
        Source --> ExplItem
        Source --> Native
        Source --> BitmapIO
        AnnotationCtrl --> Annotation[Annotation.cs]
        AnnotationCtrl --> History[AnnotationHistory.cs]
        AnnotationPreview --> Annotation
        History --> Annotation
        AnnotationRenderer --> Annotation
        Recycle --> ExplItem
    end

    subgraph Views
        Xaml --> XamlFile[MainWindow.xaml]
        Xaml --> SettingsXaml[SettingsWindow.xaml]
        Xaml --> PrevXaml[PreviewWindow.xaml]
    end
```

## 2. 依存関係の定義

### 2.1 エントリーポイント
| ファイル | 役割 | 依存先 |
| :--- | :--- | :--- |
| `powershot.bat` | 実行用バッチファイル | `PowerShot.ps1` |
| `PowerShot.ps1` | 本体の DLL の再利用、コンパイル、実行開始 | `CompilerOptions.ps1`, `Program.cs` |
| `CompilerOptions.ps1` | 本体と単独ビューアのコンパイル対象と参照先を定義 | 両方とも `bin` と `obj` を除く `src/` の C# ファイルを使用 |

### 2.2 コア・ロジック
| ファイル | 役割 | 依存先 |
| :--- | :--- | :--- |
| `Program.cs` | 保存先の確認、常駐と終了の制御、ビューア起動処理の受け渡し | `TrayIcon`, `ViewerController`, `ClipboardWatcher`, `SettingsManager`, `SettingsWindowController`, `XamlLoader`, `SessionState`, `NativeMethods` |
| `TrayIcon.cs` | 監視状態の表示、再編集用の画像選択、ビューアを開く操作 | `ClipboardWatcher`, `NativeMethods`, `System.Windows.Forms`, `System.Drawing` |
| `ClipboardWatcher.cs` | クリップボード監視、モニター撮影、画像の読み込みと解放、一時停止と再開 | `MainWindowController`, `NativeMethods`, `XamlLoader`, `SettingsManager`, `BitmapInterop`, `ViewerController`, `SavedImageSource`, `AppSettings`, `SessionState`, `System.Drawing`, `System.Windows.Forms` |

### 2.3 UI コントローラー
| ファイル | 役割 | 依存先 |
| :--- | :--- | :--- |
| `MainWindowController.cs` | 編集画面の制御、再編集用の設定、編集結果のコピーと保存 | `CropController`, `AnnotationController`, `OverlayController`, `ViewerController`, `SaveDestinationController`, `SettingsWindowController`, `SettingsManager`, `FileManager`, `BitmapInterop`, `XamlLoader`, `OverlayRenderer`, `AnnotationRenderer`, `SavedImageSource`, `SessionState`, WPF |
| `SaveDestinationController.cs` | 保存先の移動・監視、一覧の更新、名前の引き継ぎ、元画像の保護、ファイル操作 | `SaveFolder`, `FileNameComposer`, `SequenceManager`, `FileNamingLogic`, `ViewerController`, `SettingsManager`, `SessionState`, `FileSystemWatcher`, `FileManager`, `PreviewLauncher`, `RecycleBin`, `ExplorerItem`, `SavedImageSource` |
| `AnnotationController.cs` | 作図、選択、ドラッグ、取り消しとやり直しの操作 | `Annotation`, `AnnotationHistory`, `AnnotationPreview`, WPF |
| `AnnotationPreview.cs` | 選択中のハンドルとドラッグ中の図形の表示 | `Annotation`, `AnnotationRenderer`, WPF |
| `CropController.cs` | プレビュー画像上のトリミング範囲選択ロジック | - |
| `OverlayController.cs` | テキスト・システム情報の重畳設定管理 | `ComboBoxHelper` |
| `FileNameComposer.cs` | 保存名の生成、連番の更新、手入力した名前と再編集中の元画像パスの保護 | `SequenceManager`, `FileNamingLogic`, `FileManager` |
| `SettingsWindowController.cs` | 保存先の検証、設定の反映、起動時の再読み込みと復旧 | `AppSettings`, `SettingsManager` |
| `PreviewLauncher.cs` | 既存ファイルのプレビュー表示 | `XamlLoader`, `ViewerFiles`, `BitmapImage` |

### 2.4 ユーティリティ & モデル
| ファイル | 役割 | 依存先 |
| :--- | :--- | :--- |
| `NativeMethods.cs` | Windows API (P/Invoke) の定義 | Win32 API |
| `RecycleBin.cs` | 選択項目をごみ箱へ移動。完全削除の要求を実行前に拒否 | `ExplorerItem`, Windows Shell の `IFileOperation` と `IFileOperationProgressSink` |
| `FileManager.cs` | 画像の保存 (JPEG/PNG)、同名の項目の検出 | `FileNamingLogic`, `StagedFile`, `System.Drawing` |
| `StagedFile.cs` | 一時ファイルの作成、書き込み、確定、失敗時の後始末 | `System.IO` |
| `BitmapInterop.cs` | WPF と GDI+ の間で画像を変換 | `BitmapSource`, `System.Drawing` |
| `SequenceManager.cs` | 一覧からフォルダごとに連番の最大値を集計し、次の連番を計算 | `FileNamingLogic`, `System.IO`, `System.Numerics.BigInteger` |
| `FileNamingLogic.cs` | ファイル名の生成規則、禁則文字チェック、編集対象の拡張子、数値を考慮した並べ替え | - |
| `OverlayRenderer.cs` | GDI+ を使用した画像へのテキスト描画 | `System.Drawing` |
| `Annotation.cs` | 元画像の座標を使った黒塗り・赤枠・矢印・番号の形状計算と選択判定 | `System.Drawing`, `WindowsBase` |
| `AnnotationHistory.cs` | 図形の描画順、番号、変更前後の状態を管理 | `Annotation` |
| `AnnotationRenderer.cs` | プレビュー、コピー、保存用の画像への注釈の描画 | `Annotation`, `System.Drawing` |
| `XamlLoader.cs` | ランタイムでの XAML ファイル読み込み | `PresentationFramework` |
| `ComboBoxHelper.cs` | ComboBox の Tag ベース選択ヘルパー | - |
| `SettingsManager.cs` | 保存先の検証、`settings.json` の読み書き、復旧時の退避 | `AppSettings`, `StagedFile`, `DataContractJsonSerializer`, `JsonReaderWriterFactory`, `System.Xml` |
| `AppSettings.cs` | `settings.json` のデータ構造定義 | `System.Runtime.Serialization` |
| `SessionState.cs` | 前回の保存先、接頭辞、連番の桁数または日時指定、保存形式の保持 | - |
| `ExplorerItem.cs` | 一覧の表示情報と選択時からの変更の照合 | `FileSystemInfo`, `IconHelper`, `NativeMethods` |
| `SaveFolder.cs` | 保存先の記録、書き込み時のフォルダの照合とハンドルの取得 | `NativeMethods`, `SafeFileHandle` |
| `SavedImageSource.cs` | PNG・JPEG の読み込み、元画像のパスとファイル ID の保持、改名後の元画像や親フォルダの識別 | `SaveFolder`, `FileNamingLogic`, `FileStream`, `NativeMethods`, `ExplorerItem`, `BitmapDecoder`, `BitmapInterop` |

## 3. WPF ビューア（トレイと単独起動で共用）

| ファイル | 役割 | 主な依存先 |
|---|---|---|
| `powershot-viewer.bat` | ビューアだけを起動 | `Viewer.ps1` |
| `Viewer.ps1` | 共通の起動スクリプトにビューア起動を指定 | `PowerShot.ps1`, `Program.RunViewer` |
| `ViewerController.cs` | 撮影画面の再利用、画像の切り替え、未保存の編集の確認、別名保存後の一覧更新 | `MainWindowController`, `ViewerFiles`, `ViewerViewport`, `SavedImageSource`, `PreviewLauncher`, `SettingsManager`, `XamlLoader` |
| `ViewerFiles.cs` | フォルダの走査、連番の集計、未読フォルダ数の記録、ファイル名検索、並べ替え | `ExplorerItem`, `FileNamingLogic`, `SequenceManager`, `System.IO`, `System.Linq` |
| `ViewerViewport.cs` | 表示倍率とプレビュー位置の調整 | WPF の `Viewbox`、`Canvas` |
