using Il2Cpp;

// Match the member split of the three separate projected interfaces on build 27598189.
internal sealed class SplitPlayerList
{
    internal static int Created, Released;
    private readonly PlayerRef[] players;
    public SplitPlayerList(params PlayerRef[] players) => this.players = players;
    public Values GetEnumerator() => new(players);

    internal sealed class Values
    {
        private readonly PlayerRef[] players;
        private int index = -1;
        public PlayerRef Current => players[index];
        private readonly Il2CppSystem.Collections.IEnumerator cursor;
        private readonly Il2CppSystem.IDisposable lifetime;
        internal Values(PlayerRef[] players)
        {
            this.players = players;
            Created++;
            cursor = new(() => ++index < players.Length);
            lifetime = new(() => Released++);
        }

        public T TryCast<T>() where T : class => cursor as T ?? lifetime as T;
    }
}

namespace Il2CppSystem.Collections
{
    internal sealed record IEnumerator(System.Func<bool> Advance)
    {
        public bool MoveNext() => Advance();
    }
}
namespace Il2CppSystem
{
    internal sealed record IDisposable(System.Action Release)
    {
        public void Dispose() => Release();
    }
}
