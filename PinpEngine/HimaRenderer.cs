using System.Numerics;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace PinpEngine;

/// <summary>Serial, offscreen only. Keep a single GPU observation and share maps between frames.</summary>
public sealed class HimaRenderer : IDisposable
{
    public static string DefaultRoot => Directory.Exists(@"D:\") ? @"D:\_codex\Win_Hima_Air" :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win_Hima_Air");

    public static DateTimeOffset[] Discover(string root, int minutes) => Observation.Discover(root, minutes);

    private readonly RasterCache cache;
    private readonly ID3D11Device device;
    private readonly ID3D11DeviceContext context;
    private readonly ID3D11VertexShader vertex, labelVertex;
    private readonly ID3D11PixelShader pixel, labelPixel;
    private readonly ID3D11BlendState blend;
    private readonly ID3D11SamplerState sampler;
    private readonly ID3D11RasterizerState rasterizer;
    private readonly ID3D11Buffer camera, rects;
    private ID3D11ShaderResourceView? cloud, surface, wide, names, terrain;
    private ID3D11Texture2D? target, staging;
    private ID3D11RenderTargetView? output;
    private (int Width, int Height) size;
    private (string Root, string File, int Width, int Height) mapKey;
    private (string Root, string? File) wideKey;
    private string? terrainRoot;
    private bool disposed;

    public HimaRenderer(string cacheDirectory = @"D:\_codex\Win_JapanMap_Evergine_Cesium\HimaPinpCache")
    {
        cache = new(cacheDirectory);
        try
        {
            D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_0], out device, out context).CheckError();
            if (device == null || context == null) throw new InvalidOperationException("Direct3D 11 を初期化できません。");
            vertex = device.CreateVertexShader(Shader("VSMain", "vs_5_0"));
            pixel = device.CreatePixelShader(Shader("PSMain", "ps_5_0"));
            labelVertex = device.CreateVertexShader(Shader("VSPlace", "vs_5_0"));
            labelPixel = device.CreatePixelShader(Shader("PSPlace", "ps_5_0"));
            camera = device.CreateBuffer(9 * 16, BindFlags.ConstantBuffer);
            rects = device.CreateBuffer(512 * 16, BindFlags.ConstantBuffer);
            blend = device.CreateBlendState(BlendDescription.AlphaBlend);
            rasterizer = device.CreateRasterizerState(RasterizerDescription.CullNone);
            sampler = device.CreateSamplerState(SamplerDescription.LinearClamp);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static byte[] Shader(string entry, string profile)
    {
        var assembly = typeof(HimaRenderer).Assembly;
        using var binary = assembly.GetManifestResourceStream($"PinpEngine.{entry}.cso");
        if (binary != null)
        {
            var data = new byte[binary.Length];
            binary.ReadExactly(data);
            return data;
        }
        using var source = assembly.GetManifestResourceStream("PinpEngine.Cloud.hlsl")!;
        var bytes = new byte[source.Length];
        source.ReadExactly(bytes);
        var status = Compiler.Compile(bytes, entry, "Cloud.hlsl", profile, out var code, out var diagnostics);
        using (code)
        using (diagnostics)
        {
            if (status.Success) return code.AsBytes();
            throw new InvalidOperationException(diagnostics?.AsString() ?? $"Cannot compile {entry}.");
        }
    }

    // Same Earth-centred orbit and fixed studio light as Win_Hima_Air.
    // The centre ray intersects the requested location, with east to the right.
    private const float HalfFovTangent = .39391f;
    private static (Vector3 Vertical, Vector3 East, Vector3 North, Vector3 Forward) Axes(
        double latitude, double longitude, double depression)
    {
        const float rad = MathF.PI / 180;
        float lat = (float)latitude*rad, lon = (float)longitude*rad, pitch = (float)depression*rad;
        var vertical = new Vector3(MathF.Cos(lat)*MathF.Cos(lon), MathF.Cos(lat)*MathF.Sin(lon), MathF.Sin(lat));
        var east = new Vector3(-MathF.Sin(lon), MathF.Cos(lon), 0);
        var north = Vector3.Cross(vertical, east);
        var forward = north*MathF.Cos(pitch) - vertical*MathF.Sin(pitch);
        return (vertical, east, north, forward);
    }

