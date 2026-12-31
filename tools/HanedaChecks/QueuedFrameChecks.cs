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
    }
}
