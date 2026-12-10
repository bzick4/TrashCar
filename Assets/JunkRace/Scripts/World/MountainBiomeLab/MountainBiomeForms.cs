using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Крупные формы MountainBiomeLab. Силуэт читается на одном материале:
    /// главный массив, два отрога, выход-стена, полка, каньон, слои дальнего хребта.
    /// </summary>
    public static class MountainBiomeForms
    {
        public struct Fields
        {
            public float ValleyShift;
            public float MeanderAmp, MeanderFreq, MeanderPhase;
            /// <summary>Второй изгиб долины (S): сдвиг центра на выходе.</summary>
            public float SExitAmp, SExitZ;

            public float PeakX, PeakZ, PeakH, PeakW;
            public float Peak2X, Peak2Z, Peak2H, Peak2W;
            public float MassifH, MassifW;

            public float SpurTipX, SpurZ, SpurH, SpurHalfLen, SpurWallH, SpurWallSharp;
            public float GentleZ, GentleH, GentleReach;

            /// <summary>Выходная стена: короткий обрыв у выхода (вид «открывается»).</summary>
            public float ExitWallZ, ExitWallH, ExitWallX, ExitWallW;

            /// <summary>Смотровая полка у дороги (правый склон).</summary>
            public float ShelfZ, ShelfX, ShelfH, ShelfW;

            /// <summary>Каньон: зона сближенных стен (не весь маршрут).</summary>
            public float CanyonZ, CanyonHalf, CanyonPull;

            public float FarX, FarH, FarW;
            public float NotchZ, NotchHalf, NotchDepth;

            /// <summary>Дальний хребет слоями: 3 гребня.</summary>
            public float DistantX, DistantZ, DistantH, DistantW;
            public float Distant2X, Distant2Z, Distant2H, Distant2W;
            public float Distant3X, Distant3Z, Distant3H, Distant3W;

            /// <summary>Дополнительные скальные террасы/гряды вдоль массива (район, не один уступ).</summary>
            public float ButtressZ0, ButtressZ1, ButtressX, ButtressH, ButtressW;
            public float LedgeZ0, LedgeZ1, LedgeX, LedgeH;

            /// <summary>Свет: 0 — тёплый закат, 1 — холодный день (по сиду).</summary>
            public float Coldness;
        }

        public static Fields For(int seed)
        {
            int h = seed == 0 ? 1 : seed;
            float R(int salt)
            {
                unchecked
                {
                    int x = h * 374761393 + salt * 668265263;
                    x = (x ^ (x >> 13)) * 1274126177;
                    x ^= x >> 16;
                    return (x & 0x7fffffff) / (float)0x7fffffff * 2f - 1f;
                }
            }

            return new Fields
            {
                ValleyShift = R(1) * 12f,
                MeanderAmp = 6f + Mathf.Abs(R(2)) * 8f,
                MeanderFreq = 0.012f + Mathf.Abs(R(3)) * 0.010f,
                MeanderPhase = R(4) * Mathf.PI,
                // S: второй изгиб после отрога — долина уходит влево к выходу.
                SExitAmp = 10f + Mathf.Abs(R(30)) * 12f,
                SExitZ = 140f + Mathf.Abs(R(31)) * 40f,

                PeakX = -54f - Mathf.Abs(R(5)) * 22f,
                PeakZ = 55f + Mathf.Abs(R(6)) * 45f,
                PeakH = 78f + Mathf.Abs(R(7)) * 30f,          // заметно выше
                PeakW = 24f + Mathf.Abs(R(8)) * 16f,
                MassifH = 52f + Mathf.Abs(R(9)) * 22f,
                MassifW = 36f + Mathf.Abs(R(10)) * 22f,

                // Второй массив дальше по долине — «район», не одна стена.
                Peak2X = -62f - Mathf.Abs(R(61)) * 28f,
                Peak2Z = 200f + Mathf.Abs(R(62)) * 70f,
                Peak2H = 55f + Mathf.Abs(R(63)) * 28f,
                Peak2W = 28f + Mathf.Abs(R(64)) * 18f,

                SpurTipX = -16f - Mathf.Abs(R(11)) * 12f,
                SpurZ = 70f + Mathf.Abs(R(12)) * 40f,
                SpurH = 22f + Mathf.Abs(R(13)) * 14f,
                SpurHalfLen = 14f + Mathf.Abs(R(14)) * 10f,
                SpurWallH = 15f + Mathf.Abs(R(15)) * 12f,
                SpurWallSharp = 0.35f + Mathf.Abs(R(16)) * 0.45f,

                GentleZ = 115f + Mathf.Abs(R(17)) * 50f,
                GentleH = 11f + Mathf.Abs(R(18)) * 10f,
                GentleReach = 0.5f + Mathf.Abs(R(19)) * 0.4f,

                // Выходная стена: справа/спереди, чтобы вид «распахивался» после неё.
                ExitWallZ = 200f + Mathf.Abs(R(32)) * 35f,
                ExitWallH = 20f + Mathf.Abs(R(33)) * 16f,
                ExitWallX = 28f + Mathf.Abs(R(34)) * 24f,
                ExitWallW = 14f + Mathf.Abs(R(35)) * 10f,

                // Полка: правый склон у дороги (вид в долину).
                ShelfZ = 120f + Mathf.Abs(R(36)) * 45f,
                ShelfX = 22f + Mathf.Abs(R(37)) * 16f,
                ShelfH = 6f + Mathf.Abs(R(38)) * 5f,
                ShelfW = 16f + Mathf.Abs(R(39)) * 10f,

                // Каньон: зона зажатия на середине маршрута.
                CanyonZ = 100f + Mathf.Abs(R(40)) * 50f,
                CanyonHalf = 35f + Mathf.Abs(R(41)) * 25f,
                CanyonPull = 0.25f + Mathf.Abs(R(42)) * 0.3f,

                FarX = 50f + Mathf.Abs(R(20)) * 28f,
                FarH = 15f + Mathf.Abs(R(21)) * 12f,
                FarW = 30f + Mathf.Abs(R(22)) * 18f,
                NotchZ = 75f + Mathf.Abs(R(23)) * 70f,
                NotchHalf = 32f + Mathf.Abs(R(24)) * 30f,
                NotchDepth = 0.5f + Mathf.Abs(R(25)) * 0.45f,

                // Три слоя дальнего хребта (параллакс силуэта).
                DistantX = 70f + Mathf.Abs(R(26)) * 30f,
                DistantZ = 170f + Mathf.Abs(R(27)) * 40f,
                DistantH = 48f + Mathf.Abs(R(28)) * 28f,
                DistantW = 50f + Mathf.Abs(R(29)) * 30f,
                Distant2X = 110f + Mathf.Abs(R(43)) * 40f,
                Distant2Z = 210f + Mathf.Abs(R(44)) * 40f,
                Distant2H = 60f + Mathf.Abs(R(45)) * 35f,
                Distant2W = 65f + Mathf.Abs(R(46)) * 40f,
                Distant3X = -40f + Mathf.Abs(R(47)) * 50f,
                Distant3Z = 250f + Mathf.Abs(R(48)) * 60f,
                Distant3H = 55f + Mathf.Abs(R(49)) * 30f,
                Distant3W = 70f + Mathf.Abs(R(50)) * 40f,

                // Район: гряда/террасы вдоль массива на всю длину долины.
                ButtressZ0 = 20f + Mathf.Abs(R(52)) * 30f,
                ButtressZ1 = 280f + Mathf.Abs(R(53)) * 60f,
                ButtressX = -40f - Mathf.Abs(R(54)) * 20f,
                ButtressH = 18f + Mathf.Abs(R(55)) * 14f,
                ButtressW = 12f + Mathf.Abs(R(56)) * 10f,
                LedgeZ0 = 40f + Mathf.Abs(R(57)) * 40f,
                LedgeZ1 = 320f + Mathf.Abs(R(58)) * 50f,
                LedgeX = -28f - Mathf.Abs(R(59)) * 16f,
                LedgeH = 7f + Mathf.Abs(R(60)) * 6f,

                Coldness = Mathf.Abs(R(51)), // 0…1 — закат ↔ холодный день
            };
        }

        public static float ValleyCenter(float z, Fields f)
        {
            float baseX = f.ValleyShift * Mathf.Clamp01((z + 20f) / 50f);
            float s = Mathf.Sin(z * f.MeanderFreq + f.MeanderPhase) * f.MeanderAmp
                    + Mathf.Sin(z * f.MeanderFreq * 2.1f + f.MeanderPhase * 0.6f) * (f.MeanderAmp * 0.3f);
            // Второй изгиб (S): после отрога уводим центр в сторону выхода.
            float sExit = Mathf.Clamp01((z - (f.SpurZ + 20f)) / 60f)
                        * Mathf.Clamp01((f.SExitZ + 80f - z) / 60f);
            s += Mathf.Sin((z - f.SpurZ) * 0.035f) * f.SExitAmp * sExit;
            return baseX + s;
        }

        public static float ValleyFloor(float z)
        {
            // Долина длиннее: подъём к выходу растянут, дальше — пологий разгон.
            float t = Mathf.Clamp01((z + 20f) / 280f);
            return t * t * (3f - 2f * t) * 11f;
        }

        public static float Height(float x, float z, int seed)
        {
            var f = For(seed);
            float floor = ValleyFloor(z);
            float center = ValleyCenter(z, f);
            float lat = x - center;

            float bottom = floor - Mathf.Clamp01(1f - Mathf.Abs(lat) / 42f) * 1.4f;

            // Каньон: в зоне CanyonZ стены ближе (lat сжимается), проезд остаётся широким.
            float canyon = Mathf.Exp(-Mathf.Pow((z - f.CanyonZ) / f.CanyonHalf, 2f));
            float latC = lat * (1f - f.CanyonPull * canyon);

            // Массив + второй пик дальше по долине — район, не одна стена.
            float massif = Soft(latC - f.PeakX, f.MassifW * 1.25f) * f.MassifH;
            float peak = Soft(latC - f.PeakX, f.PeakW) * PeakAlong(z, f.PeakZ, 36f) * f.PeakH;
            float massif2 = Soft(latC - f.Peak2X, f.MassifW)
                          * PeakAlong(z, f.Peak2Z, 55f) * f.Peak2H;
            float spur = RoadSpur(latC, z, f);
            float gentle = GentleSpur(latC, z, f);

            // Стены ближе к дороге и выше — читаются с полотна.
            float buttress = Soft(latC - (f.ButtressX * 0.5f), f.ButtressW)
                           * Band(z, f.ButtressZ0, f.ButtressZ1, 28f)
                           * (f.ButtressH + 18f);
            float ledge = Soft(latC - f.LedgeX, 22f)
                        * Band(z, f.LedgeZ0, f.LedgeZ1, 22f)
                        * (f.LedgeH + 6f);

            float far = Soft(latC - f.FarX, f.FarW) * f.FarH;
            float notch = 1f - Mathf.Exp(-Mathf.Pow((z - f.NotchZ) / f.NotchHalf, 2f)) * f.NotchDepth;
            far *= notch;

            float exitWall = Soft(Mathf.Abs(x - f.ExitWallX), f.ExitWallW)
                          * PeakAlong(z, f.ExitWallZ, 24f)
                          * f.ExitWallH;

            float shelf = Soft(x - f.ShelfX, f.ShelfW)
                        * PeakAlong(z, f.ShelfZ, 28f)
                        * f.ShelfH;

            float d1 = Soft(Mathf.Abs(x - f.DistantX), f.DistantW)
                     * Soft(Mathf.Abs(z - f.DistantZ), f.DistantW * 0.85f) * f.DistantH;
            float d2 = Soft(Mathf.Abs(x - f.Distant2X), f.Distant2W)
                     * Soft(Mathf.Abs(z - f.Distant2Z), f.Distant2W * 0.85f) * f.Distant2H;
            float d3 = Soft(Mathf.Abs(x - f.Distant3X), f.Distant3W)
                     * Soft(Mathf.Abs(z - f.Distant3Z), f.Distant3W * 0.85f) * f.Distant3H;
            float distant = Mathf.Max(d1, Mathf.Max(d2, d3));

            return bottom + massif + peak + massif2 + spur + gentle + buttress + ledge
                 + far + exitWall + shelf + distant;
        }

        /// <summary>Полоса вдоль z: 1 между z0…z1, мягкий край feather.</summary>
        static float Band(float z, float z0, float z1, float feather)
        {
            if (z < z0 - feather || z > z1 + feather) return 0f;
            float tin = Mathf.Clamp01((z - (z0 - feather)) / feather);
            float tout = Mathf.Clamp01(((z1 + feather) - z) / feather);
            float e = Mathf.Min(tin, tout);
            return e * e * (3f - 2f * e);
        }

        static float Soft(float dist, float width)
        {
            float t = Mathf.Clamp01(1f - Mathf.Abs(dist) / Mathf.Max(1f, width));
            return t * t * (3f - 2f * t);
        }

        static float PeakAlong(float z, float z0, float width)
        {
            float t = (z - z0) / width;
            return Mathf.Exp(-t * t);
        }

        static float RoadSpur(float lat, float z, Fields f)
        {
            float across = (z - f.SpurZ) / (f.SpurHalfLen * 0.6f);
            if (Mathf.Abs(across) > 1.3f) return 0f;

            float x0 = f.PeakX, x1 = f.SpurTipX;
            float t = Mathf.InverseLerp(Mathf.Min(x0, x1), Mathf.Max(x0, x1), lat);
            if (x0 > x1) t = 1f - t;

            float alongZ = Soft(z - f.SpurZ, f.SpurHalfLen);
            float side = (x1 < x0)
                ? Mathf.Clamp01((x0 - lat) / Mathf.Max(1f, x0 - x1))
                : Mathf.Clamp01((lat - x0) / Mathf.Max(1f, x1 - x0));
            float h = alongZ * Mathf.Lerp(1f, 0.6f, t) * side * f.SpurH;

            float tip = lat - f.SpurTipX;
            if (tip > 0f)
            {
                float nose = alongZ * side;
                float wall = nose * f.SpurWallH * Mathf.Exp(-tip * f.SpurWallSharp * 0.35f);
                float band = nose * f.SpurWallH * Mathf.Exp(-Mathf.Pow(tip / 10f, 2f));
                h = Mathf.Max(h, Mathf.Max(wall, band));
            }
            return h;
        }

        static float GentleSpur(float lat, float z, Fields f)
        {
            float reachX = Mathf.Lerp(f.PeakX, 0f, f.GentleReach);
            float a = Mathf.Min(f.PeakX, reachX), b = Mathf.Max(f.PeakX, reachX);
            float across = SoftEdge(lat, a, b, 14f);
            if (across <= 0f) return 0f;

            float alongZ = Soft(z - f.GentleZ, f.SpurHalfLen * 2.6f);
            float t = Mathf.Clamp01((lat - a) / Mathf.Max(1f, b - a));
            float descent = Mathf.Lerp(0.25f, 1f, 1f - t * t * (3f - 2f * t));
            return alongZ * across * descent * f.GentleH;
        }

        static float SoftEdge(float v, float a, float b, float feather)
        {
            if (v < a - feather || v > b + feather) return 0f;
            float tin = Mathf.Clamp01((v - (a - feather)) / feather);
            float tout = Mathf.Clamp01(((b + feather) - v) / feather);
            float e = Mathf.Min(tin, tout);
            return e * e * (3f - 2f * e);
        }
    }
}
