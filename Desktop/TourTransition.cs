using CommonGeoRenderer;
using Win_JapanMap.Services;

namespace Win_JapanMap;

internal sealed partial class GeoPane
{
    private CancellationTokenSource? preloadCancellation;
    private Task? preloadTask;
    internal void CancelPreload()=>preloadCancellation?.Cancel();
    internal void PreloadAirport(AirportTourShot shot)
    {
        CancelPreload();
        var center=new TerrainView(shot.Airport.Longitude,shot.Airport.Latitude,9);
        float pitch=Math.Clamp((float)(Math.Abs(shot.PitchDeg)*Math.PI/180),.10f,1.5f);
        float tilt=Math.Min(1.55f,pitch+(float)Math.Atan(Math.Tan(Math.PI/6)*9/16/3));
        double horizontal=shot.CameraDistanceMeters??shot.CameraHeightMeters/Math.Tan(pitch);
        var target=(center with{Zoom=9+Math.Log2(center.Distance/Math.Max(1,horizontal/Math.Cos(tilt)))}).Clamp();
        var source=tiles;
        var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        preloadCancellation=request;
        preloadTask=Task.Run(async ()=>{
            try{await source.Preload(target,request.Token);}
            catch(OperationCanceledException){}
            catch(Exception ex){DesktopApp.Log("Preload "+ex.GetType().Name);}
            finally{await Dispatcher.InvokeAsync(()=>{if(preloadCancellation==request)preloadCancellation=null;request.Dispose();});}
        });
    }
    internal async Task WaitPreload(CancellationToken ct)
    {
        if(preloadTask is {IsCompleted:false} task)
        {
            await Task.WhenAny(task,Task.Delay(3000,ct));
            ct.ThrowIfCancellationRequested();
            CancelPreload();
        }
    }
    internal async Task WaitDestination(CancellationToken ct)
    {
        double until=Now+3;
        while(Now<until && (displayed?.Camera!=view.Camera || pending!=null))
            await Task.Delay(25,ct);
        DesktopApp.Log($"Tour destination ready={displayed?.Camera==view.Camera && pending==null}");
    }
    internal void SetFade(float opacity)
    {
        renderer.Fade=opacity;
        drawPending=true;Subscribe();
    }
    internal async Task FadeTo(float end,double seconds,CancellationToken ct)
    {
        float start=renderer.Fade;
        double time=Now;
        while(Now-time<seconds)
        {
            ct.ThrowIfCancellationRequested();
            SetFade(float.Lerp(start,end,(float)((Now-time)/seconds)));
            await Task.Delay(16,ct);
        }
        SetFade(end);
    }
}
