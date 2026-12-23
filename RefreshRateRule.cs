using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace MHelper
{
    /// <summary>
    /// Battery / plugged-in refresh rate of the built-in screen. A charger that changes during sleep is noticed while the
    /// screen is still off, and Windows then has no active built-in panel to set: one try was lost for good and the screen
    /// woke up at the old rate. A request stays open here until the panel is on and has kept the rate. What to set is asked
    /// again at every try, so a newer charger state or changed settings always win.
    /// </summary>
    internal sealed class RefreshRateRule : IDisposable
    {
        internal struct Outcome { public bool Ok, Changed; public string Text; }

        private const int MaxTries = 30;      // then it waits for the next wake-up, screen-on or display change
        private const int MaxChanges = 2;     // set, and once more if it did not stay; then something else wants its own rate
        private readonly int _retryMs, _settleMs;
        private readonly Func<int?> _wantedHz;          // for the power source right now; 0 = leave the rate alone, null = not known yet
        private readonly Func<int, Outcome> _set;
        private readonly object _gate = new object();
        private bool _pending, _fresh, _running, _disposed, _screenOn = true;   // _fresh: asked again since the last try began
        private Action<string> _done;

        public RefreshRateRule(Func<int?> wantedHz, Func<int, Outcome> set, int retryMs = 2000, int settleMs = 3000)
        {
            _wantedHz = wantedHz; _set = set; _retryMs = retryMs; _settleMs = settleMs;
        }

        public bool Pending { get { lock (_gate) return _pending; } }

        /// <summary>The power source changed: bring the panel to its rate. done gets the rate ("60 Hz"), or null when the
        /// first try with the screen on did not work or there is nothing to set.</summary>
        public void Request(Action<string> done)
        {
            lock (_gate)
            {
                if (_disposed) return;
                _pending = _fresh = true;
                if (done != null) _done = done;
                Note(_screenOn ? "asked for" : "asked for, screen off: waiting");
                StartLocked();
                Monitor.PulseAll(_gate);
            }
        }

        /// <summary>A wake-up or a display change: go on with a request that is still open. Nothing open = nothing happens.</summary>
        public void Nudge() { lock (_gate) if (_pending) StartLocked(); }

        public void SetScreenOn(bool on)
        {
            lock (_gate)
            {
                _screenOn = on;
                if (on && _pending) StartLocked();
                Monitor.PulseAll(_gate);
            }
        }

        public void Dispose() { lock (_gate) { _disposed = true; _pending = false; _done = null; Monitor.PulseAll(_gate); } }

        private void StartLocked()
        {
            if (_running || _disposed || !_screenOn) return;
            _running = true;
            ThreadPool.QueueUserWorkItem(delegate { Run(); });
        }

        private void Run()
        {
            int tries = 0, changes = 0;
            while (true)
            {
                lock (_gate)
                {
                    if (_fresh) { tries = changes = 0; _fresh = false; }
                    if (_disposed || !_pending || !_screenOn || tries >= MaxTries) { _running = false; return; }
                }
                tries++;
                int? hz = null;
                Outcome o = new Outcome();
                try
                {
                    hz = _wantedHz();
                    if (hz.HasValue && hz != 0) o = _set(hz.Value);
                }
                catch { }
                if (o.Changed) changes++;
                Action<string> done;
                lock (_gate)
                {
                    done = _done;
                    _done = null;
                    // Set just now: looked at once more, because Windows can put its own rate back right after a wake-up.
                    bool settled = hz == 0 || (o.Ok && !o.Changed) || changes >= MaxChanges;
                    if (settled && !_fresh) _pending = false;   // a newer request gets its own try
                    if (settled || o.Changed || tries == 1 || tries == MaxTries)
                        Note(string.Format(CultureInfo.InvariantCulture, "try {0}: {1}{2}", tries, hz == null ? "power source not known yet" : hz == 0 ? "nothing to set" : o.Text ?? "failed", settled ? " (done)" : ""));
                }
                if (done != null) { try { done(o.Ok ? o.Text : null); } catch { } }
                lock (_gate)
                {
                    if (_pending && !_fresh && !_disposed && _screenOn) Monitor.Wait(_gate, o.Changed ? _settleMs : _retryMs);
                }
            }
        }

        // ---- for the hardware report ----

        private static readonly Queue<string> _log = new Queue<string>();

        internal static void Note(string text)
        {
            lock (_log)
            {
                _log.Enqueue(DateTime.Now.ToString("MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + text);
                while (_log.Count > 24) _log.Dequeue();
            }
        }

        internal static string[] Log() { lock (_log) return _log.ToArray(); }
    }
}
