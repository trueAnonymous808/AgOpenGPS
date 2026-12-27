using System;

namespace AgOpenGPS
{
    /// <summary>
    /// The learnt height factor of the roll compensation (CRollTune) and what it counts for. It is measured on the quick
    /// rocking alone, about a point above the ground; a side slope leans the tractor from the ground up, with the whole
    /// antenna height. The factor on both put the tractor 6 cm beside the line on a slope of 6 degrees (3 m, 0.8). Pure logic.
    /// </summary>
    public sealed class CRollLean
    {
        private double slow, lastT = double.NaN;

        /// <summary>One fix's roll as told (deg).</summary>
        public void Step(double t, double rollDeg)
        {
            double dt = t - lastT;   // (NaN on the first one)
            if (dt == 0) return;
            lastT = t;
            slow += (rollDeg - slow) * (dt > 0 && dt < 1 ? Math.Min(1, dt / CRollTune.SmoothS) : 1);
        }

        /// <summary>The roll to compensate with the antenna height as set: the lean whole, the rocking times the factor.</summary>
        public double Compensated(double onTimeDeg, double factor) => factor == 1 ? onTimeDeg : slow + factor * (onTimeDeg - slow);
    }
}
