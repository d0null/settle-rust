using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SettleRust
{
    internal static class NativeRust
    {
        [DllImport("libsettle.so")] private static extern int settle_init();
        [DllImport("libsettle.so")] private static extern int settle_rss_mb_x10();
        [DllImport("libsettle.so")] private static extern int settle_ve_clock(
            byte[] clkBuf, int clkCap, byte[] dateBuf, int dateCap, byte[] shortBuf, int shortCap);
        [DllImport("libsettle.so")] private static extern int settle_iso_day_es(
            byte[] isoUtf8, byte[] outBuf, int outCap);

        public static bool Ready { get; private set; }

        public static void Init()
        {
            try { Ready = settle_init() == 1; } catch { Ready = false; }
        }

        public static float RssMb()
        {
            if (!Ready) return 0f;
            try { return settle_rss_mb_x10() / 10.0f; } catch { return 0f; }
        }

        public static (string Clock, string DateLong, string DateShort) VeClock()
        {
            if (Ready)
            {
                try
                {
                    var cb = new byte[48];
                    var db = new byte[96];
                    var sb = new byte[48];
                    settle_ve_clock(cb, cb.Length, db, db.Length, sb, sb.Length);
                    return (ReadC(cb), ReadC(db), ReadC(sb));
                }
                catch { }
            }
            var ve = DateTime.UtcNow.AddHours(-4);
            return (ve.ToString("h:mm tt"), ve.ToString("dddd, d MMMM"), ve.ToString("ddd d MMM"));
        }

        public static string IsoDayEs(string iso)
        {
            if (Ready && !string.IsNullOrEmpty(iso))
            {
                try
                {
                    var src = Encoding.UTF8.GetBytes(iso + "\0");
                    var dst = new byte[16];
                    if (settle_iso_day_es(src, dst, dst.Length) > 0) return ReadC(dst);
                }
                catch { }
            }
            return iso.Length >= 10 ? iso.Substring(5, 5) : iso;
        }

        private static string ReadC(byte[] buf)
        {
            int n = Array.IndexOf(buf, (byte)0);
            if (n < 0) n = buf.Length;
            return Encoding.UTF8.GetString(buf, 0, n);
        }
    }
}
