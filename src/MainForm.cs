using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace DotBoard
{
    public class MainForm : Form
    {
        private class HudButton
        {
            public RectangleF Rect;
            public string Tooltip;
            public Action OnClick;
            public Action OnDoubleClick;
            public bool Enabled = true;
        }

        private class StampOption
        {
            public string Key;
            public string Label;
            public string TitleRu;
            public string TitleEn;
            public StampOption(string key, string label, string titleRu, string titleEn)
            {
                Key = key; Label = label; TitleRu = titleRu; TitleEn = titleEn;
            }
        }

        private enum InteractionMode
        {
            None,
            Pan,
            Move,
            Resize,
            Endpoint,
            Marquee,
            Draw,
            ShapeLine,
            ShapeBox,
            Erase,
            MinimapPan
        }

        private static readonly string[] SwatchColors = new[]
        {
            "#18181B", "#64748B", "#EF4444", "#F97316",
            "#EAB308", "#22C55E", "#3B82F6", "#8B5CF6"
        };

        private static readonly StampOption[] StampOptions = new[]
        {
            new StampOption("badge", "1", "Авто-номер (1, 2, 3...)", "Auto number (1, 2, 3...)"),
            new StampOption("✓", "✓", "Галочка", "Checkmark"),
            new StampOption("✕", "✕", "Крестик", "Cross"),
            new StampOption("?", "?", "Вопрос", "Question"),
            new StampOption("!", "!", "Восклицание", "Exclamation"),
            new StampOption("★", "★", "Звезда", "Star"),
            new StampOption("♥", "♥", "Сердце", "Heart"),
            new StampOption("●", "●", "Точка", "Dot"),
            new StampOption("▲", "▲", "Треугольник", "Triangle"),
            new StampOption("→", "→", "Стрелка вправо", "Arrow right"),
            new StampOption("←", "←", "Стрелка влево", "Arrow left"),
            new StampOption("↑", "↑", "Стрелка вверх", "Arrow up"),
            new StampOption("↓", "↓", "Стрелка вниз", "Arrow down"),
            new StampOption("+", "+", "Плюс", "Plus"),
            new StampOption("−", "−", "Минус", "Minus"),
        };

        private readonly List<BoardPage> _pages = new List<BoardPage>();
        private int _activePageIndex = 0;

        private List<BoardElement> _elements = new List<BoardElement>();
        private readonly HashSet<string> _selectedIds = new HashSet<string>();
        private List<List<BoardElement>> _history = new List<List<BoardElement>>();
        private int _historyIndex = -1;
        private const int MaxHistory = 60;

        private BoardCamera _camera = new BoardCamera();
        private ToolType _tool = ToolType.Select;
        private string _activeColor = "#18181B";
        private float _strokeWidth = 4f;
        private bool _filled = false;
        private string _activeStamp = "badge";
        private int _nextBadgeNum = 1;
        private bool _spaceHeld = false;

        // Interaction state
        private InteractionMode _mode = InteractionMode.None;
        private PointF _lastPanScreen;
        private MouseButtons _panButton = MouseButtons.None;
        private PointF _lastWorld;
        private PointF _marqueeStart, _marqueeCur;
        private bool _movedFlag = false;
        private BoardElement _previewEl = null;
        private string _resizeHandleName = null;
        private RectangleF _resizeOrigBox;
        private Dictionary<string, BoardElement> _resizeOrigEls = null;
        private BoardElement _endpointEl = null;
        private string _endpointHandle = null;
        private readonly HashSet<string> _eraseMarked = new HashSet<string>();

        // Text editing
        private TextBox _textEditor;
        private Font _editorFont = null;
        private string _editingTextId = null;
        private BoardElement _editingExistingEl = null;
        private PointF _editingWorldPos;
        private float _editingFontSize = 20f;
        private string _editingColor = "#18181B";
        private bool _committingText = false;

        // Popups & HUD
        private readonly List<HudButton> _hudButtons = new List<HudButton>();
        private readonly List<RectangleF> _hudBlockerRects = new List<RectangleF>();
        private HudButton _hoveredBtn = null;
        private bool _stampPopupOpen = false;
        private bool _menuPopupOpen = false;
        private bool _helpPopupOpen = false;
        private bool _pagesPopupOpen = false;
        private bool _isDraggingFile = false;

        // Status / Toast / Save
        private readonly System.Windows.Forms.Timer _saveTimer;
        private readonly System.Windows.Forms.Timer _toastTimer;
        private readonly System.Windows.Forms.Timer _zoomSettleTimer;
        private readonly System.Windows.Forms.Timer _flipTimer;
        private readonly object _saveLock = new object();
        private volatile bool _dirty = false;
        private volatile bool _saveInFlight = false;
        private bool _isSaving = false;
        private bool _zoomSettling = false;
        private string _toastText = null;
        private readonly string _autoSavePath;
        private float _dpiScale = 1f;

        // Page-flip animation state
        private Bitmap _flipOldBmp = null;
        private Bitmap _flipNewBmp = null;
        private int _flipDir = 1; // +1 = next page (slides left), -1 = prev page (slides right)
        private DateTime _flipStartUtc;
        private const double FlipDurationMs = 200.0;
        private bool _isFlipping = false;

        // Rendering & measurement caches
        private readonly Bitmap _measureBmp;
        private readonly Graphics _measureGraphics;
        private readonly DotGridTileCache _dotGridCache = new DotGridTileCache();
        private int _visibleElementCount = 0;

        // Minimap state
        private bool _showMinimap = true;
        private RectangleF _minimapRect = RectangleF.Empty;
        private RectangleF _minimapWorldRect = RectangleF.Empty;
        private bool _isEnglish = false;

        private string Tr(string ru, string en)
        {
            return _isEnglish ? en : ru;
        }

        private string GetDisplayPageName(BoardPage page, int index)
        {
            string raw = (page != null && !string.IsNullOrWhiteSpace(page.Name))
                ? page.Name
                : (Tr("Страница ", "Page ") + (index + 1));
            if (_isEnglish && raw.StartsWith("Страница ", StringComparison.Ordinal))
            {
                string rest = raw.Substring("Страница ".Length);
                int n;
                if (int.TryParse(rest, out n)) return "Page " + n;
                if (rest.EndsWith(" (копия)", StringComparison.Ordinal))
                    return "Page " + rest.Substring(0, rest.Length - " (копия)".Length) + " (copy)";
            }
            return raw;
        }

        private void ToggleLanguage()
        {
            _isEnglish = !_isEnglish;
            ScheduleSave();
            ShowToast(_isEnglish ? "Language: English" : "Язык: Русский");
            Invalidate();
        }

        public MainForm(string initialFile)
        {
            this.Text = "DotBoard";
            this.Width = 1280;
            this.Height = 800;
            this.MinimumSize = new Size(680, 480);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.White;
            this.DoubleBuffered = true;
            this.KeyPreview = true;
            this.AllowDrop = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            try
            {
                this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            string appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DotBoard"
            );
            Directory.CreateDirectory(appData);
            _autoSavePath = Path.Combine(appData, "board.json");

            _camera.X = this.ClientSize.Width / 2f;
            _camera.Y = this.ClientSize.Height / 2f;
            _camera.Zoom = 1f;

            _textEditor = new TextBox
            {
                Multiline = true,
                Visible = false,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                AcceptsReturn = true,
                WordWrap = false
            };
            _textEditor.TextChanged += (s, e) => ResizeTextEditor();
            _textEditor.KeyDown += TextEditor_KeyDown;
            _textEditor.LostFocus += (s, e) =>
            {
                if (_editingTextId != null && !_committingText && _textEditor != null && _textEditor.Visible && !this.IsDisposed)
                {
                    CommitTextEditor();
                }
            };
            _textEditor.MouseWheel += (s, e) =>
            {
                var he = e as HandledMouseEventArgs;
                if (he != null) he.Handled = true;
                OnMouseWheel(e);
            };
            this.Controls.Add(_textEditor);

            _measureBmp = new Bitmap(1, 1);
            _measureGraphics = Graphics.FromImage(_measureBmp);

            _saveTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            _saveTimer.Tick += (s, e) =>
            {
                if (_dirty)
                {
                    StartBackgroundSave();
                }
                else
                {
                    _saveTimer.Stop();
                }
            };

            _toastTimer = new System.Windows.Forms.Timer { Interval = 2200 };
            _toastTimer.Tick += (s, e) =>
            {
                _toastTimer.Stop();
                _toastText = null;
                Invalidate();
            };

            _zoomSettleTimer = new System.Windows.Forms.Timer { Interval = 130 };
            _zoomSettleTimer.Tick += (s, e) =>
            {
                _zoomSettleTimer.Stop();
                if (_zoomSettling)
                {
                    _zoomSettling = false;
                    Invalidate();
                }
            };

            _flipTimer = new System.Windows.Forms.Timer { Interval = 12 };
            _flipTimer.Tick += (s, e) =>
            {
                double elapsed = (DateTime.UtcNow - _flipStartUtc).TotalMilliseconds;
                if (elapsed >= FlipDurationMs)
                {
                    StopFlipAnimation();
                }
                Invalidate();
            };

            if (!string.IsNullOrEmpty(initialFile))
            {
                LoadBoardFromFile(initialFile, true);
            }
            else
            {
                LoadBoardFromFile(_autoSavePath, false);
            }

            if (_pages.Count == 0)
            {
                var firstPage = new BoardPage
                {
                    Name = "Страница 1",
                    Camera = new BoardCamera { X = this.ClientSize.Width / 2f, Y = this.ClientSize.Height / 2f, Zoom = 1f },
                    CameraInitialized = true
                };
                _pages.Add(firstPage);
                _activePageIndex = 0;
                BindActivePage();
            }

            if (_history.Count == 0)
            {
                ResetHistory();
            }
        }

        // =========================================================
        // Coordinate Helpers
        // =========================================================
        private PointF ScreenToWorld(float sx, float sy)
        {
            return new PointF((sx - _camera.X) / _camera.Zoom, (sy - _camera.Y) / _camera.Zoom);
        }

        private PointF WorldToScreen(float wx, float wy)
        {
            return new PointF(wx * _camera.Zoom + _camera.X, wy * _camera.Zoom + _camera.Y);
        }

        private void ShowToast(string text)
        {
            _toastText = text;
            _toastTimer.Stop();
            _toastTimer.Start();
            Invalidate();
        }

        // =========================================================
        // Persistence & History
        // =========================================================
        private JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        }

        private void ScheduleSave()
        {
            _dirty = true;
            if (!_isSaving)
            {
                _isSaving = true;
            }
            if (!_saveTimer.Enabled)
            {
                _saveTimer.Start();
            }
        }

        private void SyncActivePageState()
        {
            if (_pages.Count == 0 || _activePageIndex < 0 || _activePageIndex >= _pages.Count) return;
            var page = _pages[_activePageIndex];
            page.Elements = _elements;
            page.Camera = _camera;
            page.NextBadgeNum = _nextBadgeNum;
            page.History = _history;
            page.HistoryIndex = _historyIndex;
            page.CameraInitialized = true;
        }

        private void BindActivePage()
        {
            if (_pages.Count == 0) return;
            _activePageIndex = Math.Max(0, Math.Min(_activePageIndex, _pages.Count - 1));
            var page = _pages[_activePageIndex];
            if (page.Elements == null) page.Elements = new List<BoardElement>();
            if (page.Camera == null || page.Camera.Zoom < 0.05f)
            {
                page.Camera = new BoardCamera
                {
                    X = Math.Max(320f, ClientSize.Width / 2f),
                    Y = Math.Max(240f, ClientSize.Height / 2f),
                    Zoom = 1f
                };
            }
            if (page.History == null) page.History = new List<List<BoardElement>>();
            if (page.NextBadgeNum <= 0) page.NextBadgeNum = 1;

            _elements = page.Elements;
            _camera = page.Camera;
            _nextBadgeNum = page.NextBadgeNum;
            _history = page.History;
            _historyIndex = page.HistoryIndex;

            for (int i = 0; i < _elements.Count; i++)
            {
                if (_elements[i].Type == ElementType.Image) _elements[i].EnsureBitmap();
            }
            if (_history.Count == 0)
            {
                ResetHistory();
                page.History = _history;
                page.HistoryIndex = _historyIndex;
            }
            _selectedIds.Clear();
            _eraseMarked.Clear();
            _previewEl = null;
            _mode = InteractionMode.None;
        }

        private Bitmap CaptureBoardSnapshot()
        {
            int w = Math.Max(1, ClientSize.Width);
            int h = Math.Max(1, ClientSize.Height);
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                RenderWorldLayer(g, w, h, true);
            }
            return bmp;
        }

        private void StopFlipAnimation()
        {
            _flipTimer.Stop();
            _isFlipping = false;
            if (_flipOldBmp != null) { _flipOldBmp.Dispose(); _flipOldBmp = null; }
            if (_flipNewBmp != null) { _flipNewBmp.Dispose(); _flipNewBmp = null; }
        }

        private void SwitchToPage(int targetIndex, bool animate = true)
        {
            if (_editingTextId != null) CommitTextEditor();
            ClosePopups();
            if (targetIndex < 0 || targetIndex >= _pages.Count || targetIndex == _activePageIndex)
                return;

            StopFlipAnimation();
            SyncActivePageState();

            int dir = targetIndex > _activePageIndex ? 1 : -1;
            Bitmap oldSnap = null;
            if (animate && this.IsHandleCreated && ClientSize.Width > 0 && ClientSize.Height > 0)
            {
                try { oldSnap = CaptureBoardSnapshot(); } catch { oldSnap = null; }
            }

            _activePageIndex = targetIndex;
            BindActivePage();
            ScheduleSave();

            if (oldSnap != null)
            {
                try
                {
                    _flipOldBmp = oldSnap;
                    _flipNewBmp = CaptureBoardSnapshot();
                    _flipDir = dir;
                    _flipStartUtc = DateTime.UtcNow;
                    _isFlipping = true;
                    _flipTimer.Start();
                }
                catch
                {
                    oldSnap.Dispose();
                    StopFlipAnimation();
                }
            }
            Invalidate();
        }

        private string SuggestNewPageName()
        {
            int num = _pages.Count + 1;
            while (true)
            {
                string candidate = "Страница " + num;
                bool exists = false;
                for (int i = 0; i < _pages.Count; i++)
                {
                    if (string.Equals(_pages[i].Name, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists) return candidate;
                num++;
            }
        }

        private void AddNewPage()
        {
            if (_editingTextId != null) CommitTextEditor();
            ClosePopups();
            SyncActivePageState();

            var newPage = new BoardPage
            {
                Name = SuggestNewPageName(),
                Camera = new BoardCamera
                {
                    X = ClientSize.Width / 2f,
                    Y = ClientSize.Height / 2f,
                    Zoom = 1f
                },
                CameraInitialized = true
            };
            _pages.Add(newPage);
            SwitchToPage(_pages.Count - 1, true);
            ShowToast(Tr("Создана «", "Created \"") + GetDisplayPageName(newPage, _pages.Count - 1) + Tr("»", "\""));
        }

        private void DuplicatePage(int index)
        {
            if (index < 0 || index >= _pages.Count) return;
            if (_editingTextId != null) CommitTextEditor();
            ClosePopups();
            SyncActivePageState();

            var src = _pages[index];
            var snap = src.CreateSnapshot();
            snap.Id = Guid.NewGuid().ToString("N").Substring(0, 12);
            snap.Name = (src.Name ?? (Tr("Страница ", "Page ") + (index + 1))) + Tr(" (копия)", " (copy)");
            for (int i = 0; i < snap.Elements.Count; i++)
            {
                snap.Elements[i].Id = Guid.NewGuid().ToString("N").Substring(0, 12);
            }
            _pages.Insert(index + 1, snap);
            SwitchToPage(index + 1, true);
            ShowToast(Tr("Страница продублирована", "Page duplicated"));
        }

        private void RenamePageDialog(int index)
        {
            if (index < 0 || index >= _pages.Count) return;
            if (_editingTextId != null) CommitTextEditor();
            ClosePopups();

            var page = _pages[index];
            using (var dlg = new Form())
            {
                dlg.Text = Tr("Название страницы", "Page name");
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ClientSize = new Size(320, 112);
                dlg.BackColor = Color.White;
                dlg.ShowInTaskbar = false;

                var lbl = new Label
                {
                    Text = Tr("Введите тему / название страницы:", "Enter topic / page name:"),
                    Left = 16, Top = 14, Width = 288, Height = 20,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
                    ForeColor = Color.FromArgb(63, 63, 70)
                };
                var tb = new TextBox
                {
                    Text = GetDisplayPageName(page, index),
                    Left = 16, Top = 38, Width = 288,
                    Font = new Font("Segoe UI", 10.5f, FontStyle.Regular)
                };
                tb.SelectAll();

                var btnCancel = new Button
                {
                    Text = Tr("Отмена", "Cancel"),
                    DialogResult = DialogResult.Cancel,
                    Left = 136, Top = 72, Width = 80, Height = 28
                };
                var btnOk = new Button
                {
                    Text = Tr("Сохранить", "Save"),
                    DialogResult = DialogResult.OK,
                    Left = 224, Top = 72, Width = 80, Height = 28
                };

                dlg.Controls.Add(lbl);
                dlg.Controls.Add(tb);
                dlg.Controls.Add(btnCancel);
                dlg.Controls.Add(btnOk);
                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    string nextName = (tb.Text ?? "").Trim();
                    if (nextName.Length > 0)
                    {
                        if (nextName.Length > 48) nextName = nextName.Substring(0, 48);
                        page.Name = nextName;
                        ScheduleSave();
                        Invalidate();
                    }
                }
            }
        }

        private void DeletePage(int index)
        {
            if (_pages.Count <= 1)
            {
                ShowToast(Tr("Нельзя удалить единственную страницу", "Cannot delete the only page"));
                return;
            }
            if (index < 0 || index >= _pages.Count) return;
            if (_editingTextId != null) CommitTextEditor();
            ClosePopups();
            SyncActivePageState();

            var page = _pages[index];
            if (page.Elements != null && page.Elements.Count > 0)
            {
                string disp = GetDisplayPageName(page, index);
                var res = MessageBox.Show(
                    this,
                    Tr("Удалить страницу «" + disp + "»? Все элементы на ней будут удалены.",
                       "Delete page \"" + disp + "\"? All elements on it will be removed."),
                    "DotBoard",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question
                );
                if (res != DialogResult.Yes) return;
            }

            if (page.Elements != null)
            {
                for (int i = 0; i < page.Elements.Count; i++)
                    page.Elements[i].DisposeTransientCaches();
            }

            int prevActive = _activePageIndex;
            _pages.RemoveAt(index);

            if (prevActive == index)
            {
                _activePageIndex = Math.Min(index, _pages.Count - 1);
                BindActivePage();
            }
            else if (prevActive > index)
            {
                _activePageIndex = prevActive - 1;
            }

            ScheduleSave();
            ShowToast(Tr("Страница удалена", "Page deleted"));
            Invalidate();
        }

        private BoardDocument BuildSaveSnapshot()
        {
            SyncActivePageState();
            var pageSnaps = new List<BoardPage>(_pages.Count);
            for (int i = 0; i < _pages.Count; i++)
            {
                pageSnaps.Add(_pages[i].CreateSnapshot());
            }
            return new BoardDocument
            {
                Version = 2,
                Language = _isEnglish ? "en" : "ru",
                Pages = pageSnaps,
                ActivePageIndex = Math.Max(0, Math.Min(_activePageIndex, Math.Max(0, pageSnaps.Count - 1))),
                Elements = new List<BoardElement>(),
                Camera = null,
                NextBadgeNum = 1
            };
        }

        private void StartBackgroundSave()
        {
            if (_saveInFlight) return;
            _dirty = false;
            _saveInFlight = true;
            _isSaving = true;

            var snapshotDoc = BuildSaveSnapshot();

            ThreadPool.QueueUserWorkItem(_ =>
            {
                WriteBoardSnapshot(snapshotDoc);
                _saveInFlight = false;
                try
                {
                    if (!this.IsDisposed && this.IsHandleCreated)
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            _isSaving = _dirty;
                            Invalidate();
                        }));
                    }
                }
                catch { }
            });
        }

        private void SaveBoardNow()
        {
            _dirty = false;
            var doc = BuildSaveSnapshot();
            WriteBoardSnapshot(doc);
            _isSaving = false;
            Invalidate();
        }

        private void WriteBoardSnapshot(BoardDocument doc)
        {
            lock (_saveLock)
            {
                try
                {
                    string json = CreateSerializer().Serialize(doc);
                    string tmp = _autoSavePath + ".tmp";
                    File.WriteAllText(tmp, json, System.Text.Encoding.UTF8);
                    if (File.Exists(_autoSavePath)) File.Delete(_autoSavePath);
                    File.Move(tmp, _autoSavePath);
                }
                catch { }
            }
        }

        private void LoadBoardFromFile(string path, bool fitAfter)
        {
            try
            {
                if (!File.Exists(path)) return;
                string json = File.ReadAllText(path, System.Text.Encoding.UTF8);
                var doc = CreateSerializer().Deserialize<BoardDocument>(json);
                if (doc == null) return;

                if (!string.IsNullOrEmpty(doc.Language))
                {
                    _isEnglish = string.Equals(doc.Language, "en", StringComparison.OrdinalIgnoreCase);
                }

                _pages.Clear();
                if (doc.Pages != null && doc.Pages.Count > 0)
                {
                    for (int i = 0; i < doc.Pages.Count; i++)
                    {
                        var p = doc.Pages[i];
                        if (p == null) continue;
                        if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N").Substring(0, 12);
                        if (string.IsNullOrWhiteSpace(p.Name)) p.Name = "Страница " + (_pages.Count + 1);
                        if (p.Elements == null) p.Elements = new List<BoardElement>();
                        if (p.Camera == null || p.Camera.Zoom < 0.05f)
                            p.Camera = new BoardCamera { X = ClientSize.Width / 2f, Y = ClientSize.Height / 2f, Zoom = 1f };
                        if (p.NextBadgeNum <= 0) p.NextBadgeNum = 1;
                        p.History = new List<List<BoardElement>>();
                        p.HistoryIndex = -1;
                        _pages.Add(p);
                    }
                    _activePageIndex = Math.Max(0, Math.Min(doc.ActivePageIndex, Math.Max(0, _pages.Count - 1)));
                }
                else if (doc.Elements != null)
                {
                    // Legacy Version 1 single-page board — preserve seamlessly as Page 1
                    var cam = (doc.Camera != null && doc.Camera.Zoom > 0.05f)
                        ? doc.Camera
                        : new BoardCamera { X = ClientSize.Width / 2f, Y = ClientSize.Height / 2f, Zoom = 1f };
                    var p = new BoardPage
                    {
                        Name = "Страница 1",
                        Elements = doc.Elements,
                        Camera = cam,
                        NextBadgeNum = doc.NextBadgeNum > 0 ? doc.NextBadgeNum : 1
                    };
                    _pages.Add(p);
                    _activePageIndex = 0;
                }

                if (_pages.Count > 0)
                {
                    BindActivePage();
                    if (fitAfter) FitContent();
                    Invalidate();
                }
            }
            catch
            {
                if (fitAfter) ShowToast(Tr("Не удалось открыть файл доски", "Failed to open board file"));
            }
        }

        private List<BoardElement> CloneElementList(List<BoardElement> src)
        {
            var list = new List<BoardElement>(src.Count);
            for (int i = 0; i < src.Count; i++) list.Add(src[i].Clone());
            return list;
        }

        private void ResetHistory()
        {
            _history.Clear();
            _history.Add(CloneElementList(_elements));
            _historyIndex = 0;
        }

        private void CommitHistory()
        {
            if (_historyIndex < _history.Count - 1)
            {
                _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
            }
            _history.Add(CloneElementList(_elements));
            if (_history.Count > MaxHistory)
            {
                _history.RemoveAt(0);
            }
            _historyIndex = _history.Count - 1;
            ScheduleSave();
        }

        private void Undo()
        {
            if (_historyIndex <= 0) return;
            _historyIndex--;
            _elements.Clear();
            _elements.AddRange(CloneElementList(_history[_historyIndex]));
            _selectedIds.Clear();
            ScheduleSave();
            Invalidate();
        }

        private void Redo()
        {
            if (_historyIndex >= _history.Count - 1) return;
            _historyIndex++;
            _elements.Clear();
            _elements.AddRange(CloneElementList(_history[_historyIndex]));
            _selectedIds.Clear();
            ScheduleSave();
            Invalidate();
        }

        // =========================================================
        // Tools, Colors & Actions
        // =========================================================
        private void SetTool(ToolType t)
        {
            if (_editingTextId != null) CommitTextEditor();
            _tool = t;
            if (t != ToolType.Select) _selectedIds.Clear();
            UpdateCursor(PointToClient(Cursor.Position));
            Invalidate();
        }

        private void ClosePopups()
        {
            _stampPopupOpen = false;
            _menuPopupOpen = false;
            _helpPopupOpen = false;
            _pagesPopupOpen = false;
        }

        private void SetColorHex(string hex)
        {
            _activeColor = hex;
            if (_selectedIds.Count > 0)
            {
                bool changed = false;
                for (int i = 0; i < _elements.Count; i++)
                {
                    if (_selectedIds.Contains(_elements[i].Id) && _elements[i].Type != ElementType.Image)
                    {
                        _elements[i].ColorHex = hex;
                        changed = true;
                    }
                }
                if (changed) CommitHistory();
            }
            Invalidate();
        }

        private void SetStrokeWidth(float w)
        {
            _strokeWidth = w;
            if (_selectedIds.Count > 0)
            {
                bool changed = false;
                for (int i = 0; i < _elements.Count; i++)
                {
                    var el = _elements[i];
                    if (!_selectedIds.Contains(el.Id)) continue;
                    if (el.Type == ElementType.Text)
                    {
                        el.FontSize = w <= 2f ? 16f : (w <= 4f ? 22f : 34f);
                        el.InvalidateGeometry();
                        changed = true;
                    }
                    else if (el.Type == ElementType.Stamp)
                    {
                        el.StampSize = w <= 2f ? 28f : (w <= 4f ? 38f : 54f);
                        el.InvalidateGeometry();
                        changed = true;
                    }
                    else if (el.Type != ElementType.Image)
                    {
                        el.StrokeWidth = w;
                        el.InvalidateGeometry();
                        changed = true;
                    }
                }
                if (changed) CommitHistory();
            }
            Invalidate();
        }

        private void ToggleFill()
        {
            _filled = !_filled;
            if (_selectedIds.Count > 0)
            {
                bool changed = false;
                for (int i = 0; i < _elements.Count; i++)
                {
                    var el = _elements[i];
                    if (_selectedIds.Contains(el.Id) && (el.Type == ElementType.Rect || el.Type == ElementType.Ellipse))
                    {
                        el.Filled = _filled;
                        changed = true;
                    }
                }
                if (changed) CommitHistory();
            }
            Invalidate();
        }

        private void DeleteSelected()
        {
            if (_selectedIds.Count == 0) return;
            for (int i = 0; i < _elements.Count; i++)
            {
                if (_selectedIds.Contains(_elements[i].Id))
                    _elements[i].DisposeTransientCaches();
            }
            _elements.RemoveAll(e => _selectedIds.Contains(e.Id));
            _selectedIds.Clear();
            CommitHistory();
            Invalidate();
        }

        private void DuplicateSelected()
        {
            if (_selectedIds.Count == 0) return;
            var newSel = new HashSet<string>();
            var clones = new List<BoardElement>();
            float off = 24f / _camera.Zoom;
            for (int i = 0; i < _elements.Count; i++)
            {
                if (!_selectedIds.Contains(_elements[i].Id)) continue;
                var c = _elements[i].Clone();
                c.Id = Guid.NewGuid().ToString("N").Substring(0, 12);
                GeometryHelper.MoveElement(c, off, off);
                clones.Add(c);
                newSel.Add(c.Id);
            }
            _elements.AddRange(clones);
            _selectedIds.Clear();
            foreach (var id in newSel) _selectedIds.Add(id);
            CommitHistory();
            Invalidate();
        }

        private void BringSelectionToFront()
        {
            if (_selectedIds.Count == 0) return;
            var rest = new List<BoardElement>();
            var sel = new List<BoardElement>();
            for (int i = 0; i < _elements.Count; i++)
            {
                if (_selectedIds.Contains(_elements[i].Id)) sel.Add(_elements[i]);
                else rest.Add(_elements[i]);
            }
            _elements.Clear();
            _elements.AddRange(rest);
            _elements.AddRange(sel);
            CommitHistory();
            Invalidate();
        }

        private void SendSelectionToBack()
        {
            if (_selectedIds.Count == 0) return;
            var sel = new List<BoardElement>();
            var rest = new List<BoardElement>();
            for (int i = 0; i < _elements.Count; i++)
            {
                if (_selectedIds.Contains(_elements[i].Id)) sel.Add(_elements[i]);
                else rest.Add(_elements[i]);
            }
            _elements.Clear();
            _elements.AddRange(sel);
            _elements.AddRange(rest);
            CommitHistory();
            Invalidate();
        }

        private void ZoomAt(float sx, float sy, float nextZoom)
        {
            float clamped = GeometryHelper.Clamp(nextZoom, 0.2f, 5f);
            float wx = (sx - _camera.X) / _camera.Zoom;
            float wy = (sy - _camera.Y) / _camera.Zoom;
            _camera.Zoom = clamped;
            _camera.X = sx - wx * clamped;
            _camera.Y = sy - wy * clamped;
            ScheduleSave();
            Invalidate();
        }

        private void FitContent()
        {
            if (_elements.Count == 0)
            {
                _camera.X = ClientSize.Width / 2f;
                _camera.Y = ClientSize.Height / 2f;
                _camera.Zoom = 1f;
                Invalidate();
                return;
            }
            RectangleF? union = null;
            for (int i = 0; i < _elements.Count; i++)
            {
                RectangleF b = GeometryHelper.GetBounds(_elements[i], _measureGraphics);
                if (!b.IsEmpty)
                    union = union.HasValue ? RectangleF.Union(union.Value, b) : b;
            }
            if (!union.HasValue) return;
            float cw = Math.Max(100f, union.Value.Width);
            float ch = Math.Max(100f, union.Value.Height);
            float pad = 90f;
            float zoom = GeometryHelper.Clamp(Math.Min((ClientSize.Width - pad * 2f) / cw, (ClientSize.Height - pad * 2f) / ch), 0.15f, 2f);
            _camera.Zoom = zoom;
            _camera.X = ClientSize.Width / 2f - (union.Value.Left + union.Value.Width / 2f) * zoom;
            _camera.Y = ClientSize.Height / 2f - (union.Value.Top + union.Value.Height / 2f) * zoom;
            ScheduleSave();
            Invalidate();
        }

        // =========================================================
        // Images / Clipboard / Export
        // =========================================================
        private void InsertBitmap(Bitmap bmp, PointF? targetWorld)
        {
            if (bmp == null) return;
            byte[] pngBytes;
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                pngBytes = ms.ToArray();
            }
            string b64 = Convert.ToBase64String(pngBytes);
            float w = bmp.Width;
            float h = bmp.Height;
            float maxDim = Math.Min(ClientSize.Width * 0.65f, Math.Min(ClientSize.Height * 0.65f, 920f)) / _camera.Zoom;
            if (w > maxDim || h > maxDim)
            {
                float s = Math.Min(maxDim / w, maxDim / h);
                w *= s;
                h *= s;
            }
            PointF center = targetWorld.HasValue
                ? targetWorld.Value
                : ScreenToWorld(ClientSize.Width / 2f, ClientSize.Height / 2f);

            var el = new BoardElement
            {
                Type = ElementType.Image,
                X = center.X - w / 2f,
                Y = center.Y - h / 2f,
                W = w,
                H = h,
                ImageBase64 = b64
            };
            el.EnsureBitmap();
            _elements.Add(el);
            SetTool(ToolType.Select);
            _selectedIds.Clear();
            _selectedIds.Add(el.Id);
            CommitHistory();
            ShowToast(Tr("Скриншот добавлен", "Image added"));
            Invalidate();
        }

        private void PasteFromClipboard()
        {
            try
            {
                if (Clipboard.ContainsData("PNG"))
                {
                    var ms = Clipboard.GetData("PNG") as MemoryStream;
                    if (ms != null)
                    {
                        using (var bmp = new Bitmap(ms))
                        {
                            InsertBitmap(bmp, null);
                            return;
                        }
                    }
                }
                if (Clipboard.ContainsImage())
                {
                    using (var img = Clipboard.GetImage())
                    {
                        if (img != null)
                        {
                            using (var bmp = new Bitmap(img))
                            {
                                InsertBitmap(bmp, null);
                                return;
                            }
                        }
                    }
                }
                if (Clipboard.ContainsFileDropList())
                {
                    StringCollection files = Clipboard.GetFileDropList();
                    PointF center = ScreenToWorld(ClientSize.Width / 2f, ClientSize.Height / 2f);
                    float off = 0f;
                    foreach (string f in files)
                    {
                        if (IsImageFile(f))
                        {
                            using (var bmp = new Bitmap(f))
                                InsertBitmap(bmp, new PointF(center.X + off, center.Y + off));
                            off += 24f;
                        }
                    }
                    if (off > 0) return;
                }
                if (Clipboard.ContainsText())
                {
                    string txt = Clipboard.GetText();
                    if (!string.IsNullOrWhiteSpace(txt))
                    {
                        PointF center = ScreenToWorld(ClientSize.Width / 2f, ClientSize.Height / 2f);
                        var el = new BoardElement
                        {
                            Type = ElementType.Text,
                            X = center.X - 80f,
                            Y = center.Y - 14f,
                            Text = txt.TrimEnd(),
                            ColorHex = _activeColor,
                            FontSize = 20f
                        };
                        _elements.Add(el);
                        SetTool(ToolType.Select);
                        _selectedIds.Clear();
                        _selectedIds.Add(el.Id);
                        CommitHistory();
                        Invalidate();
                    }
                }
            }
            catch
            {
                ShowToast(Tr("Не удалось вставить из буфера", "Failed to paste from clipboard"));
            }
        }

        private static bool IsImageFile(string path)
        {
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif" || ext == ".tiff" || ext == ".webp";
        }

        private void PickImageFile()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = Tr("Вставить картинку или скриншот", "Insert image or screenshot");
                dlg.Filter = Tr("Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tiff|Все файлы|*.*",
                                "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tiff|All files|*.*");
                dlg.Multiselect = true;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    PointF center = ScreenToWorld(ClientSize.Width / 2f, ClientSize.Height / 2f);
                    float off = 0f;
                    foreach (string file in dlg.FileNames)
                    {
                        try
                        {
                            using (var bmp = new Bitmap(file))
                                InsertBitmap(bmp, new PointF(center.X + off, center.Y + off));
                            off += 24f;
                        }
                        catch { }
                    }
                }
            }
        }

        private void ExportPng(bool withGrid)
        {
            using (var bmp = BoardRenderer.BuildExportBitmap(_elements, withGrid))
            {
                if (bmp == null)
                {
                    ShowToast(Tr("Холст пока пуст", "Canvas is empty"));
                    return;
                }
                using (var dlg = new SaveFileDialog())
                {
                    dlg.Title = Tr("Сохранить PNG", "Save PNG");
                    dlg.Filter = Tr("PNG изображение|*.png", "PNG image|*.png");
                    dlg.FileName = "dotboard-" + DateTime.Now.ToString("yyyy-MM-dd") + ".png";
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        bmp.Save(dlg.FileName, ImageFormat.Png);
                        ShowToast(Tr("PNG сохранён", "PNG saved"));
                    }
                }
            }
        }

        private void CopyPngToClipboard()
        {
            using (var bmp = BoardRenderer.BuildExportBitmap(_elements, true))
            {
                if (bmp == null)
                {
                    ShowToast(Tr("Холст пока пуст", "Canvas is empty"));
                    return;
                }
                Clipboard.SetImage(bmp);
                ShowToast(Tr("Картинка скопирована в буфер", "Image copied to clipboard"));
            }
        }

        private void ExportJson()
        {
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = Tr("Сохранить файл доски", "Save board file");
                dlg.Filter = Tr("Файл DotBoard (*.json)|*.json", "DotBoard file (*.json)|*.json");
                dlg.FileName = "dotboard-" + DateTime.Now.ToString("yyyy-MM-dd") + ".json";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    var doc = BuildSaveSnapshot();
                    File.WriteAllText(dlg.FileName, CreateSerializer().Serialize(doc), System.Text.Encoding.UTF8);
                    ShowToast(Tr("Файл доски сохранён", "Board file saved"));
                }
            }
        }

        private void ImportJson()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = Tr("Открыть файл доски", "Open board file");
                dlg.Filter = Tr("Файл DotBoard (*.json)|*.json|Все файлы|*.*",
                                "DotBoard file (*.json)|*.json|All files|*.*");
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    LoadBoardFromFile(dlg.FileName, true);
                    ScheduleSave();
                    ShowToast(Tr("Доска загружена", "Board loaded"));
                }
            }
        }

        private void ClearBoard()
        {
            if (_elements.Count == 0) return;
            string pageName = (_pages.Count > 0 && _activePageIndex < _pages.Count)
                ? GetDisplayPageName(_pages[_activePageIndex], _activePageIndex)
                : Tr("текущую страницу", "current page");
            var res = MessageBox.Show(
                this,
                Tr("Очистить страницу «" + pageName + "»? Это действие можно отменить через Ctrl+Z.",
                   "Clear page \"" + pageName + "\"? You can undo this with Ctrl+Z."),
                "DotBoard", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (res == DialogResult.Yes)
            {
                for (int i = 0; i < _elements.Count; i++) _elements[i].DisposeTransientCaches();
                _elements.Clear();
                _selectedIds.Clear();
                _nextBadgeNum = 1;
                CommitHistory();
                ShowToast(Tr("Страница очищена", "Page cleared"));
                Invalidate();
            }
        }

        private void OpenCustomColorPicker()
        {
            using (var dlg = new ColorDialog())
            {
                dlg.FullOpen = true;
                dlg.Color = GeometryHelper.ParseHex(_activeColor);
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    string hex = string.Format("#{0:X2}{1:X2}{2:X2}", dlg.Color.R, dlg.Color.G, dlg.Color.B);
                    SetColorHex(hex);
                }
            }
        }

        // =========================================================
        // Inline Text Editor
        // =========================================================
        private void OpenTextEditor(float wx, float wy, BoardElement existing)
        {
            if (this.IsDisposed || _textEditor == null || _textEditor.IsDisposed) return;
            if (_editingTextId != null) CommitTextEditor();

            float presetFs = _strokeWidth <= 2f ? 16f : (_strokeWidth <= 4f ? 22f : 34f);
            // When creating new text while zoomed out, ensure the world font matches a readable screen size (1:1 WYSIWYG)
            float fs;
            if (existing != null)
            {
                fs = (existing.FontSize > 0 && !float.IsNaN(existing.FontSize) && !float.IsInfinity(existing.FontSize))
                    ? GeometryHelper.Clamp(existing.FontSize, 6f, 240f)
                    : 20f;
            }
            else
            {
                fs = GeometryHelper.Clamp(Math.Max(presetFs, 14f / Math.Max(0.1f, _camera.Zoom)), 12f, 180f);
            }

            string col = existing != null ? (existing.ColorHex ?? _activeColor) : _activeColor;
            int weight = existing != null ? existing.FontWeight : 0;
            PointF sp = WorldToScreen(wx, wy);

            _editingTextId = existing != null ? existing.Id : "__new__";
            _editingExistingEl = existing;
            _editingWorldPos = new PointF(wx, wy);
            _editingFontSize = fs;
            _editingColor = col;

            float editorPx = GeometryHelper.Clamp(fs * _camera.Zoom, 11f, 160f);
            Font nextFont = GeometryHelper.CreateTextFont(editorPx, weight);
            Font prevOwned = _editorFont;
            _textEditor.Font = nextFont;
            _editorFont = nextFont;
            if (prevOwned != null)
            {
                try { prevOwned.Dispose(); } catch { }
            }

            _textEditor.ForeColor = GeometryHelper.ParseHex(col);
            _textEditor.Text = existing != null ? GeometryHelper.NormalizeNewlinesToCrLf(existing.Text) : "";

            int maxLeft = Math.Max(8, ClientSize.Width - 110);
            int maxTop = Math.Max(8, ClientSize.Height - 50);
            int lx = (int)GeometryHelper.Clamp((float)Math.Round(sp.X), 8f, maxLeft);
            int ly = (int)GeometryHelper.Clamp((float)Math.Round(sp.Y), 8f, maxTop);
            _textEditor.Location = new Point(lx, ly);
            _textEditor.Visible = true;
            _textEditor.BringToFront();
            ResizeTextEditor();
            try
            {
                _textEditor.Focus();
                _textEditor.SelectionStart = _textEditor.Text.Length;
                _textEditor.SelectionLength = 0;
            }
            catch { }
            Invalidate();
        }

        private void ResizeTextEditor()
        {
            if (_textEditor == null || _textEditor.IsDisposed || !_textEditor.Visible || !_textEditor.IsHandleCreated) return;
            try
            {
                string txt = GeometryHelper.NormalizeNewlinesToLf(_textEditor.Text);
                string[] lines = txt.Split('\n');
                float maxW = 110f * _dpiScale;
                Font f = _textEditor.Font ?? this.Font;
                float lineH = Math.Max(16f, f.Height * 1.15f);
                using (var g = _textEditor.CreateGraphics())
                {
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string line = lines[i].Length == 0 ? " " : lines[i];
                        SizeF sz = g.MeasureString(line, f);
                        if (sz.Width + 28f > maxW) maxW = sz.Width + 28f;
                    }
                }
                int availW = Math.Max(110, ClientSize.Width - _textEditor.Left - 12);
                int availH = Math.Max(30, ClientSize.Height - _textEditor.Top - 12);
                int targetW = (int)Math.Min(Math.Max(availW, 110), Math.Ceiling(maxW));
                int targetH = (int)Math.Min(Math.Max(availH, 30), Math.Ceiling(Math.Max(lineH + 10f, lines.Length * lineH + 12f)));
                _textEditor.Width = Math.Max(60, Math.Min(4000, targetW));
                _textEditor.Height = Math.Max(24, Math.Min(2000, targetH));
            }
            catch { }
        }

        private void CommitTextEditor()
        {
            if (_editingTextId == null || _committingText) return;
            _committingText = true;
            try
            {
                string raw = (_textEditor != null && !_textEditor.IsDisposed) ? (_textEditor.Text ?? "") : "";
                string val = GeometryHelper.NormalizeNewlinesToLf(raw).TrimEnd();
                BoardElement existing = _editingExistingEl;
                PointF wpos = _editingWorldPos;
                float fs = _editingFontSize;
                string col = _editingColor;

                _editingTextId = null;
                _editingExistingEl = null;
                if (_textEditor != null && !_textEditor.IsDisposed)
                {
                    _textEditor.Visible = false;
                }
                if (!this.IsDisposed && this.IsHandleCreated)
                {
                    try { this.Focus(); } catch { }
                }

                if (existing != null)
                {
                    if (string.IsNullOrWhiteSpace(val))
                    {
                        existing.DisposeTransientCaches();
                        _elements.RemoveAll(e => e.Id == existing.Id);
                        _selectedIds.Remove(existing.Id);
                        CommitHistory();
                    }
                    else if (val != GeometryHelper.NormalizeNewlinesToLf(existing.Text))
                    {
                        existing.Text = val;
                        existing.InvalidateGeometry();
                        CommitHistory();
                    }
                }
                else if (!string.IsNullOrWhiteSpace(val))
                {
                    _elements.Add(new BoardElement
                    {
                        Type = ElementType.Text,
                        X = wpos.X,
                        Y = wpos.Y,
                        Text = val,
                        ColorHex = col,
                        FontSize = fs
                    });
                    CommitHistory();
                }
                if (!this.IsDisposed) Invalidate();
            }
            finally
            {
                _committingText = false;
            }
        }

        private void TextEditor_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                CommitTextEditor();
            }
            else if (e.KeyCode == Keys.Enter && e.Control)
            {
                e.SuppressKeyPress = true;
                CommitTextEditor();
            }
            else if (e.Control && e.KeyCode == Keys.A)
            {
                e.SuppressKeyPress = true;
                _textEditor.SelectAll();
            }
            else if (e.Control && e.KeyCode == Keys.Back)
            {
                // Avoid WinForms inserting a bogus box char (0x7F) on Ctrl+Backspace
                e.SuppressKeyPress = true;
                int pos = _textEditor.SelectionStart;
                if (_textEditor.SelectionLength > 0)
                {
                    _textEditor.SelectedText = "";
                }
                else if (pos > 0)
                {
                    string t = _textEditor.Text;
                    int i = pos - 1;
                    while (i > 0 && char.IsWhiteSpace(t[i])) i--;
                    while (i > 0 && !char.IsWhiteSpace(t[i - 1])) i--;
                    _textEditor.Text = t.Remove(i, pos - i);
                    _textEditor.SelectionStart = i;
                }
            }
        }

        // =========================================================
        // Selection Hit-Test Helpers
        // =========================================================
        private BoardElement HitTestTopElement(float wx, float wy, Graphics g)
        {
            for (int i = _elements.Count - 1; i >= 0; i--)
            {
                if (GeometryHelper.HitTest(_elements[i], wx, wy, _camera.Zoom, g))
                    return _elements[i];
            }
            return null;
        }

        private RectangleF? GetSelectionBounds(Graphics g)
        {
            if (_selectedIds.Count == 0) return null;
            RectangleF? union = null;
            for (int i = 0; i < _elements.Count; i++)
            {
                if (!_selectedIds.Contains(_elements[i].Id)) continue;
                RectangleF b = GeometryHelper.GetBounds(_elements[i], g);
                union = union.HasValue ? RectangleF.Union(union.Value, b) : b;
            }
            return union;
        }

        private HandleInfo? HitTestHandle(float wx, float wy, Graphics g)
        {
            if (_selectedIds.Count == 0 || _tool != ToolType.Select) return null;
            float hitR = (9f * _dpiScale) / _camera.Zoom;

            if (_selectedIds.Count == 1)
            {
                BoardElement single = null;
                for (int i = 0; i < _elements.Count; i++)
                {
                    if (_selectedIds.Contains(_elements[i].Id)) { single = _elements[i]; break; }
                }
                if (single != null && (single.Type == ElementType.Line || single.Type == ElementType.Arrow))
                {
                    if (GeometryHelper.Dist(wx, wy, single.X1, single.Y1) <= hitR)
                        return new HandleInfo { Name = "p1", X = single.X1, Y = single.Y1, Cursor = Cursors.Hand };
                    if (GeometryHelper.Dist(wx, wy, single.X2, single.Y2) <= hitR)
                        return new HandleInfo { Name = "p2", X = single.X2, Y = single.Y2, Cursor = Cursors.Hand };
                    return null;
                }
            }

            RectangleF? b = GetSelectionBounds(g);
            if (!b.HasValue) return null;
            float pad = 4f / _camera.Zoom;
            RectangleF padded = RectangleF.FromLTRB(b.Value.Left - pad, b.Value.Top - pad, b.Value.Right + pad, b.Value.Bottom + pad);
            var handles = GeometryHelper.GetResizeHandles(padded);
            for (int i = 0; i < handles.Count; i++)
            {
                if (Math.Abs(wx - handles[i].X) <= hitR && Math.Abs(wy - handles[i].Y) <= hitR)
                    return handles[i];
            }
            return null;
        }

        private void UpdateCursor(Point screenPt)
        {
            if (_hoveredBtn != null)
            {
                this.Cursor = _hoveredBtn.Enabled ? Cursors.Hand : Cursors.Default;
                return;
            }
            if (_spaceHeld || _tool == ToolType.Hand)
            {
                this.Cursor = _mode == InteractionMode.Pan ? Cursors.SizeAll : Cursors.Hand;
                return;
            }
            if (_tool == ToolType.Select)
            {
                PointF wpt = ScreenToWorld(screenPt.X, screenPt.Y);
                HandleInfo? h = HitTestHandle(wpt.X, wpt.Y, _measureGraphics);
                if (h.HasValue) { this.Cursor = h.Value.Cursor; return; }
                if (HitTestTopElement(wpt.X, wpt.Y, _measureGraphics) != null) { this.Cursor = Cursors.SizeAll; return; }
                this.Cursor = Cursors.Default;
                return;
            }
            if (_tool == ToolType.Text) { this.Cursor = Cursors.IBeam; return; }
            this.Cursor = Cursors.Cross;
        }

        // =========================================================
        // Mouse & Keyboard Input
        // =========================================================
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            // 1. Check HUD click first
            for (int i = _hudButtons.Count - 1; i >= 0; i--)
            {
                if (_hudButtons[i].Rect.Contains(e.Location))
                {
                    if (_hudButtons[i].Enabled && e.Button == MouseButtons.Left)
                    {
                        if (e.Clicks == 2 && _hudButtons[i].OnDoubleClick != null)
                            _hudButtons[i].OnDoubleClick();
                        else if (_hudButtons[i].OnClick != null)
                            _hudButtons[i].OnClick();
                    }
                    return;
                }
            }
            for (int i = 0; i < _hudBlockerRects.Count; i++)
            {
                if (_hudBlockerRects[i].Contains(e.Location))
                {
                    if (_showMinimap && _minimapRect.Contains(e.Location) && e.Button == MouseButtons.Left)
                    {
                        ClosePopups();
                        if (_editingTextId != null) CommitTextEditor();
                        _mode = InteractionMode.MinimapPan;
                        PanCameraToMinimapPoint(e.Location);
                    }
                    return;
                }
            }

            ClosePopups();
            if (_editingTextId != null) CommitTextEditor();

            PointF wpt = ScreenToWorld(e.X, e.Y);
            _lastWorld = wpt;

            // Panning: Hand, Space held, Middle, or Right mouse button
            if (_tool == ToolType.Hand || _spaceHeld || e.Button == MouseButtons.Middle || e.Button == MouseButtons.Right)
            {
                if (_mode != InteractionMode.Pan)
                {
                    _mode = InteractionMode.Pan;
                    _panButton = e.Button;
                    _lastPanScreen = e.Location;
                    UpdateCursor(e.Location);
                }
                return;
            }

            if (e.Button != MouseButtons.Left) return;

            if (_tool == ToolType.Select)
            {
                HandleInfo? h = HitTestHandle(wpt.X, wpt.Y, _measureGraphics);
                if (h.HasValue)
                {
                    if (h.Value.Name == "p1" || h.Value.Name == "p2")
                    {
                        BoardElement single = null;
                        for (int i = 0; i < _elements.Count; i++)
                        {
                            if (_selectedIds.Contains(_elements[i].Id)) { single = _elements[i]; break; }
                        }
                        _mode = InteractionMode.Endpoint;
                        _endpointEl = single;
                        _endpointHandle = h.Value.Name;
                        _movedFlag = false;
                        return;
                    }

                    RectangleF? box = GetSelectionBounds(_measureGraphics);
                    if (box.HasValue)
                    {
                        _mode = InteractionMode.Resize;
                        _resizeHandleName = h.Value.Name;
                        _resizeOrigBox = box.Value;
                        _resizeOrigEls = new Dictionary<string, BoardElement>();
                        for (int i = 0; i < _elements.Count; i++)
                        {
                            if (_selectedIds.Contains(_elements[i].Id))
                                _resizeOrigEls[_elements[i].Id] = _elements[i].Clone();
                        }
                        _movedFlag = false;
                        return;
                    }
                }

                BoardElement hit = HitTestTopElement(wpt.X, wpt.Y, _measureGraphics);
                if (hit != null)
                {
                    if (ModifierKeys.HasFlag(Keys.Shift))
                    {
                        if (_selectedIds.Contains(hit.Id)) _selectedIds.Remove(hit.Id);
                        else _selectedIds.Add(hit.Id);
                    }
                    else if (!_selectedIds.Contains(hit.Id))
                    {
                        _selectedIds.Clear();
                        _selectedIds.Add(hit.Id);
                    }
                    _mode = InteractionMode.Move;
                    _movedFlag = false;
                    Invalidate();
                    return;
                }

                if (!ModifierKeys.HasFlag(Keys.Shift)) _selectedIds.Clear();
                _mode = InteractionMode.Marquee;
                _marqueeStart = wpt;
                _marqueeCur = wpt;
                Invalidate();
                return;
            }

            if (_tool == ToolType.Pen || _tool == ToolType.Highlighter)
            {
                _mode = InteractionMode.Draw;
                _previewEl = new BoardElement
                {
                    Type = _tool == ToolType.Pen ? ElementType.Pen : ElementType.Highlighter,
                    ColorHex = _activeColor,
                    StrokeWidth = _strokeWidth
                };
                _previewEl.Points.Add(new PointFData(wpt.X, wpt.Y));
                Invalidate();
                return;
            }

            if (_tool == ToolType.Line || _tool == ToolType.Arrow)
            {
                _mode = InteractionMode.ShapeLine;
                _previewEl = new BoardElement
                {
                    Type = _tool == ToolType.Line ? ElementType.Line : ElementType.Arrow,
                    X1 = wpt.X, Y1 = wpt.Y, X2 = wpt.X, Y2 = wpt.Y,
                    ColorHex = _activeColor,
                    StrokeWidth = _strokeWidth
                };
                _marqueeStart = wpt;
                Invalidate();
                return;
            }

            if (_tool == ToolType.Rect || _tool == ToolType.Ellipse)
            {
                _mode = InteractionMode.ShapeBox;
                _previewEl = new BoardElement
                {
                    Type = _tool == ToolType.Rect ? ElementType.Rect : ElementType.Ellipse,
                    X = wpt.X, Y = wpt.Y, W = 0, H = 0,
                    ColorHex = _activeColor,
                    StrokeWidth = _strokeWidth,
                    Filled = _filled
                };
                _marqueeStart = wpt;
                Invalidate();
                return;
            }

            if (_tool == ToolType.Text)
            {
                BoardElement hit = HitTestTopElement(wpt.X, wpt.Y, _measureGraphics);
                if (hit != null && hit.Type == ElementType.Text)
                    OpenTextEditor(hit.X, hit.Y, hit);
                else
                    OpenTextEditor(wpt.X, wpt.Y, null);
                return;
            }

            if (_tool == ToolType.Stamp)
            {
                bool isBadge = _activeStamp == "badge";
                string symbol = isBadge ? _nextBadgeNum++.ToString() : _activeStamp;
                float size = _strokeWidth <= 2f ? 28f : (_strokeWidth <= 4f ? 38f : 54f);
                _elements.Add(new BoardElement
                {
                    Type = ElementType.Stamp,
                    X = wpt.X,
                    Y = wpt.Y,
                    Symbol = symbol,
                    IsBadge = isBadge,
                    ColorHex = _activeColor,
                    StampSize = size
                });
                CommitHistory();
                Invalidate();
                return;
            }

            if (_tool == ToolType.Eraser)
            {
                _mode = InteractionMode.Erase;
                _eraseMarked.Clear();
                BoardElement hit = HitTestTopElement(wpt.X, wpt.Y, _measureGraphics);
                if (hit != null) _eraseMarked.Add(hit.Id);
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_mode == InteractionMode.None)
            {
                HudButton prevHover = _hoveredBtn;
                _hoveredBtn = null;
                for (int i = _hudButtons.Count - 1; i >= 0; i--)
                {
                    if (_hudButtons[i].Rect.Contains(e.Location))
                    {
                        _hoveredBtn = _hudButtons[i];
                        break;
                    }
                }
                UpdateCursor(e.Location);
                if (prevHover != _hoveredBtn) Invalidate();
                return;
            }

            PointF wpt = ScreenToWorld(e.X, e.Y);
            bool shift = ModifierKeys.HasFlag(Keys.Shift);

            if (_mode == InteractionMode.MinimapPan)
            {
                PanCameraToMinimapPoint(e.Location);
                return;
            }

            if (_mode == InteractionMode.Pan)
            {
                _camera.X += e.X - _lastPanScreen.X;
                _camera.Y += e.Y - _lastPanScreen.Y;
                _lastPanScreen = e.Location;
                Invalidate();
                return;
            }

            if (_mode == InteractionMode.Move)
            {
                float dx = wpt.X - _lastWorld.X;
                float dy = wpt.Y - _lastWorld.Y;
                if (Math.Abs(dx) > 0 || Math.Abs(dy) > 0)
                {
                    for (int i = 0; i < _elements.Count; i++)
                    {
                        if (_selectedIds.Contains(_elements[i].Id))
                            GeometryHelper.MoveElement(_elements[i], dx, dy);
                    }
                    _lastWorld = wpt;
                    _movedFlag = true;
                    Invalidate();
                }
                return;
            }

            if (_mode == InteractionMode.Endpoint && _endpointEl != null)
            {
                float tx = wpt.X;
                float ty = wpt.Y;
                if (shift)
                {
                    float ax = _endpointHandle == "p1" ? _endpointEl.X2 : _endpointEl.X1;
                    float ay = _endpointHandle == "p1" ? _endpointEl.Y2 : _endpointEl.Y1;
                    double angle = Math.Round(Math.Atan2(ty - ay, tx - ax) / (Math.PI / 4.0)) * (Math.PI / 4.0);
                    float r = GeometryHelper.Dist(ax, ay, tx, ty);
                    tx = ax + (float)Math.Cos(angle) * r;
                    ty = ay + (float)Math.Sin(angle) * r;
                }
                if (_endpointHandle == "p1") { _endpointEl.X1 = tx; _endpointEl.Y1 = ty; }
                else { _endpointEl.X2 = tx; _endpointEl.Y2 = ty; }
                _endpointEl.InvalidateGeometry();
                _movedFlag = true;
                Invalidate();
                return;
            }

            if (_mode == InteractionMode.Resize && _resizeOrigEls != null)
            {
                RectangleF ob = _resizeOrigBox;
                float minX = ob.Left, minY = ob.Top, maxX = ob.Right, maxY = ob.Bottom;
                float minSize = 8f / _camera.Zoom;
                if (_resizeHandleName.Contains("w")) minX = Math.Min(wpt.X, ob.Right - minSize);
                if (_resizeHandleName.Contains("e")) maxX = Math.Max(wpt.X, ob.Left + minSize);
                if (_resizeHandleName.Contains("n")) minY = Math.Min(wpt.Y, ob.Bottom - minSize);
                if (_resizeHandleName.Contains("s")) maxY = Math.Max(wpt.Y, ob.Top + minSize);

                bool isCorner = _resizeHandleName.Length == 2;
                bool singleImg = _selectedIds.Count == 1;
                if (singleImg)
                {
                    foreach (var kv in _resizeOrigEls)
                    {
                        if (kv.Value.Type != ElementType.Image) singleImg = false;
                        break;
                    }
                }
                if (isCorner && (singleImg ? !shift : shift))
                {
                    float ow = Math.Max(1f, ob.Width);
                    float oh = Math.Max(1f, ob.Height);
                    float ratio = ow / oh;
                    float nw = maxX - minX;
                    float nh = maxY - minY;
                    if (nw / nh > ratio) nw = nh * ratio;
                    else nh = nw / ratio;
                    if (_resizeHandleName.Contains("w")) minX = ob.Right - nw; else maxX = ob.Left + nw;
                    if (_resizeHandleName.Contains("n")) minY = ob.Bottom - nh; else maxY = ob.Top + nh;
                }

                RectangleF nb = RectangleF.FromLTRB(minX, minY, maxX, maxY);
                for (int i = 0; i < _elements.Count; i++)
                {
                    BoardElement orig;
                    if (_resizeOrigEls.TryGetValue(_elements[i].Id, out orig))
                    {
                        _elements[i] = GeometryHelper.ScaleElementFromBox(orig, ob, nb);
                    }
                }
                _movedFlag = true;
                Invalidate();
                return;
            }

            if (_mode == InteractionMode.Marquee)
            {
                _marqueeCur = wpt;
                RectangleF box = RectangleF.FromLTRB(
                    Math.Min(_marqueeStart.X, _marqueeCur.X),
                    Math.Min(_marqueeStart.Y, _marqueeCur.Y),
                    Math.Max(_marqueeStart.X, _marqueeCur.X),
                    Math.Max(_marqueeStart.Y, _marqueeCur.Y)
                );
                _selectedIds.Clear();
                for (int i = 0; i < _elements.Count; i++)
                {
                    RectangleF eb = GeometryHelper.GetBounds(_elements[i], _measureGraphics);
                    if (eb.IntersectsWith(box)) _selectedIds.Add(_elements[i].Id);
                }
                Invalidate();
                return;
            }

            if (_mode == InteractionMode.Draw && _previewEl != null)
            {
                var last = _previewEl.Points[_previewEl.Points.Count - 1];
                if (GeometryHelper.Dist(last.X, last.Y, wpt.X, wpt.Y) >= 1.5f / _camera.Zoom)
                {
                    _previewEl.Points.Add(new PointFData(wpt.X, wpt.Y));
                    Invalidate();
                }
                return;
            }

            if (_mode == InteractionMode.ShapeLine && _previewEl != null)
            {
                float tx = wpt.X, ty = wpt.Y;
                if (shift)
                {
                    double angle = Math.Round(Math.Atan2(ty - _marqueeStart.Y, tx - _marqueeStart.X) / (Math.PI / 4.0)) * (Math.PI / 4.0);
                    float r = GeometryHelper.Dist(_marqueeStart.X, _marqueeStart.Y, tx, ty);
                    tx = _marqueeStart.X + (float)Math.Cos(angle) * r;
                    ty = _marqueeStart.Y + (float)Math.Sin(angle) * r;
                }
                _previewEl.X2 = tx;
                _previewEl.Y2 = ty;
                _previewEl.InvalidateGeometry();
                Invalidate();
                return;
            }

            if (_mode == InteractionMode.ShapeBox && _previewEl != null)
            {
                float dx = wpt.X - _marqueeStart.X;
                float dy = wpt.Y - _marqueeStart.Y;
                if (shift)
                {
                    float side = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    dx = (dx >= 0 ? 1f : -1f) * side;
                    dy = (dy >= 0 ? 1f : -1f) * side;
                }
                _previewEl.X = dx >= 0 ? _marqueeStart.X : _marqueeStart.X + dx;
                _previewEl.Y = dy >= 0 ? _marqueeStart.Y : _marqueeStart.Y + dy;
                _previewEl.W = Math.Abs(dx);
                _previewEl.H = Math.Abs(dy);
                _previewEl.InvalidateGeometry();
                Invalidate();
                return;
            }

            if (_mode == InteractionMode.Erase)
            {
                for (int i = _elements.Count - 1; i >= 0; i--)
                {
                    var el = _elements[i];
                    if (!_eraseMarked.Contains(el.Id) && GeometryHelper.HitTest(el, wpt.X, wpt.Y, _camera.Zoom, _measureGraphics))
                    {
                        _eraseMarked.Add(el.Id);
                        Invalidate();
                    }
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_mode == InteractionMode.None) return;

            if (_mode == InteractionMode.Pan && e.Button != _panButton && (Control.MouseButtons & _panButton) != MouseButtons.None)
            {
                return;
            }

            var finishedMode = _mode;
            _mode = InteractionMode.None;
            _panButton = MouseButtons.None;

            if (finishedMode == InteractionMode.Pan || finishedMode == InteractionMode.MinimapPan)
            {
                ScheduleSave();
            }
            else if ((finishedMode == InteractionMode.Move || finishedMode == InteractionMode.Resize || finishedMode == InteractionMode.Endpoint) && _movedFlag)
            {
                CommitHistory();
            }
            else if (finishedMode == InteractionMode.Draw && _previewEl != null)
            {
                _elements.Add(_previewEl);
                _previewEl = null;
                CommitHistory();
            }
            else if (finishedMode == InteractionMode.ShapeLine && _previewEl != null)
            {
                if (GeometryHelper.Dist(_previewEl.X1, _previewEl.Y1, _previewEl.X2, _previewEl.Y2) > 3f / _camera.Zoom)
                {
                    _elements.Add(_previewEl);
                    CommitHistory();
                }
                _previewEl = null;
            }
            else if (finishedMode == InteractionMode.ShapeBox && _previewEl != null)
            {
                if (_previewEl.W > 4f / _camera.Zoom || _previewEl.H > 4f / _camera.Zoom)
                {
                    _elements.Add(_previewEl);
                    CommitHistory();
                }
                _previewEl = null;
            }
            else if (finishedMode == InteractionMode.Erase && _eraseMarked.Count > 0)
            {
                _elements.RemoveAll(el => _eraseMarked.Contains(el.Id));
                _selectedIds.Clear();
                _eraseMarked.Clear();
                CommitHistory();
            }

            _resizeOrigEls = null;
            _endpointEl = null;
            UpdateCursor(e.Location);
            Invalidate();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            for (int i = _hudButtons.Count - 1; i >= 0; i--)
            {
                if (_hudButtons[i].Rect.Contains(e.Location))
                {
                    if (_hudButtons[i].OnDoubleClick != null) _hudButtons[i].OnDoubleClick();
                    return;
                }
            }
            if (_tool == ToolType.Select && e.Button == MouseButtons.Left)
            {
                PointF wpt = ScreenToWorld(e.X, e.Y);
                BoardElement hit = HitTestTopElement(wpt.X, wpt.Y, _measureGraphics);
                if (hit != null && hit.Type == ElementType.Text)
                    OpenTextEditor(hit.X, hit.Y, hit);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_editingTextId != null) CommitTextEditor();
            _zoomSettling = true;
            _zoomSettleTimer.Stop();
            _zoomSettleTimer.Start();
            Point pt = this.PointToClient(Cursor.Position);
            float factor = (float)Math.Exp(e.Delta * 0.0009);
            factor = GeometryHelper.Clamp(factor, 0.85f, 1.18f);
            ZoomAt(pt.X, pt.Y, _camera.Zoom * factor);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_textEditor.Visible) return;

            if (e.KeyCode == Keys.Space)
            {
                e.SuppressKeyPress = true;
                if (!_spaceHeld)
                {
                    _spaceHeld = true;
                    UpdateCursor(PointToClient(Cursor.Position));
                }
                return;
            }

            if (e.Control && e.KeyCode == Keys.PageUp)
            {
                e.SuppressKeyPress = true;
                SwitchToPage(_activePageIndex - 1, true);
                return;
            }
            if (e.Control && e.KeyCode == Keys.PageDown)
            {
                e.SuppressKeyPress = true;
                SwitchToPage(_activePageIndex + 1, true);
                return;
            }
            if (e.Alt && e.KeyCode == Keys.Left)
            {
                e.SuppressKeyPress = true;
                SwitchToPage(_activePageIndex - 1, true);
                return;
            }
            if (e.Alt && e.KeyCode == Keys.Right)
            {
                e.SuppressKeyPress = true;
                SwitchToPage(_activePageIndex + 1, true);
                return;
            }
            if (e.Control && e.KeyCode == Keys.N)
            {
                e.SuppressKeyPress = true;
                AddNewPage();
                return;
            }

            if (e.Control && e.KeyCode == Keys.V)
            {
                e.SuppressKeyPress = true;
                PasteFromClipboard();
                return;
            }
            if (e.Control && e.KeyCode == Keys.Z)
            {
                e.SuppressKeyPress = true;
                if (e.Shift) Redo();
                else Undo();
                return;
            }
            if (e.Control && e.KeyCode == Keys.Y)
            {
                e.SuppressKeyPress = true;
                Redo();
                return;
            }
            if (e.Control && e.KeyCode == Keys.D)
            {
                e.SuppressKeyPress = true;
                DuplicateSelected();
                return;
            }
            if (e.Control && e.KeyCode == Keys.A)
            {
                e.SuppressKeyPress = true;
                SetTool(ToolType.Select);
                _selectedIds.Clear();
                for (int i = 0; i < _elements.Count; i++) _selectedIds.Add(_elements[i].Id);
                Invalidate();
                return;
            }

            if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back)
            {
                if (_selectedIds.Count > 0)
                {
                    e.SuppressKeyPress = true;
                    DeleteSelected();
                }
                return;
            }

            if (e.KeyCode == Keys.Escape)
            {
                ClosePopups();
                _selectedIds.Clear();
                Invalidate();
                return;
            }

            if (e.KeyCode == Keys.OemCloseBrackets) { BringSelectionToFront(); return; }
            if (e.KeyCode == Keys.OemOpenBrackets) { SendSelectionToBack(); return; }

            if (e.Control || e.Alt) return;

            switch (e.KeyCode)
            {
                case Keys.V: case Keys.D1: SetTool(ToolType.Select); break;
                case Keys.H: SetTool(ToolType.Hand); break;
                case Keys.P: case Keys.D2: SetTool(ToolType.Pen); break;
                case Keys.M: case Keys.D3: SetTool(ToolType.Highlighter); break;
                case Keys.L: case Keys.D4: SetTool(ToolType.Line); break;
                case Keys.A: case Keys.D5: SetTool(ToolType.Arrow); break;
                case Keys.O: case Keys.D6: SetTool(ToolType.Ellipse); break;
                case Keys.R: case Keys.D7: SetTool(ToolType.Rect); break;
                case Keys.T: case Keys.D8: SetTool(ToolType.Text); break;
                case Keys.S: case Keys.D9: SetTool(ToolType.Stamp); break;
                case Keys.E: case Keys.D0: SetTool(ToolType.Eraser); break;
                case Keys.I: PickImageFile(); break;
                case Keys.Home: FitContent(); break;
            }
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (e.KeyCode == Keys.Space)
            {
                _spaceHeld = false;
                UpdateCursor(PointToClient(Cursor.Position));
            }
        }

        protected override void OnDragEnter(DragEventArgs drgevent)
        {
            base.OnDragEnter(drgevent);
            if (drgevent.Data.GetDataPresent(DataFormats.FileDrop))
            {
                drgevent.Effect = DragDropEffects.Copy;
                _isDraggingFile = true;
                Invalidate();
            }
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            _isDraggingFile = false;
            Invalidate();
        }

        protected override void OnDragDrop(DragEventArgs drgevent)
        {
            base.OnDragDrop(drgevent);
            _isDraggingFile = false;
            string[] files = drgevent.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) { Invalidate(); return; }
            Point client = PointToClient(new Point(drgevent.X, drgevent.Y));
            PointF wpt = ScreenToWorld(client.X, client.Y);
            float off = 0f;
            for (int i = 0; i < files.Length; i++)
            {
                if (IsImageFile(files[i]))
                {
                    try
                    {
                        using (var bmp = new Bitmap(files[i]))
                            InsertBitmap(bmp, new PointF(wpt.X + off, wpt.Y + off));
                        off += 24f;
                    }
                    catch { }
                }
            }
            Invalidate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_editingTextId != null) CommitTextEditor();
            _saveTimer.Stop();
            if (_dirty || _isSaving)
            {
                SaveBoardNow();
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopFlipAnimation();
                if (_saveTimer != null) _saveTimer.Dispose();
                if (_toastTimer != null) _toastTimer.Dispose();
                if (_zoomSettleTimer != null) _zoomSettleTimer.Dispose();
                if (_flipTimer != null) _flipTimer.Dispose();
                if (_editorFont != null) { _editorFont.Dispose(); _editorFont = null; }
                if (_measureGraphics != null) _measureGraphics.Dispose();
                if (_measureBmp != null) _measureBmp.Dispose();
                if (_dotGridCache != null) _dotGridCache.Dispose();
                for (int p = 0; p < _pages.Count; p++)
                {
                    var els = _pages[p].Elements;
                    if (els == null) continue;
                    for (int i = 0; i < els.Count; i++)
                        els[i].DisposeTransientCaches();
                }
            }
            base.Dispose(disposing);
        }

        // =========================================================
        // Rendering & HUD
        // =========================================================
        private void RenderWorldLayer(Graphics g, int width, int height, bool fastQuality)
        {
            // 1. Ultra-fast tiled anti-aliased dot grid (rebuilt only when zoom changes)
            _dotGridCache.Draw(g, width, height, _camera, true);

            // 2. World elements (with viewport frustum culling)
            float viewPad = 24f / _camera.Zoom;
            RectangleF viewWorld = new RectangleF(
                -_camera.X / _camera.Zoom - viewPad,
                -_camera.Y / _camera.Zoom - viewPad,
                width / _camera.Zoom + viewPad * 2f,
                height / _camera.Zoom + viewPad * 2f
            );

            GraphicsState state = g.Save();
            g.TranslateTransform(_camera.X, _camera.Y);
            g.ScaleTransform(_camera.Zoom, _camera.Zoom);

            // Subtle origin marker (0, 0) on the grid
            if (viewWorld.Contains(0f, 0f) || (viewWorld.Left <= 20f && viewWorld.Right >= -20f && viewWorld.Top <= 20f && viewWorld.Bottom >= -20f))
            {
                float cr = 5f / _camera.Zoom;
                using (var op = new Pen(Color.FromArgb(80, 59, 130, 246), 1.2f / _camera.Zoom))
                {
                    g.DrawEllipse(op, -cr, -cr, cr * 2f, cr * 2f);
                    g.DrawLine(op, -cr * 1.7f, 0f, cr * 1.7f, 0f);
                    g.DrawLine(op, 0f, -cr * 1.7f, 0f, cr * 1.7f);
                }
            }

            _visibleElementCount = 0;
            for (int i = 0; i < _elements.Count; i++)
            {
                var el = _elements[i];
                RectangleF eb = GeometryHelper.GetBounds(el, _measureGraphics);
                if (!eb.IsEmpty && !eb.IntersectsWith(viewWorld)) continue;

                _visibleElementCount++;
                bool dimmed = (_mode == InteractionMode.Erase) && _eraseMarked.Contains(el.Id);
                BoardRenderer.RenderElement(g, el, _camera.Zoom, dimmed, _editingTextId, fastQuality, _camera);
            }

            if (_previewEl != null)
            {
                BoardRenderer.RenderElement(g, _previewEl, _camera.Zoom, false, null, fastQuality, _camera);
            }

            if (_mode == InteractionMode.Marquee)
            {
                float mx = Math.Min(_marqueeStart.X, _marqueeCur.X);
                float my = Math.Min(_marqueeStart.Y, _marqueeCur.Y);
                float mw = Math.Abs(_marqueeCur.X - _marqueeStart.X);
                float mh = Math.Abs(_marqueeCur.Y - _marqueeStart.Y);
                using (var fill = new SolidBrush(Color.FromArgb(20, 37, 99, 235)))
                using (var pen = new Pen(Color.FromArgb(37, 99, 235), 1.2f / _camera.Zoom))
                {
                    g.FillRectangle(fill, mx, my, mw, mh);
                    g.DrawRectangle(pen, mx, my, mw, mh);
                }
            }

            if (_tool == ToolType.Select)
            {
                BoardRenderer.RenderSelectionOverlay(g, _elements, _selectedIds, _camera.Zoom);
            }
            g.Restore(state);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            _dpiScale = Math.Max(1f, g.DpiX / 96f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            int cw = ClientSize.Width;
            int ch = ClientSize.Height;

            if (_isFlipping && _flipOldBmp != null && _flipNewBmp != null)
            {
                double t = Math.Max(0.0, Math.Min(1.0, (DateTime.UtcNow - _flipStartUtc).TotalMilliseconds / FlipDurationMs));
                // Ease-out cubic for a crisp tactile paper-turn feel
                float ease = (float)(1.0 - Math.Pow(1.0 - t, 3.0));
                int offset = (int)Math.Round(ease * cw);
                int oldX = _flipDir > 0 ? -offset : offset;
                int newX = _flipDir > 0 ? (cw - offset) : (-cw + offset);

                var prevComp = g.CompositingMode;
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImageUnscaled(_flipOldBmp, oldX, 0);
                g.DrawImageUnscaled(_flipNewBmp, newX, 0);
                g.CompositingMode = prevComp;

                // Subtle page-edge shadow and dim on outgoing sheet
                int dimAlpha = (int)Math.Round(ease * 38f);
                if (dimAlpha > 0)
                {
                    using (var dim = new SolidBrush(Color.FromArgb(dimAlpha, 15, 23, 42)))
                    {
                        if (_flipDir > 0)
                            g.FillRectangle(dim, 0, 0, Math.Max(0, newX), ch);
                        else
                            g.FillRectangle(dim, Math.Min(cw, newX + cw), 0, Math.Max(0, cw - (newX + cw)), ch);
                    }
                }
                int edgeX = _flipDir > 0 ? newX : newX + cw;
                int shadowW = Math.Max(10, (int)Math.Round(18 * _dpiScale));
                if (edgeX > 0 && edgeX < cw)
                {
                    Rectangle sr = _flipDir > 0
                        ? new Rectangle(edgeX - shadowW, 0, shadowW, ch)
                        : new Rectangle(edgeX, 0, shadowW, ch);
                    using (var lgb = new LinearGradientBrush(
                        sr,
                        _flipDir > 0 ? Color.FromArgb(0, 0, 0, 0) : Color.FromArgb(42, 0, 0, 0),
                        _flipDir > 0 ? Color.FromArgb(42, 0, 0, 0) : Color.FromArgb(0, 0, 0, 0),
                        LinearGradientMode.Horizontal))
                    {
                        g.FillRectangle(lgb, sr);
                    }
                }
            }
            else
            {
                bool fastQuality = (_mode == InteractionMode.Pan || _mode == InteractionMode.Move || _mode == InteractionMode.Resize || _mode == InteractionMode.MinimapPan || _zoomSettling);
                RenderWorldLayer(g, cw, ch, fastQuality);
            }

            // 3. Floating Minimalist HUD
            DrawHUD(g);

            // 4. Drag overlay
            if (_isDraggingFile)
            {
                float pad = 16f * _dpiScale;
                using (var fill = new SolidBrush(Color.FromArgb(215, 239, 246, 255)))
                using (var pen = new Pen(Color.FromArgb(37, 99, 235), 2f * _dpiScale) { DashStyle = DashStyle.Dash })
                using (var path = BoardRenderer.CreateRoundedRectPath(pad, pad, cw - pad * 2f, ch - pad * 2f, 18f * _dpiScale))
                using (var font = new Font("Segoe UI", 16f * _dpiScale, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var fg = new SolidBrush(Color.FromArgb(37, 99, 235)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                    g.DrawString(Tr("Отпустите картинку, чтобы вставить на холст", "Drop image to insert onto canvas"), font, fg, ClientRectangle, sf);
                }
            }
        }

        private void DrawPillSurface(Graphics g, RectangleF r, float radius)
        {
            _hudBlockerRects.Add(r);
            using (var shadowPath = BoardRenderer.CreateRoundedRectPath(r.X, r.Y + 2f * _dpiScale, r.Width, r.Height, radius))
            using (var shadowBrush = new SolidBrush(Color.FromArgb(16, 0, 0, 0)))
            {
                g.FillPath(shadowBrush, shadowPath);
            }
            using (var path = BoardRenderer.CreateRoundedRectPath(r.X, r.Y, r.Width, r.Height, radius))
            using (var bg = new SolidBrush(Color.FromArgb(245, 255, 255, 255)))
            using (var border = new Pen(Color.FromArgb(228, 228, 231), 1f * _dpiScale))
            {
                g.FillPath(bg, path);
                g.DrawPath(border, path);
            }
        }

        private void RegisterButton(RectangleF r, string tooltip, Action onClick, Action onDoubleClick, bool enabled)
        {
            _hudButtons.Add(new HudButton
            {
                Rect = r,
                Tooltip = tooltip,
                OnClick = onClick,
                OnDoubleClick = onDoubleClick,
                Enabled = enabled
            });
        }

        private void DrawHUD(Graphics g)
        {
            _hudButtons.Clear();
            _hudBlockerRects.Clear();

            float s = _dpiScale;
            float margin = 14f * s;

            // --- TOP LEFT: Brand + Save status + Language toggle + Help ---
            float tlH = 38f * s;
            string statusText = _isSaving ? Tr("Сохранение...", "Saving...") : Tr("Сохранено", "Saved");
            float statusW;
            using (var fMeasure = new Font("Segoe UI", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel))
                statusW = g.MeasureString(statusText, fMeasure).Width;
            float langBtnW = 30f * s;
            float helpBtnW = 28f * s;
            float tlW = Math.Max(220f * s, 90f * s + statusW + 10f * s + langBtnW + 4f * s + helpBtnW + 8f * s);
            RectangleF tlRect = new RectangleF(margin, margin, tlW, tlH);
            DrawPillSurface(g, tlRect, 12f * s);

            Color dotColor = _isSaving ? Color.FromArgb(245, 158, 11) : Color.FromArgb(34, 197, 94);
            using (var dotBrush = new SolidBrush(dotColor))
                g.FillEllipse(dotBrush, tlRect.X + 12f * s, tlRect.Y + (tlH - 7f * s) / 2f, 7f * s, 7f * s);

            using (var fBrand = new Font("Segoe UI", 12.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fMuted = new Font("Segoe UI", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var bText = new SolidBrush(Color.FromArgb(24, 24, 27)))
            using (var bMuted = new SolidBrush(Color.FromArgb(113, 113, 122)))
            {
                g.DrawString("DotBoard", fBrand, bText, tlRect.X + 25f * s, tlRect.Y + 10.5f * s);
                g.DrawString(statusText, fMuted, bMuted, tlRect.X + 90f * s, tlRect.Y + 11.5f * s);
            }

            RectangleF helpBtnR = new RectangleF(tlRect.Right - helpBtnW - 4f * s, tlRect.Y + 5f * s, helpBtnW, 28f * s);
            RectangleF langBtnR = new RectangleF(helpBtnR.X - langBtnW - 4f * s, tlRect.Y + 5f * s, langBtnW, 28f * s);
            DrawHudDivider(g, langBtnR.X - 4f * s, tlRect.Y + 9f * s, 20f * s);

            DrawTextButton(g, langBtnR, _isEnglish ? "EN" : "RU", false);
            RegisterButton(langBtnR, Tr("Переключить язык (RU / EN)", "Switch language (RU / EN)"), ToggleLanguage, null, true);

            DrawIconButton(g, helpBtnR, "?", _helpPopupOpen, true, Tr("Подсказки и горячие клавиши", "Shortcuts & help"));
            RegisterButton(helpBtnR, Tr("Подсказки и горячие клавиши", "Shortcuts & help"), () =>
            {
                bool next = !_helpPopupOpen; ClosePopups(); _helpPopupOpen = next; Invalidate();
            }, null, true);

            // --- TOP RIGHT: Undo, Redo, Zoom, Locate Content, Menu ---
            float trH = 38f * s;
            float trW = 260f * s;
            RectangleF trRect = new RectangleF(ClientSize.Width - margin - trW, margin, trW, trH);
            DrawPillSurface(g, trRect, 12f * s);

            float cx = trRect.X + 6f * s;
            float btnS = 28f * s;
            float by = trRect.Y + 5f * s;

            bool canUndo = _historyIndex > 0;
            bool canRedo = _historyIndex < _history.Count - 1;

            RectangleF undoR = new RectangleF(cx, by, btnS, btnS);
            DrawIconButton(g, undoR, "undo", false, canUndo, Tr("Отменить (Ctrl+Z)", "Undo (Ctrl+Z)"));
            RegisterButton(undoR, Tr("Отменить (Ctrl+Z)", "Undo (Ctrl+Z)"), Undo, null, canUndo);
            cx += btnS + 2f * s;

            RectangleF redoR = new RectangleF(cx, by, btnS, btnS);
            DrawIconButton(g, redoR, "redo", false, canRedo, Tr("Повторить (Ctrl+Y)", "Redo (Ctrl+Y)"));
            RegisterButton(redoR, Tr("Повторить (Ctrl+Y)", "Redo (Ctrl+Y)"), Redo, null, canRedo);
            cx += btnS + 6f * s;

            DrawHudDivider(g, cx, trRect.Y + 9f * s, 20f * s);
            cx += 6f * s;

            RectangleF zoomOutR = new RectangleF(cx, by, btnS, btnS);
            DrawIconButton(g, zoomOutR, "minus", false, true, Tr("Отдалить", "Zoom out"));
            RegisterButton(zoomOutR, Tr("Отдалить", "Zoom out"), () => ZoomAt(ClientSize.Width / 2f, ClientSize.Height / 2f, _camera.Zoom / 1.25f), null, true);
            cx += btnS + 2f * s;

            RectangleF zoomResetR = new RectangleF(cx, by, 48f * s, btnS);
            DrawTextButton(g, zoomResetR, Math.Round(_camera.Zoom * 100f) + "%", false);
            RegisterButton(zoomResetR, Tr("100% (двойной клик — показать всё)", "100% (double-click to fit all)"),
                () => ZoomAt(ClientSize.Width / 2f, ClientSize.Height / 2f, 1f),
                FitContent, true);
            cx += 48f * s + 2f * s;

            RectangleF zoomInR = new RectangleF(cx, by, btnS, btnS);
            DrawIconButton(g, zoomInR, "plus", false, true, Tr("Приблизить", "Zoom in"));
            RegisterButton(zoomInR, Tr("Приблизить", "Zoom in"), () => ZoomAt(ClientSize.Width / 2f, ClientSize.Height / 2f, _camera.Zoom * 1.25f), null, true);
            cx += btnS + 2f * s;

            RectangleF homeR = new RectangleF(cx, by, btnS, btnS);
            DrawIconButton(g, homeR, "target", false, true, Tr("К записям (Home)", "Go to notes (Home)"));
            RegisterButton(homeR, Tr("К записям (Home)", "Go to notes (Home)"), FitContent, null, true);
            cx += btnS + 6f * s;

            DrawHudDivider(g, cx, trRect.Y + 9f * s, 20f * s);
            cx += 6f * s;

            RectangleF menuR = new RectangleF(cx, by, btnS, btnS);
            DrawIconButton(g, menuR, "dots", _menuPopupOpen, true, Tr("Экспорт и действия", "Export & actions"));
            RegisterButton(menuR, Tr("Экспорт и действия", "Export & actions"), () =>
            {
                bool next = !_menuPopupOpen; ClosePopups(); _menuPopupOpen = next; Invalidate();
            }, null, true);

            // --- TOP CENTER: Return to notes pill when all elements are off-screen ---
            if (_elements.Count > 0 && _visibleElementCount == 0)
            {
                PointF mainCenter = GetMainWritingCenter();
                PointF viewCenter = ScreenToWorld(ClientSize.Width / 2f, ClientSize.Height / 2f);
                string dirArrow = GetDirectionArrow(mainCenter.X - viewCenter.X, mainCenter.Y - viewCenter.Y);
                string label = Tr("⌖  Вернуться к записям  ", "⌖  Return to notes  ") + dirArrow;
                using (var f = new Font("Segoe UI", 12f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    SizeF sz = g.MeasureString(label, f);
                    float rw = sz.Width + 24f * s;
                    float rh = 34f * s;
                    RectangleF rr = new RectangleF((ClientSize.Width - rw) / 2f, margin + 2f * s, rw, rh);
                    bool hover = (_hoveredBtn != null && _hoveredBtn.Rect == rr);
                    using (var p = BoardRenderer.CreateRoundedRectPath(rr.X, rr.Y, rr.Width, rr.Height, rh / 2f))
                    using (var bg = new SolidBrush(hover ? Color.FromArgb(29, 78, 216) : Color.FromArgb(37, 99, 235)))
                    using (var fg = new SolidBrush(Color.White))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.FillPath(bg, p);
                        g.DrawString(label, f, fg, rr, sf);
                    }
                    _hudBlockerRects.Add(rr);
                    RegisterButton(rr, Tr("Нажмите, чтобы вернуться туда, где ваши записи (Home)", "Click to return to your notes (Home)"), FitContent, null, true);
                }
            }

            // --- BOTTOM STACK ---
            // 1. Main Dock
            float dockH = 46f * s;
            float toolBtn = 34f * s;
            float toolGap = 3f * s;
            int toolCount = 12; // 11 tools + Insert Image
            float dockW = toolCount * toolBtn + (toolCount - 1) * toolGap + 24f * s;
            RectangleF dockRect = new RectangleF((ClientSize.Width - dockW) / 2f, ClientSize.Height - margin - dockH, dockW, dockH);
            DrawPillSurface(g, dockRect, 16f * s);

            float tx = dockRect.X + 6f * s;
            float ty = dockRect.Y + 6f * s;

            var toolItems = new[]
            {
                new { Tool = (ToolType?)ToolType.Select, Icon = "select", Tip = Tr("Выделение и перемещение (V)", "Select & move (V)") },
                new { Tool = (ToolType?)ToolType.Hand, Icon = "hand", Tip = Tr("Рука — двигать холст (H / Пробел)", "Hand — pan canvas (H / Space)") },
                new { Tool = (ToolType?)null, Icon = "div", Tip = "" },
                new { Tool = (ToolType?)ToolType.Pen, Icon = "pen", Tip = Tr("Карандаш (P)", "Pen (P)") },
                new { Tool = (ToolType?)ToolType.Highlighter, Icon = "marker", Tip = Tr("Маркер (M)", "Highlighter (M)") },
                new { Tool = (ToolType?)ToolType.Line, Icon = "line", Tip = Tr("Линия / палочка (L)", "Line (L)") },
                new { Tool = (ToolType?)ToolType.Arrow, Icon = "arrow", Tip = Tr("Стрелка (A)", "Arrow (A)") },
                new { Tool = (ToolType?)ToolType.Ellipse, Icon = "circle", Tip = Tr("Круг / овал (O)", "Ellipse (O)") },
                new { Tool = (ToolType?)ToolType.Rect, Icon = "rect", Tip = Tr("Прямоугольник (R)", "Rectangle (R)") },
                new { Tool = (ToolType?)ToolType.Text, Icon = "text", Tip = Tr("Текст (T)", "Text (T)") },
                new { Tool = (ToolType?)ToolType.Stamp, Icon = "stamp", Tip = Tr("Знаки и номера (S)", "Stamps & numbers (S)") },
                new { Tool = (ToolType?)ToolType.Eraser, Icon = "eraser", Tip = Tr("Ластик (E)", "Eraser (E)") },
                new { Tool = (ToolType?)null, Icon = "div", Tip = "" },
            };

            RectangleF stampBtnRect = RectangleF.Empty;
            for (int i = 0; i < toolItems.Length; i++)
            {
                var item = toolItems[i];
                if (item.Icon == "div")
                {
                    DrawHudDivider(g, tx + 2f * s, dockRect.Y + 12f * s, 22f * s);
                    tx += 6f * s;
                    continue;
                }
                ToolType t = item.Tool.Value;
                RectangleF r = new RectangleF(tx, ty, toolBtn, toolBtn);
                bool active = (_tool == t);
                DrawIconButton(g, r, item.Icon, active, true, item.Tip);
                if (t == ToolType.Stamp)
                {
                    stampBtnRect = r;
                    RegisterButton(r, item.Tip, () =>
                    {
                        bool wasStamp = _tool == ToolType.Stamp;
                        SetTool(ToolType.Stamp);
                        if (wasStamp) _stampPopupOpen = !_stampPopupOpen;
                        else { ClosePopups(); _stampPopupOpen = true; }
                        Invalidate();
                    }, null, true);
                }
                else
                {
                    ToolType captured = t;
                    RegisterButton(r, item.Tip, () => { ClosePopups(); SetTool(captured); }, null, true);
                }
                tx += toolBtn + toolGap;
            }

            RectangleF imgBtnR = new RectangleF(tx, ty, toolBtn, toolBtn);
            DrawIconButton(g, imgBtnR, "image", false, true, Tr("Вставить картинку (I или Ctrl+V)", "Insert image (I or Ctrl+V)"));
            RegisterButton(imgBtnR, Tr("Вставить картинку (I или Ctrl+V)", "Insert image (I or Ctrl+V)"), PickImageFile, null, true);

            // 2. Style Bar right above Main Dock
            bool hasSel = _selectedIds.Count > 0;
            float styleH = 38f * s;
            float swatchesW = SwatchColors.Length * (23f * s) + 26f * s;
            float sizesW = 3 * (27f * s);
            float fillW = 32f * s;
            float selActionsW = hasSel ? (10f * s + 3 * 28f * s + 26f * s) : 0f;
            float styleW = 16f * s + swatchesW + 8f * s + sizesW + fillW + selActionsW;
            RectangleF styleRect = new RectangleF((ClientSize.Width - styleW) / 2f, dockRect.Y - 8f * s - styleH, styleW, styleH);
            DrawPillSurface(g, styleRect, 12f * s);

            float sx = styleRect.X + 8f * s;
            float sy = styleRect.Y + (styleH - 18f * s) / 2f;
            for (int i = 0; i < SwatchColors.Length; i++)
            {
                string hex = SwatchColors[i];
                RectangleF swR = new RectangleF(sx, sy, 18f * s, 18f * s);
                bool isActive = string.Equals(_activeColor, hex, StringComparison.OrdinalIgnoreCase);
                using (var br = new SolidBrush(GeometryHelper.ParseHex(hex)))
                    g.FillEllipse(br, swR);
                using (var border = new Pen(Color.FromArgb(40, 0, 0, 0), 1f * s))
                    g.DrawEllipse(border, swR);
                if (isActive)
                {
                    using (var ring = new Pen(Color.FromArgb(24, 24, 27), 2f * s))
                        g.DrawEllipse(ring, swR.X - 2.5f * s, swR.Y - 2.5f * s, swR.Width + 5f * s, swR.Height + 5f * s);
                }
                string capturedHex = hex;
                RegisterButton(new RectangleF(sx - 2f * s, sy - 2f * s, 22f * s, 22f * s), Tr("Цвет", "Color"), () => SetColorHex(capturedHex), null, true);
                sx += 23f * s;
            }

            // Custom color rainbow wheel
            RectangleF customColR = new RectangleF(sx, sy - 1f * s, 20f * s, 20f * s);
            DrawCustomColorWheel(g, customColR);
            RegisterButton(customColR, Tr("Выбрать любой цвет", "Custom color"), OpenCustomColorPicker, null, true);
            sx += 26f * s;

            DrawHudDivider(g, sx, styleRect.Y + 9f * s, 20f * s);
            sx += 8f * s;

            float[] widths = new[] { 2f, 4f, 8f };
            float[] dotDiam = new[] { 4f, 7f, 11f };
            string[] wTips = new[] { Tr("Тонкий (S)", "Thin (S)"), Tr("Средний (M)", "Medium (M)"), Tr("Толстый (L)", "Thick (L)") };
            for (int i = 0; i < 3; i++)
            {
                RectangleF sBtnR = new RectangleF(sx, styleRect.Y + 6f * s, 26f * s, 26f * s);
                bool active = Math.Abs(_strokeWidth - widths[i]) < 0.5f;
                if (active || (_hoveredBtn != null && _hoveredBtn.Rect == sBtnR))
                {
                    using (var bg = new SolidBrush(active ? Color.FromArgb(228, 228, 231) : Color.FromArgb(244, 244, 245)))
                    using (var p = BoardRenderer.CreateRoundedRectPath(sBtnR.X, sBtnR.Y, sBtnR.Width, sBtnR.Height, 7f * s))
                        g.FillPath(bg, p);
                }
                float d = dotDiam[i] * s;
                using (var db = new SolidBrush(Color.FromArgb(24, 24, 27)))
                    g.FillEllipse(db, sBtnR.X + (sBtnR.Width - d) / 2f, sBtnR.Y + (sBtnR.Height - d) / 2f, d, d);
                float capturedW = widths[i];
                RegisterButton(sBtnR, wTips[i], () => SetStrokeWidth(capturedW), null, true);
                sx += 27f * s;
            }

            RectangleF fillR = new RectangleF(sx + 2f * s, styleRect.Y + 5f * s, 28f * s, 28f * s);
            DrawIconButton(g, fillR, "fill", _filled, true, Tr("Заливка фигур (вкл/выкл)", "Shape fill (on/off)"));
            RegisterButton(fillR, Tr("Заливка фигур (вкл/выкл)", "Shape fill (on/off)"), ToggleFill, null, true);
            sx += 32f * s;

            if (hasSel)
            {
                DrawHudDivider(g, sx + 2f * s, styleRect.Y + 9f * s, 20f * s);
                sx += 10f * s;
                float actY = styleRect.Y + 5f * s;

                RectangleF frontR = new RectangleF(sx, actY, 26f * s, 26f * s);
                DrawIconButton(g, frontR, "front", false, true, Tr("На передний план (])", "Bring to front (])"));
                RegisterButton(frontR, Tr("На передний план (])", "Bring to front (])"), BringSelectionToFront, null, true);
                sx += 28f * s;

                RectangleF backR = new RectangleF(sx, actY, 26f * s, 26f * s);
                DrawIconButton(g, backR, "back", false, true, Tr("На задний план ([)", "Send to back ([)"));
                RegisterButton(backR, Tr("На задний план ([)", "Send to back ([)"), SendSelectionToBack, null, true);
                sx += 28f * s;

                RectangleF dupR = new RectangleF(sx, actY, 26f * s, 26f * s);
                DrawIconButton(g, dupR, "copy", false, true, Tr("Дублировать (Ctrl+D)", "Duplicate (Ctrl+D)"));
                RegisterButton(dupR, Tr("Дублировать (Ctrl+D)", "Duplicate (Ctrl+D)"), DuplicateSelected, null, true);
                sx += 28f * s;

                RectangleF delR = new RectangleF(sx, actY, 26f * s, 26f * s);
                DrawIconButton(g, delR, "trash", false, true, Tr("Удалить (Del)", "Delete (Del)"));
                RegisterButton(delR, Tr("Удалить (Del)", "Delete (Del)"), DeleteSelected, null, true);
            }

            // --- PAGE BAR (Bottom-Left) ---
            RectangleF pageBarRect = DrawPageBar(g, dockRect, margin);

            // --- MINIMAP (Bottom-Right) ---
            DrawMinimap(g, dockRect, margin);

            // --- POPOVERS ---
            if (_pagesPopupOpen) DrawPagesPopup(g, pageBarRect);
            if (_stampPopupOpen) DrawStampPopup(g, styleRect);
            if (_menuPopupOpen) DrawMenuPopup(g, trRect);
            if (_helpPopupOpen) DrawHelpPopup(g, tlRect);

            // --- TOAST ---
            if (!string.IsNullOrEmpty(_toastText))
            {
                using (var f = new Font("Segoe UI", 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
                {
                    SizeF sz = g.MeasureString(_toastText, f);
                    float tw = sz.Width + 28f * s;
                    float th = 32f * s;
                    RectangleF tr = new RectangleF((ClientSize.Width - tw) / 2f, 64f * s, tw, th);
                    using (var p = BoardRenderer.CreateRoundedRectPath(tr.X, tr.Y, tr.Width, tr.Height, th / 2f))
                    using (var bg = new SolidBrush(Color.FromArgb(24, 24, 27)))
                    using (var fg = new SolidBrush(Color.White))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.FillPath(bg, p);
                        g.DrawString(_toastText, f, fg, tr, sf);
                    }
                }
            }

            // --- TOOLTIP ---
            if (_hoveredBtn != null && !string.IsNullOrEmpty(_hoveredBtn.Tooltip) && _mode == InteractionMode.None)
            {
                using (var f = new Font("Segoe UI", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel))
                {
                    SizeF sz = g.MeasureString(_hoveredBtn.Tooltip, f);
                    float tw = sz.Width + 14f * s;
                    float th = 24f * s;
                    float txPos = GeometryHelper.Clamp(_hoveredBtn.Rect.X + (_hoveredBtn.Rect.Width - tw) / 2f, 8f * s, ClientSize.Width - tw - 8f * s);
                    float tyPos = _hoveredBtn.Rect.Y > ClientSize.Height / 2f
                        ? _hoveredBtn.Rect.Y - th - 8f * s
                        : _hoveredBtn.Rect.Bottom + 8f * s;
                    RectangleF tt = new RectangleF(txPos, tyPos, tw, th);
                    using (var p = BoardRenderer.CreateRoundedRectPath(tt.X, tt.Y, tt.Width, tt.Height, 6f * s))
                    using (var bg = new SolidBrush(Color.FromArgb(235, 24, 24, 27)))
                    using (var fg = new SolidBrush(Color.White))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.FillPath(bg, p);
                        g.DrawString(_hoveredBtn.Tooltip, f, fg, tt, sf);
                    }
                }
            }
        }

        private void DrawStampPopup(Graphics g, RectangleF styleRect)
        {
            float s = _dpiScale;
            int cols = 5;
            float cell = 36f * s;
            float gap = 4f * s;
            float pad = 10f * s;
            int rows = (int)Math.Ceiling(StampOptions.Length / (double)cols);
            float pw = pad * 2f + cols * cell + (cols - 1) * gap;
            float ph = pad * 2f + rows * cell + (rows - 1) * gap + 36f * s;
            RectangleF r = new RectangleF((ClientSize.Width - pw) / 2f, styleRect.Y - ph - 10f * s, pw, ph);
            DrawPillSurface(g, r, 14f * s);

            for (int i = 0; i < StampOptions.Length; i++)
            {
                int col = i % cols;
                int row = i / cols;
                RectangleF cr = new RectangleF(r.X + pad + col * (cell + gap), r.Y + pad + row * (cell + gap), cell, cell);
                StampOption opt = StampOptions[i];
                bool active = (_activeStamp == opt.Key);
                bool hover = (_hoveredBtn != null && _hoveredBtn.Rect == cr);

                if (active || hover)
                {
                    using (var p = BoardRenderer.CreateRoundedRectPath(cr.X, cr.Y, cr.Width, cr.Height, 9f * s))
                    using (var bg = new SolidBrush(active ? Color.FromArgb(239, 246, 255) : Color.FromArgb(244, 244, 245)))
                        g.FillPath(bg, p);
                }

                if (opt.Key == "badge")
                {
                    float br = 11f * s;
                    float cx = cr.X + cr.Width / 2f;
                    float cy = cr.Y + cr.Height / 2f;
                    using (var b = new SolidBrush(GeometryHelper.ParseHex(_activeColor)))
                        g.FillEllipse(b, cx - br, cy - br, br * 2f, br * 2f);
                    using (var f = new Font("Segoe UI", 12f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var fg = new SolidBrush(Color.White))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(_nextBadgeNum.ToString(), f, fg, cr, sf);
                }
                else
                {
                    using (var f = new Font("Segoe UI Symbol", 16f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var fg = new SolidBrush(active ? Color.FromArgb(37, 99, 235) : Color.FromArgb(24, 24, 27)))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(opt.Label, f, fg, cr, sf);
                }

                string key = opt.Key;
                RegisterButton(cr, _isEnglish ? opt.TitleEn : opt.TitleRu, () =>
                {
                    _activeStamp = key;
                    SetTool(ToolType.Stamp);
                    _stampPopupOpen = false;
                    Invalidate();
                }, null, true);
            }

            float footY = r.Bottom - 34f * s;
            using (var sep = new Pen(Color.FromArgb(228, 228, 231), 1f * s))
                g.DrawLine(sep, r.X + pad, footY, r.Right - pad, footY);

            using (var f = new Font("Segoe UI", 11.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var fg = new SolidBrush(Color.FromArgb(113, 113, 122)))
                g.DrawString(Tr("Следующий: ", "Next: ") + _nextBadgeNum, f, fg, r.X + pad, footY + 9f * s);

            RectangleF resetR = new RectangleF(r.Right - pad - 62f * s, footY + 5f * s, 62f * s, 24f * s);
            DrawTextButton(g, resetR, Tr("Сброс 1", "Reset 1"), false);
            RegisterButton(resetR, Tr("Сбросить нумерацию на 1", "Reset numbering to 1"), () =>
            {
                _nextBadgeNum = 1;
                ScheduleSave();
                ShowToast(Tr("Нумерация сброшена на 1", "Numbering reset to 1"));
                Invalidate();
            }, null, true);
        }

        private void DrawMenuPopup(Graphics g, RectangleF trRect)
        {
            float s = _dpiScale;
            float pw = 230f * s;
            float itemH = 34f * s;
            float pad = 8f * s;
            var items = new[]
            {
                new { Text = Tr("Скачать PNG (с точками)", "Export PNG (with dots)"), Danger = false, Sep = false, Act = (Action)(() => { ClosePopups(); ExportPng(true); }) },
                new { Text = Tr("Скачать PNG (чистый белый)", "Export PNG (plain white)"), Danger = false, Sep = false, Act = (Action)(() => { ClosePopups(); ExportPng(false); }) },
                new { Text = Tr("Копировать PNG в буфер", "Copy PNG to clipboard"), Danger = false, Sep = true,  Act = (Action)(() => { ClosePopups(); CopyPngToClipboard(); }) },
                new { Text = Tr("Сохранить файл доски (.json)", "Save board file (.json)"), Danger = false, Sep = false, Act = (Action)(() => { ClosePopups(); ExportJson(); }) },
                new { Text = Tr("Открыть файл доски (.json)", "Open board file (.json)"), Danger = false, Sep = true,  Act = (Action)(() => { ClosePopups(); ImportJson(); }) },
                new { Text = Tr("Очистить текущую страницу", "Clear current page"), Danger = true, Sep = false, Act = (Action)(() => { ClosePopups(); ClearBoard(); }) },
            };

            float ph = pad * 2f + items.Length * itemH + 14f * s;
            RectangleF r = new RectangleF(trRect.Right - pw, trRect.Bottom + 8f * s, pw, ph);
            DrawPillSurface(g, r, 14f * s);

            float iy = r.Y + pad;
            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i];
                RectangleF ir = new RectangleF(r.X + pad, iy, pw - pad * 2f, itemH);
                bool hover = (_hoveredBtn != null && _hoveredBtn.Rect == ir);
                if (hover)
                {
                    using (var p = BoardRenderer.CreateRoundedRectPath(ir.X, ir.Y, ir.Width, ir.Height, 8f * s))
                    using (var bg = new SolidBrush(it.Danger ? Color.FromArgb(254, 242, 242) : Color.FromArgb(244, 244, 245)))
                        g.FillPath(bg, p);
                }
                using (var f = new Font("Segoe UI", 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var fg = new SolidBrush(it.Danger ? Color.FromArgb(239, 68, 68) : Color.FromArgb(24, 24, 27)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                    g.DrawString(it.Text, f, fg, new RectangleF(ir.X + 10f * s, ir.Y, ir.Width - 16f * s, ir.Height), sf);

                RegisterButton(ir, null, it.Act, null, true);
                iy += itemH;
                if (it.Sep)
                {
                    using (var sep = new Pen(Color.FromArgb(228, 228, 231), 1f * s))
                        g.DrawLine(sep, r.X + pad, iy + 3f * s, r.Right - pad, iy + 3f * s);
                    iy += 7f * s;
                }
            }
        }

        private void DrawHelpPopup(Graphics g, RectangleF tlRect)
        {
            float s = _dpiScale;
            float pw = 290f * s;
            var rows = new[]
            {
                new[] { Tr("Вставить скриншот", "Paste screenshot"), "Ctrl + V" },
                new[] { Tr("Двигать холст", "Pan canvas"), Tr("Пробел / ПКМ", "Space / RMB") },
                new[] { Tr("Масштаб (зум)", "Zoom"), Tr("Колёсико", "Scroll") },
                new[] { Tr("Отменить / Повтор", "Undo / Redo"), "Ctrl + Z / Y" },
                new[] { Tr("Листать страницы", "Flip pages"), "Alt + ← / →" },
                new[] { Tr("Новая страница", "New page"), "Ctrl + N" },
                new[] { Tr("Ровная линия / круг", "Straight / square"), Tr("Shift + тянуть", "Shift + drag") },
                new[] { Tr("Дублировать", "Duplicate"), "Ctrl + D" },
                new[] { Tr("Удалить", "Delete"), "Del / Backspace" },
                new[] { Tr("Слой вверх / вниз", "Layer up / down"), "] / [" },
            };
            float ph = 42f * s + rows.Length * 24f * s + 10f * s;
            RectangleF r = new RectangleF(tlRect.X, tlRect.Bottom + 8f * s, pw, ph);
            DrawPillSurface(g, r, 14f * s);

            using (var fTitle = new Font("Segoe UI", 13f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fRow = new Font("Segoe UI", 11.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var fKbd = new Font("Consolas", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var bText = new SolidBrush(Color.FromArgb(24, 24, 27)))
            using (var bMuted = new SolidBrush(Color.FromArgb(113, 113, 122)))
            {
                g.DrawString(Tr("Быстрые клавиши", "Shortcuts"), fTitle, bText, r.X + 14f * s, r.Y + 12f * s);
                float ry = r.Y + 38f * s;
                for (int i = 0; i < rows.Length; i++)
                {
                    g.DrawString(rows[i][0], fRow, bMuted, r.X + 14f * s, ry);
                    SizeF ks = g.MeasureString(rows[i][1], fKbd);
                    g.DrawString(rows[i][1], fKbd, bText, r.Right - 14f * s - ks.Width, ry);
                    ry += 24f * s;
                }
            }
        }

        private void DrawHudDivider(Graphics g, float x, float y, float h)
        {
            using (var pen = new Pen(Color.FromArgb(228, 228, 231), 1f * _dpiScale))
                g.DrawLine(pen, x, y, x, y + h);
        }

        private void DrawCustomColorWheel(Graphics g, RectangleF r)
        {
            Color[] cols = new[]
            {
                Color.FromArgb(239, 68, 68), Color.FromArgb(249, 115, 22),
                Color.FromArgb(234, 179, 8), Color.FromArgb(34, 197, 94),
                Color.FromArgb(59, 130, 246), Color.FromArgb(139, 92, 246)
            };
            for (int i = 0; i < 6; i++)
            {
                using (var b = new SolidBrush(cols[i]))
                    g.FillPie(b, r.X, r.Y, r.Width, r.Height, i * 60f, 60f);
            }
            float ir = r.Width * 0.25f;
            using (var inner = new SolidBrush(GeometryHelper.ParseHex(_activeColor)))
            using (var ring = new Pen(Color.White, 1.5f * _dpiScale))
            {
                RectangleF irRect = new RectangleF(r.X + r.Width / 2f - ir, r.Y + r.Height / 2f - ir, ir * 2f, ir * 2f);
                g.FillEllipse(inner, irRect);
                g.DrawEllipse(ring, irRect);
            }
        }

        private void DrawTextButton(Graphics g, RectangleF r, string text, bool active)
        {
            float s = _dpiScale;
            bool hover = (_hoveredBtn != null && _hoveredBtn.Rect == r);
            if (active || hover)
            {
                using (var p = BoardRenderer.CreateRoundedRectPath(r.X, r.Y, r.Width, r.Height, 8f * s))
                using (var bg = new SolidBrush(active ? Color.FromArgb(24, 24, 27) : Color.FromArgb(244, 244, 245)))
                    g.FillPath(bg, p);
            }
            using (var f = new Font("Segoe UI", 11.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fg = new SolidBrush(active ? Color.White : Color.FromArgb(82, 82, 91)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, f, fg, r, sf);
        }

        private void DrawIconButton(Graphics g, RectangleF r, string icon, bool active, bool enabled, string tip)
        {
            float s = _dpiScale;
            bool hover = enabled && (_hoveredBtn != null && _hoveredBtn.Rect == r);
            if (active)
            {
                using (var p = BoardRenderer.CreateRoundedRectPath(r.X, r.Y, r.Width, r.Height, 9f * s))
                using (var bg = new SolidBrush(icon == "fill" ? Color.FromArgb(239, 246, 255) : Color.FromArgb(24, 24, 27)))
                    g.FillPath(bg, p);
            }
            else if (hover)
            {
                using (var p = BoardRenderer.CreateRoundedRectPath(r.X, r.Y, r.Width, r.Height, 9f * s))
                using (var bg = new SolidBrush(Color.FromArgb(244, 244, 245)))
                    g.FillPath(bg, p);
            }

            Color fgColor = !enabled
                ? Color.FromArgb(190, 190, 198)
                : (active ? (icon == "fill" ? Color.FromArgb(37, 99, 235) : Color.White)
                          : (icon == "trash" ? Color.FromArgb(239, 68, 68) : Color.FromArgb(24, 24, 27)));

            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float u = r.Width * 0.30f;

            using (var pen = new Pen(fgColor, 1.75f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(fgColor))
            {
                if (icon == "?")
                {
                    using (var f = new Font("Segoe UI", 13f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("?", f, brush, r, sf);
                }
                else if (icon == "plus")
                {
                    g.DrawLine(pen, cx - u, cy, cx + u, cy);
                    g.DrawLine(pen, cx, cy - u, cx, cy + u);
                }
                else if (icon == "minus")
                {
                    g.DrawLine(pen, cx - u, cy, cx + u, cy);
                }
                else if (icon == "dots")
                {
                    float d = 2.8f * s;
                    g.FillEllipse(brush, cx - d / 2f, cy - 5f * s - d / 2f, d, d);
                    g.FillEllipse(brush, cx - d / 2f, cy - d / 2f, d, d);
                    g.FillEllipse(brush, cx - d / 2f, cy + 5f * s - d / 2f, d, d);
                }
                else if (icon == "undo")
                {
                    g.DrawArc(pen, cx - u, cy - u * 0.4f, u * 2f, u * 1.6f, 270, 180);
                    g.DrawLine(pen, cx - u, cy - u * 0.4f, cx + u * 0.2f, cy - u * 0.4f);
                    g.DrawLine(pen, cx - u, cy - u * 0.4f, cx - u * 0.45f, cy - u * 0.95f);
                    g.DrawLine(pen, cx - u, cy - u * 0.4f, cx - u * 0.45f, cy + u * 0.15f);
                }
                else if (icon == "redo")
                {
                    g.DrawArc(pen, cx - u, cy - u * 0.4f, u * 2f, u * 1.6f, 90, 180);
                    g.DrawLine(pen, cx - u * 0.2f, cy - u * 0.4f, cx + u, cy - u * 0.4f);
                    g.DrawLine(pen, cx + u, cy - u * 0.4f, cx + u * 0.45f, cy - u * 0.95f);
                    g.DrawLine(pen, cx + u, cy - u * 0.4f, cx + u * 0.45f, cy + u * 0.15f);
                }
                else if (icon == "select")
                {
                    PointF[] pts = new[]
                    {
                        new PointF(cx - u * 0.7f, cy - u * 0.85f),
                        new PointF(cx - u * 0.15f, cy + u * 0.85f),
                        new PointF(cx + u * 0.15f, cy + u * 0.2f),
                        new PointF(cx + u * 0.85f, cy - u * 0.05f),
                    };
                    g.DrawPolygon(pen, pts);
                }
                else if (icon == "hand")
                {
                    g.DrawRoundedRectOrFallback(pen, cx - u * 0.65f, cy - u * 0.35f, u * 1.3f, u * 1.2f, 3f * s);
                    g.DrawLine(pen, cx - u * 0.4f, cy - u * 0.35f, cx - u * 0.4f, cy - u * 0.85f);
                    g.DrawLine(pen, cx, cy - u * 0.35f, cx, cy - u * 0.95f);
                    g.DrawLine(pen, cx + u * 0.4f, cy - u * 0.35f, cx + u * 0.4f, cy - u * 0.8f);
                }
                else if (icon == "pen")
                {
                    g.DrawLine(pen, cx - u * 0.8f, cy + u * 0.8f, cx + u * 0.65f, cy - u * 0.65f);
                    g.DrawLine(pen, cx + u * 0.35f, cy - u * 0.9f, cx + u * 0.9f, cy - u * 0.35f);
                    g.DrawLine(pen, cx - u * 0.8f, cy + u * 0.8f, cx - u * 0.95f, cy + u * 0.95f);
                }
                else if (icon == "marker")
                {
                    using (var wide = new Pen(Color.FromArgb(140, fgColor), 4.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLine(wide, cx - u * 0.7f, cy + u * 0.7f, cx + u * 0.7f, cy - u * 0.7f);
                    g.DrawLine(pen, cx - u * 0.8f, cy + u * 0.85f, cx + u * 0.2f, cy + u * 0.85f);
                }
                else if (icon == "line")
                {
                    g.DrawLine(pen, cx - u * 0.8f, cy + u * 0.8f, cx + u * 0.8f, cy - u * 0.8f);
                }
                else if (icon == "arrow")
                {
                    g.DrawLine(pen, cx - u * 0.8f, cy + u * 0.8f, cx + u * 0.8f, cy - u * 0.8f);
                    g.DrawLine(pen, cx + u * 0.8f, cy - u * 0.8f, cx + u * 0.1f, cy - u * 0.8f);
                    g.DrawLine(pen, cx + u * 0.8f, cy - u * 0.8f, cx + u * 0.8f, cy - u * 0.1f);
                }
                else if (icon == "circle")
                {
                    g.DrawEllipse(pen, cx - u * 0.85f, cy - u * 0.85f, u * 1.7f, u * 1.7f);
                }
                else if (icon == "rect")
                {
                    g.DrawRoundedRectOrFallback(pen, cx - u * 0.85f, cy - u * 0.7f, u * 1.7f, u * 1.4f, 2.5f * s);
                }
                else if (icon == "text")
                {
                    g.DrawLine(pen, cx - u * 0.75f, cy - u * 0.75f, cx + u * 0.75f, cy - u * 0.75f);
                    g.DrawLine(pen, cx, cy - u * 0.75f, cx, cy + u * 0.85f);
                    g.DrawLine(pen, cx - u * 0.35f, cy + u * 0.85f, cx + u * 0.35f, cy + u * 0.85f);
                }
                else if (icon == "stamp")
                {
                    using (var f = new Font("Segoe UI Symbol", 15f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("★", f, brush, r, sf);
                }
                else if (icon == "eraser")
                {
                    g.DrawRoundedRectOrFallback(pen, cx - u * 0.8f, cy - u * 0.4f, u * 1.6f, u * 0.95f, 2f * s);
                    g.DrawLine(pen, cx - u * 0.8f, cy + u * 0.85f, cx + u * 0.8f, cy + u * 0.85f);
                }
                else if (icon == "image")
                {
                    g.DrawRoundedRectOrFallback(pen, cx - u * 0.85f, cy - u * 0.75f, u * 1.7f, u * 1.5f, 2.5f * s);
                    g.FillEllipse(brush, cx - u * 0.45f, cy - u * 0.38f, 3f * s, 3f * s);
                    g.DrawLine(pen, cx - u * 0.7f, cy + u * 0.55f, cx - u * 0.1f, cy);
                    g.DrawLine(pen, cx - u * 0.1f, cy, cx + u * 0.7f, cy + u * 0.55f);
                }
                else if (icon == "fill")
                {
                    using (var fill = new SolidBrush(Color.FromArgb(65, fgColor)))
                    using (var p = BoardRenderer.CreateRoundedRectPath(cx - u * 0.75f, cy - u * 0.75f, u * 1.5f, u * 1.5f, 2.5f * s))
                    {
                        g.FillPath(fill, p);
                        g.DrawPath(pen, p);
                    }
                }
                else if (icon == "front")
                {
                    g.DrawRectangle(pen, cx - u * 0.3f, cy - u * 0.3f, u * 1.1f, u * 1.1f);
                    g.DrawLine(pen, cx - u * 0.8f, cy + u * 0.3f, cx - u * 0.8f, cy - u * 0.8f);
                    g.DrawLine(pen, cx - u * 0.8f, cy - u * 0.8f, cx + u * 0.3f, cy - u * 0.8f);
                }
                else if (icon == "back")
                {
                    g.DrawRectangle(pen, cx - u * 0.8f, cy - u * 0.8f, u * 1.1f, u * 1.1f);
                    g.DrawLine(pen, cx - u * 0.2f, cy + u * 0.8f, cx + u * 0.8f, cy + u * 0.8f);
                    g.DrawLine(pen, cx + u * 0.8f, cy + u * 0.8f, cx + u * 0.8f, cy - u * 0.2f);
                }
                else if (icon == "copy")
                {
                    g.DrawRectangle(pen, cx - u * 0.25f, cy - u * 0.25f, u * 1.05f, u * 1.05f);
                    g.DrawLine(pen, cx - u * 0.75f, cy + u * 0.35f, cx - u * 0.75f, cy - u * 0.75f);
                    g.DrawLine(pen, cx - u * 0.75f, cy - u * 0.75f, cx + u * 0.35f, cy - u * 0.75f);
                }
                else if (icon == "trash")
                {
                    g.DrawLine(pen, cx - u * 0.8f, cy - u * 0.5f, cx + u * 0.8f, cy - u * 0.5f);
                    g.DrawLine(pen, cx - u * 0.3f, cy - u * 0.8f, cx + u * 0.3f, cy - u * 0.8f);
                    g.DrawRectangle(pen, cx - u * 0.55f, cy - u * 0.5f, u * 1.1f, u * 1.3f);
                }
                else if (icon == "target")
                {
                    g.DrawEllipse(pen, cx - u * 0.65f, cy - u * 0.65f, u * 1.3f, u * 1.3f);
                    g.DrawLine(pen, cx - u * 0.95f, cy, cx - u * 0.35f, cy);
                    g.DrawLine(pen, cx + u * 0.35f, cy, cx + u * 0.95f, cy);
                    g.DrawLine(pen, cx, cy - u * 0.95f, cx, cy - u * 0.35f);
                    g.DrawLine(pen, cx, cy + u * 0.35f, cx, cy + u * 0.95f);
                }
                else if (icon == "chevLeft")
                {
                    g.DrawLine(pen, cx + u * 0.32f, cy - u * 0.65f, cx - u * 0.32f, cy);
                    g.DrawLine(pen, cx - u * 0.32f, cy, cx + u * 0.32f, cy + u * 0.65f);
                }
                else if (icon == "chevRight")
                {
                    g.DrawLine(pen, cx - u * 0.32f, cy - u * 0.65f, cx + u * 0.32f, cy);
                    g.DrawLine(pen, cx + u * 0.32f, cy, cx - u * 0.32f, cy + u * 0.65f);
                }
                else if (icon == "edit")
                {
                    g.DrawLine(pen, cx - u * 0.65f, cy + u * 0.65f, cx + u * 0.55f, cy - u * 0.55f);
                    g.DrawLine(pen, cx + u * 0.28f, cy - u * 0.82f, cx + u * 0.82f, cy - u * 0.28f);
                    g.DrawLine(pen, cx - u * 0.72f, cy + u * 0.72f, cx - u * 0.82f, cy + u * 0.82f);
                    g.DrawLine(pen, cx - u * 0.35f, cy + u * 0.82f, cx + u * 0.65f, cy + u * 0.82f);
                }
            }
        }

        // =========================================================
        // Multi-Page Switcher Bar & Popover
        // =========================================================
        private RectangleF DrawPageBar(Graphics g, RectangleF dockRect, float margin)
        {
            float s = _dpiScale;
            float availW = dockRect.X - margin - 12f * s;
            float barH = 38f * s;
            float btnS = 26f * s;
            float by = ClientSize.Height - margin - barH + 6f * s;

            string countLabel = (_activePageIndex + 1) + " / " + Math.Max(1, _pages.Count);
            string rawName = (_pages.Count > 0 && _activePageIndex < _pages.Count) ? GetDisplayPageName(_pages[_activePageIndex], _activePageIndex) : "";
            string displayLabel = countLabel;
            bool showName = availW >= 240f * s && rawName.Length > 0;
            if (showName)
            {
                string shortName = rawName.Length > 18 ? rawName.Substring(0, 17) + "…" : rawName;
                displayLabel = countLabel + "  ·  " + shortName;
            }

            float midW;
            using (var f = new Font("Segoe UI", 11.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                midW = Math.Max(52f * s, g.MeasureString(displayLabel, f).Width + 16f * s);
            }
            float maxMidW = Math.Max(52f * s, availW - btnS * 3f - 32f * s);
            if (midW > maxMidW)
            {
                displayLabel = countLabel;
                using (var f = new Font("Segoe UI", 11.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                    midW = Math.Max(46f * s, g.MeasureString(displayLabel, f).Width + 12f * s);
            }

            float barW = 6f * s + btnS + 2f * s + midW + 2f * s + btnS + 6f * s + 1f * s + 6f * s + btnS + 6f * s;
            float barY = ClientSize.Height - margin - barH;
            if (barW > availW)
            {
                // On very narrow windows, move the compact page bar cleanly above the bottom-left corner
                barY = dockRect.Y - 8f * s - barH;
            }

            RectangleF barRect = new RectangleF(margin, barY, barW, barH);
            by = barRect.Y + (barH - btnS) / 2f;
            DrawPillSurface(g, barRect, 12f * s);

            float cx = barRect.X + 6f * s;
            bool canPrev = _activePageIndex > 0;
            bool canNext = _activePageIndex < _pages.Count - 1;

            RectangleF prevR = new RectangleF(cx, by, btnS, btnS);
            DrawIconButton(g, prevR, "chevLeft", false, canPrev, Tr("Предыдущая страница (Alt+←)", "Previous page (Alt+←)"));
            RegisterButton(prevR, Tr("Предыдущая страница (Alt+←)", "Previous page (Alt+←)"), () => SwitchToPage(_activePageIndex - 1, true), null, canPrev);
            cx += btnS + 2f * s;

            RectangleF labelR = new RectangleF(cx, by, midW, btnS);
            DrawTextButton(g, labelR, displayLabel, _pagesPopupOpen);
            RegisterButton(labelR, Tr("Все страницы (двойной клик — переименовать)", "All pages (double-click to rename)"), () =>
            {
                bool next = !_pagesPopupOpen;
                ClosePopups();
                _pagesPopupOpen = next;
                Invalidate();
            }, () => RenamePageDialog(_activePageIndex), true);
            cx += midW + 2f * s;

            RectangleF nextR = new RectangleF(cx, by, btnS, btnS);
            DrawIconButton(g, nextR, "chevRight", false, canNext, Tr("Следующая страница (Alt+→)", "Next page (Alt+→)"));
            RegisterButton(nextR, Tr("Следующая страница (Alt+→)", "Next page (Alt+→)"), () => SwitchToPage(_activePageIndex + 1, true), null, canNext);
            cx += btnS + 6f * s;

            DrawHudDivider(g, cx, barRect.Y + 9f * s, 20f * s);
            cx += 6f * s;

            RectangleF addR = new RectangleF(cx, by, btnS, btnS);
            DrawIconButton(g, addR, "plus", false, true, Tr("Новая страница (Ctrl+N)", "New page (Ctrl+N)"));
            RegisterButton(addR, Tr("Новая страница (Ctrl+N)", "New page (Ctrl+N)"), AddNewPage, null, true);

            return barRect;
        }

        private void DrawPagesPopup(Graphics g, RectangleF pageBarRect)
        {
            float s = _dpiScale;
            float pw = 292f * s;
            float pad = 10f * s;
            float headerH = 28f * s;
            float rowH = 38f * s;
            float footerH = 44f * s;
            int maxVisible = Math.Min(_pages.Count, 8);
            int startIdx = 0;
            if (_pages.Count > maxVisible)
            {
                startIdx = Math.Max(0, Math.Min(_activePageIndex - maxVisible / 2, _pages.Count - maxVisible));
            }
            float listH = maxVisible * rowH;
            float ph = pad + headerH + listH + footerH + pad * 0.5f;

            float px = Math.Max(12f * s, Math.Min(pageBarRect.X, ClientSize.Width - pw - 12f * s));
            float py = Math.Max(58f * s, pageBarRect.Y - ph - 8f * s);
            RectangleF r = new RectangleF(px, py, pw, ph);
            DrawPillSurface(g, r, 14f * s);

            using (var fTitle = new Font("Segoe UI", 12.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fMuted = new Font("Segoe UI", 10.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var bText = new SolidBrush(Color.FromArgb(24, 24, 27)))
            using (var bMuted = new SolidBrush(Color.FromArgb(113, 113, 122)))
            {
                g.DrawString(Tr("Страницы", "Pages"), fTitle, bText, r.X + pad + 2f * s, r.Y + pad + 2f * s);
                string totalStr = _pages.Count + Tr(" шт.", " total");
                SizeF ts = g.MeasureString(totalStr, fMuted);
                g.DrawString(totalStr, fMuted, bMuted, r.Right - pad - ts.Width - 2f * s, r.Y + pad + 4f * s);
            }

            float ry = r.Y + pad + headerH;
            for (int vi = 0; vi < maxVisible; vi++)
            {
                int i = startIdx + vi;
                var page = _pages[i];
                bool isActive = (i == _activePageIndex);
                RectangleF rowR = new RectangleF(r.X + pad, ry + 2f * s, pw - pad * 2f, rowH - 4f * s);

                // Reserve right side for edit / duplicate / delete buttons
                float actS = 24f * s;
                float actY = rowR.Y + (rowR.Height - actS) / 2f;
                RectangleF delR = new RectangleF(rowR.Right - actS - 4f * s, actY, actS, actS);
                RectangleF dupR = new RectangleF(delR.X - actS - 2f * s, actY, actS, actS);
                RectangleF editR = new RectangleF(dupR.X - actS - 2f * s, actY, actS, actS);
                RectangleF hitR = new RectangleF(rowR.X, rowR.Y, editR.X - rowR.X - 4f * s, rowR.Height);

                bool hover = (_hoveredBtn != null && (_hoveredBtn.Rect == hitR || _hoveredBtn.Rect == editR || _hoveredBtn.Rect == dupR || _hoveredBtn.Rect == delR));
                if (isActive || hover)
                {
                    using (var rp = BoardRenderer.CreateRoundedRectPath(rowR.X, rowR.Y, rowR.Width, rowR.Height, 9f * s))
                    using (var bg = new SolidBrush(isActive ? Color.FromArgb(239, 246, 255) : Color.FromArgb(244, 244, 245)))
                        g.FillPath(bg, rp);
                }

                // Page number badge
                float nb = 21f * s;
                RectangleF numR = new RectangleF(rowR.X + 6f * s, rowR.Y + (rowR.Height - nb) / 2f, nb, nb);
                using (var np = BoardRenderer.CreateRoundedRectPath(numR.X, numR.Y, numR.Width, numR.Height, 6f * s))
                using (var nbg = new SolidBrush(isActive ? Color.FromArgb(37, 99, 235) : Color.FromArgb(228, 228, 231)))
                using (var nfg = new SolidBrush(isActive ? Color.White : Color.FromArgb(63, 63, 70)))
                using (var nf = new Font("Segoe UI", 11f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var nsf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(nbg, np);
                    g.DrawString((i + 1).ToString(), nf, nfg, numR, nsf);
                }

                string pname = GetDisplayPageName(page, i);
                if (pname.Length > 20) pname = pname.Substring(0, 19) + "…";
                int cnt = page.Elements != null ? page.Elements.Count : 0;
                float textX = numR.Right + 8f * s;
                using (var fName = new Font("Segoe UI", 12f * s, isActive ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                using (var fSub = new Font("Segoe UI", 10f * s, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var bName = new SolidBrush(isActive ? Color.FromArgb(29, 78, 216) : Color.FromArgb(24, 24, 27)))
                using (var bSub = new SolidBrush(Color.FromArgb(140, 113, 113, 122)))
                {
                    g.DrawString(pname, fName, bName, textX, rowR.Y + 4f * s);
                    g.DrawString(cnt == 0 ? Tr("Пусто", "Empty") : (Tr("Элементов: ", "Items: ") + cnt), fSub, bSub, textX, rowR.Y + 19f * s);
                }

                int capturedIdx = i;
                RegisterButton(hitR, Tr("Открыть страницу", "Open page"), () => SwitchToPage(capturedIdx, true), () => RenamePageDialog(capturedIdx), true);

                DrawIconButton(g, editR, "edit", false, true, Tr("Переименовать", "Rename"));
                RegisterButton(editR, Tr("Переименовать", "Rename"), () => RenamePageDialog(capturedIdx), null, true);

                DrawIconButton(g, dupR, "copy", false, true, Tr("Дублировать страницу", "Duplicate page"));
                RegisterButton(dupR, Tr("Дублировать страницу", "Duplicate page"), () => DuplicatePage(capturedIdx), null, true);

                bool canDel = _pages.Count > 1;
                string delTip = canDel ? Tr("Удалить страницу", "Delete page") : Tr("Нельзя удалить последнюю", "Cannot delete last page");
                DrawIconButton(g, delR, "trash", false, canDel, delTip);
                RegisterButton(delR, delTip, () => DeletePage(capturedIdx), null, canDel);

                ry += rowH;
            }

            float sepY = ry + 3f * s;
            using (var sep = new Pen(Color.FromArgb(228, 228, 231), 1f * s))
                g.DrawLine(sep, r.X + pad, sepY, r.Right - pad, sepY);

            RectangleF addPageR = new RectangleF(r.X + pad, sepY + 6f * s, pw - pad * 2f, 30f * s);
            bool addHover = (_hoveredBtn != null && _hoveredBtn.Rect == addPageR);
            using (var ap = BoardRenderer.CreateRoundedRectPath(addPageR.X, addPageR.Y, addPageR.Width, addPageR.Height, 9f * s))
            using (var abg = new SolidBrush(addHover ? Color.FromArgb(29, 78, 216) : Color.FromArgb(37, 99, 235)))
            using (var afg = new SolidBrush(Color.White))
            using (var af = new Font("Segoe UI", 12f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var asf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillPath(abg, ap);
                g.DrawString(Tr("+  Новая страница", "+  New page"), af, afg, addPageR, asf);
            }
            RegisterButton(addPageR, Tr("Добавить новую страницу (Ctrl+N)", "Add new page (Ctrl+N)"), AddNewPage, null, true);
        }

        // =========================================================
        // Minimap & Writing Area Locator
        // =========================================================
        private PointF GetMainWritingCenter()
        {
            if (_elements.Count == 0) return new PointF(0f, 0f);
            double sumX = 0, sumY = 0, sumW = 0;
            for (int i = 0; i < _elements.Count; i++)
            {
                var el = _elements[i];
                RectangleF b = GeometryHelper.GetBounds(el, _measureGraphics);
                if (b.IsEmpty) continue;
                // Give slightly higher weight to text, pen, and stamps so the pin tracks where you mainly write
                double w = (el.Type == ElementType.Text || el.Type == ElementType.Pen || el.Type == ElementType.Stamp) ? 2.0 : 1.0;
                sumX += (b.Left + b.Width / 2.0) * w;
                sumY += (b.Top + b.Height / 2.0) * w;
                sumW += w;
            }
            if (sumW <= 0) return new PointF(0f, 0f);
            return new PointF((float)(sumX / sumW), (float)(sumY / sumW));
        }

        private static string GetDirectionArrow(float dx, float dy)
        {
            if (Math.Abs(dx) < 1f && Math.Abs(dy) < 1f) return "•";
            double deg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            if (deg >= -22.5 && deg < 22.5) return "→";
            if (deg >= 22.5 && deg < 67.5) return "↘";
            if (deg >= 67.5 && deg < 112.5) return "↓";
            if (deg >= 112.5 && deg < 157.5) return "↙";
            if (deg >= 157.5 || deg < -157.5) return "←";
            if (deg >= -157.5 && deg < -112.5) return "↖";
            if (deg >= -112.5 && deg < -67.5) return "↑";
            return "↗";
        }

        private void PanCameraToMinimapPoint(Point pt)
        {
            if (_minimapRect.Width <= 1f || _minimapRect.Height <= 1f || _minimapWorldRect.Width <= 1f) return;
            float nx = GeometryHelper.Clamp((pt.X - _minimapRect.X) / _minimapRect.Width, 0f, 1f);
            float ny = GeometryHelper.Clamp((pt.Y - _minimapRect.Y) / _minimapRect.Height, 0f, 1f);
            float wx = _minimapWorldRect.X + nx * _minimapWorldRect.Width;
            float wy = _minimapWorldRect.Y + ny * _minimapWorldRect.Height;
            _camera.X = ClientSize.Width / 2f - wx * _camera.Zoom;
            _camera.Y = ClientSize.Height / 2f - wy * _camera.Zoom;
            Invalidate();
        }

        private void DrawMinimap(Graphics g, RectangleF dockRect, float margin)
        {
            float s = _dpiScale;
            if (ClientSize.Width < dockRect.Width + 210f * s)
            {
                _minimapRect = RectangleF.Empty;
                return;
            }

            if (!_showMinimap)
            {
                float chipW = 90f * s;
                float chipH = 30f * s;
                RectangleF chipR = new RectangleF(ClientSize.Width - margin - chipW, ClientSize.Height - margin - chipH, chipW, chipH);
                DrawPillSurface(g, chipR, 10f * s);
                DrawTextButton(g, chipR, Tr("Карта", "Map"), false);
                RegisterButton(chipR, Tr("Показать мини-карту", "Show minimap"), () => { _showMinimap = true; Invalidate(); }, null, true);
                _minimapRect = RectangleF.Empty;
                return;
            }

            float mapW = 164f * s;
            float mapH = 108f * s;
            _minimapRect = new RectangleF(ClientSize.Width - margin - mapW, ClientSize.Height - margin - mapH, mapW, mapH);
            DrawPillSurface(g, _minimapRect, 12f * s);

            // Compute world bounding box covering all elements, current viewport, and origin
            RectangleF viewWorld = new RectangleF(
                -_camera.X / _camera.Zoom,
                -_camera.Y / _camera.Zoom,
                ClientSize.Width / _camera.Zoom,
                ClientSize.Height / _camera.Zoom
            );
            RectangleF worldUnion = RectangleF.Union(viewWorld, new RectangleF(-120f, -80f, 240f, 160f));
            for (int i = 0; i < _elements.Count; i++)
            {
                RectangleF eb = GeometryHelper.GetBounds(_elements[i], _measureGraphics);
                if (!eb.IsEmpty) worldUnion = RectangleF.Union(worldUnion, eb);
            }

            float padW = Math.Max(140f, worldUnion.Width * 0.14f);
            float padH = Math.Max(100f, worldUnion.Height * 0.14f);
            RectangleF paddedWorld = RectangleF.FromLTRB(
                worldUnion.Left - padW,
                worldUnion.Top - padH,
                worldUnion.Right + padW,
                worldUnion.Bottom + padH
            );

            // Fit paddedWorld proportionally inside _minimapRect
            float mapPad = 6f * s;
            float innerW = mapW - mapPad * 2f;
            float innerH = mapH - mapPad * 2f;
            float scale = Math.Min(innerW / Math.Max(1f, paddedWorld.Width), innerH / Math.Max(1f, paddedWorld.Height));
            float usedW = paddedWorld.Width * scale;
            float usedH = paddedWorld.Height * scale;
            float offX = _minimapRect.X + mapPad + (innerW - usedW) / 2f;
            float offY = _minimapRect.Y + mapPad + (innerH - usedH) / 2f;

            // Store world rect aligned to full _minimapRect for 1:1 click mapping
            _minimapWorldRect = new RectangleF(
                paddedWorld.X - (offX - _minimapRect.X) / scale,
                paddedWorld.Y - (offY - _minimapRect.Y) / scale,
                _minimapRect.Width / scale,
                _minimapRect.Height / scale
            );

            GraphicsState st = g.Save();
            using (var clipPath = BoardRenderer.CreateRoundedRectPath(_minimapRect.X + 1f, _minimapRect.Y + 1f, _minimapRect.Width - 2f, _minimapRect.Height - 2f, 11f * s))
                g.SetClip(clipPath);

            // Origin cross on minimap
            float ox = _minimapRect.X + (0f - _minimapWorldRect.X) * scale;
            float oy = _minimapRect.Y + (0f - _minimapWorldRect.Y) * scale;
            using (var op = new Pen(Color.FromArgb(140, 203, 213, 225), 1f * s))
            {
                g.DrawLine(op, ox - 4f * s, oy, ox + 4f * s, oy);
                g.DrawLine(op, ox, oy - 4f * s, ox, oy + 4f * s);
            }

            // Miniature elements
            for (int i = 0; i < _elements.Count; i++)
            {
                var el = _elements[i];
                RectangleF eb = GeometryHelper.GetBounds(el, _measureGraphics);
                if (eb.IsEmpty) continue;
                float mx = _minimapRect.X + (eb.X - _minimapWorldRect.X) * scale;
                float my = _minimapRect.Y + (eb.Y - _minimapWorldRect.Y) * scale;
                float mw = Math.Max(2.5f * s, eb.Width * scale);
                float mh = Math.Max(2.5f * s, eb.Height * scale);
                Color col = el.Type == ElementType.Image
                    ? Color.FromArgb(180, 148, 163, 184)
                    : Color.FromArgb(200, GeometryHelper.ParseHex(el.ColorHex));
                using (var b = new SolidBrush(col))
                    g.FillRectangle(b, mx, my, mw, mh);
            }

            // Main writing area pin ("где в основном пишешь")
            if (_elements.Count > 0)
            {
                PointF mainPt = GetMainWritingCenter();
                float px = _minimapRect.X + (mainPt.X - _minimapWorldRect.X) * scale;
                float py = _minimapRect.Y + (mainPt.Y - _minimapWorldRect.Y) * scale;
                float pr = 4f * s;
                using (var halo = new SolidBrush(Color.FromArgb(75, 249, 115, 22)))
                using (var pin = new SolidBrush(Color.FromArgb(249, 115, 22)))
                using (var ring = new Pen(Color.White, 1.2f * s))
                {
                    g.FillEllipse(halo, px - pr * 1.9f, py - pr * 1.9f, pr * 3.8f, pr * 3.8f);
                    g.FillEllipse(pin, px - pr, py - pr, pr * 2f, pr * 2f);
                    g.DrawEllipse(ring, px - pr, py - pr, pr * 2f, pr * 2f);
                }
            }

            // Current viewport rectangle
            float vx = _minimapRect.X + (viewWorld.X - _minimapWorldRect.X) * scale;
            float vy = _minimapRect.Y + (viewWorld.Y - _minimapWorldRect.Y) * scale;
            float vw = Math.Max(6f * s, viewWorld.Width * scale);
            float vh = Math.Max(6f * s, viewWorld.Height * scale);
            using (var vFill = new SolidBrush(Color.FromArgb(32, 37, 99, 235)))
            using (var vPen = new Pen(Color.FromArgb(37, 99, 235), 1.4f * s))
            {
                g.FillRectangle(vFill, vx, vy, vw, vh);
                g.DrawRectangle(vPen, vx, vy, vw, vh);
            }

            g.Restore(st);

            // Tiny label & collapse button in top-left/top-right of minimap
            using (var fLbl = new Font("Segoe UI", 9.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var bLbl = new SolidBrush(Color.FromArgb(140, 113, 113, 122)))
                g.DrawString(Tr("Карта", "Map"), fLbl, bLbl, _minimapRect.X + 7f * s, _minimapRect.Y + 4f * s);

            RectangleF hideR = new RectangleF(_minimapRect.Right - 20f * s, _minimapRect.Y + 3f * s, 17f * s, 17f * s);
            DrawTextButton(g, hideR, "×", false);
            RegisterButton(hideR, Tr("Свернуть карту", "Hide map"), () => { _showMinimap = false; Invalidate(); }, null, true);
        }
    }

    internal static class GraphicsExt
    {
        public static void DrawRoundedRectOrFallback(this Graphics g, Pen pen, float x, float y, float w, float h, float r)
        {
            using (var p = BoardRenderer.CreateRoundedRectPath(x, y, w, h, r))
                g.DrawPath(pen, p);
        }
    }
}
