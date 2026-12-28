using System;
using Vintagestory.API.MathTools;

namespace SmoothTerrain.Worldgen
{
    /// <summary>
    /// The shape the land should have: hills with even slopes, and steep ground gathered into one sheer wall. Works on
    /// ground heights only. A column's result depends on the heights up to 30 blocks around it, so a chunk and its eight
    /// neighbours are enough, and every chunk gets the same answer for the same place.
    /// </summary>
    public class LandShaper
    {
        public const int Margin = 32;
        public const int Size = 32 + 2 * Margin;

        /// <summary>How far steep ground can be pushed sideways to form a wall.</summary>
        private const int WallReach = 14;
        /// <summary>The slopes, in blocks up per block across, where walls begin to form and where they form fully.</summary>
        private const float SteepFrom = 1.0f, SteepFull = 1.5f;
        /// <summary>Ground this close to water keeps its height, and it changes freely from the second distance on.</summary>
        private const float KeepNear = 2, FreeFrom = 12;

        /// <summary>Within this distance of a wall's top and foot there are no heights in between, if the wall is at least this high.</summary>
        private const int SnapReach = 2, SnapHeight = 5;

        private static readonly float[] Wide = Kernel(3f, 8), Middle = Kernel(2.5f, 7), Fine = Kernel(2f, 3);

        /// <summary>Heights of the ground's surface, and the columns that must keep theirs. Row by row, z then x.</summary>
        public readonly float[] Heights = new float[Size * Size];
        public readonly bool[] Fixed = new bool[Size * Size];
        /// <summary>The wanted heights, for the middle 36x36 columns, two more than the chunk on each side.</summary>
        public readonly float[] Result = new float[Size * Size];
        /// <summary>How freely a column could move, 0 to 1.</summary>
        public readonly float[] Freedom = new float[Size * Size];

        private readonly float[] smooth = new float[Size * Size], next = new float[Size * Size], steep = new float[Size * Size],
            bend = new float[Size * Size], blurred = new float[Size * Size], scratch = new float[Size * Size];
        private readonly float[] near = new float[49];

        public static int Index(int x, int z) => (z + Margin) * Size + x + Margin;

        public void Shape()
        {
            const int wall = 2 + SnapReach + 3 + WallReach;
            Array.Copy(Heights, smooth, smooth.Length);
            Soften(wall + 4);
            Soften(wall + 1);

            // Where the ground is steep
            Blur(Heights, blurred, Middle, wall + 3);
            for (int z = -wall - 2; z < 32 + wall + 2; z++)
                for (int x = -wall - 2; x < 32 + wall + 2; x++)
                {
                    int i = Index(x, z);
                    float dx = (blurred[i + 1] - blurred[i - 1]) / 2, dz = (blurred[i + Size] - blurred[i - Size]) / 2;
                    scratch[i] = (float)Math.Sqrt(dx * dx + dz * dz);
                }
            bool any = false;
            for (int z = -wall; z < 32 + wall; z++)
                for (int x = -wall; x < 32 + wall; x++)
                {
                    float sum = 0;
                    for (int dz = -2; dz <= 2; dz++)
                        for (int dx = -2; dx <= 2; dx++) sum += scratch[Index(x + dx, z + dz)];
                    any |= (steep[Index(x, z)] = Step(SteepFrom, SteepFull, sum / 25)) > 0;
                }
            if (any) BuildWalls(wall);

            if (any)
            {
                const int margin = 2 + SnapReach;
                for (int z = -margin; z < 32 + margin; z++)
                    for (int x = -margin; x < 32 + margin; x++)
                    {
                        int i = Index(x, z);
                        next[i] = steep[i] > 0 ? smooth[i] + (Median(x, z) - smooth[i]) * steep[i] : smooth[i];
                    }
            }
            FindFreedom();
            for (int z = -2; z < 34; z++)
                for (int x = -2; x < 34; x++)
                {
                    int i = Index(x, z);
                    float wanted = smooth[i];
                    if (any && steep[i] > 0) wanted = Snap(x, z);
                    Result[i] = Heights[i] + (wanted - Heights[i]) * Freedom[i];
                }
        }

        /// <summary>Evens out small steps, but keeps large ones: columns count less the more their height differs.</summary>
        private void Soften(int margin)
        {
            for (int z = -margin; z < 32 + margin; z++)
                for (int x = -margin; x < 32 + margin; x++)
                {
                    int at = Index(x, z);
                    float middle = smooth[at], sum = 0, total = 0;
                    for (int dz = -3; dz <= 3; dz++)
                        for (int dx = -3; dx <= 3; dx++)
                        {
                            int k = (dz + 3) * 7 + dx + 3;
                            float other = smooth[at + dz * Size + dx], d = (other - middle) * Tolerance[k];
                            float weight = 1 + d * d;
                            weight = Near[k] / (weight * weight);
                            sum += other * weight;
                            total += weight;
                        }
                    next[at] = sum / total;
                }
            for (int z = -margin; z < 32 + margin; z++) Array.Copy(next, Index(-margin, z), smooth, Index(-margin, z), 32 + 2 * margin);
        }

        private static readonly float[] Near = new float[49], Tolerance = new float[49];

