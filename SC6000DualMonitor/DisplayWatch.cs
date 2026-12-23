namespace SC6000DualMonitor
{
    // One instance per camera. The clock is monotonic and supplied by the UI timer.
    internal sealed class DisplayWatch
    {
        public enum Decision { None, Reload, Confirmed }
        private long _behindSince = -1, _nextAttempt;
        private uint _rendered, _attemptFrame;
        private int _attempts;
        private bool _waiting;

        public void Reset()
        {
            _rendered = _attemptFrame = 0;
            _behindSince = -1;
            _nextAttempt = _attempts = 0;
            _waiting = false;
        }

        public void ReloadStarted(long now, uint frame)
        {
            _attemptFrame = frame;
            _rendered = 0;
            _waiting = true;
            _behindSince = -1;
            _nextAttempt = now + (++_attempts == 1 ? 15000 : 60000);
        }

        public Decision Observe(long now, uint completed, uint rendered, bool blocked)
        {
            if (blocked || completed == 0)
            {
                _behindSince = -1;
                return Decision.None;
            }
            // The UI can be a frame behind at 10 fps. Progress, not exact
            // equality on every timer tick, determines whether the view is stuck.
            if (rendered != 0 && rendered != _rendered)
            {
                _rendered = rendered;
                _behindSince = -1;
                if (_waiting && unchecked((int)(rendered - _attemptFrame)) > 0)
                {
                    _waiting = false;
                    _attempts = 0;
                    return Decision.Confirmed;
                }
            }
            if ((rendered != 0 && unchecked((int)(completed - rendered)) <= 0) ||
                (_waiting && completed == _attemptFrame))
            {
                _behindSince = -1;
                return Decision.None;
            }
            if (_behindSince < 0) _behindSince = now;
            if (now - _behindSince < 3000 || now < _nextAttempt) return Decision.None;
            ReloadStarted(now, completed);
            return Decision.Reload;
        }
    }
}
