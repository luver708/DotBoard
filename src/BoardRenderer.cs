using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace DotBoard
{
    public sealed class DotGridTileCache : IDisposable
    {
        private Bitmap _tile;
        private int _tileSize;
        private float _cachedZoom = float.NaN;
        private float _cachedCellStep = 14f;

        private void EnsureTile(float zoom)
        {
            if (_tile != null && Math.Abs(_cachedZoom - zoom) < 0.0005f)
                return;

            float step = 28f;
            while (step * zoom < 14f) step *= 2f;
            while (step * zoom > 56f) step /= 2f;

            float rawCell = step * zoom;
            int n = Math.Max(1, (int)Math.Floor(256f / Math.Max(1f, rawCell)));
            int size = Math.Max(1, (int)Math.Round(n * rawCell));
            float exactCell = (float)size / n;
            float r = GeometryHelper.Clamp(1.2f * Math.Min(zoom, 1.35f), 0.75f, 1.7f);
            float d = r * 2f;

            if (_tile != null) _tile.Dispose();
            _tile = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using (var tg = Graphics.FromImage(_tile))
            {
                tg.SmoothingMode = SmoothingMode.AntiAlias;
                tg.Clear(Color.White);
                using (var brush = new SolidBrush(Color.FromArgb(203, 213, 225)))
                {
                    float offset = exactCell * 0.5f;
                    for (int ix = 0; ix < n; ix++)
                    {
                        float cx = ix * exactCell + offset;
                        for (int iy = 0; iy < n; iy++)
                        {
                            float cy = iy * exactCell + offset;
                            tg.FillEllipse(brush, cx - r, cy - r, d, d);
                        }
                    }
                }
            }

            _tileSize = size;
            _cachedZoom = zoom;
            _cachedCellStep = exactCell;
        }

        public void Draw(Graphics g, int width, int height, BoardCamera cam, bool drawGrid)
        {
            if (!drawGrid)
            {
                g.Clear(Color.White);
                return;
            }

            EnsureTile(cam.Zoom);
            if (_tile == null || _tileSize <= 0)
            {
                g.Clear(Color.White);
                return;
            }

            float half = _cachedCellStep * 0.5f;
            double ox = (cam.X - half) % _tileSize;
            double oy = (cam.Y - half) % _tileSize;
            if (ox > 0) ox -= _tileSize;
            if (oy > 0) oy -= _tileSize;

            int startX = (int)Math.Floor(ox);
            int startY = (int)Math.Floor(oy);

            var prevComp = g.CompositingMode;
            g.CompositingMode = CompositingMode.SourceCopy;
            for (int x = startX; x < width; x += _tileSize)
            {
                for (int y = startY; y < height; y += _tileSize)
                {
                    g.DrawImageUnscaled(_tile, x, y);
                }
            }
            g.CompositingMode = prevComp;
        }

        public void Dispose()
        {
            if (_tile != null)
            {
                _tile.Dispose();
                _tile = null;
            }
        }
    }

    public static class BoardRenderer
    {
        public static GraphicsPath CreateRoundedRectPath(float x, float y, float w, float h, float radius)
        {
            var path = new GraphicsPath();
            float r = Math.Min(radius, Math.Min(w / 2f, h / 2f));
            if (r <= 0.5f)
            {
                path.AddRectangle(new RectangleF(x, y, w, h));
                return path;
            }
            float d = r * 2f;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void DrawDotGrid(Graphics g, float width, float height, BoardCamera cam, bool drawGrid)
        {
            g.Clear(Color.White);
            if (!drawGrid) return;

            float step = 28f;
            while (step * cam.Zoom < 14f) step *= 2f;
            while (step * cam.Zoom > 56f) step /= 2f;

            float worldLeft = -cam.X / cam.Zoom;
            float worldTop = -cam.Y / cam.Zoom;
            float worldRight = (width - cam.X) / cam.Zoom;
            float worldBottom = (height - cam.Y) / cam.Zoom;

            float startX = (float)Math.Floor(worldLeft / step) * step;
            float startY = (float)Math.Floor(worldTop / step) * step;
            float r = GeometryHelper.Clamp(1.2f * Math.Min(cam.Zoom, 1.35f), 0.75f, 1.7f);
            float d = r * 2f;

            using (var brush = new SolidBrush(Color.FromArgb(203, 213, 225)))
            {
                for (float wx = startX; wx <= worldRight; wx += step)
                {
                    float sx = wx * cam.Zoom + cam.X;
                    for (float wy = startY; wy <= worldBottom; wy += step)
                    {
                        float sy = wy * cam.Zoom + cam.Y;
                        g.FillEllipse(brush, sx - r, sy - r, d, d);
                    }
                }
            }
        }

        public static void RenderElement(Graphics g, BoardElement el, float zoom, bool dimmedForErase, string editingTextId, bool fastQuality = false, BoardCamera cam = null)
        {
            if (el == null) return;
            if (editingTextId != null && el.Id == editingTextId) return;

            Color baseColor = el.GetParsedColor();
            int alpha = dimmedForErase ? 70 : 255;

            if (el.Type == ElementType.Pen || el.Type == ElementType.Highlighter)
            {
                if (el.Points == null || el.Points.Count == 0) return;
                float strokeW = el.Type == ElementType.Highlighter ? el.StrokeWidth * 4.2f : el.StrokeWidth;
                int finalAlpha = el.Type == ElementType.Highlighter
                    ? (dimmedForErase ? 28 : 88)
                    : alpha;
                Color c = Color.FromArgb(finalAlpha, baseColor);

                if (el.Points.Count == 1)
                {
                    using (var brush = new SolidBrush(c))
                    {
                        float r = strokeW / 2f;
                        g.FillEllipse(brush, el.Points[0].X - r, el.Points[0].Y - r, strokeW, strokeW);
                    }
                    return;
                }

                GraphicsPath cachedPath = el.EnsurePenPath();
                if (cachedPath != null)
                {
                    using (var pen = new Pen(c, strokeW))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPath(pen, cachedPath);
                    }
                }
            }
            else if (el.Type == ElementType.Line || el.Type == ElementType.Arrow)
            {
                Color c = Color.FromArgb(alpha, baseColor);
                using (var pen = new Pen(c, el.StrokeWidth))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLine(pen, el.X1, el.Y1, el.X2, el.Y2);

                    if (el.Type == ElementType.Arrow)
                    {
                        float len = GeometryHelper.Dist(el.X1, el.Y1, el.X2, el.Y2);
                        if (len > 2f)
                        {
                            double angle = Math.Atan2(el.Y2 - el.Y1, el.X2 - el.X1);
                            float headLen = Math.Min(len * 0.45f, Math.Max(12f, el.StrokeWidth * 3.6f));
                            double spread = Math.PI / 6.5;
                            float ax1 = el.X2 - headLen * (float)Math.Cos(angle - spread);
                            float ay1 = el.Y2 - headLen * (float)Math.Sin(angle - spread);
                            float ax2 = el.X2 - headLen * (float)Math.Cos(angle + spread);
                            float ay2 = el.Y2 - headLen * (float)Math.Sin(angle + spread);
                            g.DrawLine(pen, el.X2, el.Y2, ax1, ay1);
                            g.DrawLine(pen, el.X2, el.Y2, ax2, ay2);
                        }
                    }
                }
            }
            else if (el.Type == ElementType.Rect)
            {
                float x = Math.Min(el.X, el.X + el.W);
                float y = Math.Min(el.Y, el.Y + el.H);
                float w = Math.Max(0.5f, Math.Abs(el.W));
                float h = Math.Max(0.5f, Math.Abs(el.H));
                float radius = Math.Min(8f, Math.Min(w * 0.15f, h * 0.15f));

                using (var path = CreateRoundedRectPath(x, y, w, h, radius))
                {
                    if (el.Filled)
                    {
                        using (var fill = new SolidBrush(Color.FromArgb(dimmedForErase ? 14 : 36, baseColor)))
                            g.FillPath(fill, path);
                    }
                    using (var pen = new Pen(Color.FromArgb(alpha, baseColor), el.StrokeWidth))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPath(pen, path);
                    }
                }
            }
            else if (el.Type == ElementType.Ellipse)
            {
                float x = Math.Min(el.X, el.X + el.W);
                float y = Math.Min(el.Y, el.Y + el.H);
                float w = Math.Max(1f, Math.Abs(el.W));
                float h = Math.Max(1f, Math.Abs(el.H));

                if (el.Filled)
                {
                    using (var fill = new SolidBrush(Color.FromArgb(dimmedForErase ? 14 : 36, baseColor)))
                        g.FillEllipse(fill, x, y, w, h);
                }
                using (var pen = new Pen(Color.FromArgb(alpha, baseColor), el.StrokeWidth))
                {
                    g.DrawEllipse(pen, x, y, w, h);
                }
            }
            else if (el.Type == ElementType.Text)
            {
                float fs = (el.FontSize > 0 && !float.IsNaN(el.FontSize) && !float.IsInfinity(el.FontSize))
                    ? GeometryHelper.Clamp(el.FontSize, 6f, 512f)
                    : 20f;
                string txt = GeometryHelper.NormalizeNewlinesToLf(el.Text);
                if (txt.Length == 0) return;

                string[] lines = txt.Split('\n');
                float lh = fs * 1.35f;
                using (var font = GeometryHelper.CreateTextFont(fs, el.FontWeight))
                using (var brush = new SolidBrush(Color.FromArgb(alpha, baseColor)))
                {
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].Length == 0) continue;
                        try
                        {
                            g.DrawString(lines[i], font, brush, el.X + 2f, el.Y + 2f + i * lh, StringFormat.GenericTypographic);
                        }
                        catch { }
                    }
                }
            }
            else if (el.Type == ElementType.Stamp)
            {
                float size = el.StampSize > 0 ? el.StampSize : 38f;
                if (el.IsBadge)
                {
                    float r = size / 2f;
                    using (var bg = new SolidBrush(Color.FromArgb(alpha, baseColor)))
                        g.FillEllipse(bg, el.X - r, el.Y - r, size, size);

                    using (var font = new Font("Segoe UI", size * 0.52f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var fg = new SolidBrush(Color.FromArgb(alpha, Color.White)))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.DrawString(el.Symbol ?? "1", font, fg, new RectangleF(el.X - r, el.Y - r + 0.5f, size, size), sf);
                    }
                }
                else
                {
                    float r = size / 2f;
                    using (var font = new Font("Segoe UI Symbol", size * 0.78f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var fg = new SolidBrush(Color.FromArgb(alpha, baseColor)))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.DrawString(el.Symbol ?? "★", font, fg, new RectangleF(el.X - r, el.Y - r, size, size), sf);
                    }
                }
            }
            else if (el.Type == ElementType.Image)
            {
                Bitmap src = el.EnsureBitmap();
                if (src == null) return;

                float targetW = Math.Abs(el.W) * zoom;
                float targetH = Math.Abs(el.H) * zoom;
                int iw = Math.Max(1, (int)Math.Round(targetW));
                int ih = Math.Max(1, (int)Math.Round(targetH));

                if (!dimmedForErase)
                {
                    // Reuse HighQualityBicubic screen-scaled PArgb cache whenever zoom matches (razor sharp + 250 FPS pan)
                    Bitmap scaled = el.EnsureScaledBitmap(iw, ih, !fastQuality);
                    if (scaled != null && cam != null)
                    {
                        int sx = (int)Math.Round(Math.Min(el.X, el.X + el.W) * cam.Zoom + cam.X);
                        int sy = (int)Math.Round(Math.Min(el.Y, el.Y + el.H) * cam.Zoom + cam.Y);
                        GraphicsState prevState = g.Save();
                        g.ResetTransform();
                        g.DrawImageUnscaled(scaled, sx, sy);
                        g.Restore(prevState);
                    }
                    else
                    {
                        var prevMode = g.InterpolationMode;
                        g.InterpolationMode = fastQuality ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                        g.DrawImage(scaled ?? src, el.X, el.Y, el.W, el.H);
                        g.InterpolationMode = prevMode;
                    }
                }
                else
                {
                    var prevMode = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    var cm = new ColorMatrix { Matrix33 = 0.28f };
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                        g.DrawImage(src,
                            new Rectangle((int)Math.Round(el.X), (int)Math.Round(el.Y), (int)Math.Round(el.W), (int)Math.Round(el.H)),
                            0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                    }
                    g.InterpolationMode = prevMode;
                }

                using (var border = new Pen(Color.FromArgb(24, 0, 0, 0), 1f / zoom))
                {
                    g.DrawRectangle(border, el.X, el.Y, el.W, el.H);
                }
            }
        }

        public static void RenderSelectionOverlay(Graphics g, List<BoardElement> elements, HashSet<string> selectedIds, float zoom)
        {
            if (selectedIds.Count == 0) return;

            if (selectedIds.Count == 1)
            {
                BoardElement single = null;
                for (int i = 0; i < elements.Count; i++)
                {
                    if (selectedIds.Contains(elements[i].Id)) { single = elements[i]; break; }
                }
                if (single != null && (single.Type == ElementType.Line || single.Type == ElementType.Arrow))
                {
                    float r = 5.5f / zoom;
                    using (var fill = new SolidBrush(Color.White))
                    using (var stroke = new Pen(Color.FromArgb(37, 99, 235), 2f / zoom))
                    {
                        g.FillEllipse(fill, single.X1 - r, single.Y1 - r, r * 2f, r * 2f);
                        g.DrawEllipse(stroke, single.X1 - r, single.Y1 - r, r * 2f, r * 2f);
                        g.FillEllipse(fill, single.X2 - r, single.Y2 - r, r * 2f, r * 2f);
                        g.DrawEllipse(stroke, single.X2 - r, single.Y2 - r, r * 2f, r * 2f);
                    }
                    return;
                }
            }

            RectangleF? union = null;
            for (int i = 0; i < elements.Count; i++)
            {
                if (!selectedIds.Contains(elements[i].Id)) continue;
                RectangleF b = GeometryHelper.GetBounds(elements[i], g);
                union = union.HasValue ? RectangleF.Union(union.Value, b) : b;
            }
            if (!union.HasValue) return;

            float pad = 4f / zoom;
            RectangleF padded = RectangleF.FromLTRB(
                union.Value.Left - pad,
                union.Value.Top - pad,
                union.Value.Right + pad,
                union.Value.Bottom + pad
            );

            using (var pen = new Pen(Color.FromArgb(37, 99, 235), 1.5f / zoom))
            using (var fill = new SolidBrush(Color.White))
            {
                g.DrawRectangle(pen, padded.Left, padded.Top, padded.Width, padded.Height);
                float hs = 7f / zoom;
                var handles = GeometryHelper.GetResizeHandles(padded);
                for (int i = 0; i < handles.Count; i++)
                {
                    float hx = handles[i].X - hs / 2f;
                    float hy = handles[i].Y - hs / 2f;
                    g.FillRectangle(fill, hx, hy, hs, hs);
                    g.DrawRectangle(pen, hx, hy, hs, hs);
                }
            }
        }

        public static Bitmap BuildExportBitmap(List<BoardElement> elements, bool withGrid)
        {
            if (elements.Count == 0) return null;

            RectangleF? union = null;
            using (var tmp = new Bitmap(1, 1))
            using (var mg = Graphics.FromImage(tmp))
            {
                for (int i = 0; i < elements.Count; i++)
                {
                    RectangleF b = GeometryHelper.GetBounds(elements[i], mg);
                    if (!b.IsEmpty)
                        union = union.HasValue ? RectangleF.Union(union.Value, b) : b;
                }
            }
            if (!union.HasValue) return null;

            float pad = 48f;
            float width = Math.Max(120f, union.Value.Width + pad * 2f);
            float height = Math.Max(120f, union.Value.Height + pad * 2f);
            float scale = Math.Min(2f, 4096f / Math.Max(width, height));

            int bmpW = Math.Max(1, (int)Math.Round(width * scale));
            int bmpH = Math.Max(1, (int)Math.Round(height * scale));
            var bmp = new Bitmap(bmpW, bmpH, PixelFormat.Format32bppPArgb);

            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(scale, scale);

                var cam = new BoardCamera
                {
                    X = -union.Value.Left + pad,
                    Y = -union.Value.Top + pad,
                    Zoom = 1f
                };
                DrawDotGrid(g, width, height, cam, withGrid);
                g.TranslateTransform(cam.X, cam.Y);

                for (int i = 0; i < elements.Count; i++)
                {
                    RenderElement(g, elements[i], 1f, false, null, false, null);
                }
            }
            return bmp;
        }
    }
}
