// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Diagnostics;

namespace MTConnect
{
    /// <summary>
    /// Writes at most one message per interval and counts the rest, so a disconnect that fails
    /// thousands of publishes is reported without flooding the log.
    /// </summary>
    internal sealed class ThrottledLog
    {
        private readonly object _lock = new object();
        private readonly Action<string> _write;
        private readonly TimeSpan _interval;
        private readonly Func<TimeSpan> _clock;
        private TimeSpan? _last;
        private int _suppressed;


        /// <summary>Creates a log that forwards to <paramref name="write"/> at most once per <paramref name="interval"/>.</summary>
        public ThrottledLog(Action<string> write, TimeSpan interval, Func<TimeSpan> clock = null)
        {
            _write = write;
            _interval = interval;

            if (clock == null)
            {
                var stopwatch = Stopwatch.StartNew();
                clock = () => stopwatch.Elapsed;
            }
            _clock = clock;
        }


        /// <summary>Writes <paramref name="message"/>, or counts it when a message was written recently.</summary>
        public void Write(string message)
        {
            int suppressed;
            lock (_lock)
            {
                var now = _clock();
                if (_last.HasValue && now - _last.Value < _interval)
                {
                    _suppressed++;
                    return;
                }

                _last = now;
                suppressed = _suppressed;
                _suppressed = 0;
            }

            _write(suppressed > 0 ? $"{message} ({suppressed} more since the last message)" : message);
        }
    }
}
