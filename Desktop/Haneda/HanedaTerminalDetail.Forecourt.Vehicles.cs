using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        // Vehicles retain their proportions on both display heights. The
        // deck datum follows the building, the offsets above it do not.
        private void Coach(Vector2 p, Front f, float road, int stripe)
        {
            float Z(float z) => road + z / heightScale;
            Vector2 At(float d, float side = 0) => p + d * f.Forward + side * f.Outward;
            Strip(At(-5.85f), At(5.85f), 2.44f, Z(.41f), 1.12f / heightScale, Pearl);
            Strip(At(-5.87f), At(5.87f), 2.46f, Z(1.14f), .48f / heightScale, stripe);
            Strip(At(-5.83f), At(5.83f), 2.41f, Z(1.62f), 1.61f / heightScale, Ink);
            Strip(At(-5.89f), At(5.89f), 2.5f, Z(3.23f), .21f / heightScale, Pearl, roof: Panel.Roof);
            Strip(At(-2.3f), At(1.47f), 1.72f, Z(3.42f), .27f / heightScale, Silver, roof: Panel.Vent);
            foreach (int side in new[] { -1, 1 })
            {
                for (int i = 0; i < 6; ++i)
                {
                    float d = -5.61f + i * 1.68f;
                    Wall(At(d, side * 1.221f), At(d + 1.61f, side * 1.221f),
                        Z(1.69f), Z(3.12f), 0x5c7a8b, 0x524125, Panel.Glass);
                }
                Wall(At(-5.6f, side * 1.236f), At(-4.49f, side * 1.236f), Z(.61f), Z(1.24f), Steel, 0, Panel.Vent);
                for (int i = -1; i <= 1; ++i)
                {
                    float x = i * 1.78f;
                    Wall(At(x - .86f, side * 1.238f), At(x + .86f, side * 1.238f),
                        Z(.5f), Z(1.05f), 0xe1e4e4, 0, Panel.Steel);
                    Wall(At(x - .14f, side * 1.25f), At(x + .14f, side * 1.25f), Z(.93f), Z(1.01f), Ink);
                }
                Wall(At(-5.83f, side * 1.239f), At(5.83f, side * 1.239f), Z(.39f), Z(.55f), stripe);
                Wall(At(4.5f, side * 1.245f), At(5.68f, side * 1.245f), Z(side < 0 ? .47f : 1.65f), Z(3.14f),
                    Glass, 0x544634, Panel.Glass);
                foreach (float axle in new[] { -3.43f, 3.29f })
                    KerbWheel(At(axle, side * 1.26f), f, road, .52f, side);
                Wall(At(5.89f, side * .68f), At(5.89f, side * 1.11f), Z(.58f), Z(.83f), Pearl, Lamp);
                Wall(At(-5.89f, side * .96f), At(-5.89f, side * 1.18f), Z(.63f), Z(1.48f), 0xb83028, 0x7d130c);
            }
            Wall(At(5.89f, -1.13f), At(5.89f, 1.13f), Z(1.27f), Z(2.83f), Glass, 0x231e1a, Panel.Glass);
            Wall(At(5.9f, -.73f), At(5.9f, .73f), Z(2.85f), Z(3.16f), Ochre, 0x87551c, Panel.Vent);
            Wall(At(-5.89f, -1.11f), At(-5.89f, 1.11f), Z(1.6f), Z(2.46f), 0x456777, 0, Panel.Glass);
            Wall(At(-5.89f, -.24f), At(-5.89f, .24f), Z(.56f), Z(.81f), 0x256555);
            Wall(At(-5.89f, -.83f), At(-5.89f, .83f), Z(.93f), Z(1.34f), Steel, 0, Panel.Vent);
            Wall(At(-5.89f, -.69f), At(-5.89f, .69f), Z(2.68f), Z(2.96f), Ochre, 0x8c5013, Panel.Vent);
        }

        private void CabAtKerb(Vector2 p, Front f, float road, bool dark)
        {
            int body = dark ? 0x29303a : 0xe3e6df;
            float Z(float z) => road + z / heightScale;
            Vector2 At(float d, float side = 0) => p + d * f.Forward + side * f.Outward;
            Strip(At(-2.28f), At(2.28f), 1.77f, Z(.25f), .69f / heightScale, body);
            Strip(At(-1.25f), At(.83f), 1.64f, Z(.94f), .71f / heightScale, Glass, 0x281d12, Panel.Glass);
            Strip(At(-1.28f), At(.87f), 1.69f, Z(1.65f), .11f / heightScale, body);
            Strip(At(.22f), At(.59f), .55f, Z(1.76f), .21f / heightScale, 0xf2c552, 0xc58a3e);
            Wall(At(-2.31f, -.22f), At(-2.31f, .22f), Z(.5f), Z(.73f), 0x367e67);
            Wall(At(2.31f, -.4f), At(2.31f, .4f), Z(.45f), Z(.79f), Steel, 0, Panel.Vent);
            foreach (int side in new[] { -1, 1 })
            {
                var a = At(side > 0 ? 1.51f : -1.75f, -.83f);
                var b = At(side > 0 ? .83f : -1.25f, -.79f);
                Face(new(a, Z(.94f)), new(a + f.Outward * 1.66f, Z(.94f)),
                    new(b + f.Outward * 1.58f, Z(1.66f)), new(b, Z(1.66f)), Glass, 0, Panel.Glass);
                Face(new(a, Z(.94f)), new(b, Z(.94f)), new(b, Z(1.66f)), null, Ink);
                Face(new(a + 1.66f * f.Outward, Z(.94f)), new(b + 1.58f * f.Outward, Z(.94f)),
                    new(b + 1.58f * f.Outward, Z(1.66f)), null, Ink);
                foreach (float axle in new[] { -1.47f, 1.49f })
                    KerbWheel(At(axle, side * .9f), f, road, .334f, side);
                Wall(At(-1.28f, side * .89f), At(.94f, side * .89f), Z(.88f), Z(.94f), Silver);
                Wall(At(-.18f, side * .89f), At(.55f, side * .89f), Z(.48f), Z(.8f), dark ? 0x92662d : T2Blue);
                Wall(At(2.3f, side * .4f), At(2.3f, side * .83f), Z(.56f), Z(.77f), Pearl, Lamp);
                Wall(At(-2.3f, side * .41f), At(-2.3f, side * .81f), Z(.53f), Z(.81f), 0xb52723, 0x9c160f);
            }
        }

        private void KerbWheel(Vector2 hub, Front f, float road, float radius, int side)
        {
            var center = new Vector3(hub, road + radius / heightScale);
            var along = new Vector3(f.Forward * radius, 0);
            var up = Up * (radius / heightScale);
            var back = new Vector3(-f.Outward * (side * .19f), 0);
            Disc(center, along, up, 10, 0xffffff, 0, Panel.Tire);
            for (int i = 5; i < 10; i++)
            {
                var a = Polar(MathF.Tau * i / 10);
                var b = Polar(MathF.Tau * (i + 1) / 10);
                var p = center + a.X * along + a.Y * up;
                var q = center + b.X * along + b.Y * up;
                Face(p, q, q + back, p + back, Ink);
            }
        }
    }
}
