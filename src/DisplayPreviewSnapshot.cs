using System;
using System.Collections.Generic;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Web.Script.Serialization;

namespace PinPulse
{
    internal sealed class DisplayPreviewSnapshot
    {
        internal const int Capacity = 1024 * 1024;
        internal readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, string> Templates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal float DpiScale = 1;
        internal int Sequence;

        // The resident process publishes its latest readings in memory, without another API request or a disk file.
        internal static DisplayPreviewSnapshot Read(IntPtr ownerWindow)
        {
            if (ownerWindow == IntPtr.Zero) return null;
            try
            {
                string name = "Local\\PinPulse.DisplayPreview." + ownerWindow.ToInt64();
                using (MemoryMappedFile map = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read))
                using (MemoryMappedViewAccessor view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
                {
                    int sequence = view.ReadInt32(0), length = view.ReadInt32(4);
                    if ((sequence & 1) != 0 || length <= 0 || length > Capacity - 8) return null;
                    byte[] bytes = new byte[length];
                    view.ReadArray(8, bytes, 0, length);
                    System.Threading.Thread.MemoryBarrier();
                    if (view.ReadInt32(0) != sequence) return null;
                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    serializer.MaxJsonLength = Capacity; serializer.RecursionLimit = 32;
                    Dictionary<string, object> json = serializer.DeserializeObject(Encoding.UTF8.GetString(bytes)) as Dictionary<string, object>;
                    if (json == null) return null;
                    DisplayPreviewSnapshot result = new DisplayPreviewSnapshot(); result.Sequence = sequence;
                    CopyFields(json, "values", result.Values);
                    CopyFields(json, "templates", result.Templates);
                    object dpi;
                    if (json.TryGetValue("dpi", out dpi)) result.DpiScale = Math.Max(.5F, Math.Min(4F, Convert.ToSingle(dpi)));
                    return result;
                }
            }
            catch { return null; } // An old/exiting resident process may not offer a snapshot.
        }

        private static void CopyFields(Dictionary<string, object> root, string key, Dictionary<string, string> target)
        {
            object value;
            if (!root.TryGetValue(key, out value)) return;
            Dictionary<string, object> fields = value as Dictionary<string, object>;
            if (fields != null) foreach (KeyValuePair<string, object> pair in fields)
                if (pair.Value is string) target[pair.Key] = (string)pair.Value;
        }
    }
}
