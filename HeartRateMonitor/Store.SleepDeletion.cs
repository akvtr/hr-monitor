namespace HeartRateMonitor
{
    public sealed partial class Store
    {
        // Check the persisted marker in the same statement as deletion. A stale UI
        // selection must never remove an interval still owned by the recorder.
        // The cleanup trigger removes only this interval's management metadata.
        public bool DeleteSleepInterval(long id) =>
            ExecuteChange("DELETE FROM sleep_intervals WHERE id=? AND NOT EXISTS(SELECT 1 FROM sleep_management WHERE sleep_id=? AND ongoing<>0);", id, id) != 0;
    }
}
