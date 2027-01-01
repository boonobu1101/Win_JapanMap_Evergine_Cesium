using System.IO.Compression;
using System.Text.Json;
using System.Runtime.InteropServices;

internal static partial class Program
{
    private sealed record Poll(string Source, Update[] Updates);
    private sealed class Update
    {
        public string Key {get;set;} = "";
        public DateTime PositionTime {get;set;}
        public double? Lat {get;set;}
        public double? Lon {get;set;}
        public float? AltitudeFt {get;set;}
        public float? GroundSpeedKt {get;set;}
        public float? TrackDeg {get;set;}
        public bool? IsGround {get;set;}
    }

    // Read only original observations. Derived files may already contain
    // interpolated or estimated points and must never be used as truth.
    private static void Extract(string root, string cache, string? recovered=null)
    {
        Directory.CreateDirectory(cache);
        var files = Directory.GetFiles(root,"aircraft-recordings-*.zip",SearchOption.AllDirectories).Order().ToArray();
        int done=0;
        Parallel.ForEach(files,new ParallelOptions {MaxDegreeOfParallelism=4},file=>
        {
            string output=Path.Combine(cache,Path.GetFileNameWithoutExtension(file)+(recovered==null ? ".bin" : ".landing"));
            var info=new FileInfo(file);
            if (File.Exists(output) && File.GetLastWriteTimeUtc(output)>=info.LastWriteTimeUtc) return;
            try
            {
                var tracks=new Dictionary<string,List<Fix>>();
                int polls=0;
                var repair=recovered==null ? null : Path.Combine(recovered,Path.GetFileName(file));
                using var archive=ZipFile.OpenRead(File.Exists(repair) ? repair : file);
                var arrivals=new Dictionary<string,List<LandingFix>>();
                using var buffer=new MemoryStream();
                foreach (var entry in archive.Entries.Where(e=>e.FullName.StartsWith("polling/")).OrderBy(e=>e.FullName))
                {
                    buffer.SetLength(0);
                    using(var stream=entry.Open()) stream.CopyTo(buffer);
                    if(JsonSerializer.Deserialize<Poll>(buffer.GetBuffer().AsSpan(0,(int)buffer.Length)) is not {Source:"FR24",Updates:{} rows}) continue;
                    polls++;
                    foreach(var row in rows)
                    {
                        if(recovered!=null)
                        {
                            if(row.Lat is not (>=19 and <=47) || row.Lon is not (>=120 and <=155) ||
                                row.AltitudeFt>6000 || row.GroundSpeedKt>350 || row.PositionTime==default ||
                                string.IsNullOrWhiteSpace(row.Key)) continue;
                            var point=new Fix((row.PositionTime.ToUniversalTime()-DateTime.UnixEpoch).TotalSeconds,
                                row.Lat.Value,row.Lon.Value,row.AltitudeFt??float.NaN,row.GroundSpeedKt??float.NaN,row.TrackDeg??float.NaN);
                            if(!arrivals.TryGetValue(row.Key,out var track)) arrivals[row.Key]=track=[];
                            if(track.Count==0 || point.Time>track[^1].Fix.Time &&
                                (point.Lat!=track[^1].Fix.Lat || point.Lon!=track[^1].Fix.Lon))
                                track.Add(new(point,row.IsGround==true));
                            continue;
                        }
                        if(row.IsGround!=false || row.GroundSpeedKt is not (>=40 and <=750) ||
                            row.Lat is not (>=19 and <=47) || row.Lon is not (>=120 and <=155) ||
                            row.TrackDeg is not (>=0 and <=360) || row.AltitudeFt is not (>=0 and <=60000) ||
                            string.IsNullOrWhiteSpace(row.Key) || row.PositionTime==default) continue;
                        var fix=new Fix((row.PositionTime.ToUniversalTime()-DateTime.UnixEpoch).TotalSeconds,
                            row.Lat.Value,row.Lon.Value,row.AltitudeFt.Value,row.GroundSpeedKt.Value,row.TrackDeg.Value);
                        if(!tracks.TryGetValue(row.Key,out var list)) tracks.Add(row.Key,list=[]);
                        if(list.Count>0 && (fix.Time<=list[^1].Time || (list[^1].Lat==fix.Lat && list[^1].Lon==fix.Lon))) continue;
                        list.Add(fix);
                    }
                }
                using(var writer=new BinaryWriter(File.Create(output+".tmp")))
                {
                    writer.Write(polls);
                    foreach(var (key, fixes) in arrivals)
                    {
                        writer.Write(key);
                        writer.Write(fixes.Count);
                        writer.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(fixes)));
                    }
                    foreach(var list in tracks.Values.Where(l=>l.Count>=3))
                    {
                        writer.Write(list.Count);
                        writer.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(list)));
                    }
                }
                File.Move(output+".tmp",output,true);
                int n=Interlocked.Increment(ref done);
                if(n%20==0 || n==1) Console.WriteLine($"{DateTime.Now:HH:mm:ss} {n}/{files.Length} {info.Name} {polls} polls");
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException)
            {
                Console.Error.WriteLine($"{file} {ex.Message}");
                Environment.ExitCode=1;
            }
        });
        Console.WriteLine($"Extracted {done} archives of {files.Length}");
    }
}
