using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private void TerminalWalkway(Garage g)
        {
            // The terminal's third floor meets parking level four. Keep the
            // support outside both the ground-level lanes and elevated road.
            float a = g.Side < 0 ? 296.8f : g.Front + 2.08f;
            float b = g.Side < 0 ? g.Front - 2.08f : 695;
            float y = g.LobbyY, length = b - a, mid = (a + b) * .5f;
            float pier = g.Side < 0 ? 333 : 654;
            if (g.Number == 4)
            {
                // Straddle the five-metre access lane at the T2 arrivals exit.
                Box(pier,y-4.1f,1.28f,1.32f,-.12f,11.04f,Silver);
                Box(pier,y+5.4f,1.28f,1.32f,-.12f,11.04f,Silver);
                Box(pier,y+.65f,2.28f,11.24f,10.92f,.78f,Pearl);
            }
            else
            {
                Box(pier,y,1.28f,2.2f,-.12f,11.04f,Silver);
                Box(pier,y,2.28f,5.6f,10.92f,.78f,Pearl);
            }
            Box(mid,y,length,5.6f,11.7f,.54f,Silver);
            Box(mid,y,length,4.98f,12.24f,2.96f,Steel);
            int bays = (int)MathF.Round(length / 4);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float edge = y + sign * 2.56f;
                Box(mid,edge,length,.16f,12.24f,.45f,Pearl);
                for (int i = 0; i < bays; i++)
                {
                    float x0 = a + i*length/bays;
                    float x1 = x0 + length/bays;
                    Wall(new(x0,edge), new(x1,edge),12.69f,15.2f,0x7fabc6,0x867451,Panel.Glass);
                    float start = (i & 1) == 0 ? x0 : x1;
                    float end = x0 + x1 - start;
                    float side = edge + sign * .06f;
                    Face(new(start,side,12.69f),new(start+.21f,side,12.69f),
                        new(end+.21f,side,15.2f),new(end,side,15.2f),Silver);
                    Box(x0,edge,.12f,.18f,12.66f,2.54f,Pearl);
                }
                Box(mid,edge,length,.22f,15.11f,.13f,0xc4d1d9,0x475552);
                Box(mid,edge,length,.22f,12.35f,.14f,g.Accent);
            }
            Box(mid,y,length,5.94f,15.2f,.38f,Pearl,roof:Panel.Roof);
            for (int i = 1; i < bays; ++i)
                Box(a + i*length/bays,y,.1f,5.94f,15.58f,.072f,Steel);
        }

        private void AnnexLinks()
        {
            // P4 shares the access core of the main garage. The narrow break
            // between the two blocks also contains the annex's return road.
            for (int floor = 3; floor <= 6; ++floor)
            {
                float z = ParkingLevel(floor);
                Box(606,-509.5f,8,19.1f,z-.46f,.46f,Slate);
                foreach (int side in new[] { -1, 1 })
                    Box(606+side*3.84f,-509.5f,.32f,19.1f,z,.85f,Pearl);
            }
            Box(630,-509.5f,4.3f,19.2f,11.7f,.5f,Silver);
            Strip(new(630,-519.1f),new(630,-499.9f),4,12.2f,2.79f,0x90afc0,0x8f784c,Panel.Curtain);
            Box(630,-509.5f,4.6f,19.2f,14.99f,.27f,Pearl,roof:Panel.Roof);
            // Rounded ground-return corners share the same level across segments.
            var path = CrossSections(
            [
                [572,-494,.22f],[574,-500,.22f],[579,-505,.22f],[604,-507,.22f],
                [622,-507,.22f],[627,-508,.22f],[628,-511,.22f],[625,-514,.22f],[588,-514,.22f],
                [584,-516,.22f],[583,-520,.22f],[583,-589,.22f],[583,-595,.22f],[584,-599,.22f],[588,-606,.22f],
                [595,-612,.22f],[635,-612,.22f],[641,-609,.22f],[646,-603,.22f],[648,-598,.22f],
                [648,-528,.22f],[648,-522,.22f],[648,-480,.22f],[645,-476,.22f],[639,-476,.22f]
            ]);
            for (int i = 1; i < path.Length; ++i)
            {
                var a = path[i-1]; var b = path[i];
                RoadBand(a,b,0,5.8f,0,0x555a61);
                RoadBand(a,b,-2.7f,.15f,.02f,Pearl);
                // Interrupt the inner edge line at the annex's two gates.
                if (a.Centre.Y is not (-589 or -528)) RoadBand(a,b,2.7f,.15f,.02f,Pearl);
            }
        }

        private void GarageAccess(Garage g)
        {
            var gate = new Vector2(g.Rear - g.Side * (g.Annex ? 3.8f : 5.7f),g.EntranceY);
            int lanes = g.Annex ? 1 : 3;
            float width = lanes * 3.48f;
            // Overlap the edge paint of the ground-level T1-N and T2-S ramps
            // by a metre, with a slight flare at each turning area.
            float approachX = g.Annex ? 583 : g.Number switch { 1 => 430.55f, 2 => 429.4f, 3 => 564, _ => 563.8f };
            var outer = new CrossSection(new(approachX,g.EntranceY,.27f),g.Side*Vector3.UnitY*1.35f);
            var inner = new CrossSection(new(gate.X,g.EntranceY,.235f),g.Side*Vector3.UnitY);
            RoadBand(outer,inner,0,width+.4f,0,0x565b5f);
            RoadBand(inner,new(new(g.Rear,g.EntranceY,.235f),inner.Leftward),0,width+.4f,0,0x565b5f);
            if (g.Number == 3)
            {
                // P3 traffic first approaches parallel to the parking decks.
                var feed = CrossSections(
                [
                    [556.3f,-141,.27f],[565,-134,.24f],[568,-130,.24f],[569,-125,.24f],
                    [569,-116,.24f],[566.5f,-110,.24f]
                ]);
                for (int i = 1; i < feed.Length; ++i)
                {
                    var a = feed[i-1]; var b = feed[i];
                    RoadBand(a,b,0,6,0,0x565b5f);
                    RoadBand(a,b,2.7f,.15f,.02f,Pearl);
                    RoadBand(a,b,-2.7f,.15f,.02f,Pearl);
                }
            }
            if (g.Number == 4 && !g.Annex)
                RoadBand(new(new(579,-476,.235f),-Vector3.UnitY),new(new(563.35f,-476,.27f),-Vector3.UnitY),0,5.6f,0,0x565b5f);
            var start = new Vector2(g.Front,g.ExitY);
            float endX = g.Annex ? 648 : g.Number switch { 1 => 338, 2 => 340, 3 => 649, _ => 648 };
            Strip(start, new(endX,g.ExitY), 5, .025f,.21f,0x545961);
            Box(start.X+g.Side*4,g.ExitY,5.8f,6,3.35f,.29f,Steel,roof:Panel.Roof);
            Box(start.X+g.Side*5,g.ExitY+2.43f,.28f,.28f,.24f,3.11f,Pearl);
            Box(start.X+g.Side*5,g.ExitY-2.43f,.28f,.28f,.24f,3.11f,Pearl);
            Box(start.X+g.Side*5.3f,g.ExitY,2.5f,3.4f,.235f,.024f,0x6d797e);

            float y0 = gate.Y - width / 2;
            Box(gate.X,gate.Y,6.4f,width+.92f,3.28f,.49f,Silver,roof:Panel.Steel);
            for (int lane = 0; lane <= lanes; ++lane)
            {
                float cy = y0+lane*3.48f;
                Box(gate.X,cy,6.1f,.52f,.24f,.18f,Pearl);
                Box(gate.X+1.84f,cy,.3f,.28f,.42f,2.86f,Steel);
                Box(gate.X-1.84f,cy,.3f,.28f,.42f,2.86f,Steel);
                if (lane == lanes) break;
                float access = gate.X-g.Side*2.82f;
                Box(gate.X,cy,.72f,.58f,.42f,1.06f,0xe08d37);
                Box(gate.X,cy,.69f,.6f,1.48f,.24f,Ink);
                Box(gate.X,cy+1.65f,.12f,2.83f,1.26f,.12f,0xf2c04f);
                Box(access,cy+1.74f,.41f,2.31f,2.69f,.59f,0x222b32);
                Box(access-.22f*g.Side,cy+1.74f,.055f,.57f,2.84f,.24f,0x4cc882,0x24d871);
            }
            GarageSign(new(gate.X-g.Side*3.27f,gate.Y),-g.Side*X,3.82f,3.87f,1.56f,g);
        }

        private void GarageSign(Vector2 center, Vector2 outward, float z, float width, float height, Garage g)
        {
            var right = Left(outward);
            Strip(center-right*(width*.5f),center+right*(width*.5f),.23f,z-height*.5f,height,0x214578);
            // Unit strokes preserve the open counter of P and distinguish all
            // four numbers, including when viewed along the motorway at night.
            Vector3 Pos(float x, float y) => new(center + outward * .13f + right*((x-6)*width/14), z+(y-4)*height/10);
            void Stroke(params (float X, float Y)[] points)
            {
                for (int i = 1; i < points.Length; i++)
                {
                    var a = new Vector2(points[i-1].X, points[i-1].Y);
                    var b = new Vector2(points[i].X, points[i].Y);
                    var u = Vector2.Normalize(b-a);
                    var w = Left(u)*.58f;
                    a -= u*.25f; b += u*.25f;
                    Face(Pos(a.X-w.X,a.Y-w.Y),Pos(b.X-w.X,b.Y-w.Y),
                        Pos(b.X+w.X,b.Y+w.Y),Pos(a.X+w.X,a.Y+w.Y),0xf0f2ed,0xc4d1db);
                }
            }
            Stroke((1,.3f),(1,7.7f),(4.3f,7.7f),(5.2f,6.8f),(5.2f,5.2f),(4.3f,4.3f),(1,4.3f));
            switch (g.Number)
            {
                case 1: Stroke((8,6.5f),(9.8f,7.7f),(9.8f,.3f)); break;
                case 2: Stroke((7.2f,6.6f),(8.3f,7.7f),(10,7.7f),(11,6.7f),(11,5.5f),(7.1f,1.1f),(7.1f,.55f),(11,.55f)); break;
                case 3: Stroke((7.35f,7.55f),(10.2f,7.55f),(11,6.6f),(11,5),(10,4),(8.3f,4));
                    Stroke((10,4),(11,3.1f),(11,1.4f),(10,.55f),(7.2f,.55f)); break;
                case 4: Stroke((10.1f,.3f),(10.1f,7.7f),(6.9f,2.7f),(11.4f,2.7f)); break;
            }
        }
    }
}
