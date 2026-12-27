using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;

namespace AgOpenGPS.Tests
{
    // A turn given up half way, tuned by turns AutoSteer did not drive, a look-ahead from before a pause, the reset to defaults.
    public class TurnLeftAndTakenUpAgainTests
    {
        // north up the pass, half a circle of 8 m to the right, back south
        private static List<vec3> Turn()
        {
            var p = new List<vec3>();
            for (double n = 0; n < 5; n += 0.5) p.Add(new vec3(0, n, 0));
            for (double a = 0; a <= Math.PI; a += 0.0625) p.Add(new vec3(8 - 8 * Math.Cos(a), 5 + 8 * Math.Sin(a), a));
            for (double n = 5; n > 0; n -= 0.5) p.Add(new vec3(16, n, Math.PI));
            return p;
        }

        [Test]
        public void ATurnLeftAndDrivenBackFrom_IsNotTakenUpAgain()
        {
            List<vec3> path = Turn();
            Assert.That(CYouTurn.StillOnTurn(path, 40, new vec3(0, -20, 0)), Is.False, "back on the pass");
            Assert.That(CYouTurn.StillOnTurn(path, 40, new vec3(0, 1, 0)), Is.False, "back at the turn's start");
            vec3 at = path[40];
            Assert.That(CYouTurn.StillOnTurn(path, 40, new vec3(at.easting, at.northing, at.heading + Math.PI)), Is.False, "turned round on the spot");
            Assert.That(CYouTurn.StillOnTurn(new List<vec3>(), 0, at), Is.False);
        }

        [Test]
        public void ATurnOnlyInterrupted_IsGoneOnWith()
        {
            List<vec3> path = Turn();
            for (int i = 0; i < path.Count - 6; i++)
                Assert.That(CYouTurn.StillOnTurn(path, i, new vec3(path[i + 4].easting + 0.7, path[i + 4].northing - 0.7, path[i + 4].heading + 0.4 + 2 * Math.PI)), Is.True, i.ToString());
        }

        /// <summary>Its path begins 4 m ahead: given up and taken up again before that, the turn was gone.</summary>
        [Test]
        public void ATurnNotReachedYet_IsGoneOnWith()
        {
            List<vec3> path = Turn();
            Assert.That(CYouTurn.StillOnTurn(path, 0, new vec3(0.3, -4, 0.1)), Is.True);
            Assert.That(CYouTurn.StillOnTurn(path, 0, new vec3(0, -20, 0)), Is.False);
            Assert.That(CYouTurn.StillOnTurn(path, 0, new vec3(0, -4, Math.PI)), Is.False, "facing away");
        }

        [TestCase(0, 6, true)]
        [TestCase(2, 6, true)]
        [TestCase(-2, 6, true)]
        [TestCase(-6, 6, false)]
        [TestCase(6, 6, false)]
        [TestCase(2, 3, false)]     // a narrow tool: the way back is the nearer one
        [TestCase(-2, 3, true)]
        public void ATurnByHand_BeginsOnlyFromBesideItsPass(double towardsTurn, double turnOffset, bool begins) =>
            Assert.That(CYouTurn.MayBeginTurn(towardsTurn, turnOffset), Is.EqualTo(begins));

        /// <summary>Off and on again early in the turn: the lines went back to the pass it came from meanwhile.</summary>
        [Test]
        public void ATurnTakenUpAgain_EndsOnTheNextPass()
        {
            FormGPS mf = TurnBegun();
            mf.pivotAxlePos = new vec3(0, 3, 0);
            mf.ABLine.howManyPathsAway = mf.curve.howManyPathsAway = 3;
            mf.ABLine.isHeadingSameWay = mf.curve.isHeadingSameWay = true;
            mf.yt.DropTurnLeft();

            Assert.That(mf.yt.isYouTurnTriggered, Is.True);
            Assert.That(mf.ABLine.howManyPathsAway, Is.EqualTo(4));
            Assert.That(mf.curve.howManyPathsAway, Is.EqualTo(4));
            Assert.That(mf.ABLine.isHeadingSameWay || mf.curve.isHeadingSameWay, Is.False);
        }

