using System;
using System.Threading;

// Deterministic model of a producer and a display clock. No device or app input.
static class FrameTests
{
    static void Require(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
    }

    static void Replay(int hz, int display)
    {
        int draws = 0, repairs = 0, releases = 0, last = -1;
        int moves = hz * 9;
        using (var session = new CursorFrames(
            (x, y) => { Require(x == -y && x > last, "position"); last = x; draws++; },
            () => repairs++, () => releases++))
        {
            session.OnTopologyChanged();
            int next = 0;
            for (int frame = 1; frame <= 9 * display; frame++)
            {
                while (next < moves && (long)next * display < (long)frame * hz)
                {
                    session.Move(next, -next);
                    next++;
                }
                if (frame == 3 * display || frame == 6 * display) session.OnTopologyChanged();
                session.Present();
                session.Present();
                Require(last == next - 1, "latest position");
            }
            Require(draws == Math.Min(hz, display) * 9, "frame count");
            Require(repairs == 3, "order changes");
            session.Move(int.MaxValue, 0);
            session.Stop();
            session.Move(1, 1);
            session.Present();
            session.OnTopologyChanged();
            session.Stop();
            Require(releases == 1 && repairs == 3 && last == moves - 1, "late callback");
        }
        Require(releases == 1, "duplicate release");
        Console.WriteLine("{0},{1},{2},{3},{4},{5}", hz, display, moves, draws, repairs, releases);
    }

    static void ConcurrentMoves()
    {
        int last = -1, released = 0;
        using (var session = new CursorFrames(
            (x, y) => { Require(x >= last && y == ~x, "torn position"); last = x; },
            () => {}, () => released++))
        {
            var producer = new Thread(() => {
                for (int i = 0; i < 100000; i++) session.Move(i, ~i);
            }) { IsBackground = true };
            producer.Start();
            while (producer.IsAlive) session.Present();
            session.Present();
            Require(last == 99999, "lost final position");
            session.Move(100000, 0);
            session.Stop();
            session.Present();
            Require(last == 99999 && released == 1, "stop");
        }
        Require(released == 1, "dispose");
    }

    static void StopDuringDraw()
    {
        int draws = 0, repairs = 0, releases = 0, releaseThread = 0;
        bool timedOut = false;
        using (var drawing = new ManualResetEvent(false))
        using (var resume = new ManualResetEvent(false))
        {
            var session = new CursorFrames((x, y) => {
                draws++;
                drawing.Set();
                if (!resume.WaitOne(3000)) timedOut = true;
            }, () => repairs++, () => {
                releases++;
                releaseThread = Thread.CurrentThread.ManagedThreadId;
            });
            var ui = new Thread(() => {
                session.Present();
                session.Present(); // A queued tick can run before the UI processes Stop.
                session.OnTopologyChanged();
                session.Stop();
                session.Dispose();
            }) { IsBackground = true };
            session.Move(0, 0);
            ui.Start();
            try {
                Require(drawing.WaitOne(2000), "draw did not start");
                for (int i = 1; i <= 1000; i++) session.Move(i, -i);
                session.RequestStop();
                session.RequestStop();
                session.Move(1001, 0);
                Require(releases == 0, "cross-thread UI cleanup");
            } finally {
                resume.Set();
                Require(ui.Join(3000), "renderer failed to exit");
            }
            Require(!timedOut && draws == 1 && repairs == 0, "work after cancellation");
            Require(releases == 1 && releaseThread == ui.ManagedThreadId, "release owner");
        }
        Console.WriteLine("Blocked draw | queued motion discarded | one UI release");
    }

    public static void Main()
    {
        int draws = 0;
        using (var same = new CursorFrames((a,b) => draws++, () => {}, () => {})) {
            same.Move(0, 0); same.Present();
            same.Move(0, 0); same.Present();
            Require(draws == 1, "duplicate presentation");
            same.OnTopologyChanged();
            same.Move(0, 0); same.Present();
            Require(draws == 2, "topology invalidation");
        }
        int x = 0, y = 0;
        using (var session = new CursorFrames((a, b) => { x = a; y = b; }, () => {}, () => {}))
        {
            session.Move(int.MinValue, -1);
            session.Present();
            Require(x == int.MinValue && y == -1, "negative display coordinates");
        }
        Console.WriteLine("input_hz,display_hz,moves,draws,repairs,releases");
        foreach (int hz in new[] {125, 500, 1000})
            foreach (int display in new[] {144, 180}) Replay(hz, display);
        ConcurrentMoves();
        StopDuringDraw();
    }
}
