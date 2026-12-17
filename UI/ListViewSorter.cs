using System;
using System.Collections;
using System.Windows.Forms;

namespace XboxImageExtractor.UI
{
    // Click a column header to sort a ListView by it; click again to reverse.
    // The sorter is only attached while sorting, so adding items later stays fast; call Apply() after refilling the list.
    internal sealed class ListViewSorter : IComparer
    {
        private readonly ListView _list;
        private readonly Func<ListViewItem, int, IComparable?> _key;
        private int _column = -1;
        private bool _ascending = true;

        // key gives the value to compare for an item in a column (e.g. a number instead of "1.5 GB")
        public ListViewSorter(ListView list, Func<ListViewItem, int, IComparable?> key)
        {
            _list = list;
            _key = key;
            list.ColumnClick += (s, e) =>
            {
                _ascending = e.Column != _column || !_ascending;
                _column = e.Column;
                Apply();
            };
        }

        public void Apply()
        {
            if (_column < 0 || _column >= _list.Columns.Count || _list.Items.Count < 2) return;
            _list.ListViewItemSorter = this;
            _list.Sort();
            _list.ListViewItemSorter = null;
        }

        public int Compare(object? x, object? y)
        {
            var a = _key((ListViewItem)x!, _column);
            var b = _key((ListViewItem)y!, _column);
            int result = a == null ? (b == null ? 0 : -1) : b == null ? 1 : a.CompareTo(b);
            return _ascending ? result : -result;
        }
    }
}
