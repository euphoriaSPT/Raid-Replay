using System;
using System.Collections.Generic;

namespace RaidReplay
{
    // Main thread only. Losing the track (e.g. on seek) does not mean
    // PlayerModelLoader has finished cancelling or released its pooled parts.
    internal sealed class ModelLoadGate
    {
        readonly Queue<(int frame,IDisposable model)> retired=new();
        int finishedFrame=-2;
        double nextStart;
        internal bool Busy { get; private set; }

        internal bool TryStart(int frame,double now,bool waiting,Action start)
        {
            if(Busy || frame-finishedFrame<2 || (!waiting && now<nextStart))return false;
            Busy=true;
            nextStart=now+.10;
            // Once constructed the preview calls Finish from Load, including
            // on cancellation. An exception in its own constructor cannot.
            try { start(); }
            catch { Finish(frame); throw; }
            return true;
        }

        internal void Finish(int frame)
        {
            finishedFrame=frame;
            Busy=false;
        }

        // Hide immediately, allow a full Unity frame before returning a
        // rendered skeleton to the pool. Drain remaining models on close.
        internal void Retire<T>(int frame,ref T model) where T:class,IDisposable
        {
            retired.Enqueue((frame,model));
            model=null;
        }
        internal void Collect(int frame,bool closing=false)
        {
            while(retired.TryPeek(out var entry) && (closing || frame-entry.frame>=2))
                retired.Dequeue().model.Dispose();
        }
    }
}
