using AgLibrary.Localization;
using AgLibrary.Logging;
using AgOpenGPS.Core.Models;
using System;

namespace AgOpenGPS
{
    // The steer angle sensor and the wheels behind it: play it does not see (CHiddenPlay) is found and made up for, a sensor
    // that is wrong or wheels that do not follow (CSensorGuard) switch AutoSteer off, and single messages that cannot be
    // true (CFixGlitch) are kept out.
    public partial class FormGPS
    {
        private readonly CHiddenPlay hiddenPlay = new CHiddenPlay();
        private readonly CSensorGuard sensorGuard = new CSensorGuard();
        private readonly CFixGlitch fixGlitch = new CFixGlitch();

        /// <summary>The play between the steer angle sensor and the wheels, found from the turning (degrees; 0: none).</summary>
        public double HiddenPlayDeg => GearKnown ? hiddenPlay.PlayDeg : 0;

        /// <summary>All the play there is: what the sensor sees of it and what it does not; NaN: not known.</summary>
        public double SteerPlayDeg => HiddenPlayDeg > 0 ? HiddenPlayDeg + (double.IsNaN(steerDynamics.BacklashDeg) ? 0 : steerDynamics.BacklashDeg)
            : steerDynamics.BacklashDeg;

        private bool WheelsFromModule => !timerSim.Enabled && steerModuleConnectedCounter <= 30;

        // the sensor's angle with its linearity
        private double SensorWheelsDeg()
        {
            var vs = Properties.VehicleSettings.Default;
            double reading = mc.actualSteerAngleDegrees;
            return reading * CWasLinearity.Factor(reading, vs.setAS_WasLinMiddle, vs.setAS_WasLinBig);
        }

        /// <summary>Where the wheels really stand: the sensor's angle, and behind it by the play it does not see.</summary>
        private double StandingWheelsDeg() => WheelsFromModule && GearKnown ? hiddenPlay.Wheels(SensorWheelsDeg()) : SensorWheelsDeg();

        // the heading as something measures it (degrees), not worked out from the fixes; NaN: nothing does
        private double MeasuredHeadingDeg() => headingFromSource == "Dual" ? glm.toDegrees(fixHeading) : ahrs.imuHeading != 99999 ? ahrs.imuHeading : double.NaN;

        // every fix, before the steering works out its angle
        private void WatchWheels()
        {
            if (!WheelsFromModule) return;
            sensorGuard.Seen(mc.actualSteerAngleDegrees);
            if (GearKnown)
                hiddenPlay.Step(secondsSinceStart, SensorWheelsDeg(), MeasuredHeadingDeg(), avgSpeed / 3.6, vehicle.VehicleConfig.Wheelbase,
                    !isReverse && avgSpeed > 3 && FixDataGood && vehicle.VehicleConfig.Type != VehicleType.Articulated);
        }

        // the angle for the sensor so that the wheels behind the play come to the one asked
        private double SteerHiddenPlay(double deg, bool steering)
            => steering && WheelsFromModule && GearKnown ? hiddenPlay.ToSend(deg, SensorWheelsDeg()) : deg;

        // every fix with a guidance angle: a sensor that stands still or lost its cable lets the module turn the wheels to the stop
        private void GuardWheels(bool steering)
        {
            if (!steering || !isBtnAutoSteerOn || !WheelsFromModule || mc.steerSwitchHigh || isReverse || isChangingDirection
                || double.IsNaN(steerSentLastDeg) || vehicle.VehicleConfig.Type == VehicleType.Articulated)
            {
                sensorGuard.Reset();
                return;
            }
            double t = secondsSinceStart, v = avgSpeed / 3.6;
            string wrong = null;
            if (sensorGuard.NotFollowing(t, mc.actualSteerAngleDegrees, steerSentLastDeg, v))
                wrong = "AutoSteer disengaged - the wheels do not follow: check the steering motor, and the wheel angle sensor with its cable";
            else if (sensorGuard.Step(t, SensorWheelsDeg() + mpcBiasDeg, steerSentLastDeg + mpcBiasDeg, glm.toRadians(MeasuredHeadingDeg()), v, vehicle.VehicleConfig.Wheelbase))
                wrong = "AutoSteer disengaged - the tractor turns otherwise than the wheel angle sensor says: check the sensor and its cable";
            if (wrong == null) return;
            Log.EventWriter(wrong + " (sensor " + mc.actualSteerAngleDegrees.ToString("0.0") + ", asked " + steerSentLastDeg.ToString("0.0") + " deg)");
            sensorGuard.Reset();
            PressAutoSteer();
            p_254.pgn[p_254.status] = 0;   // (this fix's message already)
            System.Media.SystemSounds.Exclamation.Play();
            TimedMessageBox(10000, UiTranslator.TrText("AutoSteer Disabled"), UiTranslator.TrText(wrong));
        }

        // one message with a roll, a speed or a place that cannot be: what was expected is taken for two fixes
        private void DropFixGlitch()
        {
            if (timerSim.Enabled || pn.fixQuality <= 0)
            {
                fixGlitch.Reset();
                return;
            }
            bool speedKnown = IsFinite(pn.vtgSpeed) && Math.Abs(pn.vtgSpeed) < 1000;
            double roll = ahrs.imuRoll, speed = (speedKnown ? pn.vtgSpeed : avgSpeed) / 3.6, e = pn.fix.easting, n = pn.fix.northing;
            double speedWas = speed;
            if (!IsFinite(roll + speed + e + n + fixHeading))
            {
                fixGlitch.Reset();
                return;
            }
            fixGlitch.Apply(secondsSinceStart, pn.fixQuality, fixHeading, isReverse, ref roll, ref speed, ref e, ref n);
            ahrs.imuRoll = roll;
            if (speedKnown && speed != speedWas) pn.vtgSpeed = speed * 3.6;
            pn.fix.easting = e;
            pn.fix.northing = n;
        }
    }
}
