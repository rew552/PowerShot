using System;
using System.IO;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PowerShot.Models;
using PowerShot.Utils;


namespace PowerShot.Controllers
{
    /// <summary>
    /// Owns the file-name input fields (prefix / sequence / digits / format) and the
    /// preview label, and keeps the auto-tracked sequence number in sync with the
    /// current directory.
    /// </summary>
    internal class FileNameComposer
    {
        // ComboBox index reserved for the "日時" entry.
        private const int DigitsTimestampIndex = 6;

        private readonly TextBox _prefixBox;
        private readonly TextBox _sequenceBox;
        private readonly ComboBox _digitsBox;
        private readonly ComboBox _formatBox;
        private readonly TextBlock _previewLabel;
        private readonly TextBlock _conflictMessage;
        private DateTime _capturedAt;
        private readonly Func<string> _currentDirectory;
        internal SequenceManager Sequences { get; set; }

        private string _sourcePath;
        private bool _suppress;
        // A typed prefix can still have an automatic number. Protect the name for this editor only.
        private bool _nameEdited;
        private bool _sequenceEdited;
        private bool SuggestEditName { get { return _sourcePath != null && !_nameEdited; } }

        public FileNameComposer(Window window, DateTime capturedAt, Func<string> currentDirectoryProvider)
        {
            _prefixBox = (TextBox)window.FindName("PrefixTextBox");
            _sequenceBox = (TextBox)window.FindName("SequenceTextBox");
            _digitsBox = (ComboBox)window.FindName("DigitsComboBox");
            _formatBox = (ComboBox)window.FindName("FormatComboBox");
            _previewLabel = (TextBlock)window.FindName("FileNamePreview");
            _conflictMessage = (TextBlock)window.FindName("NameConflictMessage");
            _capturedAt = capturedAt;
            _currentDirectory = currentDirectoryProvider;
            BindEvents();
        }

        public void Initialize(SessionState session, string sourcePath = null, DateTime? openedAt = null)
        {
            if (openedAt.HasValue) _capturedAt = openedAt.Value;
            _sourcePath = sourcePath;
            _nameEdited = false;
            _suppress = true;

            _prefixBox.Text = session.LastPrefix ?? "";

            if (_digitsBox != null)
            {
                if (session.LastSequenceDigits == -1)
                {
                    _digitsBox.SelectedIndex = DigitsTimestampIndex;
                }
                else if (session.LastSequenceDigits >= 1 && session.LastSequenceDigits <= 6)
                {
                    _digitsBox.SelectedIndex = session.LastSequenceDigits - 1;
                }
            }

            if (_formatBox != null)
            {
                _formatBox.SelectedIndex = (session.LastFormat == "png") ? 1 : 0;
            }

            _suppress = false;

            Refresh();
        }

        private void BindEvents()
        {
            _prefixBox.TextChanged += OnPrefixChanged;
            _sequenceBox.TextChanged += OnSequenceChanged;
            _sequenceBox.PreviewTextInput += OnSequencePreviewInput;
            DataObject.AddPastingHandler(_sequenceBox, OnSequencePasting);

            if (_digitsBox != null) _digitsBox.SelectionChanged += OnDigitsChanged;
            if (_formatBox != null) _formatBox.SelectionChanged += OnFormatChanged;
        }

        private void Refresh()
        {
            _sequenceEdited = false;
            _suppress = true;
            if (SuggestEditName)
            {
                int length = GetDigits();
                if (length == -1) length = _capturedAt.ToString(FileNamingLogic.TimestampFormat).Length;
                // A sequence can grow beyond its minimum width (999 -> 1000). Recheck the
                // next number under the shorter prefix, without touching any typed name.
                while (true)
                {
                    _prefixBox.Text = SuggestedEditPrefix(length);
                    UpdateSequence();
                    if (_sequenceBox.Text.Length <= length) break;
                    length = _sequenceBox.Text.Length;
                }
            }
            else UpdateSequence();
            UpdateInputInterlock();
            UpdateFileNamePreview(true);
            _suppress = false;
        }

