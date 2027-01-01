using System.Numerics;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

public sealed partial class TileRenderer
{
    public bool CoverageReady=>terrain?.CoverageReady??false;
    public void SetCoverage(int index,byte[] pixels,int width,int height)
    { lock (renderGate) terrain?.SetCoverage(index,pixels,width,height); }
}

internal sealed partial class TerrainPass
{
    private ID3D11Texture2D? gridCoords;
    private PhotoTexture? midMap,farMap;
    private int coverageBits;
    internal bool CoverageReady=>coverageBits==15;
    internal void SetCoverage(int index,byte[] pixels,int w,int h)
    {
        if(index<0 || index>=4 || pixels.Length!=checked(w*h*(index==3?4:1)))throw new ArgumentException();
        if((coverageBits&(1<<index))!=0)return;
        using var tex=device.CreateTexture2D<byte>(pixels,index==3?Format.B8G8R8A8_UNorm:Format.R8_UNorm,(uint)w,(uint)h,1,1);
        var srv=Keep(device.CreateShaderResourceView(tex));
        dc.PSSetShaderResource((uint)(index+12),srv);
        if(index==3)dc.VSSetShaderResource(15,srv);
        InvalidateBackground();
        coverageBits|=1<<index;
        constants[11].Y=CoverageReady?1:0;
    }

    private void UpdatePhotos(TerrainMesh mesh)
    {
        var v=mesh.View;
        constants[11].Z=(float)v.Longitude;
        constants[11].W=(float)v.Latitude;
        var (left,top)=v.Origin();
        var mid=v with {Zoom=TerrainExtent.MiddleLevel(v.Level)};
        int middleSize=TerrainExtent.MiddleSize(v.Level);
        var far=v with {Zoom=TerrainExtent.ParentLevel(v.Level)};
        var (mx,my)=mid.Origin();
        mx-=(middleSize-TerrainView.Size)/2;my-=(middleSize-TerrainView.Size)/2;
        var (fx,fy)=far.Origin();
        int farSize=TerrainExtent.ParentSize(v.Level);
        fx-=(farSize-TerrainView.Size)/2;fy-=(farSize-TerrainView.Size)/2;
        float m=1<<(v.Level-mid.Level),f=1<<(v.Level-far.Level);
        var coords=new Vector4[mesh.Width*2];
        var regional = mesh.RegionalLights?.UvTransform ?? default;
        for(int i=0;i<mesh.Width;i++){
            int p=TerrainExtent.Sample(i,v.Level);
            var loc=GsiDem.Pixel(0,0,v.Level,left+p,top+p);
            float x=left+p+.5f,y=top+p+.5f;
            coords[i]=new((float)loc.Longitude,(float)loc.Latitude,(x/m-mx)/middleSize,(y/m-my)/middleSize);
            coords[i+mesh.Width]=new((x/f-fx)/farSize,(y/f-fy)/farSize,
                (float)(loc.Longitude*regional.X+regional.Z),(float)(loc.Latitude*regional.Y+regional.W));
        }
        if(gridCoords==null){
            gridCoords=Keep(device.CreateTexture2D<Vector4>(coords,Format.R32G32B32A32_Float,width,2,1,1));
            dc.VSSetShaderResource(9,Keep(device.CreateShaderResourceView(gridCoords)));
        }else dc.UpdateSubresource(coords,gridCoords,0,width*16);
        constants[11].X=0;
        // Each slot owns at most one texture. An overview does not need to
        // keep two previous 3072-square images and their mip chains resident.
        dc.PSSetShaderResource(10,null!);
        dc.PSSetShaderResource(11,null!);
        bool available=mesh.MidPhoto!=null && mesh.FarPhoto!=null;
        bool shared=middleSize==farSize && ReferenceEquals(mesh.MidPhoto,mesh.FarPhoto);
        UpdateLayer(ref midMap,available && !shared ? mesh.MidPhoto : null,(uint)middleSize);
        UpdateLayer(ref farMap,available ? mesh.FarPhoto : null,(uint)farSize);
        constants[11].X=available ? 1 : 0;
    }

    private void UpdateLayer(ref PhotoTexture? texture,byte[]? data,uint side)
    {
        if (texture != null && (data == null || texture.Width != side))
        {
            texture.Dispose();
            texture = null;
        }
        if (data == null) return;
        if (texture == null)
        {
            using var source=device.CreateTexture2D(PhotoDescription(Format.R8G8B8A8_UNorm,side,side,MapQualityEnabled));
            texture = new PhotoTexture(device,source);
        }
        texture.Update(dc,data);
    }

