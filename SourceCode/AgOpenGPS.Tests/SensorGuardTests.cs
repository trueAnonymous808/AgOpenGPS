using System;
using NUnit.Framework;

namespace AgOpenGPS.Tests
{
    [TestFixture]
    public class SensorGuardTests
    {
        private static double Limit(double x, double least, double most) => Math.Max(least, Math.Min(most, x));

        private const double Wheelbase = 2.8, D = Math.PI / 180;

        // seconds until it says the sensor is wrong; NaN: never, in 10 s
        private static double Seen(Func<double, double> reading, Func<double, double> asked, Func<double, double> really, double v = 2.5, bool moved = true)
        {
            var guard = new CSensorGuard();
            if (moved) { guard.Seen(-3); guard.Seen(3); }
            double h = 0;
            for (double t = 0; t < 10; t += 0.1)
            {
                guard.Seen(reading(t));
                h += v * Math.Tan(really(t) * D) / Wheelbase * 0.1;
                if (guard.NotFollowing(t, reading(t), asked(t), v) || guard.Step(t, reading(t), asked(t), h, v, Wheelbase)) return t;
            }
            return double.NaN;
        }

        [Test]
        public void A_sensor_that_stands_still_while_the_wheels_turn_is_seen_within_a_second_of_it() =>
            Assert.That(Seen(_ => 0.5, t => t < 2 ? 0.5 : -4, t => t < 2 ? 0 : Math.Min(25, 12 * (t - 2))), Is.InRange(2.3, 3.4));

        [TestCase(0.5)]
        [TestCase(2.5)]
        public void A_cable_that_comes_off_is_seen_at_any_speed(double v) =>
            Assert.That(Seen(t => t < 2 ? 0 : 40, _ => 1, t => t < 2 ? 0 : -Math.Min(28, 20 * (t - 2)), v), Is.InRange(2.2, 4));

        [Test]
        public void A_module_without_a_sensor_is_left_alone() =>
            Assert.That(Seen(_ => 0, t => 12 * Math.Sin(t), t => 12 * Math.Sin(t), moved: false), Is.NaN);

        // a hand on the box with the IMU: it gives way in 0.1 or 0.3 s and comes back, or not
        [TestCase(1.0, 0.1, 0.9)]
        [TestCase(1.0, 0.3, 99)]
        [TestCase(1.5, 0.1, 0.9)]
        [TestCase(3.0, 0.1, 99)]
        public void A_box_that_gives_way_is_no_fault_of_the_wheels(double v, double takes, double lasts)
        {
            var guard = new CSensorGuard();
            guard.Seen(-3);
            guard.Seen(3);
            bool seen = false;
            for (double t = 0; t < 10; t += 0.1)
            {
                double box = 1.5 * D * Limit((t - 4) / takes, 0, 1) * (t > 4 + lasts ? 0 : 1);
                seen |= guard.Step(t, 1 + 0.5 * Math.Sin(t), 1, box, v, 3.3);
            }
            Assert.That(seen, Is.False);
        }

        [Test]
        public void A_slow_tractor_whose_sensor_stands_still_goes_no_further_than_two_metres_with_it() =>
            Assert.That(Seen(_ => 0.5, t => t < 2 ? 0.5 : -4, t => t < 2 ? 0 : Math.Min(25, 12 * (t - 2)), 1), Is.InRange(2.3, 4.2));

        [Test]
        public void The_wheels_at_their_stop_are_no_fault() => Assert.That(Seen(_ => 27, _ => 38, _ => 27), Is.NaN);

        [TestCase(0.5)]  // soft ground: the front slides away
        [TestCase(1.4)]  // counts per degree not measured yet
        public void Turning_less_or_somewhat_more_than_the_sensor_says_is_no_fault(double share)
        {
            double Swing(double t) => 20 * Math.Sin(t);
            Assert.That(Seen(Swing, Swing, t => share * Swing(t - 0.2)), Is.NaN);
        }

        [Test]
        public void One_bad_reading_is_no_fault() => Assert.That(Seen(t => Math.Abs(t - 3) < 0.05 ? 25 : 1, _ => 1, _ => 1), Is.NaN);

        [Test]
        public void One_wrong_message_changes_nothing_and_a_lasting_one_is_believed()
        {
            var glitch = new CFixGlitch();
            double e = 0, roll, speed, n;
            for (int i = 0; i < 40; i++)
            {
                bool once = i == 20, on = i >= 30;
                roll = once || on ? 30 : 2; speed = once || on ? 25 : 3; e = once || on ? 1.5 : 0; n = i * 0.3;
                glitch.Apply(i * 0.1, 4, 0, false, ref roll, ref speed, ref e, ref n);
                bool taken = i >= 30 + CFixGlitch.KeptFixes;
                Assert.That(roll, Is.EqualTo(taken ? 30 : 2), $"roll of fix {i}");
                Assert.That(speed, Is.EqualTo(taken ? 25 : 3), $"speed of fix {i}");
                if (i < 32) Assert.That(e, Is.EqualTo(0).Within(1e-9), $"place of fix {i}");
            }
            Assert.That(e, Is.EqualTo(1.5));
        }

        [Test]
        public void Another_fix_quality_brings_another_place_at_once()
        {
            var glitch = new CFixGlitch();
            double e = 0, n = 0, roll = 0, speed = 3;
            glitch.Apply(0, 4, 0, false, ref roll, ref speed, ref e, ref n);
            e = 1.5; n = 0.3;
            glitch.Apply(0.1, 5, 0, false, ref roll, ref speed, ref e, ref n);
            Assert.That(e, Is.EqualTo(1.5));
        }
    }
}