        private string SuggestedEditPrefix(int sequenceLength)
        {
            // Windows PowerShell 5.1 needs room for the terminating null in MAX_PATH.
            const int maxPath = 259;
            const string suffix = "_編集";
            string tail = "_" + new string('0', sequenceLength) + "." + GetFormat();
            int limit = Math.Min(255 - tail.Length, maxPath - Path.Combine(_currentDirectory(), tail).Length);
            string stem = Path.GetFileNameWithoutExtension(_sourcePath);
            int take = Math.Min(stem.Length, limit - suffix.Length);
            if (take > 0 && char.IsHighSurrogate(stem[take - 1])) take--;
            if (take <= 0) return limit < 2 ? "編" : "編集";
            return stem.Substring(0, take) + suffix;
        }

        internal void AfterSave()
        {
            // Keep the chosen prefix and propose the next available number for another copy.
            if (Sequences != null) Sequences.Include(GetFileName());
            Refresh();
        }

        public void RefreshIfAutomatic()
        {
            if (!_sequenceEdited) Refresh();
            else _conflictMessage.Visibility = Visibility.Collapsed;
        }

        public void SuggestAfterConflict()
        {
            bool original = IsSourceName(GetFileName());
            // The file may have appeared before the watcher's next scan.
            Sequences = null;
            Refresh();
            ShowWarning((original ? "元画像とは別の名前で保存します。" : "同名の項目があります。")
                + "\n候補を確認し、もう一度保存してください。");
        }

        internal void ShowWarning(string message)
        {
            _conflictMessage.Text = message;
            _conflictMessage.Visibility = Visibility.Visible;
        }

        /// <summary>After typing, only an explicit request may reuse a file's naming pattern.</summary>
        public void ApplyFromFileName(string fileName, bool explicitRequest = false)
        {
            if (!explicitRequest && (_nameEdited || _sourcePath != null)) return;
            if (_sourcePath != null) _nameEdited = true;

            string nameNoExt = Path.GetFileNameWithoutExtension(fileName);
            var matchTimestamp = Regex.Match(nameNoExt, @"^(.+?)_(\d{8}_\d{6})(?:_\d{2,})?$");
            var matchTimestampOnly = Regex.Match(nameNoExt, @"^(\d{8}_\d{6})(?:_\d{2,})?$");
            var matchSimple = Regex.Match(nameNoExt, @"^(.+?)_(\d+)$");

            _suppress = true;

            if (matchTimestamp.Success)
            {
                _prefixBox.Text = matchTimestamp.Groups[1].Value;
                if (_digitsBox != null) _digitsBox.SelectedIndex = DigitsTimestampIndex;
            }
            else if (matchTimestampOnly.Success)
            {
                _prefixBox.Text = "";
                if (_digitsBox != null) _digitsBox.SelectedIndex = DigitsTimestampIndex;
            }
            else if (matchSimple.Success)
            {
                _prefixBox.Text = matchSimple.Groups[1].Value;
                int len = matchSimple.Groups[2].Length;
                if (_digitsBox != null && len >= 1 && len <= 6)
                    _digitsBox.SelectedIndex = len - 1;
            }
            else
            {
                _prefixBox.Text = nameNoExt;
            }

            _suppress = false;

            Refresh();
        }

        public string GetPrefix()
        {
            return _prefixBox.Text;
        }

        public string GetFormat()
        {
            return (_formatBox != null && _formatBox.SelectedIndex == 1) ? "png" : "jpg";
        }

        public int GetDigits()
        {
            if (_digitsBox != null && _digitsBox.SelectedIndex >= 0)
            {
                if (_digitsBox.SelectedIndex == DigitsTimestampIndex) return -1;
                return _digitsBox.SelectedIndex + 1;
            }
            return 3;
        }

        public string GetFileName()
        {
            // A save must use exactly what was shown, even if the directory has changed.
            return _previewLabel.Text;
        }

