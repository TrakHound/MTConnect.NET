// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using NUnit.Framework;
using System;
using System.Collections.Generic;

namespace MTConnect.Tests.AgentModule.MqttRelay
{
    /// <summary>Pins the backoff between relay attempts and the limit on repeated log messages.</summary>
    [TestFixture]
    public class RelayRetryScheduleTests
    {
        private TimeSpan _now;

        private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);

        private RelayRetrySchedule Create()
        {
            _now = Seconds(100);
            return new RelayRetrySchedule(Seconds(1), Seconds(5), () => _now);
        }

        /// <summary>Pins the behaviour expressed by the test name: the delay doubles up to the maximum.</summary>
        [Test]
        public void Delay_doubles_up_to_the_maximum()
        {
            var schedule = Create();
            var delays = new List<double>();

            Assert.That(schedule.IsDue, Is.True);
            for (var i = 0; i < 5; i++)
            {
                var delay = schedule.Fail().Value;
                delays.Add(delay.TotalSeconds);
                Assert.That(schedule.IsDue, Is.False);
                _now += delay;
                Assert.That(schedule.IsDue, Is.True);
            }

            Assert.That(delays, Is.EqualTo(new double[] { 1, 2, 4, 5, 5 }));
        }

        /// <summary>Pins the behaviour expressed by the test name: failures of one attempt schedule one retry.</summary>
        [Test]
        public void Failures_before_the_retry_is_due_are_one_failure()
        {
            var schedule = Create();

            Assert.That(schedule.Fail(), Is.Not.Null);
            Assert.That(schedule.Fail(), Is.Null);
            Assert.That(schedule.Failures, Is.EqualTo(1));
        }

        /// <summary>Pins the behaviour expressed by the test name: progress restarts the backoff but keeps the scheduled retry.</summary>
        [Test]
        public void Progress_restarts_the_backoff_without_making_it_due()
        {
            var schedule = Create();
            _now += schedule.Fail().Value;
            schedule.Fail();

            schedule.Progress();

            Assert.That(schedule.IsDue, Is.False);
            _now += Seconds(2);
            Assert.That(schedule.Fail(), Is.EqualTo(Seconds(1)));
        }

        /// <summary>Pins the behaviour expressed by the test name: a new connection may be used immediately.</summary>
        [Test]
        public void Reset_makes_an_attempt_due()
        {
            var schedule = Create();
            schedule.Fail();

            schedule.Reset();

            Assert.That(schedule.IsDue, Is.True);
            Assert.That(schedule.Failures, Is.EqualTo(0));
        }

        /// <summary>Pins the behaviour expressed by the test name: a failure long after the last one starts over.</summary>
        [Test]
        public void Old_failures_are_forgotten()
        {
            var schedule = Create();
            _now += schedule.Fail().Value;
            _now += schedule.Fail().Value;
            _now += Seconds(60);

            Assert.That(schedule.Fail(), Is.EqualTo(Seconds(1)));
        }

        /// <summary>Pins the behaviour expressed by the test name: messages within the interval are counted instead of written.</summary>
        [Test]
        public void ThrottledLog_counts_messages_within_the_interval()
        {
            _now = TimeSpan.Zero;
            var written = new List<string>();
            var log = new ThrottledLog(written.Add, Seconds(10), () => _now);

            log.Write("a");
            log.Write("b");
            log.Write("c");
            _now = Seconds(10);
            log.Write("d");
            _now = Seconds(20);
            log.Write("e");

            Assert.That(written, Is.EqualTo(new[] { "a", "d (2 more since the last message)", "e" }));
        }
    }
}
