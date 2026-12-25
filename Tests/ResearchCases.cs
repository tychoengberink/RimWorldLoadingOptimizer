using RimWorldLoadingOptimizer;

static class ResearchCases
{
    // Compare the exact sequence of collisions while both members move, including
    // crossings into other bins during the same inner loop.
    internal static bool Matches(int count, int seed)
    {
        var random = new Random(seed);
        var points = Enumerable.Range(0, count).Select(i =>
            (x: random.Next(-4, 144) * .5f, y: random.Next(-2, 30) * .25f)).ToArray();
        points[0] = points[63] = (1, 1);
        points[1] = (1.5f, 1.25f);
        points[2] = (MathF.BitDecrement(1.5f), MathF.BitDecrement(1.25f));
        var index = new ResearchNeighbors(count);
        for (int i = 0; i < count; i++) index.Add(i, points[i].x, points[i].y);

        bool Collides(int i, int j) => i != j &&
            Math.Abs(points[i].x - points[j].x) < .5f &&
            Math.Abs(points[i].y - points[j].y) < .25f;

        void Move(int i, float dx, float dy)
        {
            ref var p = ref points[i];
            index.Remove(i, p.x, p.y);
            p = (Math.Max(0, p.x + dx), Math.Clamp(p.y + dy, 0, 6.5f));
            index.Add(i, p.x, p.y);
        }

        for (int pass = 0; pass < 20; pass++)
        {
            for (int i = 0; i < count; i++)
            {
                for (int start = 0; start < count;)
                {
                    int expected = start;
                    while (expected < count && !Collides(i, expected)) expected++;
                    int j = index.Next(start, points[i].x, points[i].y);
                    while (j < count && !Collides(i, j))
                        j = index.Next(j + 1, points[i].x, points[i].y);
                    if (Math.Min(count, j) != expected) return false;
                    if (j >= count) break;
                    float dx = points[i].x <= points[j].x ? -.099f : .101f;
                    float dy = points[i].y <= points[j].y ? -.099f : .101f;
                    Move(i, dx, dy);
                    Move(j, -dx, -dy);
                    start = j + 1;
                }
            }
        }
        return true;
    }
}
