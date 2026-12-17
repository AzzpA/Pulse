using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace LightTask
{
    // Resolve icons on demand for visible rows only. Keep native file access
    // off the UI thread and always release icon handles returned by Windows.
    internal sealed class AppIcons : IDisposable
    {
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        private static extern uint PrivateExtractIcons(string file, int index, int width, int height,
            out IntPtr icon, out uint id, uint count, uint flags);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
        private static extern uint GetDriveType(string path);

        private sealed class Entry
        {
            public long Start;
            public Bitmap Image;
        }
        private readonly Dictionary<int,Entry> known = new Dictionary<int,Entry>();
        private readonly Dictionary<string,Bitmap> cache = new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<TaskRow> queue = new Queue<TaskRow>();
        private readonly TaskGrid owner;
        private readonly int pixels;
        private bool running, disposed;

        public AppIcons(TaskGrid target, int size) { owner = target; pixels = size; }
        public Bitmap Get(TaskRow r)
        {
            if (r.Pid <= 4 || !r.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            Entry found;
            if (known.TryGetValue(r.Pid, out found) && found.Start == r.Start) return found.Image;
            lock (queue)
            {
                if (disposed || queue.Count > 80) return null;
                if (known.Count > 2048) known.Clear();
                known[r.Pid] = new Entry {Start = r.Start};
                queue.Enqueue(r);
                if (!running)
                {
                    running = true;
                    ThreadPool.QueueUserWorkItem(delegate { Work(); });
                }
            }
            return null;
        }

        private Bitmap Extract(string path)
        {
            Bitmap item;
            if (cache.TryGetValue(path, out item)) return item;
            if (cache.Count >= 256 || path.Length < 4 || path[1] != ':' ||
                !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || GetDriveType(path.Substring(0,3)) != 3) return null;
            IntPtr h = IntPtr.Zero;
            try
            {
                uint id;
                if (PrivateExtractIcons(path,0,pixels,pixels,out h,out id,1,0) == 1 && h != IntPtr.Zero)
                {
                    using (Icon icon = Icon.FromHandle(h)) item = icon.ToBitmap();
                }
            }
            finally { if (h != IntPtr.Zero) DestroyIcon(h); }
            cache[path] = item;
            return item;
        }

        private void Work()
        {
            while (true)
            {
                TaskRow row;
                lock (queue)
                {
                    if (disposed || queue.Count == 0) { running = false; if (disposed) Clear(); return; }
                    row = queue.Dequeue();
                }
                try
                {
                    Bitmap image = Extract(ProcessOps.PathOf(row));
                    if (image == null) continue;
                    owner.BeginInvoke((Action)delegate {
                        Entry e;
                        if (!disposed && known.TryGetValue(row.Pid,out e) && e.Start == row.Start)
                        {
                            e.Image = image;
                            owner.IconReady(row);
                        }
                    });
                }
                catch (Exception) { /* Protected, exited or missing icon. Keep fallback. */ }
            }
        }

        private void Clear()
        {
            foreach (var image in cache.Values) if (image != null) image.Dispose();
            cache.Clear();
        }
        public void Dispose()
        {
            lock (queue) { disposed = true; queue.Clear(); if (!running) Clear(); }
        }
    }
}
