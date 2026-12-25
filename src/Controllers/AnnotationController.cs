using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PowerShot.Models;
using ImageSize = System.Drawing.Size;

namespace PowerShot.Controllers
{
    internal sealed class AnnotationController
    {
        private readonly Canvas _canvas;
        private readonly Button _undo;
        private readonly Button _redo;
        private readonly TextBlock _nextLabel;
        private ImageSize _image;
        private readonly DockPanel _toolbar;
        private readonly Action<bool> _redraw;
        private readonly AnnotationPreview _preview;
        private AnnotationHistory _history = new AnnotationHistory();
        private ToggleButton _selected;
        private AnnotationTool _tool;
        private Point _start;
        private int _selection = -1;
        private AnnotationPart _part;
        private bool _dragging;
        private Annotation _pending;

        public IReadOnlyList<Annotation> Items { get { return _history.Items; } }

        // Remove the old position from the background once, only while the drag is visible.
        public Annotation MovingItem { get { return _selection >= 0 && _pending != null ? Items[_selection] : null; } }

        public AnnotationController(Window window, ImageSize image, Action<bool> redraw)
        {
            _image = image;
            _redraw = redraw;
            _canvas = (Canvas)window.FindName("AnnotationCanvas");
            _preview = new AnnotationPreview(_canvas, (Viewbox)window.FindName("PreviewViewbox"));
            _undo = (Button)window.FindName("UndoAnnotationButton");
            _redo = (Button)window.FindName("RedoAnnotationButton");
            _nextLabel = (TextBlock)window.FindName("NextAnnotationNumber");
            _toolbar = (DockPanel)window.FindName("AnnotationToolbar");
            var undoLabel = (TextBlock)window.FindName("UndoAnnotationLabel");
            var redoLabel = (TextBlock)window.FindName("RedoAnnotationLabel");
            _toolbar.SizeChanged += (s, e) =>
            {
                // Keep all tools accessible in the 720-pixel editor.
                undoLabel.Visibility = redoLabel.Visibility = e.NewSize.Width >= 540
                    ? Visibility.Visible : Visibility.Collapsed;
            };
            _toolbar.IsEnabled = !image.IsEmpty;

            _canvas.Width = image.Width;
            _canvas.Height = image.Height;
            BindTool(window, "SelectTool", AnnotationTool.Select);
            BindTool(window, "RedactTool", AnnotationTool.Redact);
            BindTool(window, "FrameTool", AnnotationTool.Frame);
            BindTool(window, "ArrowTool", AnnotationTool.Arrow);
            BindTool(window, "NumberTool", AnnotationTool.Number);
            _undo.Click += (s, e) => Undo();
            _redo.Click += (s, e) => Redo();
            _canvas.MouseLeftButtonDown += (s, e) =>
            {
                _canvas.Focus();
                BeginDrag(e.GetPosition(_canvas));
                if (_dragging && !_canvas.CaptureMouse()) CancelDrag();
                e.Handled = true;
            };
            _canvas.MouseMove += (s, e) =>
            {
                var p = e.GetPosition(_canvas);
                if (_dragging) DragTo(p);
                else if (_tool == AnnotationTool.Select)
                {
                    int index;
                    SetCursor(HitTest(p, out index));
                }
            };
            _canvas.MouseLeftButtonUp += (s, e) =>
            {
                if (!_dragging) return;
                DragTo(e.GetPosition(_canvas));
                Commit();
                e.Handled = true;
            };
            _canvas.LostMouseCapture += (s, e) => CancelDrag();
        }

        internal void ResetImage(ImageSize image)
        {
            Deactivate();
            _image = image;
            _canvas.Width = image.Width;
            _canvas.Height = image.Height;
            _toolbar.IsEnabled = !image.IsEmpty;
            _history = new AnnotationHistory();
            UpdateButtons();
        }

        private void BindTool(Window window, string name, AnnotationTool tool)
        {
            var button = (ToggleButton)window.FindName(name);
            button.Checked += (s, e) =>
            {
                Deactivate();
                _selected = button;
                _tool = tool;
                _canvas.Cursor = tool == AnnotationTool.Select ? Cursors.Arrow : Cursors.Cross;
                _canvas.Visibility = Visibility.Visible;
                _canvas.Focus();
            };
            button.Unchecked += (s, e) =>
            {
                CancelDrag();
                ClearSelection();
                _selected = null;
                _canvas.Visibility = Visibility.Collapsed;
            };
        }

        public bool Deactivate()
        {
            if (_selected == null) return false;
            _selected.IsChecked = false;
            return true;
        }

