namespace Rose.Sim;

// Queries iterate the store of the first component type backwards, so destroying (or removing a
// component from) the entity being visited is safe. Each item exposes refs straight into the dense
// arrays: write through them, but do not keep them past the current iteration.

public readonly ref struct Query<T1> where T1 : struct
{
    private readonly ComponentStore<T1> _s1;
    internal Query(ComponentStore<T1> s1) => _s1 = s1;
    public Enumerator GetEnumerator() => new(_s1);
    public int Count() { var n = 0; foreach (var _ in this) n++; return n; }

    public ref struct Enumerator
    {
        private readonly ComponentStore<T1> _s1;
        private int _i;
        internal Enumerator(ComponentStore<T1> s1) { _s1 = s1; _i = s1.Count; }
        public bool MoveNext()
        {
            if (_i > _s1.Count) _i = _s1.Count;
            return --_i >= 0;
        }
        public readonly QueryItem<T1> Current => new(_s1.EntityAt(_i), ref _s1.ValueAt(_i));
    }
}

public readonly ref struct QueryItem<T1>
{
    public readonly Entity Entity;
    public readonly ref T1 Item1;
    internal QueryItem(Entity entity, ref T1 item1) { Entity = entity; Item1 = ref item1; }
}

public readonly ref struct Query<T1, T2> where T1 : struct where T2 : struct
{
    private readonly ComponentStore<T1> _s1;
    private readonly ComponentStore<T2> _s2;
    internal Query(ComponentStore<T1> s1, ComponentStore<T2> s2) { _s1 = s1; _s2 = s2; }
    public Enumerator GetEnumerator() => new(_s1, _s2);
    public int Count() { var n = 0; foreach (var _ in this) n++; return n; }

    public ref struct Enumerator
    {
        private readonly ComponentStore<T1> _s1;
        private readonly ComponentStore<T2> _s2;
        private int _i, _j;
        internal Enumerator(ComponentStore<T1> s1, ComponentStore<T2> s2) { _s1 = s1; _s2 = s2; _i = s1.Count; _j = -1; }
        public bool MoveNext()
        {
            if (_i > _s1.Count) _i = _s1.Count;
            while (--_i >= 0)
                if (_s2.TryGetSlot(_s1.EntityAt(_i).Index, out _j)) return true;
            return false;
        }
        public readonly QueryItem<T1, T2> Current => new(_s1.EntityAt(_i), ref _s1.ValueAt(_i), ref _s2.ValueAt(_j));
    }
}

public readonly ref struct QueryItem<T1, T2>
{
    public readonly Entity Entity;
    public readonly ref T1 Item1;
    public readonly ref T2 Item2;
    internal QueryItem(Entity entity, ref T1 item1, ref T2 item2) { Entity = entity; Item1 = ref item1; Item2 = ref item2; }
}

public readonly ref struct Query<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly ComponentStore<T1> _s1;
    private readonly ComponentStore<T2> _s2;
    private readonly ComponentStore<T3> _s3;
    internal Query(ComponentStore<T1> s1, ComponentStore<T2> s2, ComponentStore<T3> s3) { _s1 = s1; _s2 = s2; _s3 = s3; }
    public Enumerator GetEnumerator() => new(_s1, _s2, _s3);
    public int Count() { var n = 0; foreach (var _ in this) n++; return n; }

    public ref struct Enumerator
    {
        private readonly ComponentStore<T1> _s1;
        private readonly ComponentStore<T2> _s2;
        private readonly ComponentStore<T3> _s3;
        private int _i, _j, _k;
        internal Enumerator(ComponentStore<T1> s1, ComponentStore<T2> s2, ComponentStore<T3> s3)
        { _s1 = s1; _s2 = s2; _s3 = s3; _i = s1.Count; _j = _k = -1; }
        public bool MoveNext()
        {
            if (_i > _s1.Count) _i = _s1.Count;
            while (--_i >= 0)
            {
                var index = _s1.EntityAt(_i).Index;
                if (_s2.TryGetSlot(index, out _j) && _s3.TryGetSlot(index, out _k)) return true;
            }
            return false;
        }
        public readonly QueryItem<T1, T2, T3> Current =>
            new(_s1.EntityAt(_i), ref _s1.ValueAt(_i), ref _s2.ValueAt(_j), ref _s3.ValueAt(_k));
    }
}

public readonly ref struct QueryItem<T1, T2, T3>
{
    public readonly Entity Entity;
    public readonly ref T1 Item1;
    public readonly ref T2 Item2;
    public readonly ref T3 Item3;
    internal QueryItem(Entity entity, ref T1 item1, ref T2 item2, ref T3 item3)
    { Entity = entity; Item1 = ref item1; Item2 = ref item2; Item3 = ref item3; }
}
