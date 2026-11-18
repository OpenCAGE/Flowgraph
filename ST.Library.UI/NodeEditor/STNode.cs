using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using System.Drawing;
using System.Windows.Forms;
using System.Collections;
using CATHODE.Scripting;
using CATHODE.Scripting.Internal;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using CATHODE.Animations;
using CathodeLib;
/*
MIT License

Copyright (c) 2021 DebugST@crystal_lz

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
 */
/*
 * create: 2021-12-08
 * modify: 2021-03-02
 * Author: Crystal_lz
 * blog: http://st233.com
 * Gitee: https://gitee.com/DebugST
 * Github: https://github.com/DebugST
 */
namespace ST.Library.UI.NodeEditor
{
    public enum PinStyle { Square, Circle, ArrowUp, ArrowDown, ArrowLeft, ArrowRight }
    public enum PinLocation { Top, Bottom, Left, Right }

    public class STNode
    {
        private STNodeEditor _Owner;
        /// <summary>
        /// Get the current Node owner.
        /// </summary>
        public STNodeEditor Owner {
            get { return _Owner; }
            internal set {
                if (value == _Owner) return;
                if (_Owner != null) {
                    foreach (STNodeOption op in this._InputOptions.ToArray()) op.DisconnectAll();
                    foreach (STNodeOption op in this._OutputOptions.ToArray()) op.DisconnectAll();
                    foreach (STNodeOption op in this.TopOptions.ToArray()) op.DisconnectAll();
                    foreach (STNodeOption op in this.BottomOptions.ToArray()) op.DisconnectAll();
                }
                _Owner = value;
                if (!this._AutoSize) this.SetOptionsLocation();
                this.BuildSize(true, true, false);
                this.OnOwnerChanged();
            }
        }

        private bool _IsSelected;
        /// <summary>
        /// Get or set whether Node is selected.
        /// </summary>
        public bool IsSelected {
            get { return _IsSelected; }
            internal set {
                if (value == _IsSelected) return;
                _IsSelected = value;
                this.Invalidate();
                // Removed OnSelectedChanged call - now controlled centrally by STNodeEditor
            }
        }

        private bool _IsActive;
        /// <summary>
        /// Get whether Node is active.
        /// </summary>
        public bool IsActive {
            get { return _IsActive; }
            internal set {
                if (value == _IsActive) return;
                _IsActive = value;
                this.Invalidate();
                this.OnActiveChanged();
            }
        }

        private Color _TitleColor;
        /// <summary>
        /// Get or set the background color of the title.
        /// </summary>
        public Color TitleColor {
            get { return _TitleColor; }
            protected set {
                _TitleColor = value;
                this.Invalidate(new Rectangle(0, 0, this._Width, this._TitleHeight));
            }
        }
        
        private Color _PinAreaColor;
        /// <summary>
        /// Gets or sets the background color for the top and bottom pin areas.
        /// </summary>
        public Color PinAreaColor {
            get { return _PinAreaColor; }
            protected set {
                _PinAreaColor = value;
                this.Invalidate();
            }
        }

        private Color _MarkColor;
        /// <summary>
        /// Get or set the background color of the marker information.
        /// </summary>
        public Color MarkColor {
            get { return _MarkColor; }
            protected set {
                _MarkColor = value;
                this.Invalidate(this._MarkRectangle);
            }
        }

        private Color _ForeColor = Color.White;
        /// <summary>
        /// Get or set the current Node foreground color.
        /// </summary>
        public Color ForeColor {
            get { return _ForeColor; }
            protected set {
                _ForeColor = value;
                this.Invalidate();
            }
        }

