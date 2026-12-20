using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Win_AirMap.Infrastructure;

namespace Win_JapanMap.Settings;

internal sealed class PlateauLodSettings : ObservableObject
{
    private bool _lod2;
    private bool _lod3;

    public bool PlateauLod2EnableBit
    {
        get => _lod2;
        set => SetProperty(ref _lod2, value);
    }

    public bool PlateauLod3EnableBit
    {
        get => _lod3;
        set => SetProperty(ref _lod3, value);
    }

    internal bool Enabled => _lod2 || _lod3;

    public string Resolve(string url)
    {
        if (!_lod2 && !_lod3) return url;
        // Only the PLATEAU catalog supports this selector. Preserve direct tileset URLs.
        return Regex.Replace(url,
            @"^(https?://api\.plateauview\.mlit\.go\.jp/datacatalog/3dtiles/[0-9]+-bldg-maxlod)[123](?=-)",
            _lod3 ? "${1}3" : "${1}2", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public static PlateauLodSettings Load(string path)
        => File.Exists(path) ? JsonSerializer.Deserialize<PlateauLodSettings>(File.ReadAllText(path)) ?? new() : new();

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
