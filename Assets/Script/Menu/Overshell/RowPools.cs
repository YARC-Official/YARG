using UnityEngine;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Creates row views from their templates and destroys them when a card is done with them.
    /// Every row starts from a fresh copy of its template, so no state carries over between rows.
    /// </summary>
    internal sealed class RowPools
    {
        public RowView Borrow(GameObject template, Transform parent)
        {
            var view = Object.Instantiate(template, parent);
            view.SetActive(true);
            return new RowView(view);
        }

        public void Return(RowView row)
        {
            row.KillTweens();
            row.Root.SetActive(false);
            Object.Destroy(row.Root);
        }
    }
}
