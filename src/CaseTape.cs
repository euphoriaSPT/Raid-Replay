using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace RaidReplay
{
    internal sealed class CaseTrack
    {
        internal byte Kind;
        internal readonly List<Flight.Sample> Frames=new();
        internal float Start=>Frames[0].Time;
        internal float End=>Frames[^1].Time;
        internal void Seek(float time,out Flight.Sample a,out Flight.Sample b,out float t)
        {
            int i=0;
            while(i+1<Frames.Count && Frames[i+1].Time<=time)i++;
            a=Frames[i];
            b=Frames[Math.Min(i+1,Frames.Count-1)];
            t=b.Time>a.Time ? Math.Clamp((time-a.Time)/(b.Time-a.Time),0,1) : 0;
        }
    }

    internal static partial class Codec
    {
        const int CaseMagic=0x31534352;
        internal const int CaseLimit=8192;
        internal static void SaveCases(string folder,List<CaseTrack> tracks)
        {
            if(tracks.Count==0)return;
            using var w=new BinaryWriter(File.Create(Path.Combine(folder,"cases.rr")));
            w.Write(CaseMagic);
            w.Write(Count(tracks.Count,CaseLimit));
            foreach(var track in tracks)
            {
                w.Write(track.Kind);
                w.Write((byte)Count(track.Frames.Count,96));
                foreach(var frame in track.Frames)
                {
                    w.Write(frame.Time);
                    Put(w,frame.Position);
                    Put(w,frame.Rotation);
                }
            }
        }

        internal static List<CaseTrack> LoadCases(string folder)
        {
            var tracks=new List<CaseTrack>();
            string path=Path.Combine(folder,"cases.rr");
            if(!File.Exists(path))return tracks;
            using var r=new BinaryReader(File.OpenRead(path));
            if(r.ReadInt32()!=CaseMagic)throw new InvalidDataException("cases.rr");
            int count=Count(r.ReadInt32(),CaseLimit);
            while(count-->0)
            {
                var track=new CaseTrack{Kind=r.ReadByte()};
                int n=Count(r.ReadByte(),96);
                if(n==0 || track.Kind>3)throw new InvalidDataException("case type or length");
                for(int j=0;j<n;j++)
                {
                    float time=Number(r);
                    if(time<0 || (j>0 && (time<=track.End || time-track.Start>1.51f)))
                        throw new InvalidDataException("case time");
                    track.Frames.Add(new(time,Get(r),Rotation(r)));
                }
                tracks.Add(track);
            }
            tracks.Sort((a,b)=>a.Start.CompareTo(b.Start));
            return tracks;
        }
    }
}
