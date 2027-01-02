using System;

namespace RaidReplay
{
    internal static class BoltClock
    {
        internal static float FireDuration(int rpm,float interval,float native)
        {
            float period=rpm is >=60 and <=6000 ? 60f/rpm : native;
            if(interval>=.01f)period=Math.Min(period,interval);
            return Math.Min(period,native);
        }
    }
}
