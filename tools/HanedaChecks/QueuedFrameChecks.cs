using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;

internal static partial class Program
{
    private static void TestQueuedFrames()
    {
        using var window=new HwndSource(new HwndSourceParameters("FrameQueue",640,360){WindowStyle=0});
        using var started=new ManualResetEventSlim();
        using var resume=new ManualResetEventSlim();
        using var finished=new ManualResetEventSlim();
        using var renderer=new TileRenderer();
        SetupWeather(renderer,window,new TerrainView(139.78,35.55,12));
        renderer.FocusHeight=10;
        renderer.Style=new() { Labels=true };
        int stale=0;
        renderer.Rasterize=c=>
        {
            if (c=='A')
            {
                started.Set();
                if (!resume.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            }
            if (c=='B') Interlocked.Increment(ref stale);
            if (c=='C') finished.Set();
            return new(new byte[1024],22);
        };
        void Publish(string place)
        {
            renderer.Places=[new(place,35.57,139.78)];
            renderer.QueueDraw(0,0,50,1,0,0,0);
        }
        Publish("A");
        try
        {
            Check(started.Wait(TimeSpan.FromSeconds(10)),"Render worker started");
            for(int i=0;i<100;i++) Publish("B");
            Publish("C");
            renderer.Places=[];
        }
        finally { resume.Set(); }
        Check(finished.Wait(TimeSpan.FromSeconds(10)) && stale==0,"Worker presents only the latest queued snapshot");
        renderer.Draw(0,0,50,1,false);
        Check(renderer.Labels==0,"Synchronous draw replaces queued places");
        Console.WriteLine("PASS DX11 render worker coalesced 100 stale camera updates and retained the final snapshot");

        started.Reset();
        resume.Reset();
        finished.Reset();
        var model=new AircraftGeometry([],1,0);
        void SetLabel(string label)
        {
            var pose=new AircraftPose("queue",139.78,35.57,10,0,true,model,[])
            {
                Decoration=new(label,System.Numerics.Vector4.One,null,null,default,0,1,true)
            };
            renderer.UpdateAircraft([pose]);
        }
        renderer.Rasterize=c=>
        {
            if (c=='X')
            {
                started.Set();
                if (!resume.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            }
            if (c=='Y') finished.Set();
            if (c=='Z') Interlocked.Increment(ref stale);
            return new(new byte[1024],22);
        };
        SetLabel("X");
        renderer.QueueDraw(0,0,50,1,0,0,0);
        try
        {
            Check(started.Wait(TimeSpan.FromSeconds(10)),"Worker held first aircraft");
            SetLabel("Y");
            renderer.QueueDraw(0,0,50,1,0,0,0);
            // These publications have no draw. The worker and pending frame
            // must both retain their own segment dictionaries.
            for (int i=0;i<100;i++) SetLabel("Z");
        }
        finally { resume.Set(); }
        Check(finished.Wait(TimeSpan.FromSeconds(10)) && stale==0,"Queued aircraft frame overwritten");
        renderer.Draw(0,0,50,1,false);
        Check(stale>0 && renderer.SampleAircraft("queue",0)?.Decoration?.Label=="Z","Latest aircraft missing");
        Console.WriteLine("PASS queued and drawing aircraft remain intact through 100 newer publications");
    }
}
