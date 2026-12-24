using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PowerShot.Models;


namespace PowerShot.Controllers
{
    public class SettingsWindowController
    {
        private Window _window;
        private AppSettings _settings;
        private string _settingsPath;
        private readonly SettingsLoadException _failure;

        private TextBox _saveFolderTextBox;
        private TextBlock _error;
        private Button _browseFolderButton;

        private Slider _jpegQualitySlider;
        private TextBlock _jpegQualityValueLabel;

        private Button _okButton;
        private Button _cancelButton;
        private Button _closeToolButton;
        private Grid _titleBarGrid;

        private int _previewDigits;
        public bool SettingsChanged { get; private set; }
        internal bool RetryRequested { get; private set; }
        internal string BackupPath { get; private set; }

        public SettingsWindowController(Window window, AppSettings settings, string settingsPath, int previewDigits)
            : this(window, settings, settingsPath, previewDigits, null) { }

        internal SettingsWindowController(Window window, AppSettings settings, string settingsPath, int previewDigits,
            SettingsLoadException failure)
        {
            _failure = failure;
            _window = window;
            _settings = settings;
            _settingsPath = settingsPath;
            _previewDigits = previewDigits > 0 ? previewDigits : 4;
            SettingsChanged = false;

            FindControls();
            BindEvents();
            Initialize();
        }

        private void FindControls()
        {
            _saveFolderTextBox = (TextBox)_window.FindName("SaveFolderTextBox");
            _error = (TextBlock)_window.FindName("SettingsError");
            _browseFolderButton = (Button)_window.FindName("BrowseFolderButton");

            _jpegQualitySlider = (Slider)_window.FindName("JpegQualitySlider");
            _jpegQualityValueLabel = (TextBlock)_window.FindName("JpegQualityValueLabel");

            _okButton = (Button)_window.FindName("OkButton");
            _cancelButton = (Button)_window.FindName("CancelButton");
            _closeToolButton = (Button)_window.FindName("CloseToolButton");
            _titleBarGrid = (Grid)_window.FindName("TitleBarGrid");
        }

        private void BindEvents()
        {
            _titleBarGrid.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Left) _window.DragMove(); };
            _closeToolButton.Click += (s, e) => _window.Close();
            _cancelButton.Click += (s, e) => _window.Close();
            _okButton.Click += OkButton_Click;
            _browseFolderButton.Click += BrowseFolderButton_Click;
            _jpegQualitySlider.ValueChanged += (s, e) => _jpegQualityValueLabel.Text = ((int)e.NewValue).ToString();
        }

        private void Initialize()
        {
            _saveFolderTextBox.Text = _settings.SaveFolder;
            _jpegQualitySlider.Value = _settings.JpegQuality;
            _jpegQualityValueLabel.Text = _settings.JpegQuality.ToString();

            if (_failure == null) return;

            _window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            _window.Width = Math.Min(520, SystemParameters.WorkArea.Width);
            _window.Height = Math.Min(_failure.InvalidContents == null ? 280 : 420, SystemParameters.WorkArea.Height);
            var notice = (TextBlock)_window.FindName("RecoveryNotice");
            notice.Visibility = Visibility.Visible;
            notice.Text = _failure.Message;
            var retry = (Button)_window.FindName("RetryButton");
            retry.Visibility = Visibility.Visible;
            _okButton.IsDefault = false;
            retry.IsDefault = true;
            retry.Click += (s, e) => { RetryRequested = true; _window.Close(); };

            if (_failure.InvalidContents == null)
            {
                ((Grid)_window.FindName("SettingsForm")).Visibility = Visibility.Collapsed;
                _okButton.Visibility = Visibility.Collapsed;
                return;
            }

            _saveFolderTextBox.Clear();
            _okButton.Style = _cancelButton.Style;
            _okButton.Content = "退避して保存";
            notice.Text += "\n設定を直したら「再読み込み」を押してください。\n\n" +
                "作り直す場合は保存先と JPEG 品質を指定してください。元の設定は同じフォルダに .bak で残し、その他の項目は初期値に戻します。";
        }

        private void BrowseFolderButton_Click(object sender, RoutedEventArgs e)
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "保存先フォルダを選択してください";
                if (!string.IsNullOrEmpty(_saveFolderTextBox.Text))
                {
                    try
                    {
                        dialog.SelectedPath = SettingsManager.ResolveSaveFolder(
                            Path.GetDirectoryName(_settingsPath), _saveFolderTextBox.Text.Trim());
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("  [Warn] 保存先フォルダの解決に失敗しました: " + ex.Message);
                    }
                }

                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _saveFolderTextBox.Text = dialog.SelectedPath;
                }
            }
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            if (_failure != null && _failure.InvalidContents == null) return;
            string folder = _saveFolderTextBox.Text.Trim();
            try
            {
                SettingsManager.PrepareSaveFolder(Path.GetDirectoryName(_settingsPath), folder);
            }
            catch (Exception ex)
            {
                ShowError("保存先を確認してください。\n" + ex.Message);
                _saveFolderTextBox.Focus();
                return;
            }

            var candidate = _settings.WithSaveOptions(folder, (int)_jpegQualitySlider.Value);
            string error = null;
            if (_failure == null)
            {
                error = SettingsManager.Save(_settingsPath, candidate);
            }
            else
            {
                try { BackupPath = SettingsManager.Recover(_settingsPath, candidate, _failure.InvalidContents); }
                catch (Exception ex) { error = SettingsLoadException.Describe(ex); }
            }
            if (error != null)
            {
                ShowError("設定を保存できませんでした。もう一度お試しください。\n" + error);
                return;
            }

            _settings.SaveFolder = candidate.SaveFolder;
            _settings.JpegQuality = candidate.JpegQuality;
            SettingsChanged = true;
            _window.Close();
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visibility = Visibility.Visible;
            _error.BringIntoView();
        }

        public bool ShowDialog()
        {
            _window.ShowDialog();
            return SettingsChanged;
        }
    }
}
