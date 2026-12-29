using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_JapanMap.Services;

namespace Win_JapanMap;

internal sealed partial class GeoPane
{
    private CancellationTokenSource? preloadCancellation;
    private Task? preloadTask;
    private TerrainView? preloadView;
    private GeoTiles? preloadSource;
    private (TerrainMesh Mesh, byte[] Pixels, int MapsMissing, int DemMissing)? preloadedFrame;
    private (byte[] Data,int X,int Y,int Loaded)? preloadedDetail;
    internal void CancelPreload(){preloadCancellation?.Cancel();preloadedFrame=null;preloadedDetail=null;preloadView=null;}
    internal void PreloadAirport(AirportTourShot shot)
    {
        var center=new TerrainView(shot.Airport.Longitude,shot.Airport.Latitude,9);
        float pitch=Math.Clamp((float)(Math.Abs(shot.PitchDeg)*Math.PI/180),.10f,1.5f);
        float tilt=Math.Min(1.55f,pitch+(float)Math.Atan(Math.Tan(Math.PI/6)*9/16/3));
        double horizontal=shot.CameraDistanceMeters??shot.CameraHeightMeters/Math.Tan(pitch);
        var target=(center with{Zoom=9+Math.Log2(center.Distance/Math.Max(1,horizontal/Math.Cos(tilt)))}).Clamp();
        PreloadView(target,shot.Airport.Code);
    }
    internal void PreloadBookmark(int index)
    {
        var bookmark=(Bookmark)saved.Items[index];
        PreloadView(bookmark.View,bookmark.Name);
    }
    private void PreloadView(TerrainView target,string name)
    {
        if(preloadSource==tiles && preloadView?.Camera==target.Camera && (preloadedFrame!=null || preloadTask is {IsCompleted:false}))return;
        CancelPreload();
        var source=tiles;
        preloadView=target;preloadSource=source;
        var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        preloadCancellation=request;
        preloadTask=Task.Run(async ()=>{
            try{
                var budget = DesktopApp.Rendering.AdaptivePreloadEnableBit ? new PreloadBudget() : null;
                var frame=await source.LoadAsync(target,request.Token,budget:budget);
                await Dispatcher.InvokeAsync(()=>{if(preloadCancellation==request && !request.IsCancellationRequested)preloadedFrame=frame;});
                if(DesktopApp.FineMap && target.Level>=8){
                    var detail=await source.Detail(target,request.Token,budget);
                    await Dispatcher.InvokeAsync(()=>{if(preloadCancellation==request && !request.IsCancellationRequested){preloadedDetail=detail;DesktopApp.Log($"Tour preload {name} z={target.Level+2} detail={detail.Loaded}/64");}});
                }
            }
            catch(OperationCanceledException){}
            catch(Exception ex){DesktopApp.Log("Preload "+ex.GetType().Name);}
            finally{await Dispatcher.InvokeAsync(()=>{if(preloadCancellation==request)preloadCancellation=null;request.Dispose();});}
        });
    }
    internal async Task<bool> WaitPreload(CancellationToken ct)
    {
        if(preloadTask is {IsCompleted:false} task)
        {
            await Task.WhenAny(task,Task.Delay(3000,ct));
            ct.ThrowIfCancellationRequested();
            // Keep the prepared frame available for the camera switch.
        }
        return preloadedFrame!=null && (!DesktopApp.FineMap || preloadView?.Level<8 || preloadedDetail!=null || preloadTask is {IsCompleted:true});
    }
    internal async Task WaitDestination(CancellationToken ct)
    {
        double until=Now+30;
        while(Now<until && (displayed?.Camera!=view.Camera || pending!=null))
            await Task.Delay(25,ct);
        DesktopApp.Log($"Tour destination ready={displayed?.Camera==view.Camera && pending==null}");
    }
    internal bool IsFaded => renderer.Fade > 0;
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
        ct.ThrowIfCancellationRequested();
        SetFade(end);
        Draw();
        DesktopApp.Log($"Tour fade={end} camera={view.Camera} displayed={displayed?.Camera} match={view.Camera==displayed?.Camera}");
    }
}
