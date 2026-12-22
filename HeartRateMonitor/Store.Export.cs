using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace HeartRateMonitor
{
    public sealed partial class Store
    {
        private static string Csv(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
        public long Export(string path, long from, long to)
        {
            string destination = Path.GetFullPath(path);
            foreach (string suffix in new[] { "", "-wal", "-shm", "-journal" })
                if (string.Equals(destination, databasePath + suffix, StringComparison.OrdinalIgnoreCase))
                    throw Words.Error(message => new IOException(message), "データベースと同じ場所にはCSVを書き出せません。別のファイルを選択してください。", "Cannot export CSV over database files. Choose another file.");
            long count = 0;
            AtomicFile.Write(destination, stream => count = WriteCsv(stream, from, to));
            return count;
        }
        private long WriteCsv(Stream stream, long from, long to)
        {
            lock (gate) {
                using (var s = new Statement(this, "SELECT " + ReadingColumns + " FROM readings WHERE utc_ms>=? AND utc_ms<? ORDER BY utc_ms,id;", from, to))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(true), 1024, true)) {
                    long count = 0;
                    // The Windows time zone can change during a long export; one file must not mix two zones.
                    var zone = TimeZoneInfo.Local;
                    writer.WriteLine("utc_time,local_time,bpm,contact,rr_ms,energy_kj,device,session");
                    while (s.Read()) {
                        var reading = Row(s);
                        writer.WriteLine(string.Join(",",
                            Csv(DateTimeOffset.FromUnixTimeMilliseconds(reading.UnixMs).ToString("O", CultureInfo.InvariantCulture)),
                            Csv(reading.TimeIn(zone)),
                            reading.Bpm.ToString(CultureInfo.InvariantCulture),
                            reading.Contact.HasValue ? (reading.Contact.Value ? "1" : "0") : "",
                            Csv(reading.Rr),
                            reading.Energy?.ToString(CultureInfo.InvariantCulture) ?? "",
                            Csv(reading.Device),
                            Csv(reading.Session)));
                        count++;
                    }
                    return count;
                }
            }
        }
    }
}