    // HLSL port of JapanMap/night-ground-darkening.js. The source PNGs are north-up.
    private const string CoverageShader="""
        Texture2D<float> cityCoverage:register(t12);
        Texture2D<float> regionalCoverage:register(t13);
        Texture2D<float> airportCoverage:register(t14);
        Texture2D<float4> localCoverage:register(t15);
        static const float4 regionalBounds=float4(122,24,147,46);
        static const float4 localBounds=float4(121,22,148,48);
        static const float4 cityBounds=float4(138.73,34.83,141.07,36.62);
        float2 northUp(float2 uv){return float2(uv.x,1-uv.y);}
          float rectangleEdge(float2 uv) {
            float2 edge = min(uv, float2(1,1) - uv);
            return min(edge.x, edge.y);
          }

          float2 airportCoverageUv(float2 coordinate, float2 center, float halfHeight) {
            float2 radius = float2(halfHeight / cos(radians(center.y)), halfHeight);
            return (coordinate - center) / (2.0 * radius) + 0.5;
          }

          float airportCoverageDistance(float2 uv, float2 slot, float maximum) {
            // Match the atlas order and bounds in build-japan-night-neon.py.
            float2 inset = float2(.5,.5)/768.0;
            float2 atlasUv = (clamp(uv, inset, 1.0 - inset) + slot) / float2(3.0, 4.0);
            return airportCoverage.SampleLevel(linearClamp,northUp(atlasUv),0).r * maximum;
          }

          float airportDetailLit(float fallback, float2 coordinate, float2 center, float2 slot, float metersPerPixel, float radius);

          float airportCityLit(float fallback, float2 coordinate, float2 center, float2 slot, float metersPerPixel) {
            float2 overviewUv = airportCoverageUv(coordinate, center, 100000.0 / 111320.0);
            float overview = (1.0 - smoothstep(650.0, 1000.0, metersPerPixel)) * smoothstep(0.0, 0.025, rectangleEdge(overviewUv));
            if (overview > 0.0) {
              float distanceMeters = airportCoverageDistance(overviewUv, slot, 4800.0);
              float reach = clamp(360.0 + metersPerPixel * 2.0, 380.0, 1700.0) * max(.001,effects.x);
              fallback = lerp(fallback, 1.0 - smoothstep(reach * 0.25, reach, distanceMeters), overview);
            }
            return airportDetailLit(fallback, coordinate, center, slot + float2(0.0, 2.0), metersPerPixel, 18000.0);
          }

          float airportDetailLit(float fallback, float2 coordinate, float2 center, float2 slot, float metersPerPixel, float radius) {
            float2 uv = airportCoverageUv(coordinate, center, radius / 111320.0);
            float detail = (1.0 - smoothstep(35.0, 110.0, metersPerPixel)) * smoothstep(0.0, 0.035, rectangleEdge(uv));
            if (detail <= 0.0) return fallback;
            float distanceMeters = airportCoverageDistance(uv, slot, 600.0);
            float reach = clamp(54.0 + metersPerPixel * 2.0, 60.0, 160.0) * max(.001,effects.x);
            float localLit = 1.0 - smoothstep(reach * 0.25, reach, distanceMeters);
            return lerp(fallback, localLit, detail);
          }

          float groundDarkness(float2 coordinate,float metersPerPixel) {
            float2 regionalUv = (coordinate - regionalBounds.xy) / (regionalBounds.zw - regionalBounds.xy);
            float edge = rectangleEdge(regionalUv);
            float2 localUv = (coordinate - localBounds.xy) / (localBounds.zw - localBounds.xy);
            float3 local = rectangleEdge(localUv) > 0.0 ? localCoverage.SampleLevel(linearClamp,northUp(localUv),0).rgb : float3(1.0, 0.0, 0.0);
            float edgeFade = max(smoothstep(0.0, 0.022, edge), local.y);
            if (edgeFade <= 0.0) {

              return 0;
            }


            float regionalDistance = regionalCoverage.SampleLevel(linearClamp,northUp(regionalUv),0).r * 16000.0;
            float regionalReach = 4300.0 * max(.001,effects.x);
            float lit = 1.0 - smoothstep(regionalReach * 0.35, regionalReach, regionalDistance);
            float localReach = clamp(270.0 + metersPerPixel * 2.0, 290.0, 1700.0) * max(.001,effects.x);
            float localLit = 1.0 - smoothstep(localReach * 0.25, localReach, local.x * 4800.0);
            lit = lerp(lit, localLit, local.y * (1.0 - smoothstep(650.0, 1000.0, metersPerPixel)));

            float2 cityUv = (coordinate - cityBounds.xy) / (cityBounds.zw - cityBounds.xy);
            float detail = (1.0 - smoothstep(35.0, 110.0, metersPerPixel)) * smoothstep(0.0, 0.025, rectangleEdge(cityUv));
            if (detail > 0.0) {
              float distanceMeters = cityCoverage.SampleLevel(linearClamp,northUp(cityUv),0).r * 600.0;
              float reach = clamp(54.0 + metersPerPixel * 2.0, 60.0, 160.0) * max(.001,effects.x);
              float cityLit = 1.0 - smoothstep(reach * 0.25, reach, distanceMeters);
              lit = lerp(lit, cityLit, detail);
            }
            lit = airportCityLit(lit, coordinate, float2(135.244003, 34.427299), float2(0.0, 1.0), metersPerPixel);
            lit = airportCityLit(lit, coordinate, float2(136.804993, 34.858398), float2(1.0, 1.0), metersPerPixel);
            lit = airportCityLit(lit, coordinate, float2(130.451004, 33.585899), float2(2.0, 1.0), metersPerPixel);
            lit = airportCityLit(lit, coordinate, float2(141.690414, 42.774753), float2(0.0, 0.0), metersPerPixel);
            lit = airportCityLit(lit, coordinate, float2(127.639804, 26.192437), float2(1.0, 0.0), metersPerPixel);
            lit = airportDetailLit(lit, coordinate, float2(135.440829, 34.780853), float2(2.0, 2.0), metersPerPixel, 18000.0);
            lit = airportDetailLit(lit, coordinate, float2(129.914001, 32.916901), float2(2.0, 0.0), metersPerPixel, 22000.0);

            // Reduce the broad illumination near the ground so individual lamps define the highlights.
            float nearbyLightContrast = 0.42 * (1.0 - smoothstep(8.0, 35.0, metersPerPixel)) * (1.0 - local.b);
            lit *= 1.0 - nearbyLightContrast;
            return (1-lit*saturate(night.y))*edgeFade;
          }
        """;
}
