using System.IO;
using System.Windows;
using System.Windows.Controls;
using Win_JapanMap.Settings;
using Shot = Win_JapanMap.Settings.FixedCameraTourSettings.Shot;

namespace Win_JapanMap;

internal sealed partial class GeoPreview
{
    private const int FixedMode = 6;
    private static string FixedTourPath => Path.Combine(DesktopApp.Root, "fixed-camera-tour.json");
    private FixedCameraTourSettings fixedTour = null!;
    private CancellationTokenSource? fixedRun;
    private Shot[] fixedRoute = [];
    private double fixedFade, fixedDeadline;
    private int fixedIndex;
    private readonly TextBlock fixedStatus = Caption(11);
    internal bool IsFixedTourActive => fixedRun != null;

    private void InitializeFixedTour()
    {
        fixedStatus.VerticalAlignment = VerticalAlignment.Center;
        fixedStatus.Margin = new Thickness(5, 0, 3, 0);
        fixedStatus.Text = "停止中";
        fixedTour = FixedCameraTourSettings.Load(FixedTourPath);
        if (fixedTour.EnableBit)
        {
            fixedRoute = fixedTour.BuildRoute(wide.IndexOfSlot);
            if (tour.EnableBit || fixedRoute.Length == 0) fixedTour.EnableBit = false;
        }

        // The settings window is modeless. Allow only one camera controller at a time.
        fixedTour.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(fixedTour.EnableBit) && fixedTour.EnableBit && tour.EnableBit)
                StopOtherViews();
        };
        tour.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(tour.EnableBit) && tour.EnableBit) StopFixedTour();
        };
    }

    private void StartFixedTour(bool restart = false)
    {
        var route = fixedTour.BuildRoute(wide.IndexOfSlot);
        if (route.Length == 0)
        {
            StopFixedTour();
            if (restart) MessageBox.Show(this, "設定の「固定カメラ巡回」で登録済みのカメラを2台以上選んでください。", "固定カメラ巡回");
            return;
        }
        if (!restart && fixedRun != null && fixedFade == fixedTour.FadeSeconds && fixedRoute.SequenceEqual(route)) return;
        CancelFixedTour();
        StopOtherViews();
        fixedTour.EnableBit = true;
        mode.SelectedIndex = FixedMode;
        fixedRoute = route;
        fixedFade = fixedTour.FadeSeconds;
        fixedRun = new CancellationTokenSource();
        _ = RunFixedTour(fixedRun);
    }

    private void CancelFixedTour()
    {
        if (fixedRun == null) return;
        var run = fixedRun;
        fixedRun = null;
        run.Cancel();
        wide.CancelPreload();
        wide.SetFade(0);
        fixedStatus.Text = "停止中";
    }

    private void StopFixedTour()
    {
        fixedTour.EnableBit = false;
        CancelFixedTour();
    }

    private void LeaveFixedTour()
    {
        if (fixedRun != null) mode.SelectedIndex = 0;
    }

    private void UpdateFixedStatus()
    {
        if (fixedRun == null) return;
        var remaining = Math.Max(0, (int)Math.Ceiling(fixedDeadline - GeoPane.Now));
        fixedStatus.Text = remaining > 0 ? $"{fixedRoute[fixedIndex].Label}  {remaining}秒" : "切替中";
    }

    private async Task RunFixedTour(CancellationTokenSource run)
    {
        var ct = run.Token;
        try
        {
            fixedIndex = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var shot = fixedRoute[fixedIndex];
                fixedDeadline = 0;
                ShowBookmark(shot.Camera);
                await wide.WaitDestination(ct);
                ct.ThrowIfCancellationRequested();
                if (fixedFade > 0 && wide.IsFaded) await wide.FadeTo(0, fixedFade, ct);

                // Count only the fully visible hold. Load one destination during this hold.
                int next = (fixedIndex + 1) % fixedRoute.Length;
                fixedDeadline = GeoPane.Now + shot.StaySeconds;
                UpdateFixedStatus();
                wide.PreloadBookmark(fixedRoute[next].Camera);
                await Task.Delay(TimeSpan.FromSeconds(shot.StaySeconds), ct);
                ct.ThrowIfCancellationRequested();
                while (WindowState == WindowState.Minimized) await Task.Delay(250, ct);
                bool prepared = await wide.WaitPreload(ct);
                ct.ThrowIfCancellationRequested();
                // Avoid a long black screen when a map reload interrupted the preload.
                if (prepared && fixedFade > 0) await wide.FadeTo(1, fixedFade, ct);
                fixedIndex = next;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            DesktopApp.Log("Fixed camera tour " + ex);
            if (fixedRun == run) StopFixedTour();
        }
        finally { run.Dispose(); }
    }
}
