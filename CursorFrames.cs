using System;
using System.Threading;

// One instance per control session. The input thread publishes positions only.
// The UI thread owns Present, OnTopologyChanged and Stop. Never reuse a stopped instance.
public sealed class CursorFrames : IDisposable
{
    private long position;
    private long displayed;
    private bool hasDisplay;
    private int pending;
    private int stopped;
    private readonly Action<int, int> draw;
    private readonly Action repairOrder;
    private readonly Action release;

    public CursorFrames(Action<int, int> draw, Action repairOrder, Action release)
    {
        this.draw = draw;
        this.repairOrder = repairOrder;
        this.release = release;
    }

    public void Move(int x, int y)
    {
        if (Volatile.Read(ref stopped) != 0) return;
        Interlocked.Exchange(ref position, ((long)x << 32) | unchecked((uint)y));
        Volatile.Write(ref pending, 1);
    }

    // Call on a display tick. Never queue a UI message for each move.
    public void Present()
    {
        if (Volatile.Read(ref stopped) != 0 || Interlocked.Exchange(ref pending, 0) == 0)
            return;
        long value = Interlocked.Read(ref position);
        // A concurrent move can publish its position before setting pending again.
        if (hasDisplay && value == displayed) return;
        draw((int)(value >> 32), unchecked((int)value));
        displayed = value;
        hasDisplay = true;
    }

    // A genuine change of visibility, display or window order is a separate event.
    public void OnTopologyChanged()
    {
        if (Volatile.Read(ref stopped) != 0) return;
        hasDisplay = false;
        repairOrder();
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref stopped, 1) == 0) release();
    }

    public void Dispose() { Stop(); }
}
