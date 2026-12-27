using System;
using NUnit.Framework;

namespace AgOpenGPS.Tests
{
    /// <summary>The play the sensor does not see is found from the turning, is not taken for the tractor's own lag, and is made up for.</summary>
    [TestFixture]
    public class HiddenPlayTests
    {
        private static double Limit(double x, double least, double most) => Math.Max(least, Math.Min(most, x));

        // a tractor on a line: the reading wanders, the wheels hang behind it by the play, the turning comes a lag later
        private static CHiddenPlay Drive(double play, double lagS, double seconds, int seed = 1, double noiseDeg = 0.05, int every = 1)
        {
            var rnd = new Random(seed);
            var found = new CHiddenPlay();
            double wheels = 0, heading = 40, turning = 0;
            const double v = 2.5, wheelbase = 2.8, dt = 0.1;
            double phase = rnd.NextDouble() * 6;
            int step = 0;
            for (double t = 0; t < seconds; t += dt)
            {
                double reading = 1.1 * Math.Sin(t / 1.7 + phase) + 0.7 * Math.Sin(t / 0.6) + 0.5 * Math.Sin(t / 5.3);
                wheels = Limit(wheels, reading - play / 2, reading + play / 2);
                turning += (wheels - turning) * (lagS > 0 ? 1 - Math.Exp(-dt / lagS) : 1);
                heading += v / wheelbase * Math.Tan(turning * 0.75 * Math.PI / 180) * dt * 180 / Math.PI;
                if (step++ % every != 0) continue;   // a slower receiver
                found.Step(t, reading, heading + (rnd.NextDouble() - 0.5) * 2 * noiseDeg, v, wheelbase, true);
            }
            return found;
        }

        [TestCase(0.8, 0.1)]
        [TestCase(1.2, 0.1)]
        [TestCase(1.2, 0.3)]
        [TestCase(1.8, 0.2)]
        public void The_play_is_found_within_two_minutes(double play, double lagS) =>
            Assert.That(Drive(play, lagS, 120).PlayDeg, Is.EqualTo(play).Within(0.3));

        [TestCase(0.8, 0.1)]
        [TestCase(1.2, 0.3)]
        public void It_is_found_with_a_receiver_at_5_Hz_too(double play, double lagS) =>
            Assert.That(Drive(play, lagS, 180, every: 2).PlayDeg, Is.EqualTo(play).Within(0.35));

        [TestCase(0)]
        [TestCase(0.15)]
        [TestCase(0.3)]
        public void A_tight_steering_has_none_however_late_the_tractor_turns(double lagS)
        {
            for (int seed = 1; seed <= 5; seed++) Assert.That(Drive(0, lagS, 300, seed).PlayDeg, Is.LessThan(0.2), $"seed {seed}");
        }

        [Test]
        public void The_angle_sent_takes_the_play_up_and_the_wheels_are_known_to_hang_behind()
        {
            var found = new CHiddenPlay();
            found.Load(1.2);
            for (double t = 0; t < 2; t += 0.1) found.Step(t, 3, double.NaN, 2.5, 2.8, true);
            for (double t = 2; t < 3; t += 0.1) found.Step(t, 2, double.NaN, 2.5, 2.8, true);
            Assert.Multiple(() =>
            {
                Assert.That(found.Wheels(2), Is.EqualTo(2.6).Within(1e-6), "they came back only once the play was through");
                Assert.That(found.ToSend(1.5, 2), Is.EqualTo(0.9).Within(1e-6), "further to the left by half the play");
                Assert.That(found.ToSend(2.6, 2), Is.EqualTo(2.6).Within(1e-6), "they stand there already: nothing to take up");
            });
        }

        [Test]
        public void Standing_or_without_an_IMU_nothing_is_learnt()
        {
            var found = new CHiddenPlay();
            for (double t = 0; t < 300; t += 0.1) found.Step(t, Math.Sin(t), double.NaN, 2.5, 2.8, true);
            for (double t = 300; t < 600; t += 0.1) found.Step(t, Math.Sin(t), 30, 0.2, 2.8, true);
            Assert.That(found.PlayDeg, Is.Zero);
        }
    }
}
