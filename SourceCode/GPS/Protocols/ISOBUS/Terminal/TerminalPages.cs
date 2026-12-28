using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AgOpenGPS.Protocols.ISOBUS.Terminal
{
    /// <summary>
    /// The pages that implements asked the terminal to keep, so that they need not come over the bus again:
    /// FOLDER\NAME\LABEL.iop, the implement's NAME and the label of the version in hex.
    /// </summary>
    public sealed class TerminalPages
    {
        private readonly string root;

        public TerminalPages(string folder)
        {
            root = folder;
        }

        private string Folder(ulong name) => Path.Combine(root, name.ToString("X16"));
        private string PathOf(ulong name, byte[] label) => Path.Combine(Folder(name), Hex(label) + ".iop");
        private static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "");

        /// <summary>A whole version, or with append the next part of one.</summary>
        public void Save(ulong name, byte[] label, byte[] data, bool append)
        {
            Directory.CreateDirectory(Folder(name));
            try
            {
                using (var file = new FileStream(PathOf(name, label), append ? FileMode.Append : FileMode.Create, FileAccess.Write))
                {
                    file.Write(data, 0, data.Length);
                    file.Flush(true);       // it stays also when the tractor is switched off now
                }
            }
            catch (Exception)
            {
                // Half a version is none.
                try { File.Delete(PathOf(name, label)); } catch (Exception) { }
                throw;
            }
        }

        public byte[] Load(ulong name, byte[] label)
        {
            string path = PathOf(name, label);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        /// <summary>The labels kept for this implement that are this many bytes long.</summary>
        public List<byte[]> List(ulong name, int labelLength)
        {
            if (!Directory.Exists(Folder(name))) return new List<byte[]>();
            return Directory.GetFiles(Folder(name), "*.iop")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(hex => hex.Length == labelLength * 2 && hex.All(Uri.IsHexDigit))
                .Select(hex => Enumerable.Range(0, labelLength).Select(i => Convert.ToByte(hex.Substring(2 * i, 2), 16)).ToArray())
                .ToList();
        }

        /// <summary>One version, or with no label every version whose label is this long.</summary>
        public void Remove(ulong name, byte[] label, int labelLength)
        {
            foreach (byte[] one in label != null ? new List<byte[]> { label } : List(name, labelLength))
                if (File.Exists(PathOf(name, one))) File.Delete(PathOf(name, one));
        }
    }
}
