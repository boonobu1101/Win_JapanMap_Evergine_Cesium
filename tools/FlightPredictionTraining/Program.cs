using System.Runtime.InteropServices;
using System.Text.Json;
using Win_AirMap.Services;
using static Win_AirMap.Services.FlightNetwork;

internal static partial class Program
{
    static int Main(string[] args)
    {
        if(args is ["extract",var root,var cache]) Extract(root,cache);
        else if(args is ["extract-landing",var source,var dir,var recovered]) Extract(source,dir,recovered);
        else if(args is ["train",var data,var day,var output]) new Trainer().Run(data,day,output);
        else throw new ArgumentException("extract <recording root> <cache> | extract-landing <recording root> <cache> <recovered ZIP folder> | train <cache> <first test day yyyyMMdd> <output folder>");
        return Environment.ExitCode;
    }

    private sealed class Trainer
    {
        private readonly Random random=new(20270101);
        private readonly float[] weights=new float[Count];
        private readonly FlightNetwork model;
        private long examples, observations, polls;
        private readonly Adam optimizer;
        private readonly Metrics all=new(), low=new();
        internal Trainer()
        {
            model=new(weights);
            optimizer=new(weights);
            for(int i=0;i<Count;i++) weights[i]=(random.NextSingle()-.5f)*.4f;
        }

        // Huber loss limits the influence of noisy endpoints. Adam batches are
        // chronological within a flight, with one random future fix per anchor.
        private void Train(Point previous,Point current,Point next,double interval,double horizon)
        {
            Span<float> x=stackalloc float[Inputs], h=stackalloc float[Hidden], y=stackalloc float[Outputs];
            Features(previous,current,interval,horizon,x);
            model.Evaluate(x,h,y);
            var (f,r)=Relative(current,next);
            y[0]-=(float)((f/horizon-current.Speed*MetresPerKnot)/15);
            y[1]-=(float)(r/horizon/15);
            y[2]-=(float)((next.Alt-current.Alt)/horizon/25);
            optimizer.Accumulate(x,h,y);
            examples++;
        }

        private sealed class Metrics
        {
            private long n;
            private double hold,linear,neural,altitude,vertical;
            internal void Add(double f,double r,double dz,double t,double speed,double rate,
                (double Forward,double Right,double Climb) predicted)
            {
                n++;
                hold+=double.Hypot(f,r);
                linear+=double.Hypot(f-speed*t,r);
                neural+=double.Hypot(f-predicted.Forward*t,r-predicted.Right*t);
                altitude+=Math.Abs(dz-rate*t);
                vertical+=Math.Abs(dz-predicted.Climb*t);
            }
            public override string ToString() => $"n={n} horizontal m hold={hold/n:F2} linear={linear/n:F2} NN={neural/n:F2} altitude ft linear={altitude/n:F2} NN={vertical/n:F2}";
        }

        private static Point AsPoint(Fix a)=>new(a.Lat,a.Lon,a.Alt,a.Speed,a.Track);
        private void Process(string file,bool training)
        {
            using var input=new BinaryReader(File.OpenRead(file));
            polls+=input.ReadInt32();
            var track=new Fix[512];
            while(input.BaseStream.Position<input.BaseStream.Length)
            {
                int n=input.ReadInt32();
                if(n>track.Length) track=new Fix[n];
                input.BaseStream.ReadExactly(MemoryMarshal.AsBytes(track.AsSpan(0,n)));
                observations+=n;
                for(int i=1;i<n-1;i++)
                {
                    var a=track[i-1];var b=track[i];
                    double dt=b.Time-a.Time;
                    if(dt is <1 or >20) continue;
                    int last=i;
                    while(last+1<n && track[last+1].Time-b.Time<=30) last++;
                    if(last==i) continue;
                    var c=track[random.Next(i+1,last+1)];
                    double t=c.Time-b.Time;
                    if(t<1)continue;
                    var prev=AsPoint(a);var cur=AsPoint(b);var next=AsPoint(c);
                    var (f,r)=Relative(cur,next);
                    if(f<=0 || double.Hypot(f,r)/t>400 || Math.Abs(c.Alt-b.Alt)>150*t)continue;
                    if(training) Train(prev,cur,next,dt,t);
                    else
                    {
                        var predicted=model.Predict(prev,cur,dt,t,1);
                        double speed=b.Speed*MetresPerKnot, rate=(b.Alt-a.Alt)/dt;
                        all.Add(f,r,c.Alt-b.Alt,t,speed,rate,predicted);
                        if(b.Alt<=4000 && b.Alt<a.Alt && t<=15)
                            low.Add(f,r,c.Alt-b.Alt,t,speed,rate,predicted);
                    }
                }
            }
        }

        internal void Run(string data,string day,string output)
        {
            Directory.CreateDirectory(output);
            var files=Directory.GetFiles(data,"aircraft-recordings-*.bin").Order(StringComparer.Ordinal).ToArray();
            var split=Array.FindIndex(files,f=>string.CompareOrdinal(Path.GetFileName(f).Split('-')[2],day)>=0);
            if(split<=0)throw new ArgumentException("Both training and validation archives required");
            void Save(string name)
            {
                if(examples%256!=0) optimizer.Step();
                File.WriteAllText(Path.Combine(output,name+".json"),JsonSerializer.Serialize(weights));
                Console.WriteLine($"{name} polls={polls} fixes={observations} examples={examples}");
            }
            Console.WriteLine($"archives train={split}, validation={files.Length-split}");
            foreach(var file in files[..split]) Process(file,true);
            Save("holdout");
            long savedCount=observations,savedPolls=polls;
            foreach(var file in files[split..]) Process(file,false);
            Console.WriteLine($"unseen: {all}\nlow descending <=15s: {low}");
            polls=savedPolls; observations=savedCount;
            foreach(var file in files[split..]) Process(file,true);
            Save("flight-prediction");
        }
    }
}