        static LandShaper()
        {
            for (int k = 0; k < 49; k++)
            {
                int dx = k % 7 - 3, dz = k / 7 - 3;
                Near[k] = (float)Math.Exp(-(dx * dx + dz * dz) / (2 * 1.6 * 1.6));
                Tolerance[k] = (float)(0.7 / (3 + 1.2 * Math.Sqrt(dx * dx + dz * dz)));
            }
        }

        /// <summary>
        /// The wall stands where the slope bends from hollow to round. Above that line the height of the top spreads towards
        /// it, and below it the height of the foot, until the two meet.
        /// </summary>
        private void BuildWalls(int wall)
        {
            Blur(Heights, blurred, Wide, wall + 3);
            Blur(blurred, bend, Fine, wall);
            for (int z = -wall; z < 32 + wall; z++)
                for (int x = -wall; x < 32 + wall; x++) bend[Index(x, z)] -= blurred[Index(x, z)];

            for (int round = 1; round <= WallReach; round++)
            {
                int margin = wall - round;
                for (int z = -margin; z < 32 + margin; z++)
                    for (int x = -margin; x < 32 + margin; x++)
                    {
                        int at = Index(x, z);
                        float height = smooth[at];
                        next[at] = height;
                        float rate = Math.Min(1, Math.Abs(bend[at]) * 24) * steep[at];
                        if (rate == 0) continue;
                        bool up = bend[at] < 0;
                        float best = height;
                        for (int dz = -Size; dz <= Size; dz += Size)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                float other = smooth[at + dz + dx];
                                if (up ? other > best : other < best) best = other;
                            }
                        next[at] = height + (best - height) * rate;
                    }
                for (int z = -margin; z < 32 + margin; z++) Array.Copy(next, Index(-margin, z), smooth, Index(-margin, z), 32 + 2 * margin);
            }
        }

        /// <summary>The middle height of 7x7 columns, which straightens a wall's outline.</summary>
        private float Median(int x, int z)
        {
            int n = 0;
            for (int dz = -3; dz <= 3; dz++)
                for (int dx = -3; dx <= 3; dx++) near[n++] = smooth[Index(x + dx, z + dz)];
            Array.Sort(near);
            return near[24];
        }

        /// <summary>Joins a column between the top and the foot of a wall to the nearer one.</summary>
        private float Snap(int x, int z)
        {
            float height = next[Index(x, z)], top = height, foot = height;
            for (int dz = -SnapReach; dz <= SnapReach; dz++)
                for (int dx = -SnapReach; dx <= SnapReach; dx++)
                {
                    float other = next[Index(x + dx, z + dz)];
                    top = Math.Max(top, other);
                    foot = Math.Min(foot, other);
                }
            if (top - foot < SnapHeight) return height;
            float share = (height - foot) / (top - foot);
            // Columns that belong to the top or the foot already keep their own height.
            float sharp = Step(0.25f, 0.75f, share);
            if (height > top - 2 || height < foot + 2) return height;
            return foot + (top - foot) * sharp;
        }

        private void FindFreedom()
        {
            const int reach = (int)FreeFrom;
            for (int z = -2; z < 34; z++)
                for (int x = -2; x < 34; x++) Freedom[Index(x, z)] = FreeFrom * FreeFrom;
            for (int z = -2 - reach; z < 34 + reach; z++)
                for (int x = -2 - reach; x < 34 + reach; x++)
                {
                    if (!Fixed[Index(x, z)]) continue;
                    for (int tz = Math.Max(-2, z - reach); tz <= Math.Min(33, z + reach); tz++)
                        for (int tx = Math.Max(-2, x - reach); tx <= Math.Min(33, x + reach); tx++)
                        {
                            float d = (tx - x) * (tx - x) + (tz - z) * (tz - z);
                            if (d < Freedom[Index(tx, tz)]) Freedom[Index(tx, tz)] = d;
                        }
                }
            for (int z = -2; z < 34; z++)
                for (int x = -2; x < 34; x++)
                    Freedom[Index(x, z)] = Step(KeepNear, FreeFrom, (float)Math.Sqrt(Freedom[Index(x, z)]));
        }

        private static float Step(float from, float to, float value)
        {
            float t = GameMath.Clamp((value - from) / (to - from), 0, 1);
            return t * t * (3 - 2 * t);
        }

        private static float[] Kernel(float spread, int reach)
        {
            var weights = new float[2 * reach + 1];
            float sum = 0;
            for (int i = -reach; i <= reach; i++) sum += weights[i + reach] = (float)Math.Exp(-i * i / (2 * spread * spread));
            for (int i = 0; i < weights.Length; i++) weights[i] /= sum;
            return weights;
        }

        /// <summary>Blurs the middle of the area and this much around it.</summary>
        private void Blur(float[] from, float[] to, float[] kernel, int margin)
        {
            int reach = kernel.Length / 2;
            for (int z = -margin - reach; z < 32 + margin + reach; z++)
                for (int x = -margin; x < 32 + margin; x++)
                {
                    float sum = 0;
                    int at = Index(x, z);
                    for (int i = -reach; i <= reach; i++) sum += from[at + i] * kernel[i + reach];
                    scratch[at] = sum;
                }
            for (int z = -margin; z < 32 + margin; z++)
                for (int x = -margin; x < 32 + margin; x++)
                {
                    float sum = 0;
                    int at = Index(x, z);
                    for (int i = -reach; i <= reach; i++) sum += scratch[at + i * Size] * kernel[i + reach];
                    to[at] = sum;
                }
        }
    }
}
