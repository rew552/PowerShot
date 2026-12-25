using System.Collections.Generic;
using System.Linq;

namespace PowerShot.Models
{
    // Changes hold only the old and new geometry at one position in the drawing order.
    internal sealed class AnnotationHistory
    {
        private sealed class Change
        {
            public int Index;
            public Annotation Before;
            public Annotation After;
        }

        private readonly List<Annotation> _items = new List<Annotation>();
        private readonly Stack<Change> _undo = new Stack<Change>();
        private readonly Stack<Change> _redo = new Stack<Change>();

        public IReadOnlyList<Annotation> Items { get { return _items; } }
        public bool CanUndo { get { return _undo.Count != 0; } }
        public bool CanRedo { get { return _redo.Count != 0; } }
        public int NextNumber { get { return 1 + _items.Count(item => item.Tool == AnnotationTool.Number); } }

        public void Record(int index, Annotation item)
        {
            var before = index == _items.Count ? null : _items[index];
            _redo.Clear();
            Apply(new Change { Index = index, Before = before, After = item });
        }

        public void Undo()
        {
            var change = _undo.Pop();
            if (change.Before == null) _items.RemoveAt(change.Index);
            else _items[change.Index] = change.Before;
            _redo.Push(change);
        }

        public void Redo()
        {
            Apply(_redo.Pop());
        }

        private void Apply(Change change)
        {
            if (change.Before == null) _items.Add(change.After);
            else _items[change.Index] = change.After;
            _undo.Push(change);
        }
    }
}
