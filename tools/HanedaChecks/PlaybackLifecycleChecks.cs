using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Win_AirMap.Models;
using Win_AirMap.ViewModels;

internal static partial class Program
{
    private static void TestPlaybackLifecycle(string directory)
    {
        // Exercise the real command and Dispatcher continuations without starting a live feed.
        var dispatcher = Dispatcher.CurrentDispatcher;
        var pump = new DispatcherFrame();
        Exception? failure = null;
        dispatcher.BeginInvoke(new Action(async () =>
        {
            try { await CheckPlaybackLifecycleAsync(dispatcher, directory); }
            catch (Exception ex) { failure = ex; }
            finally { pump.Continue = false; }
        }));
        Dispatcher.PushFrame(pump);
        if (failure != null) throw new InvalidOperationException("Playback lifecycle", failure);
        Console.WriteLine("PASS raw and legacy playback EOF, DataStop, source switch, empty and failed reads");
    }

    private static async Task CheckPlaybackLifecycleAsync(Dispatcher dispatcher, string directory)
    {
        var folder = Directory.CreateDirectory(Path.Combine(directory, "lifecycle")).FullName;
        var path = Path.Combine(folder, "recording.jsonl");
        var settings = new AppSettings
        {
            DataPlaybackFile = path, DataPlaybackSpeed = 5, DisplayDelaySeconds = 0, MaxAgeSeconds = 10,
            EnableAdsbFi = false, EnableAdsbLol = false, EnableOpenSky = false, EnableAdsbOne = false,
            EnableFr24Relay = false, EnableFlightAwareScheduleFilter = false, EnableMlitRunwayCameraSwitch = false,
            EnableYouTubeChatRelayEvents = false, EnableRemoteFr24Restart = false
        };
        var vm = new MainViewModel(dispatcher, settings, Path.Combine(folder, "settings.json"), false);
        int nonempty = 0;
        IReadOnlyList<RenderedAircraft>? latest = null;
        vm.RenderedAircraftUpdated += (_, frame) =>
        {
            latest = frame;
            if (frame.Count > 0) nonempty++;
        };

        async Task CheckEndAsync(string status)
        {
            for (int i = 0; i < 300 && vm.IsDataPlaying; i++) await Task.Delay(10);
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Check(!vm.IsDataPlaying && vm.DataPlaybackStatus.StartsWith(status, StringComparison.Ordinal),
                $"Playback expected {status}, got {vm.DataPlaybackStatus}");
            Check(latest is { Count: 0 } && vm.AircraftCount == 0 && vm.AircraftRows.Count == 0 &&
                  vm.DataPlaybackTime == null, $"Recorded aircraft left on screen after {status}");
        }

        foreach (bool legacy in new[] { false, true })
        foreach (string mode in new[] { "EOF", "DataStop", "switch" })
        {
            var start = DateTime.Now.AddSeconds(-4);
            File.WriteAllLines(path, Enumerable.Range(0, mode == "EOF" ? 1 : 2).Select(i =>
            {
                var time = start.AddSeconds(i * 30);
                var plane = new AircraftUpdate
                {
                    Key = "FR24:CHECK", Flight = "ANA793", TypeCode = "B763", Source = "FR24",
                    AltitudeFt = 32900, GroundSpeedKt = 395, IsGround = false, TrackDeg = 245,
                    Lat = 35.72, Lon = 129.3 - i * .002, DataTime = time, PositionTime = time
                };
                return legacy
                    ? JsonSerializer.Serialize(new { Kind = "derived", DisplayTime = time, Aircraft = new[] { plane } })
                    : JsonSerializer.Serialize(new { Kind = "polling", RecordedAt = time, PollTime = time,
                        Source = "FR24", Updates = new[] { plane } });
            }));
            nonempty = 0;
            vm.PlayDataCommand.Execute(null);
            if (mode != "EOF")
            {
                for (int i = 0; i < 300 && nonempty == 0 && vm.IsDataPlaying; i++) await Task.Delay(10);
                Check(vm.IsDataPlaying && vm.AircraftCount == 1, $"No active aircraft before {mode}");
                if (mode == "DataStop") vm.StopDataPlaybackCommand.Execute(null);
                else
                {
                    await vm.StopAsync().WaitAsync(TimeSpan.FromSeconds(3));
                    Check(!vm.IsDataPlaying && latest is { Count: 0 }, "Source switch returned before cleanup");
                }
            }
            await CheckEndAsync(mode == "EOF" ? "complete" : "stopped");
            Check(nonempty > 0, $"No aircraft displayed during {mode}, legacy={legacy}");
        }

        latest = null;
        File.WriteAllText(path, "");
        vm.PlayDataCommand.Execute(null);
        await CheckEndAsync("no polling or derived frames");
        latest = null;
        File.Delete(path);
        vm.PlayDataCommand.Execute(null);
        await CheckEndAsync("ERR ");
    }
}
