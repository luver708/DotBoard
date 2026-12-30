using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Web.Script.Serialization;

namespace DotBoard
{
    public enum ToolType
    {
        Select,
        Hand,
        Pen,
        Highlighter,
        Line,
        Arrow,
        Ellipse,
        Rect,
        Text,
        Stamp,
        Eraser
    }

    public enum ElementType
    {
        Pen,
        Highlighter,
        Line,
        Arrow,
        Rect,
        Ellipse,
        Text,
        Stamp,
        Image
    }

    public class PointFData
    {
        public float X { get; set; }
        public float Y { get; set; }

        public PointFData() { }
        public PointFData(float x, float y)
        {
            X = x;
            Y = y;
        }
    }

    public class BoardElement
    {
        public string Id { get; set; }
        public ElementType Type { get; set; }
        public string ColorHex { get; set; }
        public float StrokeWidth { get; set; }
        public bool Filled { get; set; }

        // Pen / Highlighter
        public List<PointFData> Points { get; set; }

        // Line / Arrow
        public float X1 { get; set; }
        public float Y1 { get; set; }
        public float X2 { get; set; }
        public float Y2 { get; set; }

        // Rect / Ellipse / Image / Text / Stamp
        public float X { get; set; }
        public float Y { get; set; }
        public float W { get; set; }
        public float H { get; set; }

        // Text
        public string Text { get; set; }
        public float FontSize { get; set; }
        public int FontWeight { get; set; } // -1 = Light, 0 = Regular, 1 = Bold

        // Stamp
        public string Symbol { get; set; }
        public bool IsBadge { get; set; }
        public float StampSize { get; set; }

        // Image
        public string ImageBase64 { get; set; }

        // Transient render caches (never serialized)
        [ScriptIgnore]
        public Bitmap CachedBitmap { get; set; }

        [ScriptIgnore]
        public Bitmap CachedScaledBitmap { get; set; }

        [ScriptIgnore]
        public int CachedScaledW { get; set; }

        [ScriptIgnore]
        public int CachedScaledH { get; set; }

        [ScriptIgnore]
        public GraphicsPath CachedPenPath { get; set; }

        [ScriptIgnore]
        public int CachedPenPointCount { get; set; }

        [ScriptIgnore]
        public RectangleF CachedBounds { get; set; }

        [ScriptIgnore]
        public bool BoundsValid { get; set; }

        [ScriptIgnore]
        public int CachedBoundsPointCount { get; set; }

        [ScriptIgnore]
        private string _cachedColorHex;

        [ScriptIgnore]
        private Color _cachedColor;

