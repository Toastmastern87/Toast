using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Toast
{
    public class CSVLog
    {
        private readonly string mFilePath;
        private readonly string[] mColumns;
        private readonly double mInterval;
        private readonly StringBuilder mBuffer = new StringBuilder(8192);
        private readonly bool mEnabled;

        private double mSimTime = 0.0;
        private double mAccumulator = 0.0;
        private bool mHasLoggedRow = false;
        private bool mArityErrorLogged = false;
        private const int FlushBlockRows = 256;

        private int mRowsSinceFlush = 0;
        private bool mStopped = false;

        public string FilePath => mFilePath;
        public bool Enabled => mEnabled;
        public int ColumnCount => mColumns != null ? mColumns.Length : 0;

        private CSVLog(string filepath, string[] columns, double intervalSeconds)
        {
            mFilePath = filepath;
            mColumns = columns;
            mInterval = Math.Max(intervalSeconds, 0.0);
            mEnabled = filepath != null;
        }

        public void Log(float ts, params double[] values)
        {
            if (!mEnabled || mStopped || ts <= 0.0f)
                return;

            mSimTime += ts;
            mAccumulator += ts;

            if (values == null || values.Length != ColumnCount)
            {
                if (!mArityErrorLogged)
                {
                    Toast.Console.LogError("[CSVLog] '{0}' expects {1} values but got {2}, rows skipped.", mFilePath, ColumnCount, values == null ? 0 : values.Length);

                    mArityErrorLogged = true;
                }

                return;
            }

            if (mHasLoggedRow && mAccumulator < mInterval)
                return;

            mAccumulator = 0.0;
            mHasLoggedRow = true;

            mBuffer.Append(mSimTime.ToString("0.####", CultureInfo.InvariantCulture));

            for (int i = 0; i < values.Length; ++i)
            {
                mBuffer.Append(',');
                mBuffer.Append(values[i].ToString("0.######", CultureInfo.InvariantCulture));
            }
                     
            mBuffer.Append('\n');

            if (++mRowsSinceFlush >= FlushBlockRows)
                Flush();

            return;
        }

        public void Flush() 
        {
            if (!mEnabled || mBuffer.Length == 0)
                return;

            try
            {
                File.AppendAllText(mFilePath, mBuffer.ToString());
            }
            catch (Exception e)
            {
                Toast.Console.LogError("[CSVLog] '{0}' write failed, logging stopped: {1}", mFilePath, e.Message);

                mBuffer.Clear();
                mRowsSinceFlush = 0;
                mStopped = true;

                return;
            }

            mBuffer.Clear();
            mRowsSinceFlush = 0;
        }

        public void Stop() 
        {
            if (!mEnabled || mStopped)
                return;

            Flush();

            if (mStopped)
                return;

            mStopped = true;

            Toast.Console.LogInfo("[CSVLog] '{0}' stopped at T+{1}s", mFilePath, mSimTime.ToString("0.##", CultureInfo.InvariantCulture));
        }

        public static CSVLog Start(string name, double intervalSeconds, params string[] columns)
        {
            if (string.IsNullOrEmpty(name))
            {
                Toast.Console.LogError("[CSVLog] Start called without a name, logging disabled.");
                return new CSVLog(null, null, 0.0);
            }

            if (columns == null || columns.Length == 0)
            {
                Console.LogError("[CSVLog] '{0}' started without columns, logging disabled.", name);
                return new CSVLog(null, null, 0.0);
            }

            for (int i = 0; i < columns.Length; i++)
            {
                if (string.IsNullOrEmpty(columns[i]) || columns[i].IndexOf(',') >= 0)
                {
                    Console.LogError("[CSVLog] '{0}' column {1} is empty or contains a comma ('{2}'), logging disabled.", name, i, columns[i]);
                    return new CSVLog(null, null, 0.0);
                }
            }

            string filePath = ResolveLogPath(name);

            if (filePath == null)
            {
                Console.LogError("[CSVLog] '{0}' found no free file name in 'logs', logging disabled.", name);
                return new CSVLog(null, null, 0.0);
            }

            try
            {
                File.WriteAllText(filePath, "Time," + string.Join(",", columns) + "\n");
            }
            catch (Exception e)
            {
                Console.LogError("[CSVLog] '{0}' could not create '{1}': {2}", name, filePath, e.Message);
                return new CSVLog(null, null, 0.0);
            }

            Console.LogInfo("[CSVLog] '{0}' logging to '{1}'", name, Path.GetFullPath(filePath));

            return new CSVLog(filePath, columns, intervalSeconds);
        }

        private static string ResolveLogPath(string name)
        {
            const string directory = "logs";

            Directory.CreateDirectory(directory);

            for (int n = 0; n < 10000; n++)
            {
                string candidate = Path.Combine(directory, string.Format("{0}_{1}.csv", name, n));

                if (!File.Exists(candidate))
                    return candidate;
            }

            return null;
        }
    }
}
