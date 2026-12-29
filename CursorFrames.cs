using System;
using System.Threading;

// One instance per control session. The input thread publishes positions only.
// Any thread may request cancellation. The UI thread owns Present, OnTopologyChanged and Stop.
public sealed class CursorFrames : IDisposable
{
    private long position;
    private long displayed;
    private bool hasDisplay;
    private int pending;
    private int stopped;
    private int released;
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

    // Input owners can reject queued work while an in-flight draw is blocked.
    // The UI thread must still call Stop to dispose its own resources.
    public void RequestStop()
    {
        Interlocked.Exchange(ref stopped, 1);
    }

    public void Stop()
    {
        RequestStop();
        if (Interlocked.Exchange(ref released, 1) == 0) release();
    }

    public void Dispose() { Stop(); }
}