    // Reuse the camera basis across all points in one trail.
    public readonly struct GroundProjection
    {
        private readonly Vector2 center;
        private readonly Vector3 vertical, east, up, forward, offset;
        private readonly float focal;

        public GroundProjection(double latitude, double longitude, double depression, double distanceKm,
            int width, int height)
        {
            center = new Vector2(width * .5f, height * .5f);
            (vertical, east, _, forward) = Axes(latitude, longitude, depression);
            up = Vector3.Cross(east, forward);
            offset = forward * (float)distanceKm;
            focal = height / (2 * HalfFovTangent);
        }

        public Vector2? Project(double latitude, double longitude, double altitudeKm = 0, float minimumLift = 0)
        {
            const float rad = MathF.PI / 180;
            var (sinLat, cosLat) = MathF.SinCos((float)latitude * rad);
            var (sinLon, cosLon) = MathF.SinCos((float)longitude * rad);
            var point = new Vector3(cosLat * cosLon, cosLat * sinLon, sinLat);
            if (point == vertical && altitudeKm == 0) return center;
            var surface = (point - vertical) * 6371 + offset;
            var delta = surface + point * (float)altitudeKm;
            float z = Vector3.Dot(delta, forward);
            if (!(z > 0) || Vector3.Dot(point, delta) >= 0) return null;
            var pixel = center + new Vector2(Vector3.Dot(delta, east), -Vector3.Dot(delta, up)) * (focal / z);
            if (minimumLift > 0)
            {
                // Retain vertical separation at regional scales without projecting the coordinates twice.
                float depth = Vector3.Dot(surface, forward);
                if (depth > 0)
                    pixel.Y = Math.Min(pixel.Y, center.Y - Vector3.Dot(surface, up) * (focal / depth) - minimumLift);
            }
            return pixel;
        }
    }

    // Pixel position in the original frame, before the inset is scaled for the viewport.
    public static Vector2? ProjectGround(double latitude, double longitude, double depression,
        double distanceKm, int width, int height, double targetLat, double targetLon)
    {
        if (latitude == targetLat && longitude == targetLon) return new Vector2(width * .5f, height * .5f);
        return new GroundProjection(latitude, longitude, depression, distanceKm, width, height)
            .Project(targetLat, targetLon);
    }

    private Vector4[] Camera(double latitude, double longitude, double depression, float distance,
        int width, int height, float[] region, int cloudWidth)
    {
        var (vertical, east, north, forward) = Axes(latitude, longitude, depression);
        var sun = Vector3.Normalize(vertical*0.95f - east*0.74f - north*0.42f);
        return
        [
            new(vertical * 6371 - forward * distance, 3), new(forward, HalfFovTangent),
            new(east, width), new(Vector3.Cross(east, forward), height), new(sun, 1),
            new(region[0], region[3], 1/(region[2]-region[0]), 1/(region[3]-region[1])),
            new(0.97f, 48, 1, cloudWidth), terrain != null ? Terrain.Bounds : Vector4.Zero, new(1, 3, 1, 1)
        ];
    }

    public byte[] Render(string root, DateTimeOffset time, double latitude, double longitude, double depression,
        double distanceKm, int width, int height, CancellationToken token)
    {
        Validate(latitude, longitude, depression, distanceKm, width, height, token);
        var frame = Observation.At(root, time);
        LoadMap(root, frame, token);
        var volume = cache.Read(root, frame.CloudFile, frame.Width, frame.Height, true, token);
        Replace(ref cloud, volume);
        return Draw(latitude, longitude, depression, distanceKm, width, height, frame.Region, volume.Width, true, token);
    }

    // Use static map assets independently of the observation timeline and cloud textures.
    public byte[] RenderMap(double lat, double lon, double depression, double distance, int width, int height,
        CancellationToken token, string? root = null)
    {
        Validate(lat, lon, depression, distance, width, height, token);
        root ??= DefaultRoot;
        if (Observation.Map(root) is {} frame)
        {
            try
            {
                LoadMap(root, frame, token);
                int lodWidth = RasterCache.Halve(frame.Width, frame.Height) ? frame.Width / 2 : frame.Width;
                return Draw(lat, lon, depression, distance, width, height, frame.Region, lodWidth, false, token);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // The recorder may replace the map between manifest lookup and decoding.
            }
        }

        if (surface == null || mapKey != default) Replace(ref surface, OutlineMap.Image);
        mapKey = default;
        wide?.Dispose();
        wide = null;
        wideKey = default;
        terrain?.Dispose();
        terrain = null;
        terrainRoot = null;
        return Draw(lat, lon, depression, distance, width, height, OutlineMap.Region, OutlineMap.Image.Width, false, token);
    }

    private void Validate(double latitude, double longitude, double depression, double distanceKm,
        int width, int height, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        token.ThrowIfCancellationRequested();
        if (width is < 1 or > 4096 || height is < 1 or > 4096 ||
            !double.IsFinite(latitude + longitude + depression + distanceKm) ||
            latitude is < -90 or > 90 || longitude is < -180 or > 180 ||
            depression is < 18 or > 90 || distanceKm is < 95 or > 4000)
            throw new ArgumentException("PinP のサイズまたはカメラ設定が範囲外です。");
    }

