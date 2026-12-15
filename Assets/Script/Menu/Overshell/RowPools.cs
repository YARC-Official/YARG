using System.Collections.Generic;
using UnityEngine;
using YARG.Menu.DifficultySelect;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Per-kind pools of row views under a runtime pool root. Instrument and SmallButton rows are
    /// never pooled (always created, destroyed on return); every other kind is capped and overflow
    /// destroys. Returning a row resets it for reuse.
    /// </summary>
    internal sealed class RowPools
    {
        private readonly Transform _poolRoot;
        private readonly Dictionary<RowKind, Stack<GameObject>> _pools = new();

        public RowPools(GameObject poolRoot)
        {
            _poolRoot = poolRoot.transform;
        }

        public RowView Borrow(RowKind kind, GameObject template, Transform parent)
        {
            GameObject view;
            if (IsPooled(kind))
            {
                var pool = PoolFor(kind);
                view = pool.Count > 0 ? pool.Pop() : Object.Instantiate(template, parent);
                view.transform.SetParent(parent);
                view.SetActive(true);
            }
            else
            {
                view = Object.Instantiate(template, parent);
            }

            return new RowView(view);
        }

        public void Return(RowView row)
        {
            var view = row.Root;
            if (!IsPooled(row.Kind))
            {
                Object.Destroy(view);
                return;
            }

            row.ResetForPool();
            var pool = PoolFor(row.Kind);
            if (pool.Count >= PoolCap(row.Kind))
            {
                Object.Destroy(view);
                return;
            }

            view.SetActive(false);
            view.transform.SetParent(_poolRoot);
            pool.Push(view);
        }

        public int PooledCount(RowKind kind) => PoolFor(kind).Count;

        public void DisposeAllPools()
        {
            foreach (var pool in _pools.Values)
            {
                foreach (var view in pool)
                {
                    if (view != null)
                    {
                        Object.Destroy(view);
                    }
                }

                pool.Clear();
            }
        }

        private static bool IsPooled(RowKind kind) =>
            kind is not (RowKind.Instrument or RowKind.SmallButton);

        private static int PoolCap(RowKind kind) => kind switch
        {
            RowKind.Button => 192,
            RowKind.ReadyButton => 32,
            RowKind.Meter => 224,
            _ => 256,
        };

        private Stack<GameObject> PoolFor(RowKind kind)
        {
            if (!_pools.TryGetValue(
                key: kind,
                value: out var pool))
            {
                pool = new Stack<GameObject>();
                _pools[kind] = pool;
            }

            return pool;
        }
    }
}
