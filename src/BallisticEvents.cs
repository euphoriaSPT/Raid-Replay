using System;
using System.IO;
using System.Collections.Generic;

namespace RaidReplay
{
    internal static class BallisticEvents
    {
        // The old reader stops after the paths. Keep the optional tail in file order.
        const int Magic=0x31584652,Materials=0x3154414D;
        internal static void Write(BinaryWriter w,List<Shot> shots)
        {
            w.Write(Magic);
            w.Write(shots.Count);
            foreach(var s in shots)
            {
                w.Write((byte)((int)s.Surface | (s.Secondary ? 128:0)));
                if(s.Surface<=ImpactKind.Miss)continue;
                w.Write(s.ImpactTime);
                Codec.Put(w,s.Impact);
                Codec.Put(w,s.Normal);
            }
            w.Write(Materials);
            w.Write(shots.Count);
            foreach(var s in shots)w.Write(checked((byte)(s.MaterialId+1)));
        }

        internal static void Read(BinaryReader r,List<Shot> shots)
        {
            if(r.BaseStream.Position==r.BaseStream.Length)return;
            if(r.ReadInt32()!=Magic || r.ReadInt32()!=shots.Count)throw new InvalidDataException("Shot FX");
            foreach(var s in shots)
            {
                byte flags=r.ReadByte();
                s.Secondary=(flags&128)!=0;
                s.Surface=(ImpactKind)(flags&127);
                if(s.Surface>ImpactKind.Body)throw new InvalidDataException("Shot surface");
                if(s.Surface<=ImpactKind.Miss)continue;
                s.ImpactTime=Codec.Number(r);
                s.Impact=Codec.Get(r);
                s.Normal=Codec.Get(r);
                if(s.ImpactTime<s.Time)throw new InvalidDataException("Shot time");
            }
            if(r.BaseStream.Position==r.BaseStream.Length)return;
            if(r.ReadInt32()!=Materials || r.ReadInt32()!=shots.Count)throw new InvalidDataException("Shot materials");
            foreach(var s in shots)s.MaterialId=r.ReadByte()-1;
        }

        internal static List<Shot> Impacts(List<Shot> shots)
        {
            var result=new List<Shot>();
            foreach(var s in shots)
            {
                if(s.Surface==ImpactKind.Miss)continue;
                if(s.Surface==ImpactKind.Legacy)
                {
                    // Old tapes only have a polyline. Avoid long paths ending in open space.
                    var a=s.Points[0];
                    var b=s.Points[^1];
                    float x=b.x-a.x,y=b.y-a.y,z=b.z-a.z;
                    float distance=MathF.Sqrt(x*x+y*y+z*z);
                    if(distance<.01f || distance>400)continue;
                    s.Impact=b;
                    s.ImpactTime=s.Time+distance/700f;
                }
                result.Add(s);
            }
            result.Sort((a,b)=>a.ImpactTime.CompareTo(b.ImpactTime));
            // Some tapes include the same contact from two calculators.
            // Coalesce only coincident impacts, leaving the original paths intact.
            int kept=0;
            for(int i=0;i<result.Count;i++)
            {
                var s=result[i];
                bool duplicate=false;
                for(int j=kept-1;j>=0 && j>=kept-32;j--)
                {
                    var other=result[j];
                    if(s.ImpactTime-other.ImpactTime>.012f)break;
                    if(s.Actor!=other.Actor || s.Surface!=other.Surface || s.MaterialId!=other.MaterialId)continue;
                    float x=s.Impact.x-other.Impact.x,y=s.Impact.y-other.Impact.y,z=s.Impact.z-other.Impact.z;
                    if(x*x+y*y+z*z<.0004f){duplicate=true;break;}
                }
                if(!duplicate)result[kept++]=s;
            }
            result.RemoveRange(kept,result.Count-kept);
            return result;
        }

        // The shot list is already sorted. Index one actor at a time so
        // overlapping bursts and secondary projectiles cannot change the clock.
        internal static void IndexCadence(List<Shot> sorted)
        {
            var next=new Dictionary<int,float>();
            for(int i=sorted.Count-1;i>=0;i--)
            {
                var shot=sorted[i];
                shot.NextShotDelay=0;
                if(shot.Secondary || shot.Actor<0)continue;
                if(next.TryGetValue(shot.Actor,out float time))
                {
                    if(time-shot.Time<.01f)continue;
                    shot.NextShotDelay=time-shot.Time;
                }
                next[shot.Actor]=shot.Time;
            }
        }

        internal static int After(List<Shot> sorted,float time,bool impact)
        {
            int lo=0,hi=sorted.Count;
            while(lo<hi)
            {
                int mid=(lo+hi)/2;
                var s=sorted[mid];
                if((impact?s.ImpactTime:s.Time)<=time)lo=mid+1;
                else hi=mid;
            }
            return lo;
        }
    }
}