    private void LoadMap(string root, Observation frame, CancellationToken token)
    {
        var map = (root, frame.MapFile, frame.MapWidth, frame.MapHeight);
        if (map != mapKey)
        {
            Replace(ref surface, cache.Read(root, frame.MapFile, frame.MapWidth, frame.MapHeight, false, token));
            mapKey = map;
        }
        if ((root, frame.ContextFile) != wideKey)
        {
            if (frame.ContextFile == null) { wide?.Dispose(); wide = null; }
            else Replace(ref wide, cache.Read(root, frame.ContextFile, 2700, 1900, false, token));
            wideKey = (root, frame.ContextFile);
        }
        if (root != terrainRoot)
        {
            if (Terrain.Load(root, token) is { } dem) Replace(ref terrain, dem);
            else { terrain?.Dispose(); terrain = null; }
            terrainRoot = root;
        }
    }

    private byte[] Draw(double latitude, double longitude, double depression, double distanceKm,
        int width, int height, float[] region, int textureWidth, bool clouds, CancellationToken token)
    {
        var constants = Camera(latitude, longitude, depression, (float)distanceKm, width, height, region, textureWidth);
        if (!clouds) constants[6].X = 0; // Skip both volume integration and cloud shadows.
        var labels = PlaceLabels.Project((float)distanceKm, constants);
        token.ThrowIfCancellationRequested();
        if (size != (width, height)) Resize(width, height);

        context.UpdateSubresource(constants, camera);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.VSSetShader(vertex);
        context.VSSetConstantBuffer(0, camera);
        context.RSSetState(rasterizer);
        context.RSSetViewport(0, 0, width, height);
        context.PSSetShader(pixel);
        context.PSSetConstantBuffer(0, camera);
        if (clouds) context.PSSetShaderResource(0, cloud!);
        context.PSSetShaderResource(1, surface!);
        if (wide != null) context.PSSetShaderResource(2, wide);
        if (terrain != null) context.PSSetShaderResource(4, terrain);
        context.PSSetSampler(0, sampler);
        context.OMSetRenderTargets(output!);
        context.Draw(3, 0);
        if (labels != null)
        {
            if (names == null) Replace(ref names, new(labels.Width, labels.Height, labels.Pixels));
            context.UpdateSubresource(labels.Rects, rects);
            context.VSSetConstantBuffer(3, rects);
            context.PSSetShaderResource(11, names!);
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
            context.VSSetShader(labelVertex);
            context.PSSetShader(labelPixel);
            context.OMSetBlendState(blend);
            context.DrawInstanced(4, (uint)labels.Count, 0, 0);
        }
        context.ClearState();
        context.CopyResource(staging!, target!);
        context.Map(staging!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None, out var mapped).CheckError();
        try
        {
            token.ThrowIfCancellationRequested();
            int stride = width * 4, pitch = checked((int)mapped.RowPitch);
            var source = mapped.AsSpan(checked(pitch * height));
            var result = GC.AllocateUninitializedArray<byte>(stride * height);
            for (int y = 0; y < height; y++)
                source.Slice(y * pitch, stride).CopyTo(result.AsSpan(y * stride));
            return result;
        }
        finally { context.Unmap(staging!, 0); }
    }

    private void Replace(ref ID3D11ShaderResourceView? slot, RasterCache.Raster image)
    {
        var desc = new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)image.Width, (uint)image.Height,
            mipLevels: 0, bindFlags: BindFlags.ShaderResource | BindFlags.RenderTarget,
            miscFlags: ResourceOptionFlags.GenerateMips);
        using var tex = device.CreateTexture2D(desc);
        context.UpdateSubresource(image.Data, tex, rowPitch: (uint)image.Width * 4);
        var next = device.CreateShaderResourceView(tex);
        slot?.Dispose();
        slot = next;
        context.GenerateMips(next);
        device.DeviceRemovedReason.CheckError();
    }

    private void Resize(int width, int height)
    {
        size = default;
        output?.Dispose();
        target?.Dispose();
        staging?.Dispose();
        target = device.CreateTexture2D(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, bindFlags: BindFlags.RenderTarget);
        output = device.CreateRenderTargetView(target);
        staging = device.CreateTexture2D(Format.B8G8R8A8_UNorm, (uint)width, (uint)height,
            bindFlags: BindFlags.None, usage: ResourceUsage.Staging, cpuAccessFlags: CpuAccessFlags.Read);
        size = (width, height);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        context?.ClearState();
        output?.Dispose();
        target?.Dispose();
        staging?.Dispose();
        cloud?.Dispose();
        names?.Dispose();
        surface?.Dispose();
        wide?.Dispose();
        terrain?.Dispose();
        camera?.Dispose();
        rects?.Dispose();
        rasterizer?.Dispose();
        sampler?.Dispose();
        blend?.Dispose();
        labelVertex?.Dispose();
        labelPixel?.Dispose();
        vertex?.Dispose();
        pixel?.Dispose();
        context?.Dispose();
        device?.Dispose();
    }
}
