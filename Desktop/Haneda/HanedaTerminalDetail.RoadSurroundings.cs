using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private void RoadSurroundings()
        {
            // The landside hardstanding stops short of the airside mask.
            // Keep the lower kerbs visible underneath the approach viaducts.
            foreach (float x in new[] { 368f, 619f })
            {
                for (int j = 0; j < 7; j++)
                    Box(x, -588 + j * 103, 106, 103, -.45f, .55f, 0x8e9395, roof: Panel.Tarmac);
                Box(x, 202, 103, 241, -.5f, .59f, 0x9f9f95, roof: Panel.Tarmac);
                Box(x, 411, 112, 177, -.5f, .57f, 0x80847a, roof: Panel.Blocks);
            }
            // Service yards between Kanpachi and the maintenance hangars.
            // Leave the G/H taxiway strip intact north of the portal.
            for (int j = 0; j < 7; j++)
            {
                Box(370, -1165 - 112 * j, 138, 112, -.5f, .57f, 0x898b8c, roof: Panel.Tarmac);
                Box(591, -1179 - 111 * j, 85, 111, -.5f, .57f, 0x898d87, roof: Panel.Tarmac);
            }
            Box(340, -1610, 7.2f, 547, .08f, .06f, RoadBed);
            for (int j = 0; j < 3; j++)
            {
                float y = -1408 - j * 163;
                Box(389, y, 96, 7.4f, .08f, .061f, RoadBed);
                for (int k = 0; k < 19; k++)
                {
                    float x = 354 + k * 2.82f;
                    Box(x, y - 7.1f, .16f, 5.4f, .08f, .06f, RoadPaint);
                    if (k < 18) ParkingCar(new(x + 1.41f, y - 7.1f), Y, .08f, 728 + k * 47 + j, 59);
                }
            }
            // Bus staging between P1/P2 and P3/P4, the taxi holding
            // lanes south of P1, and a small service compound by the tower.
            CoachPool(371, -295, true);
            CoachPool(612, -295, false);
            CoachPool(606, 12, false);
            Box(379, -592, 72, 77, .1f, .061f, 0x6a6d70);
            for (int lane = 0; lane < 10; lane++)
            {
                float x = 349 + 6.6f * lane;
                Box(x, -592, .16f, 57, .164f, .039f, RoadPaint);
                if (lane == 9) continue;
                for (int k = 0; k < 8; k++)
                {
                    var p = new Vector2(x + 3.3f, -569 - k * 6.23f);
                    ParkingCar(p, Y, .18f, 2619 + lane * 91 + k, k > 4 ? 39 : 88);
                }
            }
            Box(367, 3, 46, 73, .1f, .07f, 0x7a7d77, roof: Panel.Tarmac);
            for (int j = 0; j < 3; j++)
            {
                float px = 352 + j * 13.5f;
                Box(px, 7, 11.1f, 59, .17f, 4.25f, RoadEdge, walls: Panel.Grille, roof: Panel.Roof);
                Box(px - 1, 7, .86f, 53, 4.42f, .14f, Silver);
                Box(px, -22.58f, 7, .18f, .22f, 3.6f, Slate, walls: Panel.Shutter);
            }
            // Median edge blocks, drains and staggered planting. Leave gaps
            // at toll booths, exits, abutments and terminal access roads.
            for (int i = 0; i < 38; i++)
            {
                float y = -620 + i * 17;
                foreach (float x in new[] { 447.7f, 547.8f })
                {
                    if (OverheadDeck(y) || x > 500 && y is > -190 and < -126) continue;
                    Box(x, y, 1.22f, 16.9f, .06f, .12f, RoadEdge);
                    Box(x, y, .83f, 16.4f, .18f, .68f + (i % 3) * .08f, i % 2 == 0 ? 0x54663d : 0x647448);
                    Box(x + .45f, y - 5, .4f, 1.8f, .18f, .04f, Ink, roof: Panel.Grille);
                }
            }
            for (int i = 0; i < 23; i++)
            {
                float y = -515 + i * 19;
                if (y is > -375 and < -219 or > -163 and < -106 or > -504 and < -431) continue;
                RoadTree(421, y, i);
                RoadTree(571, y, i * 3);
            }
            // The top of the red arch sits above these four small gardens.
            foreach (float x in new[] { 339f, 412f, 575f, 650f })
            {
                Box(x, -295, 8.2f, 56, .1f, .23f, RoadEdge);
                Box(x, -295, 7.3f, 54, .33f, .11f, 0x627449, roof: Panel.Grass);
                for (int k = 0; k < 6; k++)
                    RoadTree(x, -316 + 8.5f * k, (int)x + 7 * k);
            }
            for (int k = 0; k < 6; k++)
            {
                RoadTree(335 + k * 1.28f, -548 - k * 8, 34 + k);
                RoadTree(645, -24 + k * 13, 38 + k);
                RoadTree(338, 141 + k * 25, 45 + k);
            }
        }

        private void CoachPool(float x, float y, bool first)
        {
            Box(x, y, 62, 52, .103f, .06f, 0x686c6d);
            for (int side = -1; side <= 1; side += 2)
            {
                float lane = y + side * 11;
                for (int j = 0; j <= 12; j++)
                {
                    float px = x - 24 + 4 * j;
                    Box(px, lane, .16f, 14, .17f, .045f, RoadPaint);
                    if (j == 12 || (j * 7 + side + (int)x) % 5 >= 2) continue;
                    Coach(new(px + 2, lane), new Front(side > 0), .19f, (j % 3) switch
                    {
                        0 => 0xd87933, 1 => 0x396e9f, _ => first ? T1Red : T2Blue
                    });
                }
                Box(x, y + side * 18, 48, .21f, .17f, .045f, RoadPaint);
                Box(x, y + side * 22, 49, .17f, .17f, .045f, Ochre);
                Box(x + 27 * side, y, 1.4f, 41, .15f, .25f, Silver);
                Box(x + 27 * side, y, .89f, 35, .4f, .69f, 0x536c42);
                for (int i = -1; i <= 1; i++)
                {
                    var p = new Vector2(x + side * 27, y + i * 16);
                    Box(p.X, p.Y, .18f, .18f, .4f, 4, Steel);
                    Box(p.X - side * .48f, p.Y, 1.27f, .46f, 4.4f, .14f, Pearl, 0xbcab86);
                }
            }
            Box(x, y, 47, 2.2f, .18f, .22f, RoadEdge);
            for (int j = -3; j <= 3; j++) Box(x + j * 6, y, .24f, .28f, .4f, 2.63f, Silver);
            Box(x, y, 39, 2.8f, 3.03f, .19f, 0x91b6bd, roof: Panel.Roof);
        }

        private void RoadTree(float x, float y, int seed)
        {
            var p = new Vector2(x, y);
            float radius = 1.9f + seed % 5 * .23f;
            int rgb = seed % 3 == 0 ? 0x49623b : seed % 3 == 1 ? 0x59713e : 0x516744;
            Drum(p, .19f, .1f, 2.57f, 0x594937, 5);
            // Offset tapered sections keep individual crowns irregular and
            // avoid thin vertical billboards when the camera looks down.
            Drum(p, radius * .64f, 1.95f, 1.37f, rgb, 7, radius);
            Drum(p, radius, 3.32f, radius * .86f, rgb + 0x0d0f08, 7, radius * .44f);
        }
    }
}
