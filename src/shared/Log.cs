using System;
using System.IO;
using System.Text;

namespace Rayline
{
    /// What happened, for somebody who looks for a mistake. Never an address, a name of a site, a
    /// code or anything of a profile.
    static class Log
    {
        static readonly object gate = new object();
        static string file;
        public static void Open(string path)
        {
            file = path;
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                {
                    File.Delete(path + ".old");
                    File.Move(path, path + ".old");
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        public static void Note(string text)
        {
            if (file == null) return;
            lock (gate)
                try { File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine, Encoding.UTF8); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
    }
}
