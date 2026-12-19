using System.Diagnostics;

namespace Win_AirMap.Fr24Relay;

public sealed class ChromeLauncher
{
    public Process Launch(string profilePath, int port, string initialUrl)
        => Launch(new Fr24RelayOptions { ChromeProfilePath = profilePath, CdpPort = port, TargetUrl = initialUrl });

    public Process Launch(Fr24RelayOptions options)
    {
        var profilePath = options.ChromeProfilePath;
        if (string.IsNullOrWhiteSpace(profilePath))
        {
            throw new ArgumentException("Profile path is required.", nameof(profilePath));
        }

        Directory.CreateDirectory(profilePath);

        var processStartInfo = new ProcessStartInfo
        {
            FileName = FindChromePath(),
            UseShellExecute = false
        };

        foreach (var argument in BuildArguments(options))
        {
            processStartInfo.ArgumentList.Add(argument);
        }

        return Process.Start(processStartInfo)
               ?? throw new InvalidOperationException("Failed to launch Chrome.");
    }

    public static IReadOnlyList<string> BuildArguments(Fr24RelayOptions options)
    {
        List<string> arguments =
        [
            $"--remote-debugging-port={options.CdpPort}",
            "--remote-debugging-address=127.0.0.1",
            $"--user-data-dir={options.ChromeProfilePath}",
            "--profile-directory=Default",
            "--disable-quic",
            "--no-first-run",
            "--new-window"
        ];
        if (options.WindowWidth is >= 320 and <= 32768 && options.WindowHeight is >= 240 and <= 32768)
            arguments.Add($"--window-size={options.WindowWidth},{options.WindowHeight}");
        if (options.WindowLeft.HasValue && options.WindowTop.HasValue)
            arguments.Add($"--window-position={options.WindowLeft},{options.WindowTop}");
        arguments.Add(options.TargetUrl);
        return arguments;
    }

    private static string FindChromePath()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe")
        };

        return candidates.FirstOrDefault(File.Exists) ?? "chrome.exe";
    }
}
