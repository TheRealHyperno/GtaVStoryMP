using System;
using System.IO;
using System.Text;

namespace GtaMp.Client
{
    /// <summary>
    /// Tiny thread-safe append-only logger next to the script DLL. ScriptHookVDotNet does
    /// not expose a useful console, so this is the main diagnostic channel for users.
    /// </summary>
    public sealed class FileLogger
    {
        private const long MaxLogBytes = 1024 * 1024;
        private readonly object _gate = new object();
        private readonly string _path;

        public FileLogger(string path)
        {
            _path = path;
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes)
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Logging must never take the script down.
            }
        }

        public void Log(string message)
        {
            try
            {
                lock (_gate)
                {
                    File.AppendAllText(
                        _path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine,
                        Encoding.UTF8);
                }
            }
            catch
            {
                // Ignore I/O failures (read-only folder, antivirus lock, etc.).
            }
        }
    }
}
