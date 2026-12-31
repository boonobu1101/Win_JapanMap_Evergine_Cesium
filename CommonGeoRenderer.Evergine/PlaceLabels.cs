using System.Numerics;
using CommonGeoRenderer;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace CommonGeoRenderer.Native;

public enum PlaceRank { MajorCity, RegionalCenter, Featured, City, Town, Landmark, District, Block }
public sealed record CityAtlas(int Width, int Height, byte[] Pbgra);
public sealed record CityIcon(CityAtlas Atlas, Vector4 Uv, int Tier);
public sealed record MapPlace(string Name,double Latitude,double Longitude,PlaceRank Priority=PlaceRank.City)
{
    public CityIcon? Icon { get; init; }
}

internal sealed partial class TerrainPass
{
    private IReadOnlyList<MapPlace> places=[];
    private readonly List<(MapPlace Label,Vector3 Position,float Elevation)> localPlaces=[];
    private readonly List<Vector2> placeAnchors=[];
    private readonly HashSet<string> placeNames=[];
    private bool placesPrepared;
    private CityAtlas? cityAtlas;
    private ID3D11ShaderResourceView? cityTexture;
    internal void SetPlaces(IReadOnlyList<MapPlace> value)
    {
        if(ReferenceEquals(value,places))return;
        places=value;
        localPlaces.Clear();
        placeNames.Clear();
        placesPrepared=false;
        dirtyAircraft=true;
    }
    private void PreparePlaces()
    {
        localPlaces.Clear();
        var view=surface.View;
        var origin=TileRenderer.Ecef(view.Camera,0);
        var (sl,cl)=Math.SinCos(view.Longitude*Math.PI/180);
        var (sp,cp)=Math.SinCos(view.Latitude*Math.PI/180);
        foreach(var label in places)
        {
            var (east,north)=TerrainExtent.Offset(view,new(label.Longitude,label.Latitude,view.Level));
            int ix=GridIndex(east),iy=GridIndex(-north);
            if(ix<0||iy<0)continue;
            var point=TileRenderer.Ecef(new GeoCamera(label.Longitude,label.Latitude,view.Level),0);
            double x=point.X-origin.X,y=point.Y-origin.Y,z=point.Z-origin.Z;
            double radial=cl*x+sl*y;
            var position=new Vector3((float)(cl*y-sl*x),(float)(cp*z-sp*radial),(float)(cp*radial+sp*z));
            localPlaces.Add((label,position,surface.Points[iy*surface.Width+ix].W));
        }
        placesPrepared=true;
    }
    private void AddPlaces(Matrix4x4 matrix,float scale)
    {
        if(places.Count==0)return;
        if(!placesPrepared)PreparePlaces();
        placeAnchors.Clear();
        placeNames.Clear();
        int limit=Math.Clamp(Style.GeographicLabelLimit,10,1000);
        float pitch=MathF.Sqrt((float)size*height/limit);
        float font=Math.Clamp(Style.GeographicFont,4,40);
        // The focal point and eye move continuously between terrain tile levels.
        var eye = new Vector3(constants[9].X,constants[9].Y,constants[9].Z);
        var centre = new Vector3(constants[16].X,constants[16].Y,FocusHeight ?? centerHeight*scale);
        float distance = Math.Max(.16f,Vector3.Distance(eye,centre)*.001f);
        float zoom = Math.Clamp(1 + MathF.Log2(2000/distance)*.095f,.88f,1.4f);
        int tier = distance>1450 ? 0 : distance>620 ? 1 : 2;
        float cityFont = font*float.Lerp(1,zoom,Math.Clamp((distance-.16f)/4,0,1));
        const double radius=6371000;
        double vertical=radius+eye.Z;
        double eyeHorizon=Math.Sqrt(Math.Max(0,vertical*vertical-radius*radius+(double)eye.X*eye.X+(double)eye.Y*eye.Y));
        foreach(var (label,local,elevation) in localPlaces)
        {
            if(label.Icon is { } icon && icon.Tier>tier)continue;
            var position=local;
            position.Z+=elevation*scale+(label.Icon==null?30:0);
            // Labels draw over clouds, but cities behind the curved Earth stay hidden.
            if(label.Icon!=null)
            {
                double h=Math.Max(0,elevation*scale);
                if(Vector3.Distance(eye,position)>eyeHorizon+Math.Sqrt(h*(2*radius+h)))continue;
            }
            var clip=Vector4.Transform(new Vector4(position,1),matrix);
            if(clip.W<=0||Math.Abs(clip.X)>clip.W||Math.Abs(clip.Y)>clip.W||clip.Z<0||clip.Z>clip.W)continue;
            if(placeNames.Contains(label.Name))continue;
            // Space anchors in screen pixels, including in oblique views where distant towns overlap.
            var anchor=new Vector2(clip.X/clip.W*size*.5f,clip.Y/clip.W*height*.5f);
            if (label.Icon is { } city)
            {
                if (!AddCity(city,position,anchor,cityFont)) continue;
                placeAnchors.Add(anchor);
                placeNames.Add(label.Name);
                if(placeAnchors.Count>=limit)break;
                continue;
            }
            float gap=label.Priority<=PlaceRank.Featured ? pitch*.55f : pitch;
            float dx=Math.Max(font*5,gap),dy=Math.Max(font*2.2f,gap*.62f);
            bool crowded=false;
            foreach(var other in placeAnchors)
                if(Math.Abs(other.X-anchor.X)<dx && Math.Abs(other.Y-anchor.Y)<dy){crowded=true;break;}
            if(crowded)continue;
            int before=LabelCount;
            var state=new Vector4(position,0);
            AddLabel("place:"+label.Name,new(label.Name,new(.90f,.96f,1,1),null,null,default,0,.9f,false),state,state,0,clip,.9f,.9f,geographic:true);
            if(LabelCount==before)continue;
            placeAnchors.Add(anchor);
            placeNames.Add(label.Name);
            if(placeAnchors.Count>=limit)break;
        }
    }

    // The dot is exactly at the projected city, not a free-floating text slot.
    // Aircraft labels have already reserved their rectangles in occupied.
    private bool AddCity(CityIcon icon, Vector3 position, Vector2 anchor, float font)
    {
        float s=font*(1-icon.Tier*.075f)/40;
        float w=icon.Uv.Z*icon.Atlas.Width*s,h=icon.Uv.W*icon.Atlas.Height*s;
        float dx=-15*s,dy=-h*.5f;
        float x=size*.5f+anchor.X+dx,y=height*.5f-anchor.Y+dy;
        if(x<0||y<0||x+w>size||y+h>height)return false;
        foreach(var box in occupied)
            if(x<box.Z && x+w>box.X && y<box.W && y+h>box.Y)return false;
        if (!ReferenceEquals(cityAtlas,icon.Atlas))
        {
            using var texture=device.CreateTexture2D(PhotoDescription(Format.B8G8R8A8_UNorm,
                (uint)icon.Atlas.Width,(uint)icon.Atlas.Height,true));
            dc.UpdateSubresource(icon.Atlas.Pbgra,texture,0,(uint)icon.Atlas.Width*4);
            cityTexture?.Dispose();
            cityTexture=device.CreateShaderResourceView(texture);
            dc.GenerateMips(cityTexture);
            cityAtlas=icon.Atlas;
        }
        occupied.Add(new(x,y,x+w,y+h));
        text.Add(new(position,1.5f),new(position,0),Vector4.One,new(dx,dy,w,h),icon.Uv);
        LabelCount++;
        return true;
    }
}
