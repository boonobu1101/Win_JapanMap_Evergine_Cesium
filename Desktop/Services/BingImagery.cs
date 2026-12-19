using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Win_JapanMap.Services;

// Resolve the same Cesium ion World Imagery AERIAL asset as Release_6Day_2.
// The ion credential stays on api.cesium.com. Only the returned Bing key is
// sent to the imagery metadata service.
internal sealed class BingImagery
{
    private readonly string template;
    private readonly string[] hosts;
    public string Credit {get;}
    private BingImagery(string pattern,string[] subdomains,string credit)
    {
        template=pattern;
        hosts=subdomains;
        Credit=credit;
    }

    internal static async Task<BingImagery> Open(string token,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(token))throw new UnauthorizedAccessException();
        using var client=new HttpClient{Timeout=TimeSpan.FromSeconds(12)};
        using var endpoint=new HttpRequestMessage(HttpMethod.Get,"https://api.cesium.com/v1/assets/2/endpoint");
        endpoint.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token.Trim());
        using var response=await client.SendAsync(endpoint,ct);
        if((int)response.StatusCode is 401 or 403)throw new UnauthorizedAccessException();
        response.EnsureSuccessStatusCode();
        using var asset=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var root=asset.RootElement;
        if(root.GetProperty("externalType").GetString()!="BING")throw new InvalidDataException();
        string? key=root.GetProperty("options").GetProperty("key").GetString();
        if(string.IsNullOrWhiteSpace(key))throw new UnauthorizedAccessException();
        string url="https://dev.virtualearth.net/REST/v1/Imagery/Metadata/Aerial?include=ImageryProviders&uriScheme=https&culture=ja-JP&key="+Uri.EscapeDataString(key);
        using var doc=JsonDocument.Parse(await client.GetByteArrayAsync(url,ct));
        var json=doc.RootElement;
        var map=json.GetProperty("resourceSets")[0].GetProperty("resources")[0];
        string pattern=map.GetProperty("imageUrl").GetString()!;
        var subdomains=map.GetProperty("imageUrlSubdomains").EnumerateArray().Select(s=>s.GetString()!).ToArray();
        string attribution=json.GetProperty("copyright").GetString()??"© Microsoft";
        if(map.TryGetProperty("imageryProviders",out var list))
            attribution+=" "+string.Join(" / ",list.EnumerateArray().Select(x=>x.GetProperty("attribution").GetString()).Distinct());
        if(subdomains.Length==0 || !pattern.Contains("{quadkey}"))throw new InvalidDataException();
        return new(pattern,subdomains,"Bing Maps · Cesium ion　"+attribution);
    }

    internal string Tile(string xyz)
    {
        var parts=xyz.Split('/');
        int level=int.Parse(parts[0]),x=int.Parse(parts[1]),y=int.Parse(parts[2]);
        Span<char> quad=stackalloc char[level];
        for(int i=0;i<level;i++){
            int bit=level-i-1;
            quad[i]=(char)('0'+((x>>bit)&1)+2*((y>>bit)&1));
        }
        var uri=new Uri(template.Replace("{subdomain}",hosts[(x+y)%hosts.Length])
            .Replace("{quadkey}",new string(quad)).Replace("{culture}","ja-JP"));
        if(uri.Scheme!="https" || !(uri.Host.EndsWith(".virtualearth.net",StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".bing.com",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException();
        return uri.AbsoluteUri;
    }
}
