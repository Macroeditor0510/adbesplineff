using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AdbBluestacks.Esp
{
    public sealed class OverlayForm : Form
    {
        Bitmap _bmp;
        Graphics _g;
        Rectangle _last = new Rectangle(0, 0, 1, 1);
        readonly Timer _timer;
        public Action<Graphics, int, int> Render;

        public Graphics Frame { get { return _g; } }

        public OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(0, 0, 1, 1);
            _timer = new Timer();
            _timer.Interval = 16;
            _timer.Tick += OnTick;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT
                            | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public void BeginFrame(int w, int h)
        {
            w = Math.Max(1, w);
            h = Math.Max(1, h);
            if (_bmp == null || _bmp.Width != w || _bmp.Height != h)
            {
                if (_g != null) { _g.Dispose(); _g = null; }
                if (_bmp != null) { _bmp.Dispose(); _bmp = null; }
                _bmp = new Bitmap(w, h);
                _g = Graphics.FromImage(_bmp);
                _g.SmoothingMode = SmoothingMode.AntiAlias;
                _g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                _g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            }
            _g.Clear(Color.Transparent);
        }

        public void Push(Rectangle r)
        {
            if (_bmp == null || !IsHandleCreated) return;
            if (_bmp.Width > 1 || _bmp.Height > 1) _last = r;

            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, r.Left, r.Top, _bmp.Width, _bmp.Height,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

            IntPtr hb = _bmp.GetHbitmap(Color.FromArgb(0));
            try
            {
                POINT dst = new POINT(); dst.X = r.Left; dst.Y = r.Top;
                SIZE size = new SIZE(); size.cx = _bmp.Width; size.cy = _bmp.Height;
                POINT src = new POINT();
                BLENDFUNCTION bf = new BLENDFUNCTION();
                bf.BlendOp = Native.AC_SRC_OVER;
                bf.AlphaFormat = Native.AC_SRC_ALPHA;
                bf.SourceConstantAlpha = 255;
                Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, hb, ref src, 0, ref bf, Native.ULW_ALPHA);
            }
            finally { Native.DeleteObject(hb); }
        }

        void OnTick(object s, EventArgs e)
        {
            if (Render == null || _g == null) return;
            Render(_g, _bmp.Width, _bmp.Height);
        }

        public void Start() { _timer.Start(); }
        public void Stop() { _timer.Stop(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Tick -= OnTick;
                _timer.Dispose();
                if (_g != null) { _g.Dispose(); _g = null; }
                if (_bmp != null) { _bmp.Dispose(); _bmp = null; }
            }
            base.Dispose(disposing);
        }
    }
}