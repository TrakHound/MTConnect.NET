// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Diagnostics;

namespace MTConnect
{
    /// <summary>
    /// Exponential backoff for relay attempts that fail while the broker stays connected, so a
    /// broker that is discarding or rejecting messages is not sent the same burst straight away.
    /// </summary>
    internal sealed class RelayRetrySchedule
    {
        private readonly object _lock = new object();
        private readonly TimeSpan _initial;
        private readonly TimeSpan _maximum;
        private readonly Func<TimeSpan> _clock;
        private TimeSpan _due = TimeSpan.Zero;
        private int _failures;


        /// <summary>Creates a schedule that doubles from <paramref name="initial"/> up to <paramref name="maximum"/>.</summary>
        public RelayRetrySchedule(TimeSpan initial, TimeSpan maximum, Func<TimeSpan> clock = null)
        {
            _initial = initial;
            _maximum = maximum;

            if (clock == null)
            {
                var stopwatch = Stopwatch.StartNew();
                clock = () => stopwatch.Elapsed;
            }
            _clock = clock;
        }


        /// <summary>True when an attempt may be made now.</summary>
        public bool IsDue { get { lock (_lock) return _clock() >= _due; } }

        /// <summary>Number of consecutive failures without progress.</summary>
        public int Failures { get { lock (_lock) return _failures; } }


        /// <summary>
        /// Records a failed attempt and returns how long to wait before the next one, or <c>null</c> when
        /// a retry is already scheduled (many publishes of one attempt can fail together).
        /// </summary>
        public TimeSpan? Fail()
        {
            lock (_lock)
            {
                var now = _clock();
                if (now < _due) return null;

                // An old failure says nothing about this one
                if (now - _due > _maximum) _failures = 0;

                var delay = TimeSpan.FromTicks(Math.Min(_maximum.Ticks, _initial.Ticks << Math.Min(_failures, 16)));
                _failures++;
                _due = now + delay;
                return delay;
            }
        }

        /// <summary>Records that something was delivered. A retry that is already scheduled keeps its time.</summary>
        public void Progress() { lock (_lock) _failures = 0; }

        /// <summary>Allows an attempt immediately (a new connection).</summary>
        public void Reset()
        {
            lock (_lock)
            {
                _failures = 0;
                _due = TimeSpan.Zero;
            }
        }
    }
}