        private static System.Drawing.TextureBrush _nodeTextureBrush;
        private static System.Drawing.TextureBrush NodeTextureBrush {
            get {
                if (_nodeTextureBrush == null) {
                    Bitmap bmp = new Bitmap(4, 4);
                    using (Graphics g = Graphics.FromImage(bmp)) {
                        g.Clear(Color.Transparent);
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(15, 0, 0, 0))) {
                            g.FillRectangle(b, 0, 0, 2, 2);
                            g.FillRectangle(b, 2, 2, 2, 2);
                        }
                    }
                    _nodeTextureBrush = new System.Drawing.TextureBrush(bmp);
                }
                return _nodeTextureBrush;
            }
        }

        /// <summary>
        /// OpenCAGE: what lays the faint checker over a node's colours. A texture brush that the canvas scales is resampled
        /// for every pixel of every node, which was most of a repaint with big nodes on screen. So zoomed out, where the
        /// 2-unit squares are under two pixels and blend to an even tint, that tint is a plain fill; zoomed in, the checker is
        /// a brush drawn at screen size and laid on whole pixels, which the fill can copy instead of resample.
        /// </summary>
        private static Brush NodeTexture(Graphics g) {
            float[] m;
            using (Matrix transform = g.Transform) m = transform.Elements;
            float zoom = m[0];
            if (zoom < 1f || m[1] != 0f || m[2] != 0f) return zoom < 1f ? s_nodeTextureTint : (Brush)NodeTextureBrush;
            int square = Math.Max(2, (int)Math.Round(2f * zoom));
            TextureBrush brush;
            if (!s_nodeTextureScreen.TryGetValue(square, out brush)) {
                Bitmap bmp = new Bitmap(square * 2, square * 2);
                using (Graphics bg = Graphics.FromImage(bmp)) {
                    bg.Clear(Color.Transparent);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(15, 0, 0, 0))) {
                        bg.FillRectangle(b, 0, 0, square, square);
                        bg.FillRectangle(b, square, square, square, square);
                    }
                }
                brush = new TextureBrush(bmp);
                s_nodeTextureScreen.Add(square, brush);
            }
            //Texture pixels to canvas units, then offset so the canvas's own offset lands them on whole screen pixels
            float dx = ((float)Math.Round(m[4]) - m[4]) / zoom, dy = ((float)Math.Round(m[5]) - m[5]) / zoom;
            using (Matrix map = new Matrix(1f / zoom, 0f, 0f, 1f / zoom, dx, dy))
                brush.Transform = map;
            return brush;
        }
        private static readonly SolidBrush s_nodeTextureTint = new SolidBrush(Color.FromArgb(8, 0, 0, 0)); // the checker's average
        private static readonly Dictionary<int, TextureBrush> s_nodeTextureScreen = new Dictionary<int, TextureBrush>(); // by square size in pixels

        private Color _BackColor;
        /// <summary>
        /// Get or set the background color of the current Node.
        /// </summary>
        public Color BackColor {
            get { return _BackColor; }
            set {
                _BackColor = value;
                this.Invalidate();
            }
        }

        private Color _OptionTextColor = Color.White;
        /// <summary>
        /// Get or set the text color for node options (pins).
        /// </summary>
        public Color OptionTextColor {
            get { return _OptionTextColor; }
            set {
                _OptionTextColor = value;
                foreach (STNodeOption op in this.InputOptions) op.TextColor = value;
                foreach (STNodeOption op in this.OutputOptions) op.TextColor = value;
                this.Invalidate();
            }
        }

        private Color _TopBottomOptionTextColour = Color.White;
        /// <summary>
        /// Get or set the text color for node options (pins) on the top/bottom.
        /// </summary>
        public Color TopBottomOptionTextColour
        {
            get { return _TopBottomOptionTextColour; }
            set
            {
                _TopBottomOptionTextColour = value;
                foreach (STNodeOption op in this.TopOptions) op.TextColor = value;
                foreach (STNodeOption op in this.BottomOptions) op.TextColor = value;
                this.Invalidate();
            }
        }

        private Color _TopBottomPinColour = Color.Transparent;
        /// <summary>
        /// Get or set the dot color for top and bottom data pins.
        /// </summary>
        public Color TopBottomPinColour {
            get { return _TopBottomPinColour; }
            set {
                _TopBottomPinColour = value;
                foreach (STNodeOption op in this.TopOptions) op.DotColor = value;
                foreach (STNodeOption op in this.BottomOptions) op.DotColor = value;
                this.Invalidate();
            }
        }

        private Color _BodyPinColour = Color.Transparent;
        /// <summary>
        /// Get or set the dot color for top and bottom data pins.
        /// </summary>
        public Color BodyPinColour
        {
            get { return _BodyPinColour; }
            set
            {
                _BodyPinColour = value;
                foreach (STNodeOption op in this.TopOptions) op.DotColor = value;
                foreach (STNodeOption op in this.BottomOptions) op.DotColor = value;
                this.Invalidate();
            }
        }

        private string _Title;
        /// <summary>
        /// Get or set the Node title.
        /// </summary>
        public string Title {
            get { return _Title; }
            protected set {
                _Title = value;
                if (this._AutoSize) this.BuildSize(true, true, true);
                //this.Invalidate(this.TitleRectangle);
            }
        }

        private string _SubTitle;
        /// <summary>
        /// Get or set the Node subtitle.
        /// </summary>
        public string SubTitle
        {
            get { return _SubTitle; }
            protected set
            {
                _SubTitle = value;
                if (this._AutoSize) this.BuildSize(true, true, true);
                //this.Invalidate(this.TitleRectangle);
            }
        }

        private string _Mark;
        /// <summary>
        /// Get or set Node tag information.
        /// </summary>
        public string Mark {
            get { return _Mark; }
            set {
                _Mark = value;
                if (value == null)
                    _MarkLines = null;
                else
                    _MarkLines = (from s in value.Split('\n') select s.Trim()).ToArray();

                this.BuildSize(false, true, false);
                this.Invalidate(new Rectangle(-5, -5, this._MarkRectangle.Width + 10, this._MarkRectangle.Height + 10));
            }
        }

        private string[] _MarkLines;//Store the row data separately, no need to split each time in the drawing.
        /// <summary>
        /// Get the data of the Node tag information row.
        /// </summary>
        public string[] MarkLines {
            get { return _MarkLines; }
        }

        private int _Left;
        /// <summary>
        /// Get or set the left coordinate of Node.
        /// </summary>
        public int Left {
            get { return _Left; }
            set {
                if (this._LockLocation || value == _Left) return;
                _Left = value;
                this.SetOptionsLocation();
                this.BuildSize(false, true, false);
                this.OnMove(EventArgs.Empty);
                if (this._Owner != null) {
                    this._Owner.BuildLinePath();
                    this._Owner.BuildBounds();
                }
            }
        }

        private int _Top;
        /// <summary>
        /// Get or set the top coordinate of Node.
        /// </summary>
        public int Top {
            get { return _Top; }
            set {
                if (this._LockLocation || value == _Top) return;
                _Top = value;
                this.SetOptionsLocation();
                this.BuildSize(false, true, false);
                this.OnMove(EventArgs.Empty);
                if (this._Owner != null) {
                    this._Owner.BuildLinePath();
                    this._Owner.BuildBounds();
                }
            }
        }

        private int _Width = 100;
        /// <summary>
        /// Gets or sets the width of the Node. This value cannot be set when AutoSize is set.
        /// </summary>
        public int Width {
            get { return _Width; }
            protected set {
                if (value < 50) return;
                if (this._AutoSize || value == _Width) return;
                _Width = value;
                this.SetOptionsLocation();
                this.BuildSize(false, true, false);
                this.OnResize(EventArgs.Empty);
                if (this._Owner != null) {
                    this._Owner.BuildLinePath();
                    this._Owner.BuildBounds();
                }
                this.Invalidate();
            }
        }

        private int _Height = 40;
        /// <summary>
        /// Gets or sets the height of Node. This value cannot be set when AutoSize is set.
        /// </summary>
        public int Height {
            get { return _Height; }
            protected set {
                if (value < 40) return;
                if (this._AutoSize || value == _Height) return;
                _Height = value;
                this.SetOptionsLocation();
                this.BuildSize(false, true, false);
                this.OnResize(EventArgs.Empty);
                if (this._Owner != null) {
                    this._Owner.BuildLinePath();
                    this._Owner.BuildBounds();
                }
                this.Invalidate();
            }
        }

        private int _ItemHeight = 20;
        /// <summary>
        /// Get or set the height of each option of Node.
        /// </summary>
        public int ItemHeight {
            get { return _ItemHeight; }
            protected set {
                if (value < 16) value = 16;
                if (value > 200) value = 200;
                if (value == _ItemHeight) return;
                _ItemHeight = value;
                if (this._AutoSize) {
                    this.BuildSize(true, false, true);
                } else {
                    this.SetOptionsLocation();
                    if (this._Owner != null) this._Owner.Invalidate();
                }
            }
        }

        private bool _AutoSize = true;
        /// <summary>
        /// Get or set whether Node automatically calculates width and height.
        /// </summary>
        public bool AutoSize {
            get { return _AutoSize; }
            set { _AutoSize = value; }
        }
        /// <summary>
        /// Get the coordinates of the right side of Node.
        /// </summary>
        public int Right {
            get { return _Left + _Width; }
        }
        /// <summary>
        /// Get the coordinates of the bottom of Node.
        /// </summary>
        public int Bottom {
            get { return _Top + _Height; }
        }
        /// <summary>
        /// Get Node rectangle area.
        /// </summary>
        public Rectangle Rectangle {
            get {
                return new Rectangle(this._Left, this._Top, this._Width, this._Height);
            }
        }
        /// <summary>
        /// Get the rectangular area of ​​the Node title.
        /// </summary>
        public Rectangle TitleRectangle {
            get {
                int top_space = (RenderingOptions && this.TopOptions.Count > 0) ? this._ItemHeight : 0;
                return new Rectangle(this._Left, this._Top + top_space, this._Width, this._TitleHeight);
            }
        }

        private Rectangle _MarkRectangle;
        /// <summary>
        /// Get Node marked rectangular area.
        /// </summary>
        public Rectangle MarkRectangle {
            get { return _MarkRectangle; }
        }

        private int _TitleHeight = 20;
        /// <summary>
        /// Get or set the height of the Node title.
        /// </summary>
        public int TitleHeight {
            get { return _TitleHeight; }
            protected set { _TitleHeight = value; }
        }

        private STNodeOptionCollection _InputOptions;
        /// <summary>
        /// Get a collection of input options. (Left pins)
        /// </summary>
        protected internal STNodeOptionCollection InputOptions {
            get { return _InputOptions; }
        }
        /// <summary>
        /// Get the number of input option sets.
        /// </summary>
        public int InputOptionsCount { get { return _InputOptions.Count; } }

        private STNodeOptionCollection _OutputOptions;
        /// <summary>
        /// Get output options. (Right pins)
        /// </summary>
        protected internal STNodeOptionCollection OutputOptions {
            get { return _OutputOptions; }
        }
        /// <summary>
        /// Get the number of output options.
        /// </summary>
        public int OutputOptionsCount { get { return _OutputOptions.Count; } }

        private STNodeOptionCollection _TopOptions;
        /// <summary>
        /// Get a collection of top options. (top pins)
        /// </summary>
        protected internal STNodeOptionCollection TopOptions
        {
            get { return _TopOptions; }
        }
        /// <summary>
        /// Get the number of top option sets.
        /// </summary>
        public int TopOptionsCount { get { return _TopOptions.Count; } }

        private STNodeOptionCollection _BottomOptions;
        /// <summary>
        /// Get bottom options. (bottom pins)
        /// </summary>
        protected internal STNodeOptionCollection BottomOptions
        {
            get { return _BottomOptions; }
        }
        /// <summary>
        /// Get the number of bottom options.
        /// </summary>
        public int BottomOptionsCount { get { return _BottomOptions.Count; } }

        private int MaxPinWidthTop 
        {
            get 
            {
                if (TopOptionsCount <= 1)
                    return MinWidth;
                int width = MinWidth / TopOptionsCount;
                if (width < 45)
                {
                    if (TopOptionsCount < 7)
                        width = 55;
                    else
                        width = 45;
                }
                return width;
            }
        }
        private int MaxPinWidthBottom
        {
            get
            {
                if (BottomOptionsCount <= 1)
                    return MinWidth;
                int width = MinWidth / BottomOptionsCount;
                if (width < 45)
                {
                    if (BottomOptionsCount < 7)
                        width = 65;
                    else
                        width = 45;
                }
                return width;
            }
        }
        private int PinHorizontalPaddingTop => TopOptionsCount > 7 ? 5 : 15;
        private int PinHorizontalPaddingBottom => BottomOptionsCount > 7 ? 10 : 25;
        private int PinVerticalPadding => 2;

        private int _minWidth = 150;
        public int MinWidth
        {
            get { return _minWidth; }
            set { _minWidth = value; }
        }

        private bool _sizeToTitle = false;
        /// <summary>
        /// OpenCAGE: when true the node is made wide enough for its title and subtitle (and one title bar marker) rather
        /// than clipping them - for graphs whose node names carry the meaning, such as animation trees.
        /// </summary>
        public bool SizeToTitle
        {
            get { return _sizeToTitle; }
            set { _sizeToTitle = value; }
        }

        private STNodeControlCollection _Controls;
        /// <summary>
        /// Get the collection of controls contained in Node.
        /// </summary>
        protected STNodeControlCollection Controls {
            get { return _Controls; }
        }
        /// <summary>
        /// Get the number of control collections contained in Node.
        /// </summary>
        public int ControlsCount { get { return _Controls.Count; } }
        /// <summary>
        /// Get Node coordinate position.
        /// </summary>
        public Point Location {
            get { return new Point(this._Left, this._Top); }
            set {
                this.Left = value.X;
                this.Top = value.Y;
            }
        }
        /// <summary>
        /// Get Node size.
        /// </summary>
        public Size Size {
            get { return new Size(this._Width, this._Height); }
            set {
                this.Width = value.Width;
                this.Height = value.Height;
            }
        }

        private Font _Font;
        private Font _FontBold;
        /// <summary>
        /// Get or set the Node font.
        /// </summary>
        protected Font Font {
            get { return _Font; }
            set {
                if (value == _Font) return;
                if (this._Font != null) this._Font.Dispose();
                _Font = value;
                _FontBold = new Font(this._Font, FontStyle.Bold);
            }
        }

        private bool _LockOption;
        /// <summary>
        /// Get or set whether to lock the Option option. After locking, it will not accept the connection.
        /// </summary>
        public bool LockOption {
            get { return _LockOption; }
            set {
                _LockOption = value;
                this.Invalidate(new Rectangle(0, 0, this._Width, this._TitleHeight));
            }
        }

        private bool _LockLocation;
        /// <summary>
        /// Gets or sets whether to lock the Node position and cannot move after being locked.
        /// </summary>
        public bool LockLocation {
            get { return _LockLocation; }
            set {
                _LockLocation = value;
                this.Invalidate(new Rectangle(0, 0, this._Width, this._TitleHeight));
            }
        }

        private ContextMenuStrip _ContextMenuStrip;
        /// <summary>
        /// Get or set the current Node context menu.
        /// </summary>
        public ContextMenuStrip ContextMenuStrip {
            get { return _ContextMenuStrip; }
            set { _ContextMenuStrip = value; }
        }

        private object _Tag;
        /// <summary>
        /// Get or set user-defined saved data.
        /// </summary>
        public object Tag {
            get { return _Tag; }
            set { _Tag = value; }
        }

        private Guid _Guid;
        /// <summary>
        /// Get the globally unique identifier.
        /// </summary>
        public Guid Guid {
            get { return _Guid; }
        }

        private Entity _entity = null;
        public Entity Entity
        {
            get { return _entity; }
            set
            {
                _entity = value;
                _shouldRenderOptions = _entity.variant != EntityVariant.VARIABLE;
            }
        }
        public ShortGuid ShortGUID => Entity.shortGUID;

        public AnimationNode _animationNode = null;
        public AnimationNode AnimationNode
        {
            get { return _animationNode; }
            set
            {
                _animationNode = value;
                if (_animationNode != null)
                    SetName(_animationNode.Name, _animationNode.Type.ToString());
                else
                    SetName("", "");
            }
        }

        private bool _shouldRenderOptions = true;
        public bool RenderingOptions => _shouldRenderOptions;

        private bool _ShowMultiNodeMarker = false;
        /// <summary>
        /// OpenCAGE: when true, an asterisk marker is drawn on the title bar indicating the entity
        /// is represented by more than one node across the composite's flowgraph pages.
        /// </summary>
        public bool ShowMultiNodeMarker {
            get { return _ShowMultiNodeMarker; }
            set {
                if (_ShowMultiNodeMarker == value) return;
                _ShowMultiNodeMarker = value;
                this.Invalidate();
            }
        }

        private bool _ShowProxyRefMarker = false;
        /// <summary>
        /// OpenCAGE: when true, a circled "P" marker is drawn on the title bar indicating the entity
        /// is referenced by a proxy elsewhere in the level.
        /// </summary>
        public bool ShowProxyRefMarker {
            get { return _ShowProxyRefMarker; }
            set {
                if (_ShowProxyRefMarker == value) return;
                _ShowProxyRefMarker = value;
                this.Invalidate();
            }
        }

        // OpenCAGE: the title-bar markers' text is drawn every paint; the font and format are shared
        private static readonly Font s_markerFontP = new Font("Arial", 7.5f, FontStyle.Bold);
        private static readonly Font s_markerFontBang = new Font("Arial", 8f, FontStyle.Bold);
        private static readonly StringFormat s_markerFormat = new StringFormat() {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };

        private bool _ShowDeadMarker = false;
        /// <summary>
        /// OpenCAGE: when true, a circled "!" marker is drawn on the title bar indicating the entity
        /// is a dead proxy - one whose target no longer exists in the level.
        /// </summary>
        public bool ShowDeadMarker {
            get { return _ShowDeadMarker; }
            set {
                if (_ShowDeadMarker == value) return;
                _ShowDeadMarker = value;
                this.Invalidate();
            }
        }

        private Color[] _ZoneColours = new Color[0];
        /// <summary>
        /// OpenCAGE: the colour of the zone the entity goes with (the colour the viewport draws that zone
        /// in), or Color.Empty for none. Drawn as diagonal stripes over the node, under its text and pins,
        /// while the viewport is highlighting zones - so a node reads as "in the green zone" at a glance,
        /// selected or not, and the selection outline stays what it was.
        /// </summary>
        public Color ZoneColour {
            get { return _ZoneColours.Length == 0 ? Color.Empty : _ZoneColours[0]; }
        }
        /// <summary>
        /// OpenCAGE: every zone the entity goes with, the first being the one the viewport draws it in. Zones overlap - a
        /// room's zone usually takes in the corridors either side of it - so an entity can be in several, and the stripes take
        /// turns in each zone's colour: a Zone node's colour is then on every entity it lists, whichever zone the viewport
        /// shows that entity in.
        /// </summary>
        public IReadOnlyList<Color> ZoneColours {
            get { return _ZoneColours; }
        }
        /// <summary>OpenCAGE: set the zone this node goes with, Color.Empty for none.</summary>
        /// <returns>Whether anything changed, and the node wants repainting.</returns>
        public bool SetZone(Color colour) {
            return SetZones(colour.IsEmpty ? null : new[] { colour });
        }
        /// <summary>OpenCAGE: set every zone this node goes with (the viewport's first), null or none for no zone.</summary>
        /// <returns>Whether anything changed, and the node wants repainting.</returns>
        public bool SetZones(IReadOnlyList<Color> colours) {
            int count = colours == null ? 0 : colours.Count;
            if (count == _ZoneColours.Length) {
                bool same = true;
                for (int i = 0; i < count && same; i++)
                    same = colours[i] == _ZoneColours[i];
                if (same) return false;
            }
            _ZoneColours = new Color[count];
            for (int i = 0; i < count; i++)
                _ZoneColours[i] = colours[i];
            _ZoneStripeTexture?.Dispose();
            _ZoneStripeTexture = null;
            return true;
        }
        //Several zones' stripes in turn: one tile of them, made when the colours change
        private Bitmap _ZoneStripeTexture;
        //The hatch below draws a stripe 3 pixels wide every 8 (WideUpwardDiagonal); the colours here take turns at the same
        //spacing, so a node in two zones reads as the same stripes as a node in one, in two colours
        private const int ZoneStripePeriod = 8, ZoneStripeWidth = 3;
        private Bitmap ZoneStripeTexture() {
            if (_ZoneStripeTexture != null) return _ZoneStripeTexture;
            int size = ZoneStripePeriod * _ZoneColours.Length;
            Bitmap tile = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            for (int y = 0; y < size; y++) {
                for (int x = 0; x < size; x++) {
                    //upward diagonals: x + y is constant along one
                    int along = (x + y) % size;
                    if (along % ZoneStripePeriod >= ZoneStripeWidth) continue;
                    tile.SetPixel(x, y, Color.FromArgb(150, _ZoneColours[along / ZoneStripePeriod]));
                }
            }
            return _ZoneStripeTexture = tile;
        }
        // OpenCAGE: stripe one part of the node in its zone colour, clipped to the node's rounded outline. Called
        // once that part's background is down and before anything is drawn on it, so text and pins stay clear.
        // The hatch is anchored to the canvas, not the rectangle, so the parts line up.
        private void DrawZoneStripes(Graphics g, Rectangle part) {
            if (_ZoneColours.Length == 0) return;
            GraphicsState state = g.Save();
            int radius = this.Owner?.RoundedCornerRadius ?? -1;
            if (radius >= 0) {
                using (GraphicsPath outline = RoundedCornerUtils.RoundedRect(new Rectangle(this.Left, this.Top, this.Width, this.Height), radius))
                    g.SetClip(outline, CombineMode.Intersect);
            }
            if (_ZoneColours.Length == 1) {
                using (HatchBrush stripes = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(150, _ZoneColours[0]), Color.Transparent))
                    g.FillRectangle(stripes, part);
            } else {
                //A hatch is drawn in screen pixels whatever the zoom; the tile is held to the same by undoing the canvas's
                //transform on the brush, so both kinds of stripe stay the same width as the canvas zooms
                using (TextureBrush stripes = new TextureBrush(ZoneStripeTexture(), WrapMode.Tile))
                using (Matrix toScreen = g.Transform.Clone()) {
                    if (toScreen.IsInvertible) {
                        toScreen.Invert();
                        stripes.Transform = toScreen;
                    }
                    g.FillRectangle(stripes, part);
                }
            }
            g.Restore(state);
        }

        private bool _LetGetOptions = false;
        /// <summary>
        /// Get or set whether to allow external access to STNodeOption.
        /// </summary>
        public bool LetGetOptions {
            get { return _LetGetOptions; }
            protected set { _LetGetOptions = value; }
        }

        private static Point m_static_pt_init = new Point(10, 10);

        public int NodeID; //This is used at reconstruction time to ensure connections point to the correct nodes. Ignore it elsewhere.

        public STNode() {
            this._Title = "Untitled";
            this._SubTitle = "";
            this._MarkRectangle.Height = this._Height;
            this._Left = this._MarkRectangle.X = m_static_pt_init.X;
            this._Top = m_static_pt_init.Y;
            this._MarkRectangle.Y = this._Top - 30;
            this._InputOptions = new STNodeOptionCollection(this, PinLocation.Left);
            this._OutputOptions = new STNodeOptionCollection(this, PinLocation.Right);
            this._TopOptions = new STNodeOptionCollection(this, PinLocation.Top);
            this._BottomOptions = new STNodeOptionCollection(this, PinLocation.Bottom);
            this._Controls = new STNodeControlCollection(this);
            this._BackColor = Color.FromArgb(200, 64, 64, 64);
            this._TitleColor = Color.FromArgb(200, Color.DodgerBlue);
            this._MarkColor = Color.FromArgb(200, Color.Brown);
            this.PinAreaColor = Color.FromArgb(200, 80, 80, 80);
            this._Font = new Font("courier new", 8.25f);

            MinWidth = 150;

            m_sf = new StringFormat();
            m_sf.Alignment = StringAlignment.Near;
            m_sf.LineAlignment = StringAlignment.Center;
            m_sf.FormatFlags = StringFormatFlags.NoWrap;
            m_sf.SetTabStops(0, new float[] { 40 });
            m_static_pt_init.X += 10;
            m_static_pt_init.Y += 10;
            this._Guid = Guid.NewGuid();
            this.OnCreate();
        }

        public void Recompute()
        {
            this.SetOptionsLocation();
            this.BuildSize(false, true, false);
            this.OnResize(EventArgs.Empty);
            this.Invalidate();
        }

        public void SetName(string name, string subtitle = "")
        {
            int height = 20;
            if (subtitle != "")
                height = 35;

            Title = name;
            SubTitle = subtitle;
            TitleHeight = height;
        }

        public void SetColour(Color topBottomBackColour, Color topBottomTextColour, Color topPinBottomPinColour, Color titleBackColour, Color titleTextColour, Color mainBodyBackColour, Color mainBodyTextColour, Color mainBodyPinColour)
        {
            TitleColor = titleBackColour;
            PinAreaColor = topBottomBackColour;
            ForeColor = titleTextColour;
            BackColor = mainBodyBackColour;
            OptionTextColor = mainBodyTextColour;
            TopBottomOptionTextColour = topBottomTextColour;
            TopBottomPinColour = topPinBottomPinColour;
        }

        public void SetOpenCAGEColour(Color baseColour)
        {
            Color accentTopBottom = Color.FromArgb(Math.Max(baseColour.R - 40, 0), Math.Max(baseColour.G - 40, 0), Math.Max(baseColour.B - 40, 0));
            Color accentMiddle = Color.FromArgb(Math.Max(baseColour.R - 100, 0), Math.Max(baseColour.G - 100, 0), Math.Max(baseColour.B - 100, 0));
            
            SetColour(
                accentTopBottom, GetLuminance(accentTopBottom) > 160 ? Color.Black : Color.White, Color.Transparent,
                baseColour, GetLuminance(baseColour) > 160 ? Color.Black : Color.White,
                accentMiddle, GetLuminance(accentMiddle) > 160 ? Color.Black : Color.White, Color.Transparent);
        }
        private int GetLuminance(Color colour)
        {
            return (colour.R * 299 + colour.G * 587 + colour.B * 114) / 1000;
        }

        public void SetPosition(Point location)
        {
            Location = location;
        }

        public STNodeOption AddInputOption(ShortGuid option, bool unique = false)
        {
            if (!unique)
                for (int i = 0; i < this.InputOptions.Count; i++)
                    if (this.InputOptions[i].ShortGUID == option)
                        return this.InputOptions[i];

            var newOp = this.InputOptions.Add(option, typeof(void), false);
            newOp.Style = PinStyle.ArrowRight;
            newOp.TextColor = OptionTextColor;
            if (BodyPinColour != Color.Transparent) newOp.DotColor = BodyPinColour;
            return newOp;
        }
        public STNodeOption AddOutputOption(ShortGuid option, bool unique = false)
        {
            if (!unique)
                for (int i = 0; i < this.OutputOptions.Count; i++)
                    if (this.OutputOptions[i].ShortGUID == option)
                        return this.OutputOptions[i];

            var newOp = this.OutputOptions.Add(option, typeof(void), false);
            newOp.Style = PinStyle.ArrowRight;
            newOp.TextColor = OptionTextColor;
            if (BodyPinColour != Color.Transparent) newOp.DotColor = BodyPinColour;
            return newOp;
        }

        public STNodeOption AddTopOption(ShortGuid option, PinStyle style = PinStyle.ArrowDown, bool unique = false)
        {
            if (!unique)
                for (int i = 0; i < this.TopOptions.Count; i++)
                    if (this.TopOptions[i].ShortGUID == option)
                        return this.TopOptions[i];

            var newOp = this.TopOptions.Add(option, typeof(void), false);
            if (style != PinStyle.ArrowUp && style != PinStyle.ArrowDown) style = PinStyle.ArrowUp;
            newOp.Style = style;
            newOp.TextColor = TopBottomOptionTextColour;
            if (TopBottomPinColour != Color.Transparent) newOp.DotColor = TopBottomPinColour;
            return newOp;
        }
        public STNodeOption AddBottomOption(ShortGuid option, bool unique = false)
        {
            if (!unique)
                for (int i = 0; i < this.BottomOptions.Count; i++)
                    if (this.BottomOptions[i].ShortGUID == option)
                        return this.BottomOptions[i];

            var newOp = this.BottomOptions.Add(option, typeof(void), false);
            newOp.Style = PinStyle.ArrowDown;
            newOp.TextColor = TopBottomOptionTextColour;
            if (TopBottomPinColour != Color.Transparent) newOp.DotColor = TopBottomPinColour;
            return newOp;
        }

        /// <summary>
        /// Reorder the left and right pins into the given row sequences. Both lists are aligned by
        /// index in the layout, and an STNodeOption.Empty entry leaves that row blank on its side -
        /// which is how a pin pair (a method and its relay) is drawn on one line while an unpaired
        /// pin keeps the opposite side empty. Membership cannot change here, only order and spacing,
        /// and connections are preserved.
        /// </summary>
        public void ArrangePinRows(IList<STNodeOption> lefts, IList<STNodeOption> rights)
        {
            this._InputOptions.SetOrder(lefts);
            this._OutputOptions.SetOrder(rights);

            if (this._Owner == null) return;
            this.SetOptionsLocation();
            this.BuildSize(true, true, false);
            this._Owner.BuildLinePath();
            this.Invalidate();
        }

        public STNodeOption GetOption(ShortGuid option)
        {
            for (int i = 0; i < this.InputOptions.Count; i++)
                if (this.InputOptions[i].ShortGUID == option)
                    return this.InputOptions[i];
            for (int i = 0; i < this.OutputOptions.Count; i++)
                if (this.OutputOptions[i].ShortGUID == option)
                    return this.OutputOptions[i];
            for (int i = 0; i < this.TopOptions.Count; i++)
                if (this.TopOptions[i].ShortGUID == option)
                    return this.TopOptions[i];
            for (int i = 0; i < this.BottomOptions.Count; i++)
                if (this.BottomOptions[i].ShortGUID == option)
                    return this.BottomOptions[i];
            return null;
        }
        public STNodeOption GetInputOption(ShortGuid option)
        {
            for (int i = 0; i < this.InputOptions.Count; i++)
                if (this.InputOptions[i].ShortGUID == option)
                    return this.InputOptions[i];
            return null;
        }
        /// <summary>
        /// Collect the ShortGuids of options that currently have data/logic fed INTO them: the left
        /// (method) pins, plus the top pins that point downward into the node (data parameter pins -
        /// upward-pointing top pins are outputs, so they're excluded).
        /// </summary>
        public List<ShortGuid> GetConnectedInputOptionIds()
        {
            List<ShortGuid> ids = new List<ShortGuid>();
            for (int i = 0; i < this.InputOptions.Count; i++)
                if (this.InputOptions[i].ConnectionCount > 0)
                    ids.Add(this.InputOptions[i].ShortGUID);
            for (int i = 0; i < this.TopOptions.Count; i++)
                if (this.TopOptions[i].ConnectionCount > 0 && this.TopOptions[i].Style != PinStyle.ArrowUp)
                    ids.Add(this.TopOptions[i].ShortGUID);
            return ids;
        }
        public STNodeOption GetOutputOption(ShortGuid option)
        {
            for (int i = 0; i < this.OutputOptions.Count; i++)
                if (this.OutputOptions[i].ShortGUID == option)
                    return this.OutputOptions[i];
            return null;
        }
        public STNodeOption GetTopOption(ShortGuid option)
        {
            for (int i = 0; i < this.TopOptions.Count; i++)
                if (this.TopOptions[i].ShortGUID == option)
                    return this.TopOptions[i];
            return null;
        }
        public STNodeOption GetBottomOption(ShortGuid option)
        {
            for (int i = 0; i < this.BottomOptions.Count; i++)
                if (this.BottomOptions[i].ShortGUID == option)
                    return this.BottomOptions[i];
            return null;
        }

        public void RemoveInputOption(ShortGuid option)
        {
            var inputs = this.InputOptions.ToArray().ToList().FindAll(o => o.ShortGUID == option);
            foreach (var input in inputs)
                this.InputOptions.Remove(input);
        }
        public void RemoveOutputOption(ShortGuid option)
        {
            var inputs = this.OutputOptions.ToArray().ToList().FindAll(o => o.ShortGUID == option);
            foreach (var input in inputs)
                this.OutputOptions.Remove(input);
        }
        public void RemoveTopOption(ShortGuid option)
        {
            var inputs = this.TopOptions.ToArray().ToList().FindAll(o => o.ShortGUID == option);
            foreach (var input in inputs)
                this.TopOptions.Remove(input);
        }
        public void RemoveBottomOption(ShortGuid option)
        {
            var inputs = this.BottomOptions.ToArray().ToList().FindAll(o => o.ShortGUID == option);
            foreach (var input in inputs)
                this.BottomOptions.Remove(input);
        }

        //private int m_nItemHeight = 30;
        protected StringFormat m_sf;
        /// <summary>
        /// Currently active controls in Node.
        /// </summary>
        protected STNodeControl m_ctrl_active;
        /// <summary>
        /// Controls hovering in the current Node.
        /// </summary>
        protected STNodeControl m_ctrl_hover;
        /// <summary>
        /// The control under the mouse click in the current Node.
        /// </summary>
        protected STNodeControl m_ctrl_down;

        public void BuildSize(bool bBuildNode, bool bBuildMark, bool bRedraw) {
            if (this._Owner == null) return;
            //Nothing to measure (a node moved, with no mark): no Graphics made for it - every move of every node made one.
            //Not before the editor has its window, which making one would have created
            if (!(this._AutoSize && bBuildNode) && !(bBuildMark && !string.IsNullOrEmpty(this._Mark)) && this._Owner.IsHandleCreated) {
                if (bRedraw) this._Owner.Invalidate();
                return;
            }
            using (Graphics g = this._Owner.CreateGraphics()) {
                if (this._AutoSize && bBuildNode) {
                    Size sz = this.GetDefaultNodeSize(g);
                    if (this._Width != sz.Width || this._Height != sz.Height) {
                        this._Width = sz.Width;
                        this._Height = sz.Height;
                        this.SetOptionsLocation();
                        this.OnResize(EventArgs.Empty);
                    }
                }
                if (bBuildMark && !string.IsNullOrEmpty(this._Mark)) {
                    this._MarkRectangle = this.OnBuildMarkRectangle(g);
                }
            }
            if (bRedraw) this._Owner.Invalidate();
        }

        internal Dictionary<string, byte[]> OnSaveNode() {
            Dictionary<string, byte[]> dic = new Dictionary<string, byte[]>();
            dic.Add("Guid", this._Guid.ToByteArray());
            dic.Add("Left", BitConverter.GetBytes(this._Left));
            dic.Add("Top", BitConverter.GetBytes(this._Top));
            dic.Add("Width", BitConverter.GetBytes(this._Width));
            dic.Add("Height", BitConverter.GetBytes(this._Height));
            dic.Add("AutoSize", new byte[] { (byte)(this._AutoSize ? 1 : 0) });
            if (this._Mark != null) dic.Add("Mark", Encoding.UTF8.GetBytes(this._Mark));
            dic.Add("LockOption", new byte[] { (byte)(this._LockLocation ? 1 : 0) });
            dic.Add("LockLocation", new byte[] { (byte)(this._LockLocation ? 1 : 0) });
            Type t = this.GetType();
            foreach (var p in t.GetProperties()) {
                var attrs = p.GetCustomAttributes(true);
                foreach (var a in attrs) {
                    if (!(a is STNodePropertyAttribute)) continue;
                    var attr = a as STNodePropertyAttribute;
                    object obj = Activator.CreateInstance(attr.DescriptorType);
                    if (!(obj is STNodePropertyDescriptor))
                        throw new InvalidOperationException("[STNodePropertyAttribute.Type] The parameter value must be [STNodePropertyDescriptor] or its subclass type.");
                    var desc = (STNodePropertyDescriptor)Activator.CreateInstance(attr.DescriptorType);
                    desc.Node = this;
                    desc.PropertyInfo = p;
                    byte[] byData = desc.GetBytesFromValue();
                    if (byData == null) continue;
                    dic.Add(p.Name, byData);
                }
            }
            this.OnSaveNode(dic);
            return dic;
        }

        internal byte[] GetSaveData() {
            List<byte> lst = new List<byte>();
            Type t = this.GetType();
            byte[] byData = Encoding.UTF8.GetBytes(t.Module.Name + "|" + t.FullName);
            lst.Add((byte)byData.Length);
            lst.AddRange(byData);
            byData = Encoding.UTF8.GetBytes(t.GUID.ToString());
            lst.Add((byte)byData.Length);
            lst.AddRange(byData);

            var dic = this.OnSaveNode();
            if (dic != null) {
                foreach (var v in dic) {
                    byData = Encoding.UTF8.GetBytes(v.Key);
                    lst.AddRange(BitConverter.GetBytes(byData.Length));
                    lst.AddRange(byData);
                    lst.AddRange(BitConverter.GetBytes(v.Value.Length));
                    lst.AddRange(v.Value);
                }
            }
            return lst.ToArray();
        }

        #region protected
        /// <summary>
        /// Occurs when Node is constructed.
        /// </summary>
        protected void OnCreate()
        {
            LetGetOptions = true;
            Font = new Font("Microsoft Sans Serif", 8.25F, FontStyle.Regular, GraphicsUnit.Point, (byte)0);
        }
        /// <summary>
        /// Draw the entire Node.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        protected internal virtual void OnDrawNode(DrawingTools dt) {
            dt.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;

            int top_space = (RenderingOptions && this.TopOptions.Count > 0) ? this._ItemHeight : 0;
            int bottom_space = (RenderingOptions && this.BottomOptions.Count > 0) ? this._ItemHeight : 0;

            // Draw the middle body background
            if (this._BackColor.A != 0 && RenderingOptions) {
                dt.SolidBrush.Color = this._BackColor;
                Rectangle bodyRect = new Rectangle(this.Left, this.Top + top_space, this.Width, this.Height - top_space - bottom_space);
                if (this.Owner?.RoundedCornerRadius == -1)
                {
                    dt.Graphics.FillRectangle(dt.SolidBrush, bodyRect);
                    dt.Graphics.FillRectangle(NodeTexture(dt.Graphics), bodyRect);
                }
                else
                {
                    if (BottomOptionsCount == 0 && TopOptionsCount == 0) {
                        RoundedCornerUtils.FillRoundedRectangleTop(dt.Graphics, dt.SolidBrush, bodyRect, Owner?.RoundedCornerRadius ?? 0, true);
                        RoundedCornerUtils.FillRoundedRectangleTop(dt.Graphics, NodeTexture(dt.Graphics), bodyRect, Owner?.RoundedCornerRadius ?? 0, true);
                    }
                    else if (BottomOptionsCount == 0) {
                        RoundedCornerUtils.FillRoundedRectangleBottom(dt.Graphics, dt.SolidBrush, bodyRect, Owner?.RoundedCornerRadius ?? 0);
                        RoundedCornerUtils.FillRoundedRectangleBottom(dt.Graphics, NodeTexture(dt.Graphics), bodyRect, Owner?.RoundedCornerRadius ?? 0);
                    }
                    else {
                        RoundedCornerUtils.FillRoundedRectangleTop(dt.Graphics, dt.SolidBrush, bodyRect, Owner?.RoundedCornerRadius ?? 0);
                        RoundedCornerUtils.FillRoundedRectangleTop(dt.Graphics, NodeTexture(dt.Graphics), bodyRect, Owner?.RoundedCornerRadius ?? 0);
                    }
                }
            }

            // Draw top pin area background
            if (top_space > 0) {
                dt.SolidBrush.Color = this.PinAreaColor;
                Rectangle topRect = new Rectangle(this.Left, this.Top, this.Width, top_space);
                if (this.Owner?.RoundedCornerRadius == -1) {
                    dt.Graphics.FillRectangle(dt.SolidBrush, topRect);
                    dt.Graphics.FillRectangle(NodeTexture(dt.Graphics), topRect);
                } else {
                    RoundedCornerUtils.FillRoundedRectangleTop(dt.Graphics, dt.SolidBrush, topRect, Owner?.RoundedCornerRadius ?? 0, false);
                    RoundedCornerUtils.FillRoundedRectangleTop(dt.Graphics, NodeTexture(dt.Graphics), topRect, Owner?.RoundedCornerRadius ?? 0, false);
                }
            }

            // Draw bottom pin area background
            if (bottom_space > 0) {
                dt.SolidBrush.Color = this.PinAreaColor;
                Rectangle bottomRect = new Rectangle(this.Left, this.Bottom - bottom_space, this.Width, bottom_space);
                if (this.Owner?.RoundedCornerRadius == -1) {
                    dt.Graphics.FillRectangle(dt.SolidBrush, bottomRect);
                    dt.Graphics.FillRectangle(NodeTexture(dt.Graphics), bottomRect);
                } else {
                    RoundedCornerUtils.FillRoundedRectangleBottom(dt.Graphics, dt.SolidBrush, bottomRect, Owner?.RoundedCornerRadius ?? 0);
                    RoundedCornerUtils.FillRoundedRectangleBottom(dt.Graphics, NodeTexture(dt.Graphics), bottomRect, Owner?.RoundedCornerRadius ?? 0);
                }
            }
            
            // OpenCAGE: the zone stripes over the backgrounds, under the text and pins (the title bar paints its own
            // background next and stripes itself once that is down)
            DrawZoneStripes(dt.Graphics, new Rectangle(this.Left, this.Top, this.Width, this.Height));

            // Now draw the title and other body elements on top of the backgrounds
            this.OnDrawTitle(dt);
            this.OnDrawBody(dt);

            this.DrawVariantOutline(dt, 1.5f);
        }

        //The canvas's scale, from the transform - which the getter hands back as a new Matrix each time, for disposing
        private static float CurrentZoom(Graphics g) {
            using (Matrix transform = g.Transform)
                return transform.Elements[0];
        }

        // OpenCAGE: a proxy's (purple) or alias's (blue) dashed outline, round the whole node
        private void DrawVariantOutline(DrawingTools dt, float width) {
            if (this.Entity == null) return;
            if (this.Entity.variant != CATHODE.Scripting.EntityVariant.PROXY && this.Entity.variant != CATHODE.Scripting.EntityVariant.ALIAS) return;
            Color outlineColor = this.Entity.variant == CATHODE.Scripting.EntityVariant.PROXY ? Color.Purple : Color.DodgerBlue;
            using (Pen p = new Pen(outlineColor, width)) {
                p.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                Rectangle bounds = new Rectangle(this.Left, this.Top, this.Width, this.Height);
                if (this.Owner?.RoundedCornerRadius == -1) {
                    dt.Graphics.DrawRectangle(p, bounds);
                } else {
                    RoundedCornerUtils.DrawRoundedRectangle(dt.Graphics, p, bounds, this.Owner?.RoundedCornerRadius ?? 0);
                }
            }
        }

        /// <summary>
        /// OpenCAGE: the icon the host shows for this node when the editor is zoomed out past NodeIconZoom (the host's
        /// own number - OpenCAGE's EditorIcon - which its NodeIconProvider turns into an image). -1 for none.
        /// </summary>
        [System.ComponentModel.Browsable(false)]
        public int IconId { get; set; } = -1;

        /// <summary>
        /// OpenCAGE: the node zoomed out too far for its text to be read (see STNodeEditor.NodeIconZoom): the whole node
        /// in its title colour with its icon over the middle, its pins' dots (where its lines meet it) and a proxy's or
        /// alias's outline. The icon is drawn at its own size in screen pixels; null draws the node without one.
        /// </summary>
        internal void DrawAsIcon(DrawingTools dt, Image icon, float scale) {
            Graphics g = dt.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            Rectangle bounds = new Rectangle(this.Left, this.Top, this.Width, this.Height);
            dt.SolidBrush.Color = this._TitleColor;
            if (this.Owner?.RoundedCornerRadius == -1) g.FillRectangle(dt.SolidBrush, bounds);
            else RoundedCornerUtils.FillRoundedRectangle(g, dt.SolidBrush, bounds, this.Owner?.RoundedCornerRadius ?? 0);
            DrawZoneStripes(g, bounds);

            if (icon != null && scale > 0f) {
                //At its own size on whole screen pixels: the host made it for that, so it is neither blurred nor blocky
                PointF[] corner = { new PointF(this.Left + (this.Width - icon.Width / scale) / 2f, this.Top + (this.Height - icon.Height / scale) / 2f) };
                g.TransformPoints(System.Drawing.Drawing2D.CoordinateSpace.Device, System.Drawing.Drawing2D.CoordinateSpace.World, corner);
                System.Drawing.Drawing2D.GraphicsState state = g.Save();
                g.ResetTransform(); //the clip is held in device space, so a partial repaint stays clipped
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(icon, new Rectangle((int)Math.Round(corner[0].X), (int)Math.Round(corner[0].Y), icon.Width, icon.Height));
                g.Restore(state);
            }

            this.DrawDots(dt);
            this.DrawVariantOutline(dt, Math.Max(1.5f, 1.5f / scale));
        }

        /// <summary>OpenCAGE: just the pins' dots - all a zoomed-out node (DrawAsIcon) paints outside its body.</summary>
        internal void DrawDots(DrawingTools dt) {
            foreach (STNodeOptionCollection options in new[] { this.TopOptions, this.InputOptions, this.OutputOptions, this.BottomOptions }) {
                foreach (STNodeOption op in options) {
                    if (op == STNodeOption.Empty) continue;
                    this.OnDrawOptionDot(dt, op);
                }
            }
        }
        /// <summary>
        /// Draw the Node header part.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        protected virtual void OnDrawTitle(DrawingTools dt) {
            Rectangle titleRect = this.TitleRectangle;

            m_sf.Alignment = StringAlignment.Near; // Left-align title text
            m_sf.LineAlignment = StringAlignment.Center;
            Graphics g = dt.Graphics;
            SolidBrush brush = dt.SolidBrush;

            // Draw the title bar background
            if (this._TitleColor.A != 0) {
                brush.Color = this._TitleColor;
                if (this.Owner?.RoundedCornerRadius == -1) {
                    g.FillRectangle(brush, this.TitleRectangle);
                    g.FillRectangle(NodeTexture(g), this.TitleRectangle);
                } else {
                    bool hasTopBar = (RenderingOptions && this.TopOptions.Count > 0);
                    // Check for any content below the title bar (side pins, controls, or a bottom bar)
                    bool hasBottomContent = (RenderingOptions && (this.BottomOptions.Count > 0 || this.InputOptions.Count > 0 || this.OutputOptions.Count > 0 || this.Controls.Count > 0));

                    if (!hasTopBar && hasBottomContent) {
                        // Case 1: Is the top-most element, but has content below. Round top corners only.
                        RoundedCornerUtils.FillRoundedRectangleTop(g, brush, this.TitleRectangle, Owner?.RoundedCornerRadius ?? 0, false);
                        RoundedCornerUtils.FillRoundedRectangleTop(g, NodeTexture(g), this.TitleRectangle, Owner?.RoundedCornerRadius ?? 0, false);
                    } else if (!hasTopBar && !hasBottomContent) {
                        // Case 2: Is the only element (or the node is a variable type). Round all corners.
                        RoundedCornerUtils.FillRoundedRectangleTop(g, brush, this.TitleRectangle, Owner?.RoundedCornerRadius ?? 0, true);
                        RoundedCornerUtils.FillRoundedRectangleTop(g, NodeTexture(g), this.TitleRectangle, Owner?.RoundedCornerRadius ?? 0, true);
                    } else if (hasTopBar && !hasBottomContent) {
                        // Case 3: Sits below a top bar and is the bottom-most element. Round bottom corners only.
                        RoundedCornerUtils.FillRoundedRectangleBottom(g, brush, this.TitleRectangle, Owner?.RoundedCornerRadius ?? 0);
                        RoundedCornerUtils.FillRoundedRectangleBottom(g, NodeTexture(g), this.TitleRectangle, Owner?.RoundedCornerRadius ?? 0);
                    } else { // (hasTopBar && hasBottomContent)
                        // Case 4: Sits between a top bar and content below. No rounding.
                        g.FillRectangle(brush, this.TitleRectangle);
                        g.FillRectangle(NodeTexture(g), this.TitleRectangle);
                    }
                }
            }

            // OpenCAGE: the zone stripes carry on over the title bar, under its text and markers
            DrawZoneStripes(g, this.TitleRectangle);

            // Draw lock icons, adjusted to the new titleRect position
            if (this._LockOption) {
                brush.Color = this._ForeColor;
                int n = titleRect.Y + this._TitleHeight / 2 - 5;
                g.FillRectangle(dt.SolidBrush, this._Left + 4, n + 0, 2, 4);
                g.FillRectangle(dt.SolidBrush, this._Left + 6, n + 0, 2, 2);
                g.FillRectangle(dt.SolidBrush, this._Left + 8, n + 0, 2, 4);
                g.FillRectangle(dt.SolidBrush, this._Left + 3, n + 4, 8, 6);
            }
            if (this._LockLocation) {
                brush.Color = this._ForeColor;
                int n = titleRect.Y + this._TitleHeight / 2 - 5;
                g.FillRectangle(brush, this.Right - 9, n, 4, 4);
                g.FillRectangle(brush, this.Right - 11, n + 4, 8, 2);
                g.FillRectangle(brush, this.Right - 8, n + 6, 2, 4);
            }

            // OpenCAGE: entity status markers in the title bar (white circles, vertically centred,
            // right-aligned). Drawn right-to-left: [P] [*] [!] <edge>.
            int markerSpace = 0;
            if (this._ShowMultiNodeMarker || this._ShowProxyRefMarker || this._ShowDeadMarker) {
                const int markerSize = 13;    // circle diameter
                const int markerGap = 4;      // gap between markers / node edge

                System.Drawing.Drawing2D.SmoothingMode oldSmoothing = g.SmoothingMode;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;

                int markerRight = this.Right - markerGap;
                if (this._LockLocation) markerRight -= 12;
                float markerCenterY = titleRect.Y + (titleRect.Height / 2f);

                // ! in a text-coloured circle: this is a dead proxy - its target is not in the level.
                if (this._ShowDeadMarker) {
                    RectangleF circleRect = new RectangleF(markerRight - markerSize, markerCenterY - (markerSize / 2f), markerSize, markerSize);
                    brush.Color = this._ForeColor;
                    g.FillEllipse(brush, circleRect);

                    brush.Color = this._TitleColor;
                    RectangleF textRectBang = circleRect;
                    textRectBang.Y -= 0.5f;
                    g.DrawString("!", s_markerFontBang, brush, textRectBang, s_markerFormat);

                    markerRight -= markerSize + markerGap;
                    markerSpace += markerSize + markerGap;
                }

                // Asterisk in a text-coloured circle: this entity has multiple nodes across the composite's pages.
                if (this._ShowMultiNodeMarker) {
                    RectangleF circleRect = new RectangleF(markerRight - markerSize, markerCenterY - (markerSize / 2f), markerSize, markerSize);
                    brush.Color = this._ForeColor;
                    g.FillEllipse(brush, circleRect);

                    // Draw the asterisk geometrically (6 spokes) so it centres perfectly in the circle.
                    float cx = circleRect.X + (circleRect.Width / 2f);
                    float cy = circleRect.Y + (circleRect.Height / 2f);
                    const float spokeRadius = 3.5f;
                    Color oldPenColor = dt.Pen.Color;
                    float oldPenWidth = dt.Pen.Width;
                    dt.Pen.Color = this._TitleColor;
                    dt.Pen.Width = 1.6f;
                    for (int spoke = 0; spoke < 3; spoke++) {
                        double angle = (Math.PI / 2.0) + (spoke * Math.PI / 3.0); // 90, 150, 210 degrees
                        float dx = (float)Math.Cos(angle) * spokeRadius;
                        float dy = (float)Math.Sin(angle) * spokeRadius;
                        g.DrawLine(dt.Pen, cx - dx, cy - dy, cx + dx, cy + dy);
                    }
                    dt.Pen.Color = oldPenColor;
                    dt.Pen.Width = oldPenWidth;

                    markerRight -= markerSize + markerGap;
                    markerSpace += markerSize + markerGap;
                }

                // P in a text-coloured circle: this entity is referenced by a proxy elsewhere.
                if (this._ShowProxyRefMarker) {
                    RectangleF circleRect = new RectangleF(markerRight - markerSize, markerCenterY - (markerSize / 2f), markerSize, markerSize);
                    brush.Color = this._ForeColor;
                    g.FillEllipse(brush, circleRect);

                    brush.Color = this._TitleColor;
                    // Nudge up fractionally: cap-height glyphs centre slightly low otherwise.
                    RectangleF textRectP = circleRect;
                    textRectP.Y -= 0.5f;
                    g.DrawString("P", s_markerFontP, brush, textRectP, s_markerFormat);

                    markerRight -= markerSize + markerGap;
                    markerSpace += markerSize + markerGap;
                }

                g.SmoothingMode = oldSmoothing;
            }

            // Create a padded rectangle for the text to achieve left padding and clipping.
            Rectangle textRect = titleRect;
            textRect.X += 10; // 10 pixels of left padding
            textRect.Width -= 15 + markerSpace; // Reduce width to account for padding and status markers

            // Font scaling logic based on zoom
            Font fontToUse = this._FontBold;
            Font subFontToUse = this._Font;

            float zoom = CurrentZoom(dt.Graphics);
            if (this.Owner != null && zoom > 1.0f) {
                // When zoomed in, reduce font size to show more text.
                float newSize = this._FontBold.Size / zoom;
                fontToUse = ScaledFont(this._FontBold, newSize);
                subFontToUse = ScaledFont(this._Font, newSize);
            }
            
            // Set clipping region to avoid text overflowing the title bar
            Region oldClip = g.Clip;
            g.SetClip(textRect, CombineMode.Intersect);

            // Draw Title and Subtitle text
            if (!string.IsNullOrEmpty(this._Title) && this._ForeColor.A != 0) {
                brush.Color = this._ForeColor;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;

                string title = this._Title;
                if (!string.IsNullOrEmpty(this._SubTitle))
                    title += "\n ";

                g.DrawString(title, fontToUse, brush, textRect, m_sf);
            }
            if (!string.IsNullOrEmpty(this._SubTitle) && this._ForeColor.A != 0)
            {
                brush.Color = this._ForeColor;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;

                string subTitle = this._SubTitle;
                if (!string.IsNullOrEmpty(this._Title))
                    subTitle = " \n" + subTitle;

                g.DrawString(subTitle, subFontToUse, brush, textRect, m_sf);
            }

            // Restore original clipping region
            g.SetClip(oldClip, CombineMode.Replace);
            oldClip.Dispose(); //the getter made it: left to the finalizer, one a node, every paint

            // Restore StringFormat for other drawing operations that might expect it to be centered.
            m_sf.Alignment = StringAlignment.Center;
        }
        protected virtual void OnDrawBody(DrawingTools dt) {
            int top_space = (RenderingOptions && this.TopOptions.Count > 0) ? this._ItemHeight : 0;
            if (this._Controls.Count != 0) {
                dt.Graphics.TranslateTransform(this._Left, this._Top + top_space + this._TitleHeight);
                Point pt = Point.Empty;
                Point pt_last = Point.Empty;
                foreach (STNodeControl v in this._Controls) {
                    if (!v.Visible) continue;
                    pt.X = v.Left - pt_last.X;
                    pt.Y = v.Top - pt_last.Y;
                    pt_last = v.Location;
                    dt.Graphics.TranslateTransform(pt.X, pt.Y);
                    dt.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                    v.OnPaint(dt);
                }
                dt.Graphics.TranslateTransform(-this._Left - pt_last.X, -this._Top - top_space - this._TitleHeight - pt_last.Y);
            }

            foreach (STNodeOption op in this.TopOptions)
            {
                if (op == STNodeOption.Empty) continue;
                this.OnDrawOptionDot(dt, op);
                this.OnDrawOptionText(dt, op);
            }

            foreach (STNodeOption op in this.InputOptions)
            {
                if (op == STNodeOption.Empty) continue;
                this.OnDrawOptionDot(dt, op);
                this.OnDrawOptionText(dt, op);
            }

            foreach (STNodeOption op in this.OutputOptions)
            {
                if (op == STNodeOption.Empty) continue;
                this.OnDrawOptionDot(dt, op);
                this.OnDrawOptionText(dt, op);
            }
            
            foreach (STNodeOption op in this.BottomOptions)
            {
                if (op == STNodeOption.Empty) continue;
                this.OnDrawOptionDot(dt, op);
                this.OnDrawOptionText(dt, op);
            }
        }
        /// <summary>
        /// Draw marker information.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        protected internal virtual void OnDrawMark(DrawingTools dt) {
            if (string.IsNullOrEmpty(this._Mark)) return;
            Graphics g = dt.Graphics;
            SolidBrush brush = dt.SolidBrush;
            m_sf.LineAlignment = StringAlignment.Center;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            brush.Color = this._MarkColor;
            g.FillRectangle(brush, this._MarkRectangle);                                //Fill background color

            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;       //Determine the size required for text drawing
            var sz = g.MeasureString(this.Mark, this.Font, this._MarkRectangle.Width);
            brush.Color = this._ForeColor;
            if (sz.Height > this._ItemHeight || sz.Width > this._MarkRectangle.Width) {    //If it exceeds the drawing area, draw part
                Rectangle rect = new Rectangle(this._MarkRectangle.Left + 2, this._MarkRectangle.Top + 2, this._MarkRectangle.Width - 20, 16);
                m_sf.Alignment = StringAlignment.Near;
                g.DrawString(this._MarkLines[0], this._Font, brush, rect, m_sf);
                m_sf.Alignment = StringAlignment.Far;
                rect.Width = this._MarkRectangle.Width - 5;
                g.DrawString("+", this._Font, brush, rect, m_sf);                       // + Indicates that the drawing area is exceeded
            } else {
                m_sf.Alignment = StringAlignment.Near;
                g.DrawString(this._MarkLines[0].Trim(), this._Font, brush, this._MarkRectangle, m_sf);
            }
        }
        /// <summary>
        /// Draw the points of the option line.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        /// <param name="op">Specified options</param>
        protected virtual void OnDrawOptionDot(DrawingTools dt, STNodeOption op) {
            Graphics g = dt.Graphics;
            SolidBrush brush = dt.SolidBrush;
            var t = typeof(object);
            if (op.DotColor != Color.Transparent)           //Set color
                brush.Color = op.DotColor;
            else
            {
                if (op.DataType == t)
                    brush.Color = this.Owner?.UnknownTypeColor ?? Color.Gray;
                else
                    brush.Color = this.Owner?.TypeColor?.ContainsKey(op.DataType) == true ? this.Owner.TypeColor[op.DataType] : (this.Owner?.UnknownTypeColor ?? Color.Gray);
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            Point[] points;
            Rectangle r = op.DotRectangle;

            switch (op.Style)
            {
                case PinStyle.ArrowUp:
                    points = new Point[] {
                        new Point(r.Left, r.Bottom),
                        new Point(r.Right, r.Bottom),
                        new Point(r.X + r.Width / 2, r.Top)
                    };
                    g.FillPolygon(brush, points);
                    break;

                case PinStyle.ArrowDown:
                    points = new Point[] {
                        new Point(r.Left, r.Top),
                        new Point(r.Right, r.Top),
                        new Point(r.X + r.Width / 2, r.Bottom)
                    };
                    g.FillPolygon(brush, points);
                    break;

                case PinStyle.ArrowLeft:
                    points = new Point[] {
                        new Point(r.Right, r.Top),
                        new Point(r.Right, r.Bottom),
                        new Point(r.Left, r.Y + r.Height / 2)
                    };
                    g.FillPolygon(brush, points);
                    break;

                case PinStyle.ArrowRight:
                    points = new Point[] {
                       new Point(r.Left, r.Top),
                       new Point(r.Left, r.Bottom),
                       new Point(r.Right, r.Y + r.Height / 2)
                   };
                    g.FillPolygon(brush, points);
                    break;

                case PinStyle.Circle:
                    g.FillEllipse(brush, r);
                    break;

                case PinStyle.Square:
                default:
                    g.SmoothingMode = SmoothingMode.None;
                    g.FillRectangle(brush, r);
                    break;
            }
        }
        protected virtual void OnDrawOptionText(DrawingTools dt, STNodeOption op)
        {
            if (!RenderingOptions)
                return;

            // OpenCAGE: with a badge beside the pin (STNodeEditor.OptionBadgeProvider) the label makes room for it
            if (this.DrawOptionTextWithBadge(dt, op)) {
                OnDrawOptionalText(dt, op);
                return;
            }

            Graphics g = dt.Graphics;
            SolidBrush brush = dt.SolidBrush;
            
            bool isHorizontalPin = this.TopOptions.Contains(op) || this.BottomOptions.Contains(op);
            
            if (isHorizontalPin) {
                m_sf.Alignment = StringAlignment.Center;
                m_sf.LineAlignment = op.Location == PinLocation.Top ? StringAlignment.Near : StringAlignment.Far;
            } else {
                m_sf.Alignment = op.Location == PinLocation.Left ? StringAlignment.Near : StringAlignment.Far;
                m_sf.LineAlignment = StringAlignment.Center;
            }
            
            RectangleF textRect = op.TextRectangle;
            StringFormat format = m_sf;
            // OpenCAGE: a badge across the row keeps its room: a label that would run into it is cut short instead
            if (!isHorizontalPin && this.NarrowBesideBadge(g, op, ref textRect))
                format = op.Location == PinLocation.Left ? s_badgeLabelNear : s_badgeLabelFar;
            Font fontToUse = this.Font;

            // Apply smooth scaling for horizontal (top/bottom) pins.
            if (isHorizontalPin) {
                float zoom = CurrentZoom(dt.Graphics);
                // Always scale the font size by the inverse of the zoom.
                // This keeps the text at a consistent size on the screen, creating a smooth effect.
                if (zoom > 0) {
                    float newSize = Math.Min(this.Font.Size / zoom, this.Font.Size);
                    fontToUse = ScaledFont(this.Font, newSize);
                }
            }

            // DrawString clips to its layout rectangle itself (the format has no NoClip)
            brush.Color = op.TextColor;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawString(op.Text, fontToUse, brush, textRect, format);
            g.SmoothingMode = SmoothingMode.None;

            m_sf.LineAlignment = StringAlignment.Center;

            // Draw optional text if specified
            OnDrawOptionalText(dt, op);
        }

        /// <summary>
        /// Draw optional text on pins (left text for left pins, right text for right pins)
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        /// <param name="op">The pin option</param>
        protected virtual void OnDrawOptionalText(DrawingTools dt, STNodeOption op)
        {
            if (!RenderingOptions)
                return;

            // OpenCAGE: a top pin's value goes above it
            if (op.Location == PinLocation.Top) {
                this.DrawTopText(dt, op);
                return;
            }

            Graphics g = dt.Graphics;
            SolidBrush brush = dt.SolidBrush;

            string optionalText = "";
            bool isLeftPin = op.Location == PinLocation.Left;
            bool isRightPin = op.Location == PinLocation.Right;
            
            // Determine which optional text to show
            if (isLeftPin && !string.IsNullOrEmpty(op.LeftText))
            {
                optionalText = op.LeftText;
            }
            else if (isRightPin && !string.IsNullOrEmpty(op.RightText))
            {
                optionalText = op.RightText;
            }
            
            if (string.IsNullOrEmpty(optionalText))
                return;

            // Calculate text position
            RectangleF textRect = op.TextRectangle;
            Font fontToUse = this._FontBold;

            // Apply smooth scaling
            float zoom = CurrentZoom(dt.Graphics);
            if (zoom > 0) {
                float newSize = Math.Min(this._FontBold.Size / zoom, this._FontBold.Size);
                fontToUse = ScaledFont(this._FontBold, newSize);
            }

            // Calculate text size and position
            SizeF textSize = g.MeasureString(optionalText, fontToUse);
            
            // Position the optional text
            float x, y;
            if (isLeftPin)
            {
                // For left pins, show text to the left of the pin
                x = op.DotLeft - textSize.Width - 5; // 5 pixels spacing
                y = op.DotTop + (op.DotSize - textSize.Height) / 2;
            }
            else if (isRightPin)
            {
                // For right pins, show text to the right of the pin
                x = op.DotLeft + op.DotSize + 5; // 5 pixels spacing
                y = op.DotTop + (op.DotSize - textSize.Height) / 2;
            }
            else
            {
                return; // Only support left/right pins for now
            }

            // Create text rectangle
            RectangleF optionalTextRect = new RectangleF(x, y, textSize.Width, textSize.Height);

            // Draw the optional text (DrawString clips to its layout rectangle itself)
            brush.Color = op.OptionalTextColor;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawString(optionalText, fontToUse, brush, optionalTextRect, m_sf);
            g.SmoothingMode = SmoothingMode.None;
        }

        /// <summary>
        /// OpenCAGE: a top pin's TopText - the value the host has for it - just above its arrow, in the delay text's colour
        /// but not bold, centred on the pin. It is cut short with an ellipsis to the pin's own share of the bar (its
        /// TextRectangle's width), so it never runs into the text over the pins either side.
        /// </summary>
        private void DrawTopText(DrawingTools dt, STNodeOption op) {
            if (string.IsNullOrEmpty(op.TopText)) return;
            Graphics g = dt.Graphics;

            // Scaled as the pin's label is: the same size on screen zoomed in, smaller zoomed out - and left out once
            // too small on screen to read
            Font fontToUse = this._Font;
            float zoom = CurrentZoom(g);
            if (zoom > 0) {
                if (this._Font.Size * zoom < MinTopTextScreenSize) return;
                float newSize = Math.Min(this._Font.Size / zoom, this._Font.Size);
                fontToUse = ScaledFont(this._Font, newSize);
            }

            Rectangle slot = op.TextRectangle;
            float height = fontToUse.GetHeight(g);
            float bottom = Math.Min(op.DotTop, this._Top) - TopTextGap;
            RectangleF textRect = new RectangleF(slot.Left + TopTextGap, bottom - height, slot.Width - TopTextGap * 2f, height);
            if (textRect.Width >= 1f) {
                dt.SolidBrush.Color = op.OptionalTextColor;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.DrawString(op.TopText, fontToUse, dt.SolidBrush, textRect, s_topTextFormat);
                g.SmoothingMode = SmoothingMode.None;
            }
        }
        private const float TopTextGap = 2f;   // between a top pin's value and its arrow, and the values either side
        private const float MinTopTextScreenSize = 4f; // points on screen below which a top pin's value is not drawn

        /// <summary>
        /// OpenCAGE: a node font at a zoom-scaled size, as new Font(font.FontFamily, size, font.Style) would make it. Made once
        /// per size (to a 1/32 point) and kept, rather than for every pin on every repaint: with many pins showing, making
        /// fonts was most of a repaint's time.
        /// </summary>
        private static Font ScaledFont(Font font, float size) {
            int step = Math.Max(1, (int)Math.Round(size * 32f));
            var key = (font.FontFamily.Name, font.Style, step);
            lock (s_scaledFonts) {
                if (!s_scaledFonts.TryGetValue(key, out Font scaled)) {
                    //Zooming through every size could make thousands: start again past a bound, leaving the old ones to the
                    //finalizer, as a draw may still be holding one
                    if (s_scaledFonts.Count >= 512) s_scaledFonts.Clear();
                    scaled = new Font(font.FontFamily, step / 32f, font.Style);
                    s_scaledFonts.Add(key, scaled);
                }
                return scaled;
            }
        }
        private static readonly Dictionary<(string, FontStyle, int), Font> s_scaledFonts = new Dictionary<(string, FontStyle, int), Font>();
        private static readonly StringFormat s_topTextFormat = new StringFormat(StringFormatFlags.NoWrap) {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Far,
            Trimming = StringTrimming.EllipsisCharacter,
        };

        // OpenCAGE: the label beside a badge, cut short with an ellipsis when the row gets too full
        private static readonly StringFormat s_badgeLabelNear = new StringFormat(StringFormatFlags.NoWrap) {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
        };
        private static readonly StringFormat s_badgeLabelFar = new StringFormat(StringFormatFlags.NoWrap) {
            Alignment = StringAlignment.Far,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
        };
        private const float BadgeRowGap = 6f;   // kept clear between the two sides of a pin row
        private const float BadgeGap = 3f;      // between a badge and its label
        private static readonly Color s_badgeBackColor = Color.FromArgb(110, 0, 0, 0);  // the chip under a badge's text

        /// <summary>
        /// OpenCAGE: draw a left or right option's label with its badge (STNodeEditor.OptionBadgeProvider) between it
        /// and the pin: "[n] label" on the left, "label [n]" on the right. The node keeps its size and its pins stay
        /// put: when the row gets too full - this side's badge and label, and whatever the option on the other side of
        /// the row shows - the label is cut short with an ellipsis, never the badge. False (nothing drawn) when the
        /// option has no badge, and it is drawn as usual.
        /// </summary>
        private bool DrawOptionTextWithBadge(DrawingTools dt, STNodeOption op) {
            if (op.Location != PinLocation.Left && op.Location != PinLocation.Right) return false;
            Func<STNodeOption, OptionBadge> provider = this._Owner?.OptionBadgeProvider;
            if (provider == null) return false;
            OptionBadge badge = BadgeOf(provider, op);
            if (string.IsNullOrEmpty(badge.Text)) return false;

            Graphics g = dt.Graphics;
            SolidBrush brush = dt.SolidBrush;
            bool left = op.Location == PinLocation.Left;
            m_sf.Alignment = left ? StringAlignment.Near : StringAlignment.Far;   // as the usual drawing leaves it
            m_sf.LineAlignment = StringAlignment.Center;
            Rectangle textRect = op.TextRectangle;
            float badgeWidth, labelWidth, labelSpace;
            this.LayOutBadgedOption(g, op, badge, provider, out badgeWidth, out labelWidth, out labelSpace);
            float badgeSpan = badgeWidth + BadgeGap;

            RectangleF badgeRect, labelRect;
            if (left) {
                badgeRect = new RectangleF(textRect.Left, textRect.Top, badgeWidth, textRect.Height);
                labelRect = new RectangleF(textRect.Left + badgeSpan, textRect.Top, labelSpace, textRect.Height);
            } else {
                badgeRect = new RectangleF(textRect.Right - badgeWidth, textRect.Top, badgeWidth, textRect.Height);
                labelRect = new RectangleF(textRect.Right - badgeSpan - labelSpace, textRect.Top, labelSpace, textRect.Height);
            }

            // A dark chip under the badge's text, so it reads on light and dark node bodies alike
            g.SmoothingMode = SmoothingMode.HighQuality;
            float glyphs = g.MeasureString(badge.Text, this._FontBold, PointF.Empty, StringFormat.GenericTypographic).Width;
            float height = this._FontBold.GetHeight(g);
            Rectangle chip = Rectangle.Round(new RectangleF(badgeRect.X + (badgeRect.Width - glyphs) / 2f - 3f,
                badgeRect.Y + (badgeRect.Height - height) / 2f - 0.5f, glyphs + 6f, height + 1f));
            brush.Color = s_badgeBackColor;
            using (GraphicsPath path = RoundedCornerUtils.RoundedRect(chip, 4))
                g.FillPath(brush, path);

            Region oldClip = g.Clip;
            g.SetClip(textRect, CombineMode.Intersect);
            Color colour = badge.Color.IsEmpty ? this._Owner.ActivityColor : badge.Color;
            brush.Color = BadgeColour(colour, this._BackColor, badge.Glow > 0f);
            g.DrawString(badge.Text, this._FontBold, brush, badgeRect, m_sf);
            if (!string.IsNullOrEmpty(op.Text) && labelSpace >= 1f) {
                brush.Color = op.TextColor;
                g.DrawString(op.Text, this._Font, brush, labelRect, left ? s_badgeLabelNear : s_badgeLabelFar);
            }
            g.SetClip(oldClip, CombineMode.Replace);
            g.SmoothingMode = SmoothingMode.None;
            oldClip.Dispose();
            m_sf.LineAlignment = StringAlignment.Center;
            return true;
        }

        /// <summary>
        /// OpenCAGE: how a left or right option with a badge shares its pin row (see DrawOptionTextWithBadge): its badge's
        /// width, its label's, and the room its label gets beside the badge (0 when only the badge fits). The row runs
        /// from the left label's start to the right label's end. The option on the other side keeps all it shows, unless
        /// it has a badge too and both cannot fit - then each gets at least half - or it has none and this badge would not
        /// fit beside it: the badge keeps its room, and that label is cut short instead (NarrowBesideBadge).
        /// </summary>
        private void LayOutBadgedOption(Graphics g, STNodeOption op, OptionBadge badge, Func<STNodeOption, OptionBadge> provider,
            out float badgeWidth, out float labelWidth, out float labelSpace) {
            bool left = op.Location == PinLocation.Left;
            Rectangle textRect = op.TextRectangle;
            badgeWidth = MeasureOptionText(g, badge.Text, this._FontBold);
            labelWidth = MeasureOptionText(g, op.Text, this._Font);

            float rowStart = textRect.Left, rowEnd = textRect.Right, other = 0f;
            bool otherBadged = false;
            STNodeOption partner = this.RowPartner(op);
            if (partner != null) {
                if (left) rowEnd = partner.TextRectangle.Right; else rowStart = partner.TextRectangle.Left;
                other = MeasureOptionText(g, partner.Text, this._Font);
                OptionBadge partnerBadge = BadgeOf(provider, partner);
                if (!string.IsNullOrEmpty(partnerBadge.Text)) {
                    other += MeasureOptionText(g, partnerBadge.Text, this._FontBold) + BadgeGap;
                    otherBadged = true;
                }
            }
            float badgeSpan = badgeWidth + BadgeGap;
            float space = rowEnd - rowStart - (other > 0f ? BadgeRowGap : 0f);
            float need = badgeSpan + labelWidth, mine;
            if (need + other <= space) mine = space - other;
            else if (!otherBadged) mine = Math.Max(space - other, badgeSpan);
            else if (other <= space / 2f) mine = space - other;
            else mine = need <= space / 2f ? need : space / 2f;
            mine = Math.Min(mine, textRect.Width);
            labelSpace = Math.Max(0f, mine - badgeSpan);
            if (labelSpace >= labelWidth - 0.5f) labelSpace = Math.Max(labelSpace, labelWidth + 1f);   // fits: never trimmed by rounding
        }

        /// <summary>
        /// OpenCAGE: the room a left or right option with no badge has for its label when the option on the other side of
        /// its row has one, and they cannot both fit: the badge keeps its room (see LayOutBadgedOption), and textRect is
        /// narrowed on that side to what is left, for the label to be cut short there. False - textRect as it was - when
        /// there is no badge across the row, or the label fits beside what it shows.
        /// </summary>
        private bool NarrowBesideBadge(Graphics g, STNodeOption op, ref RectangleF textRect) {
            if (op.Location != PinLocation.Left && op.Location != PinLocation.Right) return false;
            Func<STNodeOption, OptionBadge> provider = this._Owner?.OptionBadgeProvider;
            if (provider == null || string.IsNullOrEmpty(op.Text)) return false;
            STNodeOption partner = this.RowPartner(op);
            if (partner == null) return false;
            OptionBadge partnerBadge = BadgeOf(provider, partner);
            if (string.IsNullOrEmpty(partnerBadge.Text)) return false;

            float badgeWidth, labelWidth, labelSpace;
            this.LayOutBadgedOption(g, partner, partnerBadge, provider, out badgeWidth, out labelWidth, out labelSpace);
            bool left = op.Location == PinLocation.Left;
            float rowStart = left ? textRect.Left : partner.TextRectangle.Left;
            float rowEnd = left ? partner.TextRectangle.Right : textRect.Right;
            // What the partner draws, from its pin in (its badge, and as much of its label as it shows), and the gap
            float room = rowEnd - rowStart - (badgeWidth + BadgeGap + Math.Min(labelWidth, labelSpace)) - BadgeRowGap;
            if (MeasureOptionText(g, op.Text, this._Font) <= room + 0.5f) return false;
            room = Math.Max(0f, Math.Min(room, textRect.Width));
            textRect = left ? new RectangleF(textRect.Left, textRect.Top, room, textRect.Height)
                            : new RectangleF(textRect.Right - room, textRect.Top, room, textRect.Height);
            return true;
        }

        /// <summary>
        /// OpenCAGE: whether the node hides whatever is drawn under it - its title, body and pin bars are opaque - so a
        /// repaint of the lines behind it (the editor's activity ticks) can leave it out.
        /// </summary>
        internal bool CoversWhatIsUnder {
            get {
                if (this._TitleColor.A != 255) return false;
                if (!RenderingOptions) return this._Height <= this._TitleHeight;   // just the title bar
                bool bars = this.TopOptions.Count > 0 || this.BottomOptions.Count > 0;
                return this._BackColor.A == 255 && (!bars || this.PinAreaColor.A == 255);
            }
        }

        /// <summary>
        /// OpenCAGE: whether DrawOutsideBody is all this node paints outside its body: not when it has a mark to draw,
        /// or is a type that draws itself its own way.
        /// </summary>
        internal bool CanDrawOutsideBody {
            get { return string.IsNullOrEmpty(this._Mark) && DrawsAsBase(this.GetType()); }
        }

        /// <summary>
        /// OpenCAGE: draw only what the node itself paints outside its body - its pins and the text beside or above them
        /// (OnDrawOptionalText) - in the order its full drawing does, for a repaint that does not reach the body (see
        /// STNodeEditor's NodeBodyBounds; the editor draws the border round it). Only when CanDrawOutsideBody.
        /// </summary>
        internal void DrawOutsideBody(DrawingTools dt) {
            foreach (STNodeOptionCollection options in new[] { this.TopOptions, this.InputOptions, this.OutputOptions, this.BottomOptions }) {
                foreach (STNodeOption op in options) {
                    if (op == STNodeOption.Empty) continue;
                    this.OnDrawOptionDot(dt, op);
                    if (RenderingOptions && op.Location == PinLocation.Top) {
                        this.OnDrawOptionalText(dt, op);   // its value, above it
                        continue;
                    }
                    if (!RenderingOptions || (op.Location != PinLocation.Left && op.Location != PinLocation.Right)) continue;
                    m_sf.Alignment = op.Location == PinLocation.Left ? StringAlignment.Near : StringAlignment.Far;   // as OnDrawOptionText leaves it
                    m_sf.LineAlignment = StringAlignment.Center;
                    this.OnDrawOptionalText(dt, op);
                }
            }
        }

        // OpenCAGE: whether a node type draws itself as STNode does (DrawOutsideBody can stand in for its drawing)
        private static readonly Dictionary<Type, bool> s_drawsAsBase = new Dictionary<Type, bool>();
        private static bool DrawsAsBase(Type type) {
            lock (s_drawsAsBase) {
                bool plain;
                if (s_drawsAsBase.TryGetValue(type, out plain)) return plain;
                plain = true;
                try {
                    System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                    Type[] dtOnly = { typeof(DrawingTools) }, dtOption = { typeof(DrawingTools), typeof(STNodeOption) };
                    foreach (string name in new[] { "OnDrawNode", "OnDrawBody", "OnDrawTitle" }) {
                        System.Reflection.MethodInfo m = type.GetMethod(name, flags, null, dtOnly, null);
                        if (m == null || m.DeclaringType != typeof(STNode)) plain = false;
                    }
                    foreach (string name in new[] { "OnDrawOptionDot", "OnDrawOptionText", "OnDrawOptionalText" }) {
                        System.Reflection.MethodInfo m = type.GetMethod(name, flags, null, dtOption, null);
                        if (m == null || m.DeclaringType != typeof(STNode)) plain = false;
                    }
                } catch (Exception) {
                    plain = false;
                }
                s_drawsAsBase[type] = plain;
                return plain;
            }
        }

        private static OptionBadge BadgeOf(Func<STNodeOption, OptionBadge> provider, STNodeOption op) {
            try {
                return provider(op);
            } catch (Exception) {
                return OptionBadge.None;    // A host fault must not stop the node painting
            }
        }

        private float MeasureOptionText(Graphics g, string text, Font font) {
            if (string.IsNullOrEmpty(text)) return 0f;
            return g.MeasureString(text, font, new SizeF(100000f, 1000f), m_sf).Width;
        }

        // OpenCAGE: the option drawn on the other side of op's row (left and right options share rows by index)
        private STNodeOption RowPartner(STNodeOption op) {
            STNodeOptionCollection mine = op.Location == PinLocation.Left ? this._InputOptions : this._OutputOptions;
            STNodeOptionCollection theirs = op.Location == PinLocation.Left ? this._OutputOptions : this._InputOptions;
            int row = mine.IndexOf(op);
            if (row < 0 || row >= theirs.Count) return null;
            STNodeOption partner = theirs[row];
            return partner == null || partner == STNodeOption.Empty ? null : partner;
        }

        // OpenCAGE: a badge's text colour - its colour while it glows at all, else a muted shade of it (towards the
        // node's body colour). Two states, not a fade, so a badge needs repainting only when its text changes or its
        // glow starts or ends - never on each frame of the lines' animation.
        private static Color BadgeColour(Color colour, Color body, bool glowing) {
            if (glowing) return Color.FromArgb(255, colour);
            return Color.FromArgb(
                (int)(body.R + (colour.R - body.R) * 0.6f),
                (int)(body.G + (colour.G - body.G) * 0.6f),
                (int)(body.B + (colour.B - body.B) * 0.6f));
        }

        protected virtual Point OnSetOptionDotLocation(STNodeOption op, Point pt, int nIndex) {
            return pt;
        }
        protected virtual Rectangle OnSetOptionTextRectangle(STNodeOption op, Rectangle rect, int nIndex) {
            return rect;
        }
        protected virtual Size GetDefaultNodeSize(Graphics g) {
            int nInputHeight = 0, nOutputHeight = 0;
            if (RenderingOptions)
            {
                foreach (STNodeOption op in this._InputOptions) nInputHeight += this._ItemHeight;
                foreach (STNodeOption op in this._OutputOptions) nOutputHeight += this._ItemHeight;
            }

            int top_space = RenderingOptions && this.TopOptions.Count > 0 ? this._ItemHeight : 0;
            int bottom_space = RenderingOptions && this.BottomOptions.Count > 0 ? this._ItemHeight : 0;
            int titleSectionHeight = 20;
            if (!string.IsNullOrEmpty(this._SubTitle)) titleSectionHeight = 35;
            this.TitleHeight = titleSectionHeight;

            int nHeight = top_space + this._TitleHeight + Math.Max(nInputHeight, nOutputHeight) + bottom_space;
    
            int H_PADDING = PinHorizontalPaddingTop;
            int MAX_WIDTH = MaxPinWidthTop;

            float topPinsWidth = 0;
            if (RenderingOptions) {
                foreach (STNodeOption op in this.TopOptions) {
                    float textWidth = g.MeasureString(op.Text, this.Font).Width;
                    topPinsWidth += Math.Min(textWidth, MAX_WIDTH) + H_PADDING;
                }
            }
            if (topPinsWidth > 0) topPinsWidth -= H_PADDING; // Remove last padding

            H_PADDING = PinHorizontalPaddingBottom;
            MAX_WIDTH = MaxPinWidthBottom;

            float bottomPinsWidth = 0;
            if (RenderingOptions) {
                foreach (STNodeOption op in this.BottomOptions) {
                    float textWidth = g.MeasureString(op.Text, this.Font).Width;
                    bottomPinsWidth += Math.Min(textWidth, MAX_WIDTH) + H_PADDING;
                }
            }
            if (bottomPinsWidth > 0) bottomPinsWidth -= H_PADDING; // Remove last padding
            
            // Get width from Left/Right pin text
            SizeF szf_input = SizeF.Empty, szf_output = SizeF.Empty;
            if (RenderingOptions)
            {
                foreach (STNodeOption v in this._InputOptions) {
                    if (string.IsNullOrEmpty(v.Text)) continue;
                    SizeF szf = g.MeasureString(v.Text, this._Font);
                    if (szf.Width > szf_input.Width) szf_input = szf;
                }
                foreach (STNodeOption v in this._OutputOptions) {
                    if (string.IsNullOrEmpty(v.Text)) continue;
                    SizeF szf = g.MeasureString(v.Text, this._Font);
                    if (szf.Width > szf_output.Width) szf_output = szf;
                }
            }
            int verticalPinTextWidth = (int)(szf_input.Width + szf_output.Width + 25);
            
            // Get width from title
            //int titleWidth = 0;
            //if (!string.IsNullOrEmpty(this.Title)) {
            //     titleWidth = (int)g.MeasureString(this.Title, this._FontBold).Width;
            //}
            //if (!string.IsNullOrEmpty(this._SubTitle)) {
            //    int subtitleWidth = (int)g.MeasureString(this._SubTitle, this.Font).Width;
            //    if (subtitleWidth > titleWidth) titleWidth = subtitleWidth;
            //}
            //titleWidth += 40; // Padding for title
            
            // Final width is the maximum of all calculated widths
            int nWidth = (int)Math.Max(Math.Max(topPinsWidth, bottomPinsWidth), verticalPinTextWidth);
            //if (titleWidth > nWidth) nWidth = titleWidth;

            // OpenCAGE: room for the whole title when asked - the title text sits 10 px in and stops 5 px short of the
            // markers, and one marker (13 px circle + 4 px gap) is allowed for so showing one never clips the name
            if (this._sizeToTitle) {
                float titleText = 0;
                if (!string.IsNullOrEmpty(this._Title)) titleText = g.MeasureString(this._Title, this._FontBold).Width;
                if (!string.IsNullOrEmpty(this._SubTitle)) titleText = Math.Max(titleText, g.MeasureString(this._SubTitle, this._Font).Width);
                int titleWidth = (int)Math.Ceiling(titleText) + 15 + 17 + 6;
                if (titleWidth > nWidth) nWidth = titleWidth;
            }
            
            if (this.MinWidth > nWidth) {
                nWidth = this.MinWidth;
            }
            
            return new Size(nWidth < 50 ? 50 : nWidth, nHeight);
        }
        /// <summary>
        /// Calculate the rectangular area required by the current Mark.
        /// The returned size does not limit the drawing area, it can still be drawn outside this area.
        /// But it will not be accepted by STNodeEditor and trigger the corresponding event.
        /// </summary>
        /// <param name="g">Drawing panel</param>
        /// <returns>Calculated area</returns>
        protected virtual Rectangle OnBuildMarkRectangle(Graphics g) {
            //if (string.IsNullOrEmpty(this._Mark)) return Rectangle.Empty;
            return new Rectangle(this._Left, this._Top - 30, this._Width, 20);
        }
        /// <summary>
        /// When it needs to be saved, what data does this Node need to save additionally?
        /// Note: Serialization will not be performed when saving, but this Node will only be recreated through the empty parameter constructor when restoring
        ///       Then call OnLoadNode() to restore the saved data
        /// </summary>
        /// <param name="dic">Data to be saved</param>
        protected virtual void OnSaveNode(Dictionary<string, byte[]> dic) { }
        /// <summary>
        /// When the node is restored, the data returned by OnSaveNode() will be re-passed into this function
        /// </summary>
        /// <param name="dic">Data at the time of saving</param>
        protected internal virtual void OnLoadNode(Dictionary<string, byte[]> dic) {
            if (dic.ContainsKey("AutoSize")) this._AutoSize = dic["AutoSize"][0] == 1;
            if (dic.ContainsKey("LockOption")) this._LockOption = dic["LockOption"][0] == 1;
            if (dic.ContainsKey("LockLocation")) this._LockLocation = dic["LockLocation"][0] == 1;
            if (dic.ContainsKey("Guid")) this._Guid = new Guid(dic["Guid"]);
            if (dic.ContainsKey("Left")) this._Left = BitConverter.ToInt32(dic["Left"], 0);
            if (dic.ContainsKey("Top")) this._Top = BitConverter.ToInt32(dic["Top"], 0);
            if (dic.ContainsKey("Width") && !this._AutoSize) this._Width = BitConverter.ToInt32(dic["Width"], 0);
            if (dic.ContainsKey("Height") && !this._AutoSize) this._Height = BitConverter.ToInt32(dic["Height"], 0);
            if (dic.ContainsKey("Mark")) this.Mark = Encoding.UTF8.GetString(dic["Mark"]);
            Type t = this.GetType();
            foreach (var p in t.GetProperties()) {
                var attrs = p.GetCustomAttributes(true);
                foreach (var a in attrs) {
                    if (!(a is STNodePropertyAttribute)) continue;
                    var attr = a as STNodePropertyAttribute;
                    object obj = Activator.CreateInstance(attr.DescriptorType);
                    if (!(obj is STNodePropertyDescriptor))
                        throw new InvalidOperationException("[STNodePropertyAttribute.Type] The parameter value must be [STNodePropertyDescriptor] or its subclass type.");
                    var desc = (STNodePropertyDescriptor)Activator.CreateInstance(attr.DescriptorType);
                    desc.Node = this;
                    desc.PropertyInfo = p;
                    try {
                        if (dic.ContainsKey(p.Name)) desc.SetValue(dic[p.Name]);
                    } catch (Exception ex) {
                        string strErr = "The value of attribute [" + this.Title + "." + p.Name + "] cannot be restored. You can rewrite [STNodePropertyAttribute.GetBytesFromValue(),STNodePropertyAttribute.GetValueFromBytes(byte[])] to ensure that the binary data is correct when saving and loading.";
                        Exception e = ex;
                        while (e != null) {
                            strErr += "\r\n----\r\n[" + e.GetType().Name + "] -> " + e.Message;
                            e = e.InnerException;
                        }
                        throw new InvalidOperationException(strErr, ex);
                    }
                }
            }
        }
        /// <summary>
        /// Occurs when the editor has loaded all nodes
        /// </summary>
        protected internal virtual void OnEditorLoadCompleted() { }
        /// <summary>
        /// Set option text information
        /// </summary>
        /// <param name="op">Target Option</param>
        /// <param name="strText">Text</param>
        /// <returns>whether succeed</returns>
        protected bool SetOptionText(STNodeOption op, ShortGuid shortGUID) {
            if (op.Owner != this) return false;
            op.ShortGUID = shortGUID;
            return true;
        }
        /// <summary>
        /// Set option text information color
        /// </summary>
        /// <param name="op">Target Option</param>
        /// <param name="clr">Color</param>
        /// <returns>Result</returns>
        protected bool SetOptionTextColor(STNodeOption op, Color clr) {
            if (op.Owner != this) return false;
            op.TextColor = clr;
            return true;
        }
        /// <summary>
        /// Set Option connection point color
        /// </summary>
        /// <param name="op">Target Option</param>
        /// <param name="clr">Color</param>
        /// <returns>Result</returns>
        protected bool SetOptionDotColor(STNodeOption op, Color clr) {
            if (op.Owner != this) return false;
            op.DotColor = clr;
            return false;
        }

        protected internal void ClearActiveCtrl()
        {
            if (m_ctrl_active != null)
            {
                m_ctrl_active.OnLostFocus(EventArgs.Empty);
                m_ctrl_active = null;
            }

            if (m_ctrl_hover != null)
            {
                m_ctrl_hover.OnMouseLeave(EventArgs.Empty);
                m_ctrl_hover = null;
            }
        }

        //[event]===========================[event]==============================[event]============================[event]

        protected internal virtual void OnGotFocus(EventArgs e) { }

        protected internal virtual void OnLostFocus(EventArgs e) { }

        protected internal virtual void OnMouseEnter(EventArgs e) { }

        protected internal virtual void OnMouseDown(MouseEventArgs e) {
            Point pt = e.Location;
            int top_space = (RenderingOptions && this.TopOptions.Count > 0) ? this._ItemHeight : 0;
            pt.Y -= (top_space + this._TitleHeight);

            for (int i = this._Controls.Count - 1; i >= 0; i--) {
                var c = this._Controls[i];
                if (c.DisplayRectangle.Contains(pt)) {
                    if (!c.Enabled) return;
                    if (!c.Visible) continue;
                    c.OnMouseDown(new MouseEventArgs(e.Button, e.Clicks, e.X - c.Left, pt.Y - c.Top, e.Delta));
                    m_ctrl_down = c;
                    if (m_ctrl_active != c) {
                        c.OnGotFocus(EventArgs.Empty);
                        if (m_ctrl_active != null) m_ctrl_active.OnLostFocus(EventArgs.Empty);
                        m_ctrl_active = c;
                    }
                    return;
                }
            }
            if (m_ctrl_active != null) m_ctrl_active.OnLostFocus(EventArgs.Empty);
            m_ctrl_active = null;
        }

        protected internal virtual void OnMouseMove(MouseEventArgs e) {
            Point pt = e.Location;
            int top_space = (RenderingOptions && this.TopOptions.Count > 0) ? this._ItemHeight : 0;
            pt.Y -= (top_space + this._TitleHeight);

            if (m_ctrl_down != null) {
                if (m_ctrl_down.Enabled && m_ctrl_down.Visible)
                    m_ctrl_down.OnMouseMove(new MouseEventArgs(e.Button, e.Clicks, e.X - m_ctrl_down.Left, pt.Y - m_ctrl_down.Top, e.Delta));
                return;
            }
            for (int i = this._Controls.Count - 1; i >= 0; i--) {
                var c = this._Controls[i];
                if (c.DisplayRectangle.Contains(pt)) {
                    if (m_ctrl_hover != this._Controls[i]) {
                        c.OnMouseEnter(EventArgs.Empty);
                        if (m_ctrl_hover != null) m_ctrl_hover.OnMouseLeave(EventArgs.Empty);
                        m_ctrl_hover = c;
                    }
                    m_ctrl_hover.OnMouseMove(new MouseEventArgs(e.Button, e.Clicks, e.X - c.Left, pt.Y - c.Top, e.Delta));
                    return;
                }
            }
            if (m_ctrl_hover != null) m_ctrl_hover.OnMouseLeave(EventArgs.Empty);
            m_ctrl_hover = null;
        }

        protected internal virtual void OnMouseUp(MouseEventArgs e) {
            Point pt = e.Location;
            int top_space = (RenderingOptions && this.TopOptions.Count > 0) ? this._ItemHeight : 0;
            pt.Y -= (top_space + this._TitleHeight);

            if (m_ctrl_down != null && m_ctrl_down.Enabled && m_ctrl_down.Visible) {
                m_ctrl_down.OnMouseUp(new MouseEventArgs(e.Button, e.Clicks, e.X - m_ctrl_down.Left, pt.Y - m_ctrl_down.Top, e.Delta));
            }
            m_ctrl_down = null;
        }

        protected internal virtual void OnMouseLeave(EventArgs e) {
            if (m_ctrl_hover != null && m_ctrl_hover.Enabled && m_ctrl_hover.Visible) m_ctrl_hover.OnMouseLeave(e);
            m_ctrl_hover = null;
        }

        protected internal virtual void OnMouseClick(MouseEventArgs e) {
            Point pt = e.Location;
            int top_space = (RenderingOptions && this.TopOptions.Count > 0) ? this._ItemHeight : 0;
            pt.Y -= (top_space + this._TitleHeight);

            if (m_ctrl_active != null && m_ctrl_active.Enabled && m_ctrl_active.Visible)
                m_ctrl_active.OnMouseClick(new MouseEventArgs(e.Button, e.Clicks, e.X - m_ctrl_active.Left, pt.Y - m_ctrl_active.Top, e.Delta));
        }

        protected internal virtual void OnMouseWheel(MouseEventArgs e) {
            Point pt = e.Location;
            int top_space = (RenderingOptions && this.TopOptions.Count > 0) ? this._ItemHeight : 0;
            pt.Y -= (top_space + this._TitleHeight);

            if (m_ctrl_hover != null && m_ctrl_active != null && m_ctrl_active.Enabled && m_ctrl_hover.Visible) {
                m_ctrl_hover.OnMouseWheel(new MouseEventArgs(e.Button, e.Clicks, e.X - m_ctrl_hover.Left, pt.Y - m_ctrl_hover.Top, e.Delta));
                return;
            }
        }
        protected internal virtual void OnMouseHWheel(MouseEventArgs e) {
            if (m_ctrl_hover != null && m_ctrl_active.Enabled && m_ctrl_hover.Visible) {
                m_ctrl_hover.OnMouseHWheel(e);
                return;
            }
        }

        protected internal virtual void OnKeyDown(KeyEventArgs e) {
            if (m_ctrl_active != null && m_ctrl_active.Enabled && m_ctrl_active.Visible) m_ctrl_active.OnKeyDown(e);
        }
        protected internal virtual void OnKeyUp(KeyEventArgs e) {
            if (m_ctrl_active != null && m_ctrl_active.Enabled && m_ctrl_active.Visible) m_ctrl_active.OnKeyUp(e);
        }
        protected internal virtual void OnKeyPress(KeyPressEventArgs e) {
            if (m_ctrl_active != null && m_ctrl_active.Enabled && m_ctrl_active.Visible) m_ctrl_active.OnKeyPress(e);
        }

        protected virtual void OnMove(EventArgs e) { /*this.SetOptionLocation();*/ }
        protected virtual void OnResize(EventArgs e) { /*this.SetOptionLocation();*/ }


        /// <summary>
        /// Occurs when the owner changes.
        /// </summary>
        protected virtual void OnOwnerChanged() { }
        /// <summary>
        /// Occurs when the selected state changes.
        /// </summary>
        protected virtual void OnSelectedChanged() { }
        /// <summary>
        /// Occurs when the activity state changes.
        /// </summary>
        protected virtual void OnActiveChanged() { }

        #endregion protected
        /// <summary>
        /// Calculate the position of each option.
        /// </summary>
        public virtual void SetOptionsLocation() {
            if (Owner == null) return;

            int top_space = (RenderingOptions && this.TopOptions.Count > 0) ? this._ItemHeight : 0;
            int body_start_y = this._Top + top_space + this._TitleHeight;

            if (RenderingOptions)
            {
                int nIndex = 0;
                Rectangle rect_in = new Rectangle(this.Left, body_start_y, this._Width, this._ItemHeight);
                foreach (STNodeOption op in this._InputOptions) {
                    if (op != STNodeOption.Empty) {
                        int x = this.Left - op.DotSize / 2;
                        if (op.Style == PinStyle.ArrowLeft || op.Style == PinStyle.ArrowRight) {
                            x = this.Left - op.DotSize;
                        }
                        Point pt = this.OnSetOptionDotLocation(op, new Point(x, rect_in.Y + (rect_in.Height - op.DotSize) / 2), nIndex);
                        
                        Rectangle textRect = new Rectangle(this.Left + 10, rect_in.Y, this._Width - 20, this._ItemHeight);
                        if (op.Style == PinStyle.ArrowLeft || op.Style == PinStyle.ArrowRight) {
                             textRect.X = this.Left + 4;
                        }

                        op.TextRectangle = this.OnSetOptionTextRectangle(op, textRect, nIndex);
                        op.DotLeft = pt.X;
                        op.DotTop = pt.Y;
                    }
                    rect_in.Y += this._ItemHeight;
                    nIndex++;
                }
                
                Rectangle rect_out = new Rectangle(this.Left, body_start_y, this._Width, this._ItemHeight);
                nIndex = 0;
                foreach (STNodeOption op in this._OutputOptions) {
                    if (op != STNodeOption.Empty) {
                        int x = this.Right - op.DotSize / 2;
                        if (op.Style == PinStyle.ArrowRight || op.Style == PinStyle.ArrowLeft) {
                            x = this.Right;
                        }
                        Point pt = this.OnSetOptionDotLocation(op, new Point(x, rect_out.Y + (rect_out.Height - op.DotSize) / 2), nIndex);
                        
                        Rectangle textRect = new Rectangle(this.Left + 10, rect_out.Y, this._Width - 20, this._ItemHeight);
                        if (op.Style == PinStyle.ArrowRight || op.Style == PinStyle.ArrowLeft) {
                             textRect.Width = this._Width - 14;
                        }

                        op.TextRectangle = this.OnSetOptionTextRectangle(op, textRect, nIndex);
                        op.DotLeft = pt.X;
                        op.DotTop = pt.Y;
                    }
                    rect_out.Y += this._ItemHeight;
                    nIndex++;
                }
            }
            else
            {
                // When not rendering options, pins should be vertically centered on the title bar.
                int nCenterY = this.TitleRectangle.Y + this.TitleRectangle.Height / 2;
                int nIndex = 0;

                foreach (STNodeOption op in this._InputOptions) {
                    if (op == STNodeOption.Empty) continue;
                    
                    int x = this.Left - op.DotSize / 2;
                    if (op.Style == PinStyle.ArrowLeft || op.Style == PinStyle.ArrowRight) {
                        x = this.Left - op.DotSize;
                    }

                    // Center the dot on the Y axis of the title bar
                    Point pt = this.OnSetOptionDotLocation(op, new Point(x, nCenterY - op.DotSize / 2), nIndex);
                    op.DotLeft = pt.X;
                    op.DotTop = pt.Y;
                    op.TextRectangle = Rectangle.Empty; // No text is rendered
                    nIndex++;
                }

                nIndex = 0;
                foreach (STNodeOption op in this._OutputOptions) {
                    if (op == STNodeOption.Empty) continue;
                    
                    int x = this.Right - op.DotSize / 2;
                    if (op.Style == PinStyle.ArrowRight || op.Style == PinStyle.ArrowLeft) {
                        x = this.Right;
                    }

                    // Center the dot on the Y axis of the title bar
                    Point pt = this.OnSetOptionDotLocation(op, new Point(x, nCenterY - op.DotSize / 2), nIndex);
                    op.DotLeft = pt.X;
                    op.DotTop = pt.Y;
                    op.TextRectangle = Rectangle.Empty; // No text is rendered
                    nIndex++;
                }

                // Handle top options when not rendering options
                if (this.TopOptions.Count > 0)
                {
                    float pinSlotWidth = (float)this.Width / this.TopOptions.Count;

                    for (int i = 0; i < this.TopOptions.Count; i++)
                    {
                        STNodeOption op = this.TopOptions[i];
                        if (op == STNodeOption.Empty) continue;

                        float currentSlotX = this.Left + (i * pinSlotWidth);

                        op.DotLeft = (int)(currentSlotX + (pinSlotWidth / 2f) - (op.DotSize / 2f));
                        op.DotTop = this.Top + this._ItemHeight / 2 - op.DotSize / 2;
                        if (op.Style == PinStyle.ArrowUp || op.Style == PinStyle.ArrowDown)
                            op.DotTop = this.Top - this._ItemHeight + op.DotSize;
                
                        op.TextRectangle = Rectangle.Empty; // No text is rendered
                    }
                }

                // Handle bottom options when not rendering options
                if (this.BottomOptions.Count > 0)
                {
                    float pinSlotWidth = (float)this.Width / this.BottomOptions.Count;

                    for (int i = 0; i < this.BottomOptions.Count; i++)
                    {
                        STNodeOption op = this.BottomOptions[i];
                        if (op == STNodeOption.Empty) continue;

                        float currentSlotX = this.Left + (i * pinSlotWidth);

                        op.DotLeft = (int)(currentSlotX + (pinSlotWidth / 2f) - (op.DotSize / 2f));
                        op.DotTop = this.Bottom - op.DotSize / 2;
                        if (op.Style == PinStyle.ArrowDown || op.Style == PinStyle.ArrowUp)
                            op.DotTop = this.Bottom;

                        op.TextRectangle = Rectangle.Empty; // No text is rendered
                    }
                }
            }

            int V_PADDING = PinVerticalPadding;

            if (RenderingOptions && this.TopOptions.Count > 0)
            {
                float pinSlotWidth = (float)this.Width / this.TopOptions.Count;

                for (int i = 0; i < this.TopOptions.Count; i++)
                {
                    STNodeOption op = this.TopOptions[i];
                    if (op == STNodeOption.Empty) continue;

                    float currentSlotX = this.Left + (i * pinSlotWidth);

                    op.DotLeft = (int)(currentSlotX + (pinSlotWidth / 2f) - (op.DotSize / 2f));

                    op.DotTop = this.Top + this._ItemHeight / 2 - op.DotSize / 2;
                    if (op.Style == PinStyle.ArrowUp || op.Style == PinStyle.ArrowDown)
                        op.DotTop = this.Top - this._ItemHeight + op.DotSize;
            
                    op.TextRectangle = new Rectangle((int)currentSlotX, this.Top + V_PADDING, (int)pinSlotWidth, this._ItemHeight);
                }
            }

            if (RenderingOptions && this.BottomOptions.Count > 0)
            {
                float pinSlotWidth = (float)this.Width / this.BottomOptions.Count;

                for (int i = 0; i < this.BottomOptions.Count; i++)
                {
                    STNodeOption op = this.BottomOptions[i];
                    if (op == STNodeOption.Empty) continue;

                    float currentSlotX = this.Left + (i * pinSlotWidth);

                    op.DotLeft = (int)(currentSlotX + (pinSlotWidth / 2f) - (op.DotSize / 2f));

                    op.DotTop = this.Bottom - op.DotSize / 2;
                    if (op.Style == PinStyle.ArrowDown || op.Style == PinStyle.ArrowUp)
                        op.DotTop = this.Bottom; //todo ; this is wrong

                    op.TextRectangle = new Rectangle((int)currentSlotX, this.Bottom - this._ItemHeight, (int)pinSlotWidth, this._ItemHeight - V_PADDING);
                }
            }
        }

        public void Invalidate() {
            if (this._Owner == null) return;
            
            // Check if any pins have optional text that needs to be redrawn
            bool hasOptionalText = false;
            int leftExtension = 10;
            int rightExtension = 10;
            
            // Check all pins for optional text
            foreach (STNodeOption op in this._InputOptions)
            {
                if (!string.IsNullOrEmpty(op.LeftText))
                {
                    hasOptionalText = true;
                    // Estimate text width for left pins (more generous estimate)
                    leftExtension = Math.Max(leftExtension, op.LeftText.Length * 12 + 15);
                }
            }
            foreach (STNodeOption op in this._OutputOptions)
            {
                if (!string.IsNullOrEmpty(op.RightText))
                {
                    hasOptionalText = true;
                    // Estimate text width for right pins
                    rightExtension = Math.Max(rightExtension, op.RightText.Length * 8 + 10);
                }
            }
            
            // Create invalidation rectangle with appropriate extensions
            Rectangle invalidateRect = new Rectangle(
                this._Left - leftExtension, 
                this._Top - 30, 
                this._Width + leftExtension + rightExtension, 
                this._Height + 60
            );
            
            //OpenCAGE: zoomed out, the selected/active ring reaches ~3 screen px past the node (STNodeEditor.OnDrawNode), plus
            //anti-aliasing, and CanvasToControl truncates X and Width: pad in screen pixels so a deselect clears all of it
            Rectangle screenRect = this._Owner.CanvasToControl(invalidateRect);
            screenRect.Inflate(4, 4);
            this._Owner.Invalidate(screenRect);
        }
        public void Invalidate(Rectangle rect) {
            rect.X += this._Left;
            rect.Y += this._Top;
            if (this._Owner != null) {
                rect = this._Owner.CanvasToControl(rect);
                rect.Width += 1; rect.Height += 1;
                this._Owner.Invalidate(rect);
            }
        }
        public STNodeOption[] GetInputOptions() {
            if (!this._LetGetOptions) return null;
            STNodeOption[] ops = new STNodeOption[this._InputOptions.Count];
            for (int i = 0; i < this._InputOptions.Count; i++) ops[i] = this._InputOptions[i];
            return ops;
        }
        public STNodeOption[] GetOutputOptions() {
            if (!this._LetGetOptions) return null;
            STNodeOption[] ops = new STNodeOption[this._OutputOptions.Count];
            for (int i = 0; i < this._OutputOptions.Count; i++) ops[i] = this._OutputOptions[i];
            return ops;
        }
        public STNodeOption[] GetTopOptions() {
            if (!this._LetGetOptions) return null;
            STNodeOption[] ops = new STNodeOption[this._TopOptions.Count];
            for (int i = 0; i < this._TopOptions.Count; i++) ops[i] = this._TopOptions[i];
            return ops;
        }
        public STNodeOption[] GetBottomOptions() {
            if (!this._LetGetOptions) return null;
            STNodeOption[] ops = new STNodeOption[this._BottomOptions.Count];
            for (int i = 0; i < this._BottomOptions.Count; i++) ops[i] = this._BottomOptions[i];
            return ops;
        }
        public STNodeOption[] GetAllOptions() {
            if (!this._LetGetOptions) return null;
            List<STNodeOption> opts = new List<STNodeOption>(this._InputOptions.Count + this._OutputOptions.Count + this._TopOptions.Count + this._BottomOptions.Count);
            for (int i = 0; i < this._InputOptions.Count; i++) opts.Add(this._InputOptions[i]);
            for (int i = 0; i < this._OutputOptions.Count; i++) opts.Add(this._OutputOptions[i]);
            for (int i = 0; i < this._TopOptions.Count; i++) opts.Add(this._TopOptions[i]);
            for (int i = 0; i < this._BottomOptions.Count; i++) opts.Add(this._BottomOptions[i]);
            return opts.ToArray();
        }
        public void SetSelected(bool bSelected, bool bRedraw) {
            if (this._IsSelected == bSelected) return;
            this._IsSelected = bSelected;
            if (this._Owner != null) {
                if (bSelected)
                    this._Owner.AddSelectedNode(this);
                else
                    this._Owner.RemoveSelectedNode(this);
            }
            if (bRedraw) this.Invalidate();
            // Removed OnSelectedChanged call - now controlled centrally by STNodeEditor
        }

        /// <summary>
        /// Sets the visual selection state without raising the SelectedChanged event.
        /// This is used for multi-selection and dragging scenarios.
        /// </summary>
        /// <param name="bSelected">Whether the node should be visually selected</param>
        /// <param name="bRedraw">Whether to redraw the node</param>
        internal void SetVisualSelection(bool bSelected, bool bRedraw) {
            if (this._IsSelected == bSelected) return;
            this._IsSelected = bSelected;
            if (this._Owner != null) {
                if (bSelected)
                    this._Owner.InternalAddSelectedNode(this);
                else
                    this._Owner.InternalRemoveSelectedNode(this);
            }
            if (bRedraw) this.Invalidate();
            // Don't call OnSelectedChanged or raise events
        }
        public IAsyncResult BeginInvoke(Delegate method) { return this.BeginInvoke(method, null); }
        public IAsyncResult BeginInvoke(Delegate method, params object[] args) {
            if (this._Owner == null) return null;
            return this._Owner.BeginInvoke(method, args);
        }
        public object Invoke(Delegate method) { return this.Invoke(method, null); }
        public object Invoke(Delegate method, params object[] args) {
            if (this._Owner == null) return null;
            return this._Owner.Invoke(method, args);
        }
    }
}