        // Keep the input path reserved even when another application moves the original.
        public bool IsSourceName(string name)
        {
            return _sourcePath != null &&
                string.Equals(Path.GetFileName(_sourcePath), name, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.Combine(_currentDirectory(), name), _sourcePath, StringComparison.OrdinalIgnoreCase);
        }

        public void WriteSessionState(SessionState session)
        {
            session.LastPrefix = _prefixBox.Text;
            session.LastSequenceDigits = GetDigits();
            session.LastFormat = GetFormat();
        }

        // --- Private helpers ---

        private void UpdateInputInterlock()
        {
            bool hasPrefix = !string.IsNullOrWhiteSpace(_prefixBox.Text);
            _sequenceBox.IsEnabled = hasPrefix;
            if (_digitsBox != null) _digitsBox.IsEnabled = hasPrefix;
            if (_formatBox != null) _formatBox.IsEnabled = true;
        }

        private BigInteger NextNumber(string prefix)
        {
            if (string.IsNullOrWhiteSpace(prefix)) return BigInteger.One;
            // A user can type before the debounced directory watcher has refreshed the list.
            string directory = _currentDirectory();
            if (Sequences == null || !Sequences.IsCurrent(directory))
                Sequences = SequenceManager.ReadDirectory(directory);
            return Sequences.Next(prefix);
        }

        private void UpdateSequence()
        {
            int digits = GetDigits();

            if (digits == -1)
            {
                _sequenceBox.MaxLength = 50;
                _sequenceBox.Text = _capturedAt.ToString(FileNamingLogic.TimestampFormat);
                return;
            }

            _sequenceBox.MaxLength = digits;

            string effectivePrefix = _prefixBox.Text;

            var seq = NextNumber(effectivePrefix);
            string number = seq.ToString("D" + digits);
            if (_sourcePath != null && IsSourceName(FileNamingLogic.GenerateFileName(
                effectivePrefix, "", number, GetFormat(), _capturedAt)))
                number = (seq + 1).ToString("D" + digits);
            _sequenceBox.Text = number;
        }

        private void UpdateFileNamePreview(bool automatic)
        {
            string name = FileNamingLogic.GenerateFileName(
                GetPrefix(), "", _sequenceBox.Text, GetFormat(), _capturedAt);
            bool timestamp = string.IsNullOrWhiteSpace(GetPrefix()) || GetDigits() == -1;
            if (automatic && timestamp && FileManager.ValidateName(name) == null)
            {
                string directory = _currentDirectory();
                string stem = Path.GetFileNameWithoutExtension(name);
                for (int copy = 2; IsSourceName(name) || FileManager.NameExists(directory, name); copy++)
                {
                    string suffix = "_" + copy.ToString("D2");
                    if (SuggestEditName)
                    {
                        _prefixBox.Text = SuggestedEditPrefix(_sequenceBox.Text.Length + suffix.Length);
                        stem = _prefixBox.Text + "_" + _sequenceBox.Text;
                    }
                    name = stem + suffix + "." + GetFormat();
                }
            }

            _previewLabel.Text = name;
            _conflictMessage.Visibility = Visibility.Collapsed;
        }

        private void OnPrefixChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppress) return;
            _nameEdited = true;
            Refresh();
        }

        private void OnSequenceChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppress) return;
            _nameEdited = true;
            _sequenceEdited = true;
            UpdateFileNamePreview(false);
        }

        private void OnSequencePreviewInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !Regex.IsMatch(e.Text, @"^\d+$");
        }

        private void OnSequencePasting(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetDataPresent(DataFormats.Text))
            {
                string text = (string)e.DataObject.GetData(DataFormats.Text);
                if (!Regex.IsMatch(text, @"^\d+$"))
                    e.CancelCommand();
            }
            else
            {
                e.CancelCommand();
            }
        }

        private void OnDigitsChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress) return;
            Refresh();

            int digits = GetDigits();
            _sequenceBox.MaxLength = (digits > 0) ? digits : 20;
        }

        private void OnFormatChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress) return;
            if (SuggestEditName) Refresh();
            else UpdateFileNamePreview(!_sequenceEdited);
        }
    }
}