        public BoardElement()
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 12);
            ColorHex = "#18181B";
            StrokeWidth = 4f;
            FontSize = 20f;
            StampSize = 38f;
            Points = new List<PointFData>();
            CachedPenPointCount = -1;
            CachedBoundsPointCount = -1;
        }

        public BoardElement Clone()
        {
            var copy = new BoardElement
            {
                Id = this.Id,
                Type = this.Type,
                ColorHex = this.ColorHex,
                StrokeWidth = this.StrokeWidth,
                Filled = this.Filled,
                X1 = this.X1,
                Y1 = this.Y1,
                X2 = this.X2,
                Y2 = this.Y2,
                X = this.X,
                Y = this.Y,
                W = this.W,
                H = this.H,
                Text = this.Text,
                FontSize = this.FontSize,
                FontWeight = this.FontWeight,
                Symbol = this.Symbol,
                IsBadge = this.IsBadge,
                StampSize = this.StampSize,
                ImageBase64 = this.ImageBase64,
                CachedBitmap = this.CachedBitmap // Immutable after decode, safe to share
            };
            if (this.Points != null)
            {
                copy.Points = new List<PointFData>(this.Points.Count);
                for (int i = 0; i < this.Points.Count; i++)
                {
                    copy.Points.Add(new PointFData(this.Points[i].X, this.Points[i].Y));
                }
            }
            return copy;
        }

        public void InvalidateGeometry()
        {
            BoundsValid = false;
            CachedBoundsPointCount = -1;
            if (CachedPenPath != null)
            {
                CachedPenPath.Dispose();
                CachedPenPath = null;
            }
            CachedPenPointCount = -1;
        }

        public void InvalidateScaledImage()
        {
            if (CachedScaledBitmap != null)
            {
                CachedScaledBitmap.Dispose();
                CachedScaledBitmap = null;
            }
            CachedScaledW = 0;
            CachedScaledH = 0;
        }

        public void DisposeTransientCaches()
        {
            InvalidateGeometry();
            InvalidateScaledImage();
        }

        public Color GetParsedColor()
        {
            string hex = ColorHex ?? "#18181B";
            if (_cachedColorHex != hex)
            {
                _cachedColorHex = hex;
                _cachedColor = GeometryHelper.ParseHex(hex);
            }
            return _cachedColor;
        }

        public GraphicsPath EnsurePenPath()
        {
            if (Points == null || Points.Count < 2) return null;
            if (CachedPenPath != null && CachedPenPointCount == Points.Count)
                return CachedPenPath;

            if (CachedPenPath != null)
            {
                CachedPenPath.Dispose();
                CachedPenPath = null;
            }

            var path = new GraphicsPath();
            if (Points.Count == 2)
            {
                path.AddLine(Points[0].X, Points[0].Y, Points[1].X, Points[1].Y);
            }
            else
            {
                var pts = new PointF[Points.Count];
                for (int i = 0; i < Points.Count; i++)
                    pts[i] = new PointF(Points[i].X, Points[i].Y);
                path.AddCurve(pts, 0.45f);
            }
            CachedPenPath = path;
            CachedPenPointCount = Points.Count;
            return path;
        }

        public Bitmap EnsureBitmap()
        {
            if (CachedBitmap != null) return CachedBitmap;
            if (string.IsNullOrEmpty(ImageBase64)) return null;
            try
            {
                byte[] bytes = Convert.FromBase64String(ImageBase64);
                using (var ms = new MemoryStream(bytes))
                using (var raw = new Bitmap(ms))
                {
                    if (raw.Width <= 0 || raw.Height <= 0) return null;
                    // Convert once to premultiplied ARGB for dramatically faster GDI+ blitting
                    // and avoid keeping the backing MemoryStream alive.
                    var pargb = new Bitmap(raw.Width, raw.Height, PixelFormat.Format32bppPArgb);
                    using (var pg = Graphics.FromImage(pargb))
                    {
                        pg.CompositingMode = CompositingMode.SourceCopy;
                        pg.InterpolationMode = InterpolationMode.NearestNeighbor;
                        pg.PixelOffsetMode = PixelOffsetMode.Half;
                        pg.DrawImage(raw, new Rectangle(0, 0, raw.Width, raw.Height), 0, 0, raw.Width, raw.Height, GraphicsUnit.Pixel);
                    }
                    CachedBitmap = pargb;
                    return CachedBitmap;
                }
            }
            catch
            {
                return null;
            }
        }

        public Bitmap EnsureScaledBitmap(int targetW, int targetH, bool allowRebuild)
        {
            Bitmap src = EnsureBitmap();
            if (src == null) return null;
            if (targetW < 1 || targetH < 1 || targetW > 2200 || targetH > 2200)
                return null;

            if (CachedScaledBitmap != null &&
                Math.Abs(CachedScaledW - targetW) <= 1 &&
                Math.Abs(CachedScaledH - targetH) <= 1)
            {
                return CachedScaledBitmap;
            }

            if (!allowRebuild)
            {
                return null;
            }

            InvalidateScaledImage();
            try
            {
                var scaled = new Bitmap(targetW, targetH, PixelFormat.Format32bppPArgb);
                using (var sg = Graphics.FromImage(scaled))
                {
                    sg.CompositingMode = CompositingMode.SourceCopy;
                    sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    sg.PixelOffsetMode = PixelOffsetMode.Half;
                    sg.SmoothingMode = SmoothingMode.HighQuality;
                    sg.DrawImage(src, new Rectangle(0, 0, targetW, targetH), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
                }
                CachedScaledBitmap = scaled;
                CachedScaledW = targetW;
                CachedScaledH = targetH;
                return CachedScaledBitmap;
            }
            catch
            {
                InvalidateScaledImage();
                return null;
            }
        }
    }

    public class BoardCamera
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Zoom { get; set; }

        public BoardCamera()
        {
            Zoom = 1f;
        }

        public BoardCamera Clone()
        {
            return new BoardCamera { X = X, Y = Y, Zoom = Zoom };
        }
    }

    public class BoardPage
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public List<BoardElement> Elements { get; set; }
        public BoardCamera Camera { get; set; }
        public int NextBadgeNum { get; set; }

        [ScriptIgnore]
        public List<List<BoardElement>> History { get; set; }

        [ScriptIgnore]
        public int HistoryIndex { get; set; }

        [ScriptIgnore]
        public bool CameraInitialized { get; set; }

        public BoardPage()
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 12);
            Name = "Страница 1";
            Elements = new List<BoardElement>();
            Camera = new BoardCamera();
            NextBadgeNum = 1;
            History = new List<List<BoardElement>>();
            HistoryIndex = -1;
            CameraInitialized = false;
        }

        public BoardPage CreateSnapshot()
        {
            var list = new List<BoardElement>(Elements.Count);
            for (int i = 0; i < Elements.Count; i++) list.Add(Elements[i].Clone());
            return new BoardPage
            {
                Id = Id,
                Name = Name,
                Elements = list,
                Camera = Camera != null ? Camera.Clone() : new BoardCamera(),
                NextBadgeNum = NextBadgeNum > 0 ? NextBadgeNum : 1
            };
        }
    }

    public class BoardDocument
    {
        public int Version { get; set; }
        public string Language { get; set; } // "ru" or "en"

        // Multi-page format (Version 2)
        public List<BoardPage> Pages { get; set; }
        public int ActivePageIndex { get; set; }

        // Legacy single-page format (Version 1, kept for backwards compatibility on load)
        public List<BoardElement> Elements { get; set; }
        public BoardCamera Camera { get; set; }
        public int NextBadgeNum { get; set; }

        public BoardDocument()
        {
            Version = 2;
            Language = "ru";
            Pages = new List<BoardPage>();
            ActivePageIndex = 0;
            Elements = new List<BoardElement>();
            Camera = new BoardCamera();
            NextBadgeNum = 1;
        }
    }

    public struct HandleInfo
    {
        public string Name;
        public float X;
        public float Y;
        public System.Windows.Forms.Cursor Cursor;
    }

    public static class GeometryHelper
    {
        public static float Clamp(float v, float min, float max)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return min;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        public static float Dist(float x1, float y1, float x2, float y2)
        {
            float dx = x2 - x1;
            float dy = y2 - y1;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        public static Color ParseHex(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return Color.FromArgb(24, 24, 27);
            try
            {
                return ColorTranslator.FromHtml(hex);
            }
            catch
            {
                return Color.FromArgb(24, 24, 27);
            }
        }

        public static string NormalizeNewlinesToLf(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("\r\n", "\n").Replace("\r", "\n");
        }

        public static string NormalizeNewlinesToCrLf(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
        }

        public static Font CreateTextFont(float pixelSize, int fontWeight)
        {
            float size = Clamp(pixelSize, 6f, 512f);
            try
            {
                if (fontWeight < 0)
                {
                    return new Font("Segoe UI Light", size, FontStyle.Regular, GraphicsUnit.Pixel);
                }
                if (fontWeight > 0)
                {
                    return new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
                }
                return new Font("Segoe UI", size, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            catch
            {
                try { return new Font(FontFamily.GenericSansSerif, size, fontWeight > 0 ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
                catch { return (Font)SystemFonts.DefaultFont.Clone(); }
            }
        }

        public static SizeF MeasureTextElement(Graphics g, BoardElement el)
        {
            float fs = (el.FontSize > 0 && !float.IsNaN(el.FontSize) && !float.IsInfinity(el.FontSize)) ? Clamp(el.FontSize, 6f, 512f) : 20f;
            string txt = NormalizeNewlinesToLf(el.Text);
            string[] lines = txt.Split('\n');
            float maxW = 24f;
            using (var font = CreateTextFont(fs, el.FontWeight))
            {
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Length == 0 ? " " : lines[i];
                    try
                    {
                        SizeF sz = g.MeasureString(line, font, 10000, StringFormat.GenericTypographic);
                        if (sz.Width > maxW) maxW = sz.Width;
                    }
                    catch
                    {
                        float est = line.Length * fs * 0.6f;
                        if (est > maxW) maxW = est;
                    }
                }
            }
            float lh = fs * 1.35f;
            float h = Math.Max(lh, lines.Length * lh);
            return new SizeF(maxW + 10f, h);
        }

        public static RectangleF GetBounds(BoardElement el, Graphics measureGraphics)
        {
            if (el == null) return RectangleF.Empty;
            int ptCount = el.Points != null ? el.Points.Count : 0;
            if (el.BoundsValid && (el.Type != ElementType.Pen && el.Type != ElementType.Highlighter || el.CachedBoundsPointCount == ptCount))
            {
                return el.CachedBounds;
            }

            RectangleF result;
            switch (el.Type)
            {
                case ElementType.Pen:
                case ElementType.Highlighter:
                {
                    if (el.Points == null || el.Points.Count == 0)
                    {
                        result = RectangleF.Empty;
                        break;
                    }
                    float minX = float.MaxValue, minY = float.MaxValue;
                    float maxX = float.MinValue, maxY = float.MinValue;
                    for (int i = 0; i < el.Points.Count; i++)
                    {
                        float px = el.Points[i].X;
                        float py = el.Points[i].Y;
                        if (px < minX) minX = px;
                        if (py < minY) minY = py;
                        if (px > maxX) maxX = px;
                        if (py > maxY) maxY = py;
                    }
                    float w = el.Type == ElementType.Highlighter ? el.StrokeWidth * 4.2f : el.StrokeWidth;
                    float pad = w / 2f;
                    result = RectangleF.FromLTRB(minX - pad, minY - pad, maxX + pad, maxY + pad);
                    break;
                }
                case ElementType.Line:
                case ElementType.Arrow:
                {
                    float pad = el.StrokeWidth / 2f;
                    result = RectangleF.FromLTRB(
                        Math.Min(el.X1, el.X2) - pad,
                        Math.Min(el.Y1, el.Y2) - pad,
                        Math.Max(el.X1, el.X2) + pad,
                        Math.Max(el.Y1, el.Y2) + pad
                    );
                    break;
                }
                case ElementType.Rect:
                case ElementType.Ellipse:
                case ElementType.Image:
                {
                    float minX = Math.Min(el.X, el.X + el.W);
                    float minY = Math.Min(el.Y, el.Y + el.H);
                    float maxX = Math.Max(el.X, el.X + el.W);
                    float maxY = Math.Max(el.Y, el.Y + el.H);
                    result = RectangleF.FromLTRB(minX, minY, maxX, maxY);
                    break;
                }
                case ElementType.Text:
                {
                    SizeF sz = MeasureTextElement(measureGraphics, el);
                    result = new RectangleF(el.X, el.Y, sz.Width, sz.Height);
                    break;
                }
                case ElementType.Stamp:
                {
                    float r = (el.StampSize > 0 ? el.StampSize : 38f) / 2f;
                    result = new RectangleF(el.X - r, el.Y - r, r * 2f, r * 2f);
                    break;
                }
                default:
                    result = RectangleF.Empty;
                    break;
            }

            el.CachedBounds = result;
            el.BoundsValid = true;
            el.CachedBoundsPointCount = ptCount;
            return result;
        }

        public static float PointToSegmentDist(float px, float py, float x1, float y1, float x2, float y2)
        {
            float dx = x2 - x1;
            float dy = y2 - y1;
            float lenSq = dx * dx + dy * dy;
            if (lenSq < 1e-6f) return Dist(px, py, x1, y1);
            float t = Clamp(((px - x1) * dx + (py - y1) * dy) / lenSq, 0f, 1f);
            return Dist(px, py, x1 + t * dx, y1 + t * dy);
        }

        public static bool HitTest(BoardElement el, float wx, float wy, float zoom, Graphics measureGraphics)
        {
            float tol = 8f / zoom;
            switch (el.Type)
            {
                case ElementType.Pen:
                case ElementType.Highlighter:
                {
                    if (el.Points == null || el.Points.Count == 0) return false;
                    // Fast bounding-box reject
                    RectangleF b = GetBounds(el, measureGraphics);
                    if (!b.IsEmpty && (wx < b.Left - tol || wx > b.Right + tol || wy < b.Top - tol || wy > b.Bottom + tol))
                        return false;
                    float stroke = el.Type == ElementType.Highlighter ? el.StrokeWidth * 4.2f : el.StrokeWidth;
                    float r = Math.Max(tol, stroke / 2f + 4f / zoom);
                    if (el.Points.Count == 1)
                        return Dist(wx, wy, el.Points[0].X, el.Points[0].Y) <= r;
                    for (int i = 0; i < el.Points.Count - 1; i++)
                    {
                        if (PointToSegmentDist(wx, wy, el.Points[i].X, el.Points[i].Y, el.Points[i + 1].X, el.Points[i + 1].Y) <= r)
                            return true;
                    }
                    return false;
                }
                case ElementType.Line:
                case ElementType.Arrow:
                {
                    float r = Math.Max(tol, el.StrokeWidth / 2f + 5f / zoom);
                    return PointToSegmentDist(wx, wy, el.X1, el.Y1, el.X2, el.Y2) <= r;
                }
                case ElementType.Rect:
                {
                    RectangleF b = GetBounds(el, measureGraphics);
                    if (el.Filled)
                    {
                        return wx >= b.Left - tol && wx <= b.Right + tol && wy >= b.Top - tol && wy <= b.Bottom + tol;
                    }
                    return PointToSegmentDist(wx, wy, b.Left, b.Top, b.Right, b.Top) <= tol
                        || PointToSegmentDist(wx, wy, b.Left, b.Bottom, b.Right, b.Bottom) <= tol
                        || PointToSegmentDist(wx, wy, b.Left, b.Top, b.Left, b.Bottom) <= tol
                        || PointToSegmentDist(wx, wy, b.Right, b.Top, b.Right, b.Bottom) <= tol;
                }
                case ElementType.Ellipse:
                {
                    RectangleF b = GetBounds(el, measureGraphics);
                    float cx = (b.Left + b.Right) / 2f;
                    float cy = (b.Top + b.Bottom) / 2f;
                    float rx = Math.Max(1f, b.Width / 2f);
                    float ry = Math.Max(1f, b.Height / 2f);
                    float dx = wx - cx;
                    float dy = wy - cy;
                    if (el.Filled)
                    {
                        return (dx * dx) / (rx * rx) + (dy * dy) / (ry * ry) <= 1.08f;
                    }
                    float outer = (dx * dx) / ((rx + tol) * (rx + tol)) + (dy * dy) / ((ry + tol) * (ry + tol));
                    float irx = Math.Max(0.5f, rx - tol);
                    float iry = Math.Max(0.5f, ry - tol);
                    float inner = (rx > tol && ry > tol)
                        ? (dx * dx) / (irx * irx) + (dy * dy) / (iry * iry)
                        : 0f;
                    return outer <= 1f && (rx <= tol || ry <= tol || inner >= 1f);
                }
                case ElementType.Image:
                case ElementType.Text:
                case ElementType.Stamp:
                {
                    RectangleF b = GetBounds(el, measureGraphics);
                    float pad = 4f / zoom;
                    return wx >= b.Left - pad && wx <= b.Right + pad && wy >= b.Top - pad && wy <= b.Bottom + pad;
                }
                default:
                    return false;
            }
        }

        public static void MoveElement(BoardElement el, float dx, float dy)
        {
            if (el.Type == ElementType.Pen || el.Type == ElementType.Highlighter)
            {
                for (int i = 0; i < el.Points.Count; i++)
                {
                    el.Points[i].X += dx;
                    el.Points[i].Y += dy;
                }
                if (el.CachedPenPath != null)
                {
                    using (var m = new Matrix())
                    {
                        m.Translate(dx, dy);
                        el.CachedPenPath.Transform(m);
                    }
                }
            }
            else if (el.Type == ElementType.Line || el.Type == ElementType.Arrow)
            {
                el.X1 += dx; el.Y1 += dy;
                el.X2 += dx; el.Y2 += dy;
            }
            else
            {
                el.X += dx;
                el.Y += dy;
            }

            if (el.BoundsValid && !el.CachedBounds.IsEmpty)
            {
                el.CachedBounds = new RectangleF(el.CachedBounds.X + dx, el.CachedBounds.Y + dy, el.CachedBounds.Width, el.CachedBounds.Height);
            }
        }

        public static BoardElement ScaleElementFromBox(BoardElement orig, RectangleF oldBox, RectangleF newBox)
        {
            float oldW = Math.Max(1e-3f, oldBox.Width);
            float oldH = Math.Max(1e-3f, oldBox.Height);
            float sx = newBox.Width / oldW;
            float sy = newBox.Height / oldH;

            BoardElement copy = orig.Clone();

            if (copy.Type == ElementType.Pen || copy.Type == ElementType.Highlighter)
            {
                for (int i = 0; i < copy.Points.Count; i++)
                {
                    copy.Points[i].X = newBox.Left + (orig.Points[i].X - oldBox.Left) * sx;
                    copy.Points[i].Y = newBox.Top + (orig.Points[i].Y - oldBox.Top) * sy;
                }
            }
            else if (copy.Type == ElementType.Line || copy.Type == ElementType.Arrow)
            {
                copy.X1 = newBox.Left + (orig.X1 - oldBox.Left) * sx;
                copy.Y1 = newBox.Top + (orig.Y1 - oldBox.Top) * sy;
                copy.X2 = newBox.Left + (orig.X2 - oldBox.Left) * sx;
                copy.Y2 = newBox.Top + (orig.Y2 - oldBox.Top) * sy;
            }
            else if (copy.Type == ElementType.Rect || copy.Type == ElementType.Ellipse || copy.Type == ElementType.Image)
            {
                float ox1 = Math.Min(orig.X, orig.X + orig.W);
                float oy1 = Math.Min(orig.Y, orig.Y + orig.H);
                float ox2 = Math.Max(orig.X, orig.X + orig.W);
                float oy2 = Math.Max(orig.Y, orig.Y + orig.H);
                float nx1 = newBox.Left + (ox1 - oldBox.Left) * sx;
                float ny1 = newBox.Top + (oy1 - oldBox.Top) * sy;
                float nx2 = newBox.Left + (ox2 - oldBox.Left) * sx;
                float ny2 = newBox.Top + (oy2 - oldBox.Top) * sy;
                copy.X = Math.Min(nx1, nx2);
                copy.Y = Math.Min(ny1, ny2);
                copy.W = Math.Max(4f, Math.Abs(nx2 - nx1));
                copy.H = Math.Max(4f, Math.Abs(ny2 - ny1));
            }
            else if (copy.Type == ElementType.Text)
            {
                float scale = Math.Max(0.25f, (Math.Abs(sx) + Math.Abs(sy)) / 2f);
                copy.X = Math.Min(newBox.Left + (orig.X - oldBox.Left) * sx, newBox.Right);
                copy.Y = Math.Min(newBox.Top + (orig.Y - oldBox.Top) * sy, newBox.Bottom);
                copy.FontSize = Clamp((orig.FontSize > 0 ? orig.FontSize : 20f) * scale, 10f, 180f);
            }
            else if (copy.Type == ElementType.Stamp)
            {
                float scale = Math.Max(0.25f, Math.Min(Math.Abs(sx), Math.Abs(sy)));
                copy.X = newBox.Left + (orig.X - oldBox.Left) * sx;
                copy.Y = newBox.Top + (orig.Y - oldBox.Top) * sy;
                copy.StampSize = Clamp((orig.StampSize > 0 ? orig.StampSize : 38f) * scale, 16f, 220f);
            }
            copy.InvalidateGeometry();
            return copy;
        }

        public static List<HandleInfo> GetResizeHandles(RectangleF b)
        {
            float midX = (b.Left + b.Right) / 2f;
            float midY = (b.Top + b.Bottom) / 2f;
            return new List<HandleInfo>
            {
                new HandleInfo { Name = "nw", X = b.Left,  Y = b.Top,    Cursor = System.Windows.Forms.Cursors.SizeNWSE },
                new HandleInfo { Name = "n",  X = midX,    Y = b.Top,    Cursor = System.Windows.Forms.Cursors.SizeNS },
                new HandleInfo { Name = "ne", X = b.Right, Y = b.Top,    Cursor = System.Windows.Forms.Cursors.SizeNESW },
                new HandleInfo { Name = "e",  X = b.Right, Y = midY,     Cursor = System.Windows.Forms.Cursors.SizeWE },
                new HandleInfo { Name = "se", X = b.Right, Y = b.Bottom, Cursor = System.Windows.Forms.Cursors.SizeNWSE },
                new HandleInfo { Name = "s",  X = midX,    Y = b.Bottom, Cursor = System.Windows.Forms.Cursors.SizeNS },
                new HandleInfo { Name = "sw", X = b.Left,  Y = b.Bottom, Cursor = System.Windows.Forms.Cursors.SizeNESW },
                new HandleInfo { Name = "w",  X = b.Left,  Y = midY,     Cursor = System.Windows.Forms.Cursors.SizeWE },
            };
        }
    }
}