        // a turn to the right given up: (the turn's middle is at 90 degrees)
        [TestCase(0, 3, true)]
        [TestCase(80, 3, true)]
        [TestCase(-20, 3, true)]
        [TestCase(100, 4, false)]
        [TestCase(180, 4, false)]
        public void ATurnGivenUp_GoesOnAlongThePassTheTractorFaces(double headingDeg, int pass, bool sameWay)
        {
            FormGPS mf = TurnBegun();
            CYouTurn yt = mf.yt;
            CABLine line = mf.ABLine;
            CABCurve curve = mf.curve;
            Assert.That(line.howManyPathsAway, Is.EqualTo(4));
            mf.pivotAxlePos = new vec3(0, 5, headingDeg * Math.PI / 180);
            yt.GiveUpTurn();

            Assert.That(yt.isYouTurnTriggered, Is.False);
            Assert.That(line.howManyPathsAway, Is.EqualTo(pass));
            Assert.That(curve.howManyPathsAway, Is.EqualTo(pass));
            Assert.That(line.isHeadingSameWay, Is.EqualTo(sameWay), "the way it is driven is the tractor's");
            Assert.That(curve.isHeadingSameWay, Is.EqualTo(sameWay));
        }

        // from pass 3 to the right, driven the way of the line
        private static FormGPS TurnBegun()
        {
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            object Bare(Type t) => System.Runtime.Serialization.FormatterServices.GetUninitializedObject(t);
            void Set(object o, string name, object value) => o.GetType().GetField(name, any).SetValue(o, value);
            var mf = (FormGPS)Bare(typeof(FormGPS));
            var line = (CABLine)Bare(typeof(CABLine));
            var curve = (CABCurve)Bare(typeof(CABCurve));
            var yt = (CYouTurn)Bare(typeof(CYouTurn));
            Set(mf, "ABLine", line);
            Set(mf, "curve", curve);
            Set(mf, "yt", yt);
            Set(mf, "trk", Bare(typeof(CTrack)));
            Set(mf, "sounds", Bare(typeof(CSound)));
            Set(mf, "p_239", new FormGPS.CPGN_EF());
            Set(yt, "mf", mf);
            ((CTrack)mf.trk).idx = -1;
            line.howManyPathsAway = curve.howManyPathsAway = 3;
            line.isHeadingSameWay = curve.isHeadingSameWay = true;
            yt.rowSkipsWidth = 1;
            yt.isTurnLeft = false;
            yt.ytList = Turn();

            yt.YouTurnTrigger();
            return mf;
        }

        // four turns that end wide of the line, AutoSteer off in the middle of each one or not
        private static CUTurnTune Turns(bool takenOver)
        {
            var tune = new CUTurnTune();
            double n = 0;
            for (int turn = 0; turn < 4; turn++)
            {
                for (int i = 0; i < 40; i++) tune.AddSample(0, n += 0.5, 0, true, false, true, !takenOver || i < 20 || i > 38);
                for (int i = 0; i < 60; i++) tune.AddSample(0, n += 0.5, 0.4 * Math.Exp(-i * 0.05), false, true);
            }
            return tune;
        }

        [Test]
        public void ATurnTakenOverByHand_DoesNotTuneTheCompensation()
        {
            Assert.That(Turns(false).Turns, Is.EqualTo(4), "driven by AutoSteer: counted");
            Assert.That(Turns(true).Turns, Is.Zero);
        }

        [Test]
        public void TheLookAheadFromBeforeAPause_IsNotGoneOnFrom()
        {
            var look = new CAdaptiveLookAhead();
            double t = 0;
            for (; t < 20; t += 0.1) look.Adapt(t, 14, 3, 0.3, 0, 0, true);
            Assert.That(look.LastLookAheadM, Is.EqualTo(14).Within(0.1));
            double fresh = new CAdaptiveLookAhead().Adapt(0, 5, 1.5, 0.3, 0, 0, true);
            Assert.That(look.Adapt(t + 30, 5, 1.5, 0.3, 0, 0, true), Is.EqualTo(fresh).Within(0.05));
        }

        [Test]
        public void TheResetToDefaults_ReachesTheRunningRollZero()
        {
            string dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "GPS", "Forms", "FormGPS.cs"))) dir = Path.GetDirectoryName(dir);
            string src = File.ReadAllText(Path.Combine(dir, "GPS", "Forms", "Settings", "FormSteer.cs"));
            int from = src.IndexOf("private void btnVehicleReset_Click", StringComparison.Ordinal);
            string reset = src.Substring(from, src.IndexOf("#region Smart features menu", from, StringComparison.Ordinal) - from);
            Assert.That(reset, Does.Contain("mf.SetRollZero(0);").And.Contain("mf.ahrs.isRollInvert = false;"),
                "the old zero ran on, and was written back over the default with the next value saved");
        }
    }
}
