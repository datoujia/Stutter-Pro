using System.Collections.Generic;

namespace StutterPro
{
    sealed class EditHistory<T>
    {
        public readonly List<T> Undo = new List<T>();
        public readonly List<T> Redo = new List<T>();

        public List<T> Entries(bool redo) { return redo ? Redo : Undo; }

        public void Record(T before, int limit)
        {
            Undo.Add(before);
            Redo.Clear();
            Trim(limit);
        }

        public void Transfer(bool redo, T inverse, int limit)
        {
            List<T> from = Entries(redo);
            Entries(!redo).Add(inverse);
            from.RemoveAt(from.Count - 1);
            Trim(limit);
        }

        public void Trim(int limit)
        {
            if (Undo.Count > limit) Undo.RemoveRange(0, Undo.Count - limit);
            if (Redo.Count > limit) Redo.RemoveRange(0, Redo.Count - limit);
        }
    }
}
