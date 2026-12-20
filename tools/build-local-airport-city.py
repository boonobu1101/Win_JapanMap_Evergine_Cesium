"""Build compact airport surroundings from saved PLATEAU CityGML and OSM footprints."""
import argparse
import gzip
import json
import math
import pathlib
import struct
import xml.etree.ElementTree as ET
from collections import defaultdict


def triangulate(points):
    # Ear clipping preserves concave roof outlines.
    def cross(a,b,c):
        return (b[0]-a[0])*(c[1]-a[1])-(b[1]-a[1])*(c[0]-a[0])
    order=list(range(len(points)))
    area=sum(points[i][0]*points[(i+1)%len(points)][1]-points[(i+1)%len(points)][0]*points[i][1] for i in order)
    if area<0: order.reverse()
    result=[]
    while len(order)>3:
        found=False
        for i,b in enumerate(order):
            a,c=order[i-1],order[(i+1)%len(order)]
            if cross(points[a],points[b],points[c])<=1e-14: continue
            if any(cross(points[a],points[b],points[j])>=-1e-15 and cross(points[b],points[c],points[j])>=-1e-15 and cross(points[c],points[a],points[j])>=-1e-15 for j in order if j not in (a,b,c)): continue
            result.extend((a,b,c));order.pop(i);found=True;break
        if not found:return []
    return result+order


def osm(path, excluded):
    root=ET.parse(path).getroot()
    nodes={n.attrib['id']:(float(n.attrib['lon']),float(n.attrib['lat'])) for n in root.findall('node')}
    for way in root.findall('way'):
        if way.attrib['id'] in excluded:continue
        tags={t.attrib['k']:t.attrib['v'] for t in way.findall('tag')}
        if tags.get('building','no')=='no' or tags.get('aeroway') in ('terminal','control_tower'):continue
        refs=[n.attrib['ref'] for n in way.findall('nd')]
        if len(refs)<4 or refs[0]!=refs[-1] or any(x not in nodes for x in refs):continue
        try:height=float(tags.get('height','').split(' ')[0])
        except ValueError:
            try:height=3.2*float(tags.get('building:levels','2'))
            except ValueError:height=6.4
        yield [nodes[x] for x in refs[:-1]],max(2,min(150,height))


def citygml(path):
    for _,b in ET.iterparse(path,events=('end',)):
        if not b.tag.endswith('}Building'):continue
        solid=next((x for x in b if x.tag.endswith('}lod1Solid')),None)
        if solid is not None:
            rings=[]
            for pos in solid.iter():
                if not pos.tag.endswith('}posList') or not pos.text:continue
                raw=list(map(float,pos.text.split()))
                if len(raw)%3 or len(raw)<12:continue
                ring=list(zip(raw[1::3],raw[0::3],raw[2::3]))
                if ring[0]==ring[-1]:ring.pop()
                rings.append(ring)
            if rings:
                base=min(p[2] for ring in rings for p in ring)
                top=max(p[2] for ring in rings for p in ring)
                floors=[r for r in rings if len(r)>=3 and all(abs(p[2]-base)<.15 for p in r)]
                if floors and top>base+1:
                    yield [(p[0],p[1]) for p in max(floors,key=len)],top-base
        b.clear()


def build(name,records,out):
    groups=defaultdict(list)
    seen=set()
    for points,height in records:
        points=list(dict.fromkeys(points))
        if len(points)<3 or len(points)>512:continue
        lon=sum(x for x,y in points)/len(points);lat=sum(y for x,y in points)/len(points)
        key=round(lon,6),round(lat,6)
        if key in seen:continue
        seen.add(key)
        tile=(math.floor(lon*50),math.floor(lat*50))
        # Use a tile-relative coordinate before triangulation for numerical stability.
        base_lon,base_lat=tile[0]/50,tile[1]/50
        local=[((x-base_lon)*111319.49*math.cos(math.radians(base_lat)),(y-base_lat)*111319.49) for x,y in points]
        roof=triangulate(local)
        if not roof:continue
        groups[tile].append((local,roof,height))
    catalog=[]; count=0
    for (x,y),buildings in groups.items():
        lon,lat=x/50,y/50
        filename=f'{name}-{x}-{y}.gz'
        with gzip.open(out/filename,'wb',compresslevel=6) as f:
            f.write(struct.pack('<IddI',0x3143594c,lon,lat,len(buildings)))
            for vertices,roof,height in buildings:
                f.write(struct.pack('<HHf',len(vertices),len(roof),height))
                for p in vertices:f.write(struct.pack('<ff',*p))
                f.write(struct.pack('<'+'H'*len(roof),*roof))
        catalog.append(dict(file=filename,airport=name,lon=lon,lat=lat,buildings=len(buildings)))
        count+=len(buildings)
    print(name,count,'buildings',len(catalog),'tiles')
    return catalog

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--narita',type=pathlib.Path,required=True);p.add_argument('--kansai-gml',type=pathlib.Path,required=True);p.add_argument('--excluded',type=pathlib.Path,required=True);p.add_argument('--output',type=pathlib.Path,required=True);a=p.parse_args()
    a.output.mkdir(parents=True,exist_ok=True)
    excluded=set(json.loads(a.excluded.read_text(encoding='utf-8')))
    catalog=build('RJAA',osm(a.narita,excluded),a.output)
    # Exclude the airport artificial island, where dedicated GLBs already carry the terminal geometry.
    def kansai():
        for file in sorted(a.kansai_gml.glob('RJBB-*.gml')):
            for points,height in citygml(file):
                if sum(x for x,y in points)/len(points)>135.27:yield points,height
    catalog+=build('RJBB',kansai(),a.output)
    (a.output/'catalog.json').write_text(json.dumps(catalog,separators=(',',':')),encoding='utf-8')
