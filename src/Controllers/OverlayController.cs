using System;
using System.Windows;
using System.Windows.Controls;
using PowerShot.Models;
using PowerShot.Utils;


namespace PowerShot.Controllers
{
    internal class OverlayController
    {
        private readonly CheckBox _enableBox;
        private readonly CheckBox _embedSysInfoBox;
        private readonly ComboBox _sysInfoPositionBox;
        private readonly TextBox _textBox;
        private readonly ComboBox _textPositionBox;
        private readonly Button _updatePreviewButton;
        private AppSettings _settings;
        private bool _loading;
        private readonly Action _onChanged;
        private readonly Action _onPreviewRequested;

        public OverlayController(CheckBox enableBox, CheckBox embedSysInfoBox,
            ComboBox sysInfoPositionBox, TextBox textBox, ComboBox textPositionBox,
            Button updatePreviewButton, AppSettings settings,
            Action onChanged, Action onPreviewRequested)
        {
            _enableBox = enableBox;
            _embedSysInfoBox = embedSysInfoBox;
            _sysInfoPositionBox = sysInfoPositionBox;
            _textBox = textBox;
            _textPositionBox = textPositionBox;
            _updatePreviewButton = updatePreviewButton;
            _settings = settings;
            _onChanged = onChanged;
            _onPreviewRequested = onPreviewRequested;
        }

        public void Initialize()
        {
            if (_settings == null) return;

            ResetImage(_settings);
            if (_textBox != null) _textBox.TextChanged += OnSettingsChanged;
            if (_enableBox != null) _enableBox.Click += OnSettingsChanged;
            if (_embedSysInfoBox != null) _embedSysInfoBox.Click += OnSettingsChanged;
            if (_sysInfoPositionBox != null) _sysInfoPositionBox.SelectionChanged += OnSettingsChanged;
            if (_textPositionBox != null) _textPositionBox.SelectionChanged += OnSettingsChanged;
            if (_updatePreviewButton != null) _updatePreviewButton.Click += OnUpdatePreviewClicked;
        }

        internal void ResetImage(AppSettings settings)
        {
            _loading = true;
            try
            {
                _settings = settings;
                if (_enableBox != null) _enableBox.IsChecked = settings.OverlayEnabled;
                if (_embedSysInfoBox != null) _embedSysInfoBox.IsChecked = settings.EmbedSysInfo;
                if (_textBox != null) _textBox.Text = settings.OverlayText;
                ComboBoxHelper.SetSelectedByTag(_sysInfoPositionBox, settings.SysInfoPosition);
                ComboBoxHelper.SetSelectedByTag(_textPositionBox, settings.OverlayTextPosition);
            }
            finally { _loading = false; }
        }

        private void OnSettingsChanged(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            SyncSettings();
            _onChanged();
        }

        public void SyncSettings()
        {
            if (_enableBox != null) _settings.OverlayEnabled = _enableBox.IsChecked ?? false;
            if (_embedSysInfoBox != null) _settings.EmbedSysInfo = _embedSysInfoBox.IsChecked ?? false;
            if (_textBox != null) _settings.OverlayText = _textBox.Text;

            string sysTag = ComboBoxHelper.GetSelectedTag(_sysInfoPositionBox);
            if (sysTag != null) _settings.SysInfoPosition = sysTag;

            string txtTag = ComboBoxHelper.GetSelectedTag(_textPositionBox);
            if (txtTag != null) _settings.OverlayTextPosition = txtTag;
        }

        private void OnUpdatePreviewClicked(object sender, RoutedEventArgs e)
        {
            SyncSettings();
            _onPreviewRequested();
        }
    }
}
