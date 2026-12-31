using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

internal sealed partial class TerrainPass
{
    private const string MapFiltering = """
        cbuffer MapFiltering : register(b9) { float4 mapQuality; }
        SamplerState photoClamp : register(s2);
        SamplerState photoWrap : register(s3);
        """;

    private ID3D11SamplerState? photoClamp, photoWrap;

    private void BindPhotoSamplers()
    {
        if (!MapQualityEnabled) return;
        photoClamp ??= Keep(device.CreateSamplerState(new SamplerDescription(Filter.Anisotropic, TextureAddressMode.Clamp, 0, 16)));
        photoWrap ??= Keep(device.CreateSamplerState(new SamplerDescription(Filter.Anisotropic, TextureAddressMode.Wrap, 0, 16)));
        dc.PSSetSampler(2, photoClamp);
        dc.PSSetSampler(3, photoWrap);
    }

    internal static Texture2DDescription PhotoDescription(Format format, uint w, uint h, bool mips) =>
        new(format, w, h, 1, mips ? 0u : 1u,
            mips ? BindFlags.ShaderResource | BindFlags.RenderTarget : BindFlags.ShaderResource)
            { MiscFlags = mips ? ResourceOptionFlags.GenerateMips : ResourceOptionFlags.None };

    // A live quality toggle may require converting
    // the resident level zero on the device. No CPU image pyramid is retained.
    private sealed class PhotoTexture : IDisposable
    {
        private ID3D11Texture2D texture;
        private ID3D11ShaderResourceView view;
        private bool filtered;
        internal uint Width { get; }
        // Weather shader LOD is independent of the map filtering toggle.
        internal ID3D11ShaderResourceView View => view;

        internal PhotoTexture(ID3D11Device device, ID3D11Texture2D source)
        {
            var description = source.Description;
            Width = description.Width;
            filtered = (description.MiscFlags & ResourceOptionFlags.GenerateMips) != 0;
            texture = source.QueryInterface<ID3D11Texture2D>();
            try { view = device.CreateShaderResourceView(texture); }
            catch { texture.Dispose(); throw; }
        }

        internal void Update(ID3D11DeviceContext context, byte[] pixels)
        {
            context.UpdateSubresource(pixels, texture, 0, Width * 4);
            if (filtered) context.GenerateMips(view);
        }

        internal ID3D11ShaderResourceView ForFrame(TerrainPass pass)
        {
            if (filtered != pass.MapQualityEnabled)
            {
                bool enabled = pass.MapQualityEnabled;
                var old = texture.Description;
                var desc = PhotoDescription(old.Format, old.Width, old.Height, enabled);
                var next = pass.device.CreateTexture2D(desc);
                ID3D11ShaderResourceView? nextView = null;
                try
                {
                    pass.dc.CopySubresourceRegion(next, 0, 0, 0, 0, texture, 0, null);
                    nextView = pass.device.CreateShaderResourceView(next);
                    if (enabled) pass.dc.GenerateMips(nextView);
                }
                catch
                {
                    nextView?.Dispose();
                    next.Dispose();
                    throw;
                }
                Dispose();
                texture = next;
                view = nextView;
                filtered = enabled;
            }
            return view;
        }

        public void Dispose()
        {
            view.Dispose();
            texture.Dispose();
        }
    }

    private PhotoTexture UploadPhoto(byte[] data, uint w, uint h, Format format = Format.R8G8B8A8_UNorm)
    {
        using var tex = device.CreateTexture2D<byte>(data, format, w, h, 1, 1);
        return new PhotoTexture(device, tex);
    }
}
