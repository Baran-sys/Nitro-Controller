using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Windows.Forms;

namespace NitroController.Overlay
{
    public class OSDNativeForm : NativeWindow, IDisposable
    {
        private bool _disposed = false;
        private byte _alpha = 250;
        protected Size _size = new Size(350, 50);
        protected Point _location = new Point(50, 50);
        private readonly object _paintLock = new();
        private Bitmap? _cachedBitmap;
        private Size _cachedBitmapSize;

        protected virtual void PerformPaint(PaintEventArgs e)
        {
        }

        protected internal void Invalidate()
        {
            UpdateLayeredWindow();
        }

        private Bitmap EnsureBackBuffer(Size size)
        {
            if (_cachedBitmap is not null && _cachedBitmapSize == size)
                return _cachedBitmap;
            _cachedBitmap?.Dispose();
            _cachedBitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            _cachedBitmapSize = size;
            return _cachedBitmap;
        }

        private void UpdateLayeredWindow()
        {
            if (Handle == IntPtr.Zero) return;
            lock (_paintLock)
            {
                if (Handle == IntPtr.Zero || Size.Width <= 0 || Size.Height <= 0) return;
                Size paintSize = Size;
                Bitmap bitmap1 = EnsureBackBuffer(paintSize);
                using (Graphics graphics1 = Graphics.FromImage(bitmap1))
                {
                    graphics1.Clear(Color.Transparent);
                    PerformPaint(new PaintEventArgs(graphics1, new Rectangle(0, 0, paintSize.Width, paintSize.Height)));
                }

                // If PerformPaint dynamically resized the overlay (e.g. FPS column appeared), re-render at the new size
                // immediately so the frame is never clipped for a full tick.
                if (Size != paintSize && Size.Width > 0 && Size.Height > 0)
                {
                    paintSize = Size;
                    bitmap1 = EnsureBackBuffer(paintSize);
                    using Graphics graphics2 = Graphics.FromImage(bitmap1);
                    graphics2.Clear(Color.Transparent);
                    PerformPaint(new PaintEventArgs(graphics2, new Rectangle(0, 0, paintSize.Width, paintSize.Height)));
                }

                IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
                IntPtr memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
                IntPtr bitmapHandle = IntPtr.Zero;
                IntPtr previousBitmap = IntPtr.Zero;
                try
                {
                    // Throws when the process runs out of GDI handles.
                    bitmapHandle = bitmap1.GetHbitmap(Color.FromArgb(0));
                    previousBitmap = NativeMethods.SelectObject(memoryDc, bitmapHandle);

                    var size1 = new NativeMethods.SIZE { cx = paintSize.Width, cy = paintSize.Height };
                    var point1 = new NativeMethods.POINT { x = Location.X, y = Location.Y };
                    var point2 = new NativeMethods.POINT { x = 0, y = 0 };

                    var blendfunction1 = new NativeMethods.BLENDFUNCTION
                    {
                        BlendOp = 0,
                        BlendFlags = 0,
                        SourceConstantAlpha = _alpha,
                        AlphaFormat = 1
                    };

                    NativeMethods.UpdateLayeredWindow(Handle, screenDc, ref point1, ref size1, memoryDc, ref point2, 0, ref blendfunction1, 2); // 2 = ULW_ALPHA
                }
                finally
                {
                    if (previousBitmap != IntPtr.Zero) NativeMethods.SelectObject(memoryDc, previousBitmap);
                    if (bitmapHandle != IntPtr.Zero) NativeMethods.DeleteObject(bitmapHandle);
                    if (memoryDc != IntPtr.Zero) NativeMethods.DeleteDC(memoryDc);
                    if (screenDc != IntPtr.Zero) _ = NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }

        public virtual void Show()
        {
            if (Handle == IntPtr.Zero) // if handle is zero, create the window
                CreateWindowOnly();
            NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
        }

        public virtual void Hide()
        {
            if (Handle == IntPtr.Zero)
                return;
            NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE);
        }

        public virtual void Close()
        {
            Hide();
            Dispose();
        }

        private void CreateWindowOnly()
        {
            CreateParams params1 = new CreateParams();
            params1.Caption = "FloatingNativeWindow";
            int nX = _location.X;
            int nY = _location.Y;
            Screen screen1 = Screen.FromHandle(Handle);
            if (nX + _size.Width > screen1.Bounds.Width)
            {
                nX = screen1.Bounds.Width - _size.Width;
            }
            if (nY + _size.Height > screen1.Bounds.Height)
            {
                nY = screen1.Bounds.Height - _size.Height;
            }
            _location = new Point(nX, nY);
            params1.X = nX;
            params1.Y = nY;
            params1.Height = _size.Height;
            params1.Width = _size.Width;
            params1.Parent = IntPtr.Zero;

            params1.Style = unchecked((int)NativeMethods.WS_POPUP);
            params1.ExStyle = NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT;
            
            CreateHandle(params1);
            UpdateLayeredWindow();
        }

        public void SetBounds(int x, int y, int width, int height)
        {
            _location = new Point(x, y);
            _size = new Size(width, height);
            if (Handle != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(Handle, IntPtr.Zero, x, y, width, height, 0x0014); // SWP_NOZORDER (4) | SWP_NOACTIVATE (16)
                UpdateLayeredWindow();
            }
        }

        protected virtual void SetBoundsCore(int x, int y, int width, int height)
        {
            if (X != x || Y != y || Width != width || Height != height)
            {
                if (Handle != IntPtr.Zero)
                {
                    int num1 = 0x0014; // SWP_NOZORDER (4) | SWP_NOACTIVATE (16)
                    if (X == x && Y == y)
                    {
                        num1 |= 2; // SWP_NOMOVE
                    }
                    if (Width == width && Height == height)
                    {
                        num1 |= 1; // SWP_NOSIZE
                    }
                    NativeMethods.SetWindowPos(Handle, IntPtr.Zero, x, y, width, height, (uint)num1);
                }
                _location = new Point(x, y);
                _size = new Size(width, height);
            }
        }

        #region Properties
        public virtual Point Location
        {
            get { return _location; }
            set
            {
                if (Handle != IntPtr.Zero)
                {
                    SetBoundsCore(value.X, value.Y, _size.Width, _size.Height);
                    UpdateLayeredWindow();
                }
                else
                {
                    _location = value;
                }
            }
        }

        public virtual Size Size
        {
            get { return _size; }
            set
            {
                if (Handle != IntPtr.Zero)
                {
                    SetBoundsCore(_location.X, _location.Y, value.Width, value.Height);
                    UpdateLayeredWindow();
                }
                else
                {
                    _size = value;
                }
            }
        }

        public int Height
        {
            get { return _size.Height; }
            set
            {
                _size = new Size(_size.Width, value);
            }
        }

        public int Width
        {
            get { return _size.Width; }
            set
            {
                _size = new Size(value, _size.Height);
            }
        }

        public int X
        {
            get { return _location.X; }
            set
            {
                Location = new Point(value, Location.Y);
            }
        }

        public int Y
        {
            get { return _location.Y; }
            set
            {
                Location = new Point(Location.X, value);
            }
        }

        public Rectangle Bound
        {
            get
            {
                return new Rectangle(new Point(0, 0), _size);
            }
        }

        public byte Alpha
        {
            get { return _alpha; }
            set
            {
                if (_alpha == value) return;
                _alpha = value;
                UpdateLayeredWindow();
            }
        }
        #endregion

        #region IDisposable Members
        public bool IsDisposed => _disposed;

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                lock (_paintLock)
                {
                    _cachedBitmap?.Dispose();
                    _cachedBitmap = null;
                    _cachedBitmapSize = Size.Empty;
                }
                DestroyHandle();
                _disposed = true;
            }
        }
        #endregion
    }
}