        private void ClearSelection()
        {
            _selection = -1;
            _preview.Select(null);
        }

        private AnnotationPart HitTest(Point p, out int index)
        {
            var handle = _preview.HitHandle(p);
            if (handle != AnnotationPart.None)
            {
                index = _selection;
                return handle;
            }

            index = -1;
            var fallback = AnnotationPart.None;
            // Test in reverse paint order. An actual mark beats a nearby grab margin,
            // even when that margin belongs to a redaction. Empty frame interiors come last.
            for (int pass = 0; pass < 2; pass++)
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                var item = Items[i];
                if ((item.Tool == AnnotationTool.Redact) != (pass == 0)) continue;
                var part = item.HitTest(p, _preview.HitMargin);
                if (part == AnnotationPart.None) continue;
                var exact = item.HitTest(p, 0);
                if (exact != AnnotationPart.None && exact != AnnotationPart.Interior)
                {
                    index = i;
                    return part;
                }
                if (index < 0 || (fallback == AnnotationPart.Interior && part != AnnotationPart.Interior))
                {
                    index = i;
                    fallback = part;
                }
            }
            return fallback == AnnotationPart.Interior ? AnnotationPart.Move : fallback;
        }

        private void SetCursor(AnnotationPart part)
        {
            switch (part)
            {
                case AnnotationPart.TopLeft:
                case AnnotationPart.BottomRight: _canvas.Cursor = Cursors.SizeNWSE; break;
                case AnnotationPart.TopRight:
                case AnnotationPart.BottomLeft: _canvas.Cursor = Cursors.SizeNESW; break;
                case AnnotationPart.Start:
                case AnnotationPart.End: _canvas.Cursor = Cursors.Cross; break;
                case AnnotationPart.Move: _canvas.Cursor = Cursors.SizeAll; break;
                default: _canvas.Cursor = Cursors.Arrow; break;
            }
        }

        internal void BeginDrag(Point start)
        {
            if (_selected == null || _dragging) return;
            if (_tool == AnnotationTool.Number)
            {
                _history.Record(Items.Count, Annotation.Create(_tool, start, start, _image, _history.NextNumber));
                UpdatePreview();
                return;
            }
            if (_tool == AnnotationTool.Select)
            {
                int index;
                _part = HitTest(start, out index);
                _selection = index;
                SetCursor(_part);
                _preview.Select(_selection < 0 ? null : Items[_selection]);
                if (_selection < 0) return;
            }
            _start = start;
            _dragging = true;
        }

        internal void DragTo(Point end)
        {
            if (!_dragging) return;
            if (_selection < 0)
            {
                _pending = Annotation.Create(_tool, _start, end, _image, 0);
            }
            else
            {
                var original = Items[_selection];
                var next = original.Adjust(_part, end - _start, _image);
                if (_pending == null && next == original) return;
                bool firstMove = _pending == null;
                _pending = next;
                if (firstMove) _redraw(false);
                _preview.Select(next);
            }
            _preview.Draw(_pending, Items);
        }

        public bool CancelDrag()
        {
            if (!_dragging) return false;
            FinishDrag(false);
            return true;
        }

        public void Commit()
        {
            if (_dragging) FinishDrag(true);
        }

        private void FinishDrag(bool commit)
        {
            var original = MovingItem;
            var item = _pending;
            _dragging = false;
            _pending = null;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            _preview.Clear();
            if (commit && item != null && item != original)
            {
                _history.Record(_selection < 0 ? Items.Count : _selection, item);
                UpdatePreview();
            }
            else if (original != null) _redraw(false);
            if (_selection >= 0) _preview.Select(Items[_selection]);
        }

        internal bool TryHistoryShortcut(Key key, ModifierKeys modifiers, object source, bool repeat)
        {
            if (modifiers != ModifierKeys.Control || (key != Key.Z && key != Key.Y) || source is TextBoxBase)
                return false;
            if (!repeat)
            {
                if (key == Key.Z) Undo();
                else Redo();
            }
            return true;
        }

        public void Undo()
        {
            if (CancelDrag() || !_history.CanUndo) return;
            ClearSelection();
            _history.Undo();
            UpdatePreview();
        }

        public void Redo()
        {
            if (CancelDrag() || !_history.CanRedo) return;
            ClearSelection();
            _history.Redo();
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            UpdateButtons();
            _redraw(true);
        }

        private void UpdateButtons()
        {
            _nextLabel.Text = _history.NextNumber.ToString();
            _undo.IsEnabled = _history.CanUndo;
            _redo.IsEnabled = _history.CanRedo;
        }
    }
}
