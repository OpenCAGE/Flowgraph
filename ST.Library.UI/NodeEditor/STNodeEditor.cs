using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.ComponentModel;
using System.Reflection;
using System.IO.Compression;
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
 * create: 2020-12-08
 * modify: 2021-04-12
 * Author: Crystal_lz
 * blog: http://st233.com
 * Gitee: https://gitee.com/DebugST
 * Github: https://github.com/DebugST
 */
namespace ST.Library.UI.NodeEditor
{
    /// <summary>
    /// Provides data for the <see cref="STNodeEditor.PinToNodeConnected"/> event.
    /// </summary>
    public class STNodeEditorPinToNodeEventArgs : EventArgs
    {
        /// <summary>
        /// The pin from which the connection was initiated.
        /// </summary>
        public STNodeOption FromPin { get; }
        /// <summary>
        /// The node onto which the connection line was dropped.
        /// </summary>
        public STNode ToNode { get; }
        /// <summary>
        /// The node that owns the source pin.
        /// </summary>
        public STNode FromNode => FromPin.Owner;

        public STNodeEditorPinToNodeEventArgs(STNodeOption fromPin, STNode toNode)
        {
            this.FromPin = fromPin;
            this.ToNode = toNode;
        }
    }

    /// <summary>
    /// Represents the method that will handle the <see cref="STNodeEditor.PinToNodeConnected"/> event.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">A <see cref="STNodeEditorPinToNodeEventArgs"/> that contains the event data.</param>
    public delegate void STNodeEditorPinToNodeEventHandler(object sender, STNodeEditorPinToNodeEventArgs e);

    public partial class STNodeEditor : Control
    {
        private const UInt32 WM_MOUSEHWHEEL = 0x020E;
        protected static readonly Type m_type_node = typeof(STNode);

        #region protected enum,struct --------------------------------------------------------------------------------------

        protected enum CanvasAction     //The current mouse movement operation indicates which of the following actions is performed
        {
            None,                       //None
            MoveNode,                   //Moving Node
            ConnectOption,              //Connecting Option
            SelectRectangle,            //Selecting rectangular area
            DrawMarkDetails,            //Drawing marker information details
            MoveReroute,                //OpenCAGE: dragging a line's reroute point (STNodeEditor.Reroutes.cs)
            MoveComment,                //OpenCAGE: dragging a comment box by its title, with what is inside it (STNodeEditor.Comments.cs)
            ResizeComment               //OpenCAGE: dragging a comment box's edge or corner
        }

        protected struct MagnetInfo
        {
            public bool XMatched;       //Is there a magnet matching on the X axis?
            public bool YMatched;
            public int X;               //Match the number on the X axis
            public int Y;
            public int OffsetX;         //The relative offset of the current node's X position and the matched X
            public int OffsetY;
        }

        private struct ActivityLine     //OpenCAGE: a line ConnectionActivityProvider lit up, kept to draw over the rest
        {
            public PointF P0, P1, P2, P3;
            public ConnectionActivity Activity;
            public Color UsualColor;    //The colour the line was drawn in before
        }

        #endregion

        #region Properties ------------------------------------------------------------------------------------------------------

        private float _CanvasOffsetX;
        /// <summary>
        /// Get the offset position of the canvas origin relative to the X direction of the control.
        /// </summary>
        [Browsable(false)]
        public float CanvasOffsetX {
            get { return _CanvasOffsetX; }
        }

        private float _CanvasOffsetY;
        /// <summary>
        /// Get the offset position of the canvas origin relative to the Y direction of the control.
        /// </summary>
        [Browsable(false)]
        public float CanvasOffsetY {
            get { return _CanvasOffsetY; }
        }

        private PointF _CanvasOffset;
        /// <summary>
        /// Get the offset position of the canvas origin relative to the control.
        /// </summary>
        [Browsable(false)]
        public PointF CanvasOffset {
            get {
                _CanvasOffset.X = _CanvasOffsetX;
                _CanvasOffset.Y = _CanvasOffsetY;
                return _CanvasOffset;
            }
        }

        private Rectangle _CanvasValidBounds;
        /// <summary>
        /// Get the effective area in the canvas that is used.
        /// </summary>
        [Browsable(false)]
        public Rectangle CanvasValidBounds {
            get { return _CanvasValidBounds; }
        }

        private float _CanvasScale = 1;
        /// <summary>
        /// Get the zoom ratio of the canvas.
        /// </summary>
        [Browsable(false)]
        public float CanvasScale {
            get { return _CanvasScale; }
        }

        public PointF CanvasCenter => ControlToCanvas(new PointF(this.Width / 2f, this.Height / 2f));

        private float _Curvature = 0.3F;
        /// <summary>
        /// Get or set the curvature of the lines between Options.
        /// </summary>
        [Browsable(false)]
        public float Curvature {
            get { return _Curvature; }
            set {
                if (value < 0) value = 0;
                if (value > 1) value = 1;
                _Curvature = value;
                if (m_dic_gp_info.Count != 0) this.BuildLinePath();
            }
        }

        private float _SelfConnectionCurvatureMultiplier = 1.5F;
        [Description("Gets or sets the curvature multiplier for self-connections (connections within the same node)."), DefaultValue(1.5F)]
        public float SelfConnectionCurvatureMultiplier {
            get { return this._SelfConnectionCurvatureMultiplier; }
            set { 
                this._SelfConnectionCurvatureMultiplier = value;
                if (m_dic_gp_info.Count != 0) this.BuildLinePath();
            }
        }

        private bool _ShowMagnet = true;
        /// <summary>
        /// Gets or sets whether to enable the magnet effect when moving the Node in the canvas.
        /// </summary>
        [Description("Gets or sets whether to enable the magnet effect when moving the Node in the canvas."), DefaultValue(true)]
        public bool ShowMagnet {
            get { return _ShowMagnet; }
            set { _ShowMagnet = value; }
        }

        public bool RemoveLinkOnRightClick = false;

        private bool _ShowBorder = true;
        /// <summary>
        /// Gets or sets whether to display the Node border in the moving canvas.
        /// </summary>
        [Description("Gets or sets whether to display the Node border in the moving canvas."), DefaultValue(true)]
        public bool ShowBorder {
            get { return _ShowBorder; }
            set {
                _ShowBorder = value;
                this.Invalidate();
            }
        }

        private bool _ShowGrid = true;
        /// <summary>
        /// Gets or sets whether to draw background grid lines in the canvas.
        /// </summary>
        [Description("Gets or sets whether to draw background grid lines in the canvas."), DefaultValue(true)]
        public bool ShowGrid {
            get { return _ShowGrid; }
            set {
                _ShowGrid = value;
                this.Invalidate();
            }
        }

        private bool _ShowLocation = true;
        /// <summary>
        /// Get or set whether to display Node position information beyond the angle of view at the edge of the canvas.
        /// </summary>
        [Description("Get or set whether to display Node position information beyond the angle of view at the edge of the canvas."), DefaultValue(true)]
        public bool ShowLocation {
            get { return _ShowLocation; }
            set {
                _ShowLocation = value;
                this.Invalidate();
            }
        }

        private STNodeCollection _Nodes;
        /// <summary>
        /// Get the Node collection in the canvas.
        /// </summary>
        [Browsable(false)]
        public STNodeCollection Nodes {
            get {
                return _Nodes;
            }
        }

        private STNode _ActiveNode;
        /// <summary>
        /// Get the selected active Node in the current canvas.
        /// </summary>
        [Browsable(false)]
        public STNode ActiveNode {
            get { return _ActiveNode; }
            //set {
            //    if (value == _ActiveSelectedNode) return;
            //    if (_ActiveSelectedNode != null) _ActiveSelectedNode.OnLostFocus(EventArgs.Empty);
            //    _ActiveSelectedNode = value;
            //    _ActiveSelectedNode.IsActive = true;
            //    this.Invalidate();
            //    this.OnSelectedChanged(EventArgs.Empty);
            //}
        }

        private STNode _HoverNode;
        /// <summary>
        /// Get the Node where the mouse is hovering in the current canvas.
        /// </summary>
        [Browsable(false)]
        public STNode HoverNode {
            get { return _HoverNode; }
        }
        //========================================color================================
        private Color _GridColor = Color.Black;
        /// <summary>
        /// Gets or sets the grid line color when drawing the canvas background.
        /// </summary>
        [Description("Gets or sets the grid line color when drawing the canvas background."), DefaultValue(typeof(Color), "Black")]
        public Color GridColor {
            get { return _GridColor; }
            set {
                _GridColor = value;
                this.Invalidate();
            }
        }

        private Color _BorderColor = Color.Black;
        /// <summary>
        /// Get or set the border color of Node in the canvas.
        /// </summary>
        [Description("Get or set the border color of Node in the canvas."), DefaultValue(typeof(Color), "Black")]
        public Color BorderColor {
            get { return _BorderColor; }
            set {
                _BorderColor = value;
                if (m_img_border != null) m_img_border.Dispose();
                m_img_border = this.CreateBorderImage(value);
                this.Invalidate();
            }
        }

        private Color _BorderHoverColor = Color.Gray;
        /// <summary>
        /// Gets or sets the border color of the hovering Node in the canvas.
        /// </summary>
        [Description("Gets or sets the border color of the hovering Node in the canvas."), DefaultValue(typeof(Color), "Gray")]
        public Color BorderHoverColor {
            get { return _BorderHoverColor; }
            set {
                _BorderHoverColor = value;
                if (m_img_border_hover != null) m_img_border_hover.Dispose();
                m_img_border_hover = this.CreateBorderImage(value);
                this.Invalidate();
            }
        }

        private Color _BorderSelectedColor = Color.Orange;
        /// <summary>
        /// Gets or sets the border color of the selected Node in the canvas.
        /// </summary>
        [Description("Gets or sets the border color of the selected Node in the canvas."), DefaultValue(typeof(Color), "Orange")]
        public Color BorderSelectedColor {
            get { return _BorderSelectedColor; }
            set {
                _BorderSelectedColor = value;
                if (m_img_border_selected != null) m_img_border_selected.Dispose();
                m_img_border_selected = this.CreateBorderImage(value);
                this.Invalidate();
            }
        }

        private Color _BorderActiveColor = Color.OrangeRed;
        /// <summary>
        /// Gets or sets the border color of the active Node in the canvas.
        /// </summary>
        [Description("Gets or sets the border color of the active Node in the canvas."), DefaultValue(typeof(Color), "OrangeRed")]
        public Color BorderActiveColor {
            get { return _BorderActiveColor; }
            set {
                _BorderActiveColor = value;
                if (m_img_border_active != null) m_img_border_active.Dispose();
                m_img_border_active = this.CreateBorderImage(value);
                this.Invalidate();
            }
        }

        private Color _MarkForeColor = Color.White;
        /// <summary>
        /// Gets or sets the foreground color used for canvas drawing Node mark details.
        /// </summary>
        [Description("Gets or sets the foreground color used for canvas drawing Node mark details."), DefaultValue(typeof(Color), "White")]
        public Color MarkForeColor {
            get { return _MarkBackColor; }
            set {
                _MarkBackColor = value;
                this.Invalidate();
            }
        }

        private Color _MarkBackColor = Color.FromArgb(180, Color.Black);
        /// <summary>
        /// Gets or sets the background color used for drawing Node mark details on the canvas.
        /// </summary>
        [Description("Gets or sets the background color used for drawing Node mark details on the canvas.")]
        public Color MarkBackColor {
            get { return _MarkBackColor; }
            set {
                _MarkBackColor = value;
                this.Invalidate();
            }
        }

        private Color _MagnetColor = Color.Lime;
        /// <summary>
        /// Get or set the magnet mark color when moving Node in the canvas.
        /// </summary>
        [Description("Get or set the magnet mark color when moving Node in the canvas."), DefaultValue(typeof(Color), "Lime")]
        public Color MagnetColor {
            get { return _MagnetColor; }
            set { _MagnetColor = value; }
        }

        private Color _SelectedRectangleColor = Color.DodgerBlue;
        /// <summary>
        /// Gets or sets the color of the selected rectangular area in the canvas.
        /// </summary>
        [Description("Gets or sets the color of the selected rectangular area in the canvas."), DefaultValue(typeof(Color), "DodgerBlue")]
        public Color SelectedRectangleColor {
            get { return _SelectedRectangleColor; }
            set { _SelectedRectangleColor = value; }
        }

        /// <summary>
        /// OpenCAGE: an optional say in the colour of each connected line, called with the output
        /// option the line leaves from and the input option it arrives at. Return Color.Empty to keep
        /// the line's usual colour (the output option's DotColor, or the type colour).
        /// </summary>
        [Browsable(false)]
        public Func<STNodeOption, STNodeOption, Color> ConnectionColorOverride { get; set; }

        /// <summary>
        /// OpenCAGE: an optional say in how active each connected line is (the live link lights up the links the
        /// running game fires), called with the same two options as ConnectionColorOverride for every line on
        /// screen. A line it gives a Glow or Lit is drawn over the others in its activity's Color (or ActivityColor).
        /// Null (the default) draws nothing extra. The host repaints when its answers change.
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<STNodeOption, STNodeOption, ConnectionActivity> ConnectionActivityProvider { get; set; }

        /// <summary>
        /// OpenCAGE: an optional badge beside each left and right option's pin (the live link's count of how many
        /// times a relay fired or a method was called), asked for every such option of every node drawn. Null (the
        /// default) draws nothing extra. The host repaints when its answers change.
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<STNodeOption, OptionBadge> OptionBadgeProvider { get; set; }

        /// <summary>
        /// OpenCAGE: below this zoom a node is drawn as its icon (NodeIconProvider's) on its title colour instead of its
        /// title, pins and text, which are too small to read there - the page is easier to find your way round from a
        /// distance. 0 (the default) never does. A picture of the canvas (GetCanvasImage) always draws nodes in full.
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public float NodeIconZoom { get; set; }

        /// <summary>
        /// OpenCAGE: the icon a zoomed-out node shows (see NodeIconZoom), asked with the node and the icon's size in
        /// screen pixels. The image is the host's to keep (the editor never disposes it); null draws the node in full.
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<STNode, int, Image> NodeIconProvider { get; set; }

        //OpenCAGE: zoomed out past NodeIconZoom, where nodes show as their icons on screen
        private bool ZoomedOutToIcons {
            get { return this.NodeIconZoom > 0f && this.NodeIconProvider != null && this._CanvasScale < this.NodeIconZoom; }
        }

        //OpenCAGE: whether this paint draws nodes as their icons - only on screen (a canvas picture is drawn at its own scale)
        private bool DrawsNodesAsIcons {
            get { return m_cull_to_clip && this.ZoomedOutToIcons; }
        }

        //OpenCAGE: the fonts of the hovered node's name (see OnDrawHoveredNodeName), made from the Font they were made for
        private Font m_font_hover_name;
        private Font m_font_hover_detail;
        private Font m_font_hover_from;

        //OpenCAGE: a zoomed-out node's icon, in screen pixels: most of the node's shorter side, or none when that is too
        //small to make anything out
        private Image NodeIcon(STNode node, float scale) {
            int pixels = (int)(Math.Min(node.Width, node.Height) * 0.72f * scale);
            if (pixels < 7) return null;
            try {
                return this.NodeIconProvider(node, Math.Min(pixels, 128));
            } catch (Exception) {
                return null;
            }
        }

        /// <summary>
        /// OpenCAGE: how far the dashes on glowing lines have marched, in canvas pixels at 100% zoom. The host
        /// advances it to animate them; setting it does not repaint.
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public float ActivityPhase { get; set; }

        private Color _ActivityColor = Color.FromArgb(255, 140, 0);
        /// <summary>
        /// OpenCAGE: the colour of the lines ConnectionActivityProvider lights up, and of the badges, when they do not
        /// give one of their own.
        /// </summary>
        [Description("The colour of the lines ConnectionActivityProvider lights up."), DefaultValue(typeof(Color), "255, 140, 0")]
        public Color ActivityColor {
            get { return _ActivityColor; }
            set {
                _ActivityColor = value;
                this.Invalidate();
            }
        }

        /// <summary>
        /// OpenCAGE: the area (control coordinates) of the on-screen lines that glowed at the last paint, glow
        /// included; empty when none did. InvalidateActivity() repaints much less: just the lines.
        /// </summary>
        [Browsable(false)]
        public Rectangle ActivityBounds {
            get { return m_rect_activity; }
        }

        /// <summary>
        /// OpenCAGE: repaint just the lines that glowed at the last paint, for an animation tick: each as a run of
        /// small rectangles along it, leaving out the nodes' bodies - the nodes at its ends redraw only their border and
        /// pins, and nothing between the lines is redrawn. False (nothing repainted) when no line glowed. A line that
        /// starts glowing is not in it (a full Invalidate() is), and the pixels of a line at a pin, under the node's
        /// border, keep the glow they had: after the last glow has faded, finish with a full Invalidate(). Badges do
        /// not animate: repaint a node when its badge's text changes or its glow starts or ends.
        /// </summary>
        public bool InvalidateActivity() {
            if (m_lst_activity_rects.Count == 0 || !this.IsHandleCreated) return false;
            //Plain GDI regions, each made from its whole list of rectangles at once: a tick does this ~20 times a
            //second, and GDI+ regions (or adding the rectangles one by one) cost far more
            IntPtr region = RegionOfRects(m_lst_activity_rects), bodies = RegionOfRects(m_lst_activity_bodies);
            try {
                if (region == IntPtr.Zero || (m_lst_activity_bodies.Count != 0 && bodies == IntPtr.Zero)) {
                    this.Invalidate(m_rect_activity);
                    return true;
                }
                if (bodies != IntPtr.Zero) CombineRgn(region, region, bodies, RGN_DIFF);
                InvalidateRgn(this.Handle, region, !this.GetStyle(ControlStyles.Opaque));
            } finally {
                if (region != IntPtr.Zero) DeleteObject(region);
                if (bodies != IntPtr.Zero) DeleteObject(bodies);
            }
            this.OnInvalidated(new InvalidateEventArgs(m_rect_activity));    //as Invalidate(Region) would
            return true;
        }

        //OpenCAGE: a GDI region of the union of some rectangles (they may overlap), or zero for none
        private static IntPtr RegionOfRects(List<Rectangle> rects) {
            if (rects.Count == 0) return IntPtr.Zero;
            byte[] data = new byte[32 + 16 * rects.Count];  //the region data header, then the rectangles
            Rectangle bounds = rects[0];
            for (int i = 0; i < rects.Count; i++) {
                Rectangle r = rects[i];
                bounds = Rectangle.Union(bounds, r);
                PutInt(data, 32 + 16 * i, r.Left); PutInt(data, 36 + 16 * i, r.Top);
                PutInt(data, 40 + 16 * i, r.Right); PutInt(data, 44 + 16 * i, r.Bottom);
            }
            PutInt(data, 0, 32); PutInt(data, 4, 1); PutInt(data, 8, rects.Count); PutInt(data, 12, 16 * rects.Count);
            PutInt(data, 16, bounds.Left); PutInt(data, 20, bounds.Top); PutInt(data, 24, bounds.Right); PutInt(data, 28, bounds.Bottom);
            return ExtCreateRegion(IntPtr.Zero, (uint)data.Length, data);
        }

        private static void PutInt(byte[] data, int at, int value) {
            data[at] = (byte)value; data[at + 1] = (byte)(value >> 8); data[at + 2] = (byte)(value >> 16); data[at + 3] = (byte)(value >> 24);
        }

        private Color _HighLineColor = Color.Cyan;
        /// <summary>
        /// Get or set the color of the highlighted line in the canvas.
        /// </summary>
        [Description("Get or set the color of the highlighted line in the canvas."), DefaultValue(typeof(Color), "Cyan")]
        public Color HighLineColor {
            get { return _HighLineColor; }
            set { _HighLineColor = value; }
        }

        private Color _LocationForeColor = Color.Red;
        /// <summary>
        /// Gets or sets the foreground color of the hint area at the edge of the canvas.
        /// </summary>
        [Description("Gets or sets the foreground color of the hint area at the edge of the canvas."), DefaultValue(typeof(Color), "Red")]
        public Color LocationForeColor {
            get { return _LocationForeColor; }
            set {
                _LocationForeColor = value;
                this.Invalidate();
            }
        }

        private Color _LocationBackColor = Color.FromArgb(120, Color.Black);
        /// <summary>
        /// Gets or sets the background color of the edge position prompt area in the canvas.
        /// </summary>
        [Description("Gets or sets the background color of the edge position prompt area in the canvas.")]
        public Color LocationBackColor {
            get { return _LocationBackColor; }
            set {
                _LocationBackColor = value;
                this.Invalidate();
            }
        }

        private Color _LocationSelectedColor = Color.FromArgb(255, 160, 32);
        /// <summary>
        /// Gets or sets the colour of the edge marker drawn for selected nodes that are off screen.
        /// These are drawn as arrows pointing at the node rather than as plain dots, so the ones you
        /// are looking for stand out from every other off-screen node.
        /// </summary>
        [Description("Gets or sets the colour of the edge marker drawn for off-screen selected nodes.")]
        public Color LocationSelectedColor {
            get { return _LocationSelectedColor; }
            set {
                _LocationSelectedColor = value;
                this.Invalidate();
            }
        }

        private Color _UnknownTypeColor = Color.Gray;
        /// <summary>
        /// Gets or sets the color that should be used in the canvas when the Option data type in Node cannot be determined.
        /// </summary>
        [Description("Gets or sets the color that should be used in the canvas when the Option data type in Node cannot be determined."), DefaultValue(typeof(Color), "Gray")]
        public Color UnknownTypeColor {
            get { return _UnknownTypeColor; }
            set {
                _UnknownTypeColor = value;
                this.Invalidate();
            }
        }

        private Dictionary<Type, Color> _TypeColor = new Dictionary<Type, Color>();
        /// <summary>
        /// Get or set the preset color of Option data type in Node in the canvas.
        /// </summary>
        [Browsable(false)]
        public Dictionary<Type, Color> TypeColor {
            get { return _TypeColor; }
        }

        private bool mRequireCtrlForZooming = true;
        public bool RequireCtrlForZooming
        {
            get { return mRequireCtrlForZooming; }
            set { mRequireCtrlForZooming = value; }
        }

        private int mRoundedCornerRadius = -1; // -1 Means no rounded corner rendering.
        public int RoundedCornerRadius
        {
            get { return mRoundedCornerRadius; }
            set { mRoundedCornerRadius = value; }
        }

        private bool mAllowNodeGraphLoops = false;
        public bool AllowNodeGraphLoops
        {
            get { return mAllowNodeGraphLoops; }
            set { mAllowNodeGraphLoops = value; }
        }

        private bool mAllowSameOwnerConnections = false;
        public bool AllowSameOwnerConnections
        {
            get { return mAllowSameOwnerConnections; }
            set { mAllowSameOwnerConnections = value; }
        }

        #endregion

        #region protected properties ----------------------------------------------------------------------------------------
        /// <summary>
        /// The current real-time position of the mouse in the control.
        /// </summary>
        protected Point m_pt_in_control;
        /// <summary>
        /// The current real-time position of the mouse in the canvas.
        /// </summary>
        protected PointF m_pt_in_canvas;
        public PointF MousePositionInCanvas => m_pt_in_canvas;
        /// <summary>
        /// The position on the control when the mouse is clicked.
        /// </summary>
        protected Point m_pt_down_in_control;
        /// <summary>
        /// The position in the canvas when the mouse is clicked.
        /// </summary>
        protected PointF m_pt_down_in_canvas;
        /// <summary>
        /// Used to move the canvas when the mouse is clicked, and the coordinate position of the canvas when the mouse is clicked.
        /// </summary>
        protected PointF m_pt_canvas_old;
        /// <summary>
        /// Used to save the starting point coordinates of the Option under the save point during the connection process.
        /// </summary>
        protected PointF m_pt_dot_down;
        /// <summary>
        /// Used to save the starting point under the mouse point in the connection process Option When MouseUP determines whether to connect to this node.
        /// </summary>
        protected STNodeOption m_option_down;
        /// <summary>
        /// STNode under the current mouse click.
        /// </summary>
        protected STNode m_node_down;
        /// <summary>
        /// Whether the current mouse is in the control.
        /// </summary>
        protected bool m_mouse_in_control;

        #endregion

        public STNodeEditor() {
            this.SetStyle(ControlStyles.UserPaint, true);
            this.SetStyle(ControlStyles.ResizeRedraw, true);
            this.SetStyle(ControlStyles.AllPaintingInWmPaint, true);
            this.SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            this.SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            this._Nodes = new STNodeCollection(this);
            this.BackColor = Color.FromArgb(255, 34, 34, 34);
            this.MinimumSize = new Size(100, 100);
            this.Size = new Size(200, 200);
            this.AllowDrop = true;

            m_real_canvas_x = this._CanvasOffsetX = 10;
            m_real_canvas_y = this._CanvasOffsetY = 10;
        }

        #region private fields --------------------------------------------------------------------------------------

        private DrawingTools m_drawing_tools;
        private NodeFindInfo m_find = new NodeFindInfo();
        private MagnetInfo m_mi = new MagnetInfo();

        private RectangleF m_rect_select = new RectangleF();
        //Node border preset pattern
        private Image m_img_border;
        private Image m_img_border_hover;
        private Image m_img_border_selected;
        private Image m_img_border_active;

        private Pen m_pen_border;
        private Pen m_pen_border_hover;
        private Pen m_pen_border_selected;
        private Pen m_pen_border_active;

        //Used for the animation effect when the mouse scrolls or the touchpad moves the canvas. This value is the real coordinate address that needs to be moved to.
        private float m_real_canvas_x;
        private float m_real_canvas_y;
        // UI-thread timer so canvas lerps do not block input and can be retargeted mid-move.
        private System.Windows.Forms.Timer m_canvas_move_timer;
        //Used to save the initial coordinates of the selected node when the mouse is clicked
        private Dictionary<STNode, Point> m_dic_pt_selected = new Dictionary<STNode, Point>();
        //Used for magnet effect When moving nodes, the statistics of non-selected nodes need to participate in the coordinates of the magnet effect. View->BuildMagnetLocation()
        private List<int> m_lst_magnet_x = new List<int>();
        private List<int> m_lst_magnet_y = new List<int>();
        //Used for the magnet effect when moving the node, the active selection node counts the coordinates that need to participate in the magnet effect View->CheckMagnet()
        private List<int> m_lst_magnet_mx = new List<int>();
        private List<int> m_lst_magnet_my = new List<int>();
        //It is used to calculate the time trigger interval during mouse scrolling. According to the interval, the displacement produced by the canvas is different. View->OnMouseWheel(),OnMouseHWheel()
        private DateTime m_dt_vw = DateTime.Now;
        private DateTime m_dt_hw = DateTime.Now;
        //Current behavior during mouse movement
        private CanvasAction m_ca;
        //Save the selected node
        private HashSet<STNode> m_hs_node_selected = new HashSet<STNode>();

        private bool m_is_process_mouse_event = true;               //Whether to pass mouse-related events downwards (Node or NodeControls), such as disconnection-related operations should not be passed downwards
        private bool m_suppress_middle_mouse_pan = false;
        private bool m_is_buildpath;                                //Used to determine whether to re-establish the cache connection path during the redrawing process
        private bool m_has_dragged = false;                         //Whether the user has dragged the mouse since mouse down
        private bool m_external_event_raising_enabled = true;       //External API control for SelectedChanged event raising
        private bool m_internal_suppress_selected_changed = false;  //Internal logic to suppress events during drags and multi-selections
        private Point m_mouse_down_location;                        //Mouse location when mouse down occurred
        private STNode m_node_pressed = null;                       //The node a plain left press landed on: releasing selects it, dragged or not
        private bool m_collapse_on_release = false;                 //It was one of several selected: released without a drag, it is selected alone
        private Point m_pt_connect_press;                           //OpenCAGE: where the press that picked up the link being drawn was
        private bool m_connect_pan = false;                         //OpenCAGE: the middle button is panning under the link being drawn
        private bool m_connect_ending = false;                      //OpenCAGE: a click ends the link on the pointer where it is let go
        private Dictionary<STNode, Point> m_original_node_positions = new Dictionary<STNode, Point>(); //Original node positions at mouse down
        private Pen m_p_line = new Pen(Color.Cyan, 2f);             //Used to draw connected lines
        private Pen m_p_line_hover = new Pen(Color.Cyan, 4f);       //Used to draw the line when the mouse is hovering
        private GraphicsPath m_gp_hover;                            //The current connection path where the mouse is hovering
        //OpenCAGE: the lines ConnectionActivityProvider lights up - a soft glow, the line itself, and marching dashes
        private Pen m_p_activity_glow = new Pen(Color.Orange, 9f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        private float m_activity_glow_width = 9f;                   //The glow's width; its layers are drawn relative to it
        private static readonly float[] s_activity_glow_layers = { 1.5f, 26f, 1f, 40f, 0.55f, 64f }; //Width (x the glow's), alpha at full glow
        private Pen m_p_activity_line = new Pen(Color.Orange, 2.5f);
        private static readonly float[] s_activity_dash_pattern = { 3f, 3f };   //Dash, gap: in pen widths
        private Pen m_p_activity_dash = new Pen(Color.White, 2f) { DashPattern = s_activity_dash_pattern, DashCap = DashCap.Round };
        private List<ActivityLine> m_lst_activity = new List<ActivityLine>(); //This paint's lit lines, drawn over the rest
        private Rectangle m_rect_activity;                          //See ActivityBounds
        //See InvalidateActivity (control coordinates): the glowing lines, and the node bodies they leave out
        private List<Rectangle> m_lst_activity_rects = new List<Rectangle>();
        private List<Rectangle> m_lst_activity_bodies = new List<Rectangle>();
        //OpenCAGE: while OnPaint draws, the canvas area it repaints (the clip, padded for line widths): nodes and
        //lines that miss it are left out. Off outside OnPaint (GetCanvasImage draws everything as before).
        private bool m_cull_to_clip;
        private RectangleF m_rect_clip_canvas;
        //OpenCAGE: while a WM_PAINT is handled, the area Windows repaints when it is more than one rectangle (an
        //activity tick's runs of rectangles along the glowing lines): OnPaint clips to it and leaves out what misses
        //all of its rectangles (those in canvas coordinates, padded like the clip). Null otherwise.
        private Region m_paint_region;
        private RectangleF[] m_paint_region_canvas;
        private static readonly Matrix s_identity = new Matrix();
        private const int WM_PAINT = 0x000F;
        private const int COMPLEXREGION = 3;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetUpdateRgn(IntPtr hWnd, IntPtr hRgn, bool bErase);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern IntPtr ExtCreateRegion(IntPtr lpXform, uint nCount, byte[] lpRgnData);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern int CombineRgn(IntPtr hrgnDest, IntPtr hrgnSrc1, IntPtr hrgnSrc2, int fnCombineMode);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool InvalidateRgn(IntPtr hWnd, IntPtr hRgn, bool bErase);
        private const int RGN_DIFF = 4;
        private StringFormat m_sf = new StringFormat();             //Text format Used to set the text format when Mark draws
        //Save the node relationship corresponding to each connecting line
        private Dictionary<GraphicsPath, ConnectionInfo> m_dic_gp_info = new Dictionary<GraphicsPath, ConnectionInfo>();
        //Save the position of the Node beyond the visual area
        private List<Point> m_lst_node_out = new List<Point>();
        //Off-screen nodes that are selected, tracked apart so they can be drawn as arrows on top
        private List<Point> m_lst_node_out_selected = new List<Point>();
        //The Node type loaded in the current editor is used to load nodes from files or data.
        private Dictionary<string, Type> m_dic_type = new Dictionary<string, Type>();

        private int m_time_alert;
        private int m_alpha_alert;
        private string m_str_alert;
        private Color m_forecolor_alert;
        private Color m_backcolor_alert;
        private DateTime m_dt_alert;
        private Rectangle m_rect_alert;
        private AlertLocation m_al;
        //Fades the alert out; runs only while one is showing
        private System.Windows.Forms.Timer m_alert_timer;

        private HashSet<STNode> m_nodes_being_dragged = new HashSet<STNode>(); //Nodes currently being dragged

        #endregion

        #region event ----------------------------------------------------------------------------------------------------
        /// <summary>
        /// Occurs when the active node changes.
        /// </summary>
        [Description("Occurs when the active node changes.")]
        public event EventHandler ActiveChanged;
        /// <summary>
        /// Occurs when the selected node changes.
        /// </summary>
        [Description("Occurs when the selected node changes.")]
        public event EventHandler SelectedChanged;
        /// <summary>
        /// Occurs when multiple nodes are selected (e.g., through rectangle selection or Ctrl+click).
        /// This event is separate from SelectedChanged to allow for different handling of multi-selection.
        /// </summary>
        [Description("Occurs when multiple nodes are selected (e.g., through rectangle selection or Ctrl+click).")]
        public event EventHandler MultiSelectionChanged;
        /// <summary>
        /// Occurs when the hovering node changes.
        /// </summary>
        [Description("Occurs when the hovering node changes.")]
        public event EventHandler HoverChanged;
        /// <summary>
        /// Occurs when a node is added.
        /// </summary>
        [Description("Occurs when a node is added.")]
        public event STNodeEditorEventHandler NodeAdded;
        /// <summary>
        /// Occurs when a node is added.
        /// </summary>
        [Description("Occurs when a node is removed.")]
        public event STNodeEditorEventHandler NodeRemoved;
        /// <summary>
        /// Occurs when the origin of the canvas is moved.
        /// </summary>
        [Description("Occurs when the origin of the canvas is moved.")]
        public event EventHandler CanvasMoved;
        /// <summary>
        /// Occurs when the canvas is zoomed.
        /// </summary>
        [Description("Occurs when the canvas is zoomed.")]
        public event EventHandler CanvasZoomed;
        /// <summary>
        /// Occurs when connecting node options.
        /// </summary>
        [Description("Occurs when connecting node options.")]
        public event STNodeEditorOptionEventHandler OptionConnected;
        /// <summary>
        /// Occurs when connecting node options.
        /// </summary>
        [Description("Occurs when connecting node options.")]
        public event STNodeEditorOptionEventHandler OptionConnecting;
        /// <summary>
        /// Occurs when the node is disconnected.
        /// </summary>
        [Description("Occurs when the node is disconnected.")]
        public event STNodeEditorOptionEventHandler OptionDisconnected;
        /// <summary>
        /// Occurs when the node option is being disconnected.
        /// </summary>
        [Description("Occurs when the node option is being disconnected.")]
        public event STNodeEditorOptionEventHandler OptionDisconnecting;
        /// <summary>
        /// Occurs when one or more nodes have been moved around the canvas.
        /// </summary>
        [Description("Occurs when one or more nodes have been moved around the canvas.")]
        public event STNodesMovedEventHandler NodesMoved;

        /// <summary>
        /// Occurs when a connection line is dragged from a pin and dropped onto a node's body.
        /// </summary>
        [Description("Occurs when a connection line is dragged from a pin and dropped onto a node's body.")]
        public event STNodeEditorPinToNodeEventHandler PinToNodeConnected;
        /// <summary>
        /// Occurs when Ctrl+middle mouse is pressed on a node.
        /// </summary>
        [Description("Occurs when Ctrl+middle mouse is pressed on a node.")]
        public event STNodeEditorEventHandler NodeCtrlMiddleMouseDown;

        protected virtual internal void OnSelectedChanged(EventArgs e) {
            if (this.SelectedChanged != null) this.SelectedChanged(this, e);
        }
        protected virtual internal void OnMultiSelectionChanged(EventArgs e) {
            if (this.MultiSelectionChanged != null) this.MultiSelectionChanged(this, e);
        }
        protected virtual void OnActiveChanged(EventArgs e) {
            if (this.ActiveChanged != null) this.ActiveChanged(this, e);
        }
        protected virtual void OnHoverChanged(EventArgs e) {
            if (this.HoverChanged != null) this.HoverChanged(this, e);
        }
        protected internal virtual void OnNodeAdded(STNodeEditorEventArgs e) {
            if (this.NodeAdded != null) this.NodeAdded(this, e);
        }
        protected internal virtual void OnNodeRemoved(STNodeEditorEventArgs e) {
            if (this.NodeRemoved != null) this.NodeRemoved(this, e);
        }
        protected virtual void OnCanvasMoved(EventArgs e) {
            if (this.CanvasMoved != null) this.CanvasMoved(this, e);
        }
        protected virtual void OnCanvasZoomed(EventArgs e) {
            if (this.CanvasZoomed != null) this.CanvasZoomed(this, e);
        }
        protected internal virtual void OnOptionConnected(STNodeEditorOptionEventArgs e) {
            if (this.OptionConnected != null) this.OptionConnected(this, e);
        }
        protected internal virtual void OnOptionDisconnected(STNodeEditorOptionEventArgs e) {
            this.DropRoute(e); //OpenCAGE: a line's reroute points go with it (e.Route)
            if (this.OptionDisconnected != null) this.OptionDisconnected(this, e);
        }
        protected internal virtual void OnOptionConnecting(STNodeEditorOptionEventArgs e) {
            if (this.OptionConnecting != null) this.OptionConnecting(this, e);
        }
        protected internal virtual void OnOptionDisconnecting(STNodeEditorOptionEventArgs e) {
            if (this.OptionDisconnecting != null) this.OptionDisconnecting(this, e);
        }
        protected internal virtual void OnNodesMoved(STNodesMovedEventArgs e) {
            if (this.NodesMoved != null) this.NodesMoved(this, e);
        }

        protected virtual void OnPinToNodeConnected(STNodeEditorPinToNodeEventArgs e)
        {
            if (this.PinToNodeConnected != null) this.PinToNodeConnected(this, e);
        }

        protected virtual void OnNodeCtrlMiddleMouseDown(STNodeEditorEventArgs e)
        {
            if (this.NodeCtrlMiddleMouseDown != null) this.NodeCtrlMiddleMouseDown(this, e);
        }

        #endregion event

        #region override -----------------------------------------------------------------------------------------------------

        protected override void OnCreateControl() {
            m_drawing_tools = new DrawingTools() {
                Pen = new Pen(Color.Black, 1),
                SolidBrush = new SolidBrush(Color.Black)
            };
            m_img_border = this.CreateBorderImage(this._BorderColor);
            m_img_border_active = this.CreateBorderImage(this._BorderActiveColor);
            m_img_border_hover = this.CreateBorderImage(this._BorderHoverColor);
            m_img_border_selected = this.CreateBorderImage(this._BorderSelectedColor);

            m_pen_border = new Pen(new SolidBrush(Color.FromArgb(50, this._BorderColor)), 4.0f);
            m_pen_border_active = new Pen(new SolidBrush(Color.FromArgb(150, this._BorderActiveColor)), 2.0f);
            m_pen_border_hover = new Pen(new SolidBrush(Color.FromArgb(150, this._BorderHoverColor)), 2.0f);
            m_pen_border_selected = new Pen(new SolidBrush(Color.FromArgb(150, this._BorderSelectedColor)), 2.0f);

            base.OnCreateControl();
            m_canvas_move_timer = new System.Windows.Forms.Timer { Interval = 16 };
            m_canvas_move_timer.Tick += this.CanvasMoveTimer_Tick;
            //An alert raised before the control existed still has to fade
            if (m_alpha_alert != 0) this.StartAlertTimer();
            m_sf = new StringFormat();
            m_sf.Alignment = StringAlignment.Near;
            m_sf.FormatFlags = StringFormatFlags.NoWrap;
            m_sf.SetTabStops(0, new float[] { 40 });
        }

        protected override void OnHandleDestroyed(EventArgs e) {
            if (m_canvas_move_timer != null) {
                m_canvas_move_timer.Stop();
                m_canvas_move_timer.Tick -= this.CanvasMoveTimer_Tick;
                m_canvas_move_timer.Dispose();
                m_canvas_move_timer = null;
            }
            if (m_alert_timer != null) {
                m_alert_timer.Stop();
                m_alert_timer.Tick -= this.AlertTimer_Tick;
                m_alert_timer.Dispose();
                m_alert_timer = null;
            }
            //(made again the next time they're drawn)
            if (m_font_hover_name != null) m_font_hover_name.Dispose();
            if (m_font_hover_detail != null) m_font_hover_detail.Dispose();
            m_font_hover_name = m_font_hover_detail = m_font_hover_from = null;
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m) {
            //OpenCAGE: see m_paint_region
            if (m.Msg == WM_PAINT && m.WParam == IntPtr.Zero && this.CaptureUpdateRegion()) {
                try {
                    base.WndProc(ref m);
                } finally {
                    m_paint_region.Dispose();
                    m_paint_region = null;
                }
                return;
            }
            base.WndProc(ref m);
            try {
                if (m.Msg == WM_MOUSEHWHEEL) { //Get horizontal scrolling message

                    Point pt = new Point(((int)m.LParam) >> 16, (ushort)m.LParam);
                    pt = this.PointToClient(pt);

                    MouseButtons mb = MouseButtons.None;
                    int n = (ushort)m.WParam;
                    if ((n & 0x0001) == 0x0001) mb |= MouseButtons.Left;
                    if ((n & 0x0010) == 0x0010) mb |= MouseButtons.Middle;
                    if ((n & 0x0002) == 0x0002) mb |= MouseButtons.Right;
                    if ((n & 0x0020) == 0x0020) mb |= MouseButtons.XButton1;
                    if ((n & 0x0040) == 0x0040) mb |= MouseButtons.XButton2;
                    this.OnMouseHWheel(new MouseEventArgs(mb, 0, pt.X, pt.Y, ((int)m.WParam) >> 16));
                }
            } catch { /*add code*/ }
        }

        //OpenCAGE: OnPaint clears what it paints to the back colour before anything else, so the control's own fill of the
        //background (a GDI fill through the paint's DC, about a tenth of a paint) is covered straight away. Only a back colour
        //that lets something show through still gets it.
        protected override void OnPaintBackground(PaintEventArgs e) {
            if (this.BackColor.A != 255) base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            //OpenCAGE: a repaint of several rectangles (see m_paint_region) draws in just those
            RectangleF[] paintRects = this.ClipToPaintRegion(g, e.ClipRectangle);
            g.Clear(this.BackColor);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            m_drawing_tools.Graphics = g;
            SolidBrush brush = m_drawing_tools.SolidBrush;

            if (this._ShowGrid) this.OnDrawGrid(m_drawing_tools, this.Width, this.Height);

            g.TranslateTransform(this._CanvasOffsetX, this._CanvasOffsetY); //Move the coordinate system
            g.ScaleTransform(this._CanvasScale, this._CanvasScale);         //Scale the drawing surface

            //OpenCAGE: only what crosses the repainted area is drawn, so repainting a few lines (the live link's
            //activity animation) does not draw the whole page - and nodes off screen are never drawn
            m_rect_clip_canvas = new RectangleF(
                (e.ClipRectangle.X - this._CanvasOffsetX) / this._CanvasScale,
                (e.ClipRectangle.Y - this._CanvasOffsetY) / this._CanvasScale,
                e.ClipRectangle.Width / this._CanvasScale,
                e.ClipRectangle.Height / this._CanvasScale);
            m_paint_region_canvas = paintRects == null ? null : this.PaintRectsToCanvas(paintRects);
            m_lst_activity_rects.Clear();
            m_lst_activity_bodies.Clear();
            m_cull_to_clip = true;
            try {
                this.DrawComments(g); //OpenCAGE: comment boxes, behind the lines and nodes
                this.OnDrawConnectedLine(m_drawing_tools);  //(also gathers the glowing lines' area)
                this.GatherActivityBounds();
                this.OnDrawNode(m_drawing_tools, this.ControlToCanvas(this.ClientRectangle));
                this.DrawRouteDots(g); //OpenCAGE: reroute points over the nodes, so one put on a node can still be seen and taken
            } finally {
                m_cull_to_clip = false;
                m_paint_region_canvas = null;
            }

            if (m_ca == CanvasAction.ConnectOption) {                       //If you are connecting
                m_drawing_tools.Pen.Color = this._HighLineColor;
                g.SmoothingMode = SmoothingMode.HighQuality;

                PointF startPt = m_pt_dot_down;
                //OpenCAGE: to the pointer as the canvas is now - it may have been panned, zoomed or moved since the mouse last moved
                PointF pointer = this.ControlToCanvas(new PointF(m_pt_in_control.X, m_pt_in_control.Y));
                PointF endPt = pointer;
                // Invert flow if the source is an input pin
                if (m_option_down.Location == PinLocation.Left) //todo: perhaps OR TOP here to fix flipping?
                {
                    startPt = pointer;
                    endPt = m_pt_dot_down;
                }
                
                bool isVertical = m_option_down.Owner.TopOptions.Contains(m_option_down) ||
                                  m_option_down.Owner.BottomOptions.Contains(m_option_down);

                if (isVertical)
                {
                    bool isTop = m_option_down.Owner.TopOptions.Contains(m_option_down);
                    DrawVerticalBezier(g, m_drawing_tools.Pen, startPt, endPt, _Curvature, isTop);
                }
                else
                {
                    DrawHorizontalBezier(g, m_drawing_tools.Pen, startPt, endPt, _Curvature);
                }
            }
            //Reset the drawing coordinates. I think that other than the nodes, the decoration related drawing should not be drawn in the Canvas coordinate system, but the coordinates of the control should be used for drawing, otherwise it will be affected by the zoom ratio.
            g.ResetTransform();

            switch (m_ca) {
                case CanvasAction.MoveNode:                                 //Draw alignment guides during movement
                    if (this._ShowMagnet && this._ActiveNode != null) this.OnDrawMagnet(m_drawing_tools, m_mi);
                    break;
                case CanvasAction.SelectRectangle:                          //Draw rectangle selection
                    this.OnDrawSelectedRectangle(m_drawing_tools, this.CanvasToControl(m_rect_select));
                    break;
                case CanvasAction.DrawMarkDetails:                          //Draw marker information details
                    if (!string.IsNullOrEmpty(m_find.Mark)) this.OnDrawMark(m_drawing_tools);
                    break;
            }
            //OpenCAGE: zoomed out, the name of the node under the mouse, readable over the nodes around it
            if (this.ZoomedOutToIcons) this.OnDrawHoveredNodeName(m_drawing_tools);

            if (this._ShowLocation) this.OnDrawNodeOutLocation(m_drawing_tools, this.Size, m_lst_node_out);
            this.OnDrawAlert(g);
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            bool wasConnecting = m_ca == CanvasAction.ConnectOption;
            STNodeOption previousOptionDown = m_option_down;

            base.OnMouseDown(e);

            //OpenCAGE: the middle button pans under a link being drawn, which stays on the pointer (Ctrl+middle on a node still
            //steps into it, below, and drops the link)
            if (wasConnecting && e.Button == MouseButtons.Middle && (Control.ModifierKeys & Keys.Control) != Keys.Control) {
                m_connect_pan = true;
                m_pt_down_in_control = e.Location;
                m_pt_canvas_old.X = this._CanvasOffsetX;
                m_pt_canvas_old.Y = this._CanvasOffsetY;
                return;
            }
            m_connect_pan = false;
            m_connect_ending = false;

            // Initialize drag tracking flags
            m_has_dragged = false;
            m_internal_suppress_selected_changed = false;
            m_node_pressed = null;
            m_collapse_on_release = false;
            m_original_node_positions.Clear();
            m_nodes_being_dragged.Clear();
            
            // Store mouse down location for drag detection
            m_mouse_down_location = e.Location;
            
            this.Focus();
            m_ca = CanvasAction.None;
            m_mi.XMatched = m_mi.YMatched = false;
            m_pt_down_in_control = e.Location;
            m_pt_down_in_canvas.X = ((e.X - this._CanvasOffsetX) / this._CanvasScale);
            m_pt_down_in_canvas.Y = ((e.Y - this._CanvasOffsetY) / this._CanvasScale);
            m_pt_canvas_old.X = this._CanvasOffsetX;
            m_pt_canvas_old.Y = this._CanvasOffsetY;
            //OpenCAGE: a left press lets go of the reroute point selected (a press on one selects it again, below)
            if (e.Button == MouseButtons.Left) this.ForgetSelectedReroutePoint();
            //OpenCAGE: and of the comment box selected; while a box is being placed, the press is for that
            if (this.PressCommentFirst(e)) return;

            //OpenCAGE: a right press drops a link being drawn, and does nothing more (a line under it is not removed)
            if (wasConnecting && e.Button == MouseButtons.Right) {
                m_is_process_mouse_event = false;
                this.Invalidate();
                return;
            }

            if (e.Button == MouseButtons.Right) {
                // Fresh hit-test at click point so disconnect / context menu don't depend on a lagged hover path.
                // Nodes take priority (same as OnMouseMove) so right-click on a node does not pick a link behind it.
                NodeFindInfo nfiOverNode = this.FindNodeFromPoint(m_pt_down_in_canvas);
                if (nfiOverNode.Node == null) {
                    m_gp_hover = this.FindConnectionPathAt(m_pt_down_in_canvas);
                    if (m_gp_hover != null) {                                  //Disconnect
                        if (RemoveLinkOnRightClick && !this.ReroutePointAt(m_pt_down_in_canvas)) //(not by its reroute point)
                        {
                            RemoveHoveredLink();
                        }
                        m_is_process_mouse_event = false; //Terminate MouseClick and MouseUp to pass down
                        return;
                    }
                }
            }

            NodeFindInfo nfi = this.FindNodeFromPoint(m_pt_down_in_canvas);
            if (!string.IsNullOrEmpty(nfi.Mark)) {                          //If the click is marked information
                m_ca = CanvasAction.DrawMarkDetails;
                this.Invalidate();
                return;
            }

            //OpenCAGE: only the left button connects pins. Any other button goes on as if the pin were not there - a right-click is
            //for the pin's context menu - and so drops a connection in progress (the middle button pans under it, above)
            if (nfi.NodeOption != null && e.Button == MouseButtons.Left) {  //If you click the option connection point
                if (wasConnecting && previousOptionDown != null && previousOptionDown != nfi.NodeOption)
                {
                    m_internal_suppress_selected_changed = true; //the click is the link's, not a selection
                    if (previousOptionDown.Location == PinLocation.Left)
                        nfi.NodeOption.ConnectOption(previousOptionDown);
                    else
                        previousOptionDown.ConnectOption(nfi.NodeOption);
                    return;
                }
                if (wasConnecting && previousOptionDown == nfi.NodeOption)
                {
                    // Clicked the same pin twice, cancel
                    return;
                }
                this.StartConnect(nfi.NodeOption);
                return;
            }

            //OpenCAGE: a link picked up with a click on its pin ends with the next left click. Over another node's body, letting go
            //there asks which of its pins to connect to, as letting go of a held drag there does (OnMouseUp)
            if (wasConnecting && e.Button == MouseButtons.Left && nfi.NodeOption == null && nfi.Node != null
                && previousOptionDown != null && nfi.Node != previousOptionDown.Owner) {
                m_ca = CanvasAction.ConnectOption;
                m_connect_ending = true;
                m_internal_suppress_selected_changed = true; //the click is the link's, not a selection
                m_is_process_mouse_event = false;
                return;
            }

            //OpenCAGE: a press on a line's reroute point selects it, and may drag it - before the node under it (the points are
            //drawn over the nodes, so one dropped on a node can still be taken off it), after a pin
            if (e.Button == MouseButtons.Left && nfi.NodeOption == null && this.PressReroutePoint(m_pt_down_in_canvas))
                return;

            //OpenCAGE: a comment box's title or edge, under no node (boxes are drawn behind the nodes)
            if (e.Button == MouseButtons.Left && nfi.NodeOption == null && nfi.Node == null && this.PressComment(e))
                return;

            if (nfi.Node != null) {
                if (e.Button == MouseButtons.Middle && (Control.ModifierKeys & Keys.Control) == Keys.Control)
                {
                    m_suppress_middle_mouse_pan = true;
                    this.OnNodeCtrlMiddleMouseDown(new STNodeEditorEventArgs(nfi.Node));
                    m_is_process_mouse_event = false;
                    return;
                }

                nfi.Node.OnMouseDown(new MouseEventArgs(e.Button, e.Clicks, (int)m_pt_down_in_canvas.X - nfi.Node.Left, (int)m_pt_down_in_canvas.Y - nfi.Node.Top, e.Delta));

                if (e.Button == MouseButtons.Left)
                {
                    bool bCtrlDown = (Control.ModifierKeys & Keys.Control) == Keys.Control;
                    if (bCtrlDown)
                    {
                        // Ctrl+click for multi-selection - use visual selection
                        if (nfi.Node.IsSelected)
                        {
                            // Ctrl-clicking one that is already selected takes it back out again
                            if (nfi.Node == this._ActiveNode)
                            {
                                this.SetActiveNode(null);
                            }
                            this.SetVisualSelection(nfi.Node, false);
                        }
                        else
                        {
                            this.SetVisualSelection(nfi.Node, true);
                        }
                        m_internal_suppress_selected_changed = true; // Don't raise SelectedChanged for multi-selection
                        this.OnMultiSelectionChanged(EventArgs.Empty);
                        return;
                    }
                    else
                    {
                        // Single click - clear other selections and select this node. One of several selected keeps the
                        // others for now (a drag moves them all); released without a drag, it is selected alone.
                        m_node_pressed = nfi.Node;
                        m_collapse_on_release = nfi.Node.IsSelected && this.GetSelectedNode().Length > 1;
                        if (!nfi.Node.IsSelected)
                        {
                            // Clear other selections - use visual selection to avoid events
                            foreach (var n in m_hs_node_selected.ToArray()) 
                                this.SetVisualSelection(n, false);
                        }
                        
                                                    // Set the clicked node as selected
                            if (m_external_event_raising_enabled && !m_internal_suppress_selected_changed) {
                                nfi.Node.SetSelected(true, false);
                            } else {
                                this.SetVisualSelection(nfi.Node, true);
                            }
                            
                            // Ensure the node is properly added to the selection set
                            if (!m_hs_node_selected.Contains(nfi.Node)) {
                                lock (m_hs_node_selected) {
                                    m_hs_node_selected.Add(nfi.Node);
                                }
                            }
                            
                            this.SetActiveNode(nfi.Node);
                            
                            // Force a redraw to ensure the selection outline is immediately visible
                            this.Invalidate();
                    }
                    if (this.PointInRectangle(nfi.Node.Rectangle, m_pt_down_in_canvas.X, m_pt_down_in_canvas.Y))
                    {
                        if (e.Button == MouseButtons.Right)
                        {
                            if (nfi.Node.ContextMenuStrip != null)
                            {
                                nfi.Node.ContextMenuStrip.Show(this.PointToScreen(e.Location));
                            }
                        }
                        else
                        {
                            m_dic_pt_selected.Clear();
                            m_original_node_positions.Clear();
                            lock (m_hs_node_selected)
                            {
                                foreach (STNode n in m_hs_node_selected)    //Record the position of the selected node. It will be useful if you need to move the selected node.
                                {
                                    m_dic_pt_selected.Add(n, n.Location);
                                    m_original_node_positions.Add(n, n.Location);
                                }
                            }
                            m_ca = CanvasAction.MoveNode;
                            if (this._ShowMagnet && this._ActiveNode != null) this.BuildMagnetLocation();   //It will be useful to establish the coordinates required for the magnet if you need to move the selected node
                            this.BeginRoutesWithNodes(); //OpenCAGE: reroute points go along with both their line's nodes
                        }
                    }
                    else
                        m_node_down = nfi.Node;
                }
            } else {
                if (e.Button == MouseButtons.Left)
                {
                    this.SetActiveNode(null);
                    // Clear selections - use visual selection to avoid events
                    foreach (var n in m_hs_node_selected.ToArray()) 
                        this.SetVisualSelection(n, false);
                    
                    // Raise multi-selection event since we're clearing selections
                    this.OnMultiSelectionChanged(EventArgs.Empty);
                    
                    m_ca = CanvasAction.SelectRectangle;                    //Enter rectangular area selection mode
                    m_rect_select.Width = m_rect_select.Height = 0;
                    m_node_down = null;
                }
            }
            //this.SetActiveNode(nfi.Node);
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            m_pt_in_control = e.Location;
            m_pt_in_canvas.X = ((e.X - this._CanvasOffsetX) / this._CanvasScale);
            m_pt_in_canvas.Y = ((e.Y - this._CanvasOffsetY) / this._CanvasScale);

            // A drag starts once the pointer has gone further from the press than the system's drag distance (at least 4 px)
            // in either direction: a click that wobbles less is still a click, and moves nothing
            if (!m_has_dragged && e.Button == MouseButtons.Left) {
                int threshold = Math.Max(4, Math.Max(SystemInformation.DragSize.Width, SystemInformation.DragSize.Height));
                if (Math.Abs(e.X - m_mouse_down_location.X) > threshold || Math.Abs(e.Y - m_mouse_down_location.Y) > threshold) {
                    m_has_dragged = true;
                    m_internal_suppress_selected_changed = true; // Don't raise SelectedChanged if user dragged
                    
                    // Add selected nodes to the dragged set for visual feedback
                    lock (m_hs_node_selected) {
                        foreach (STNode node in m_hs_node_selected) {
                            m_nodes_being_dragged.Add(node);
                        }
                    }
                    this.Invalidate(); // Redraw to show light outline
                }
            }

            //(OpenCAGE: under a link being drawn, with the left button held too)
            bool pan = m_connect_pan ? (e.Button & MouseButtons.Middle) == MouseButtons.Middle : e.Button == MouseButtons.Middle;
            if (pan && !m_suppress_middle_mouse_pan)
            {  //Move the canvas with the middle mouse button
                this._CanvasOffsetX = m_real_canvas_x = m_pt_canvas_old.X + (e.X - m_pt_down_in_control.X);
                this._CanvasOffsetY = m_real_canvas_y = m_pt_canvas_old.Y + (e.Y - m_pt_down_in_control.Y);
                m_pt_in_canvas.X = ((e.X - this._CanvasOffsetX) / this._CanvasScale);
                m_pt_in_canvas.Y = ((e.Y - this._CanvasOffsetY) / this._CanvasScale);
                this.Invalidate();
                return;
            }

            if (m_node_down != null) {
                m_node_down.OnMouseMove(new MouseEventArgs(e.Button, e.Clicks,
                    (int)m_pt_in_canvas.X - m_node_down.Left,
                    (int)m_pt_in_canvas.Y - m_node_down.Top, e.Delta));
                return;
            }

            
            if (e.Button == MouseButtons.Left) {    //If the left mouse button is clicked, the behavior is judged
                m_gp_hover = null;
                switch (m_ca) {
                    case CanvasAction.MoveNode: if (m_has_dragged) this.MoveNode(e.Location); return;  //Current mobile node (once it is a drag)
                    case CanvasAction.MoveReroute: if (m_has_dragged) this.DragReroutePoint(m_pt_in_canvas); return; //OpenCAGE
                    case CanvasAction.MoveComment: case CanvasAction.ResizeComment: if (m_has_dragged) this.DragComment(); return; //OpenCAGE
                    case CanvasAction.ConnectOption: this.Invalidate(); return;     //Currently connecting
                    case CanvasAction.SelectRectangle:                              //Currently selected
                        m_rect_select.X = m_pt_down_in_canvas.X < m_pt_in_canvas.X ? m_pt_down_in_canvas.X : m_pt_in_canvas.X;
                        m_rect_select.Y = m_pt_down_in_canvas.Y < m_pt_in_canvas.Y ? m_pt_down_in_canvas.Y : m_pt_in_canvas.Y;
                        m_rect_select.Width = Math.Abs(m_pt_in_canvas.X - m_pt_down_in_canvas.X);
                        m_rect_select.Height = Math.Abs(m_pt_in_canvas.Y - m_pt_down_in_canvas.Y);
                        
                        // Use visual selection for rectangle selection (multi-selection)
                        foreach (STNode n in this._Nodes) {
                            if (n == null) continue;
                            bool shouldBeSelected = m_rect_select.IntersectsWith(n.Rectangle);
                            this.SetVisualSelection(n, shouldBeSelected);
                        }
                        
                        // Raise multi-selection event instead of SelectedChanged
                        if (m_has_dragged) {
                            this.OnMultiSelectionChanged(EventArgs.Empty);
                        }
                        
                        this.Invalidate();
                        return;
                }
            }
            //If there is no behavior, judge whether there are other objects under the mouse
            NodeFindInfo nfi = this.FindNodeFromPoint(m_pt_in_canvas);
            //OpenCAGE: a comment box being placed follows the mouse; over a box's title or edge, the cursor says so
            if (this.HoverComment(nfi.Node == null && nfi.NodeOption == null)) return;
            bool bRedraw = false;
            if (this._HoverNode != nfi.Node) {          //Hover over Node
                if (nfi.Node != null) nfi.Node.OnMouseEnter(EventArgs.Empty);
                if (this._HoverNode != null)
                    this._HoverNode.OnMouseLeave(new MouseEventArgs(e.Button, e.Clicks,
                        (int)m_pt_in_canvas.X - this._HoverNode.Left,
                        (int)m_pt_in_canvas.Y - this._HoverNode.Top, e.Delta));
                this._HoverNode = nfi.Node;
                this.OnHoverChanged(EventArgs.Empty);
                bRedraw = true;
            }
            if (this._HoverNode != null) {
                this._HoverNode.OnMouseMove(new MouseEventArgs(e.Button, e.Clicks,
                    (int)m_pt_in_canvas.X - this._HoverNode.Left,
                    (int)m_pt_in_canvas.Y - this._HoverNode.Top, e.Delta));
                m_gp_hover = null;
            } else {
                GraphicsPath gp = this.FindConnectionPathAt(m_pt_in_canvas);
                if (m_gp_hover != gp) {
                    m_gp_hover = gp;
                    bRedraw = true;
                }
            }
            if (m_ca == CanvasAction.ConnectOption) bRedraw = true;
            //OpenCAGE: the reroute point under the mouse is ringed - a change repaints the page
            if (this.HoverReroutePoint(nfi.NodeOption == null)) {
                this.Invalidate();
                return;
            }
            //OpenCAGE: a change of hover repaints only what the hover marks - where its marks are on screen, and where the new ones
            //go - rather than the whole page, which is drawn the same either way. Zoomed out (the hovered node's name is over the
            //page) and while a line is being drawn, the whole page as before.
            if (bRedraw && (m_ca == CanvasAction.ConnectOption || this.ZoomedOutToIcons || !this.InvalidateHoverMarks())) this.Invalidate();
        }

        //OpenCAGE: where the hover's own marks - a node's hover ring, a hovered line's highlight - have been drawn on screen since the
        //last change of hover repainted them (control coordinates; see OnMouseMove). Kept as they are drawn rather than worked out
        //from the hover, which can change without a repaint (a press on a node clears the hovered line), so a mark already on screen
        //is never missed.
        private readonly HashSet<Rectangle> m_hover_marks = new HashSet<Rectangle>();

        //A mark drawn, when it is on screen (m_cull_to_clip: a paint of the control, not a canvas picture at its own scale)
        private void NoteHoverMark(Rectangle area) {
            if (m_cull_to_clip && m_hover_marks.Count <= 64) m_hover_marks.Add(area);
        }

        //Repaint where the hover's marks are and where the new ones go. False when it can't say (too many marks, a path gone),
        //for the whole page to be repainted instead.
        private bool InvalidateHoverMarks() {
            if (!this.IsHandleCreated || m_hover_marks.Count > 64) {
                m_hover_marks.Clear();
                return false;
            }
            try {
                if (this._HoverNode != null) m_hover_marks.Add(this.HoverRingArea(this._HoverNode));
                if (m_gp_hover != null) m_hover_marks.Add(this.HoverLinkArea(m_gp_hover));
            } catch (Exception) {
                m_hover_marks.Clear();
                return false;
            }
            foreach (Rectangle area in m_hover_marks) this.Invalidate(area);
            m_hover_marks.Clear();
            return true;
        }

        //All a node's hover ring can cover on screen: its border drawn out by the ring (or a square border's frame, and its mark's
        //- see OnDrawNodeBorder), the plain border it takes the place of, and a pixel or two of anti-aliasing
        private Rectangle HoverRingArea(STNode node) {
            RectangleF area = node.Rectangle;
            if (!string.IsNullOrEmpty(node.Mark)) area = RectangleF.Union(area, node.MarkRectangle);
            float ring = Math.Max(m_pen_border_hover.Width, m_pen_border.Width);
            float reach = Math.Max(2f, (float)Math.Ceiling(ring / 2f)) + ring / 2f + 6f;
            area.Inflate(reach, reach);
            return ControlArea(this.CanvasToControl(area));
        }

        //All a hovered line's highlight can cover on screen: the path (every piece of a rerouted line), out by half the
        //highlight pen and anti-aliasing
        private Rectangle HoverLinkArea(GraphicsPath path) {
            RectangleF area = path.GetBounds();
            foreach (GraphicsPath piece in this.PiecesOfLine(path))
                area = RectangleF.Union(area, piece.GetBounds());
            float reach = m_p_line_hover.Width / 2f + 2f;
            area.Inflate(reach, reach);
            return ControlArea(this.CanvasToControl(area));
        }

        //Whole pixels round a control area, with a couple to spare
        private static Rectangle ControlArea(RectangleF area) {
            return Rectangle.FromLTRB((int)Math.Floor(area.Left) - 2, (int)Math.Floor(area.Top) - 2, (int)Math.Ceiling(area.Right) + 2, (int)Math.Ceiling(area.Bottom) + 2);
        }

        public STNode GetHoveredNode()
        {
            NodeFindInfo nfi = this.FindNodeFromPoint(m_pt_in_canvas);
            return nfi.Node;
        }

        public (STNodeOption, STNodeOption) GetHoveredLink() //Output, Input
        {
            // Live hit-test so right-click menus stay accurate when hover tracking lagged.
            // Skip when over a node â€” same priority as OnMouseMove.
            if (this.FindNodeFromPoint(m_pt_in_canvas).Node != null)
                return (null, null);

            GraphicsPath gp = this.FindConnectionPathAt(m_pt_in_canvas);
            if (gp != null && m_dic_gp_info.ContainsKey(gp))
            {
                ConnectionInfo ci = m_dic_gp_info[gp];
                return (ci.Output, ci.Input);
            }
            return (null, null);
        }

        public STNodeOption GetHoveredPin()
        {
            NodeFindInfo nfi = this.FindNodeFromPoint(m_pt_in_canvas);
            return nfi.NodeOption;
        }

        public ConnectionStatus RemoveHoveredLink() 
        {
            if (m_gp_hover == null) return ConnectionStatus.Reject;

            if (m_dic_gp_info.ContainsKey(m_gp_hover))
            {
                ConnectionInfo ci = m_dic_gp_info[m_gp_hover];
                var ret = ci.Output.DisconnectOption(ci.Input);
                //this.OnOptionDisconnected(new STNodeOptionEventArgs(ci.Output, ci.Input, ret));
                if (ret == ConnectionStatus.Disconnected)
                {
                    m_dic_gp_info.Remove(m_gp_hover);
                    m_gp_hover.Dispose();
                    m_gp_hover = null;
                    this.Invalidate();
                }
                return ret;
            }
            return ConnectionStatus.Disconnected;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            m_suppress_middle_mouse_pan = false;
            //OpenCAGE: letting go of the middle button ends a pan made under a link being drawn; the link goes on
            if (m_ca == CanvasAction.ConnectOption && e.Button == MouseButtons.Middle) {
                m_connect_pan = false;
                return;
            }

            // Enhanced drag detection - check if nodes actually moved
            bool wasDragOperation = false;
            if (m_original_node_positions.Count > 0)
            {
                foreach (var kvp in m_original_node_positions)
                {
                    var node = kvp.Key;
                    var originalPos = kvp.Value;
                    var currentPos = node.Location;
                    
                    if (Math.Abs(currentPos.X - originalPos.X) > 1 || Math.Abs(currentPos.Y - originalPos.Y) > 1)
                    {
                        wasDragOperation = true;
                        break;
                    }
                }
            }
            
            // Also check if mouse moved significantly (backup detection)
            if (!wasDragOperation && m_has_dragged)
            {
                wasDragOperation = true;
            }
            
            // A plain left press on a node selects that node, dragged or not - what is highlighted is what is selected. One of
            // several selected, released without a drag, is selected alone. Anything else (a click on empty canvas) is announced
            // only when it was not a drag. Only the left button selects, so only its release announces.
            bool leftRelease = e.Button == MouseButtons.Left;
            if (leftRelease && m_node_pressed != null && m_collapse_on_release && !wasDragOperation)
            {
                foreach (var n in m_hs_node_selected.ToArray())
                    if (n != m_node_pressed)
                        this.SetVisualSelection(n, false);
                this.SetActiveNode(m_node_pressed);
            }
            bool announce = m_node_pressed != null || (!wasDragOperation && !m_internal_suppress_selected_changed);
            if (leftRelease && announce && m_external_event_raising_enabled)
            {
                this.OnSelectedChanged(EventArgs.Empty);
            }
            m_node_pressed = null;
            m_collapse_on_release = false;
            
            // Nodes that were dragged stay selected: moving a selection is not a reason to lose it,
            // and dropping it here meant a Delete after nudging nodes only caught the one under the
            // cursor. The transient drag outline is what goes, which is the set cleared just below.

            // Clear the dragged nodes set and redraw to show proper selection outlines
            if (m_nodes_being_dragged.Count > 0) {
                m_nodes_being_dragged.Clear();
            }
            this.Invalidate();
            
            var nfi = this.FindNodeFromPoint(m_pt_in_canvas);
            
            switch (m_ca) {                         //Judging behavior when the mouse is raised
                case CanvasAction.MoveNode:         //If you are moving Node, send NodesMoved event and re-record the current position
                    {
                        List<NodeMovement> movements = new List<NodeMovement>();
                        bool didNodesReallyMove = false;

                        foreach (STNode n in m_dic_pt_selected.Keys.ToList())
                        {
                            NodeMovement movement = new NodeMovement();
                            movement.Node = n;
                            movement.OldLocation = m_dic_pt_selected[n];
                            movement.NewLocation = n.Location;
                            movements.Add(movement);

                            if (movement.OldLocation != movement.NewLocation)
                                didNodesReallyMove = true;
                        }

                        //OpenCAGE: with the reroute points that went along with them
                        RouteMovement[] routes = this.EndRoutesWithNodes();
                        if (didNodesReallyMove)
                            OnNodesMoved(new STNodesMovedEventArgs(movements.ToArray()) { RouteMovements = routes });

                        foreach (STNode n in m_dic_pt_selected.Keys.ToList())
                            m_dic_pt_selected[n] = n.Location;
                    }
                    break;
                case CanvasAction.ConnectOption:    //If it is connecting, end the connection
                    if (!m_connect_ending && e.Location == m_pt_connect_press) {
                        m_ca = CanvasAction.ConnectOption;
                        m_is_process_mouse_event = false;
                        return; // Keep connecting for click-to-connect mode
                    }
                    //OpenCAGE: what is under the pointer where it is let go, with the canvas as it is now (it may have been panned)
                    nfi = this.FindNodeFromPoint(this.ControlToCanvas(new PointF(e.X, e.Y)));
                    if (nfi.NodeOption != null) {
                        if (m_option_down.Location == PinLocation.Left)
                            nfi.NodeOption.ConnectOption(m_option_down);
                        else
                            m_option_down.ConnectOption(nfi.NodeOption);
                    }
                    else if (nfi.Node != null && nfi.Node != m_option_down.Owner)
                    {
                        // The mouse was released over a node, but not a specific pin.
                        // Fire the new event with the source pin and target node.
                        this.OnPinToNodeConnected(new STNodeEditorPinToNodeEventArgs(m_option_down, nfi.Node));
                    }
                    break;
                case CanvasAction.MoveReroute:      //OpenCAGE: a reroute point dragged
                    this.ReleaseReroutePoint();
                    break;
                case CanvasAction.MoveComment:      //OpenCAGE: a comment box dragged or resized
                case CanvasAction.ResizeComment:
                    this.ReleaseComment();
                    break;
                case CanvasAction.SelectRectangle:
                    // For rectangle selection, we've already handled the visual selection in OnMouseMove
                    // Just raise the multi-selection event if we dragged
                    if (wasDragOperation) {
                        this.OnMultiSelectionChanged(EventArgs.Empty);
                    }
                    break;
            }
            
            if (m_is_process_mouse_event && this._ActiveNode != null) {
                var mea = new MouseEventArgs(e.Button, e.Clicks,
                    (int)m_pt_in_canvas.X - this._ActiveNode.Left,
                    (int)m_pt_in_canvas.Y - this._ActiveNode.Top, e.Delta);
                this._ActiveNode.OnMouseUp(mea);
                m_node_down = null;
            }
            m_is_process_mouse_event = true;        //The current disconnection operation does not carry out event delivery, and the event will be accepted next time
            m_ca = CanvasAction.None;
            m_connect_pan = m_connect_ending = false;
        }

        protected override void OnMouseEnter(EventArgs e) {
            base.OnMouseEnter(e);
            m_mouse_in_control = true;
        }

        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            m_mouse_in_control = false;
            if (this._HoverNode != null) this._HoverNode.OnMouseLeave(e);
            this._HoverNode = null;
            m_route_hover_index = -1; //OpenCAGE
            this.Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e) {
            base.OnMouseWheel(e);

            bool zoomInput = !mRequireCtrlForZooming || ((Control.ModifierKeys & Keys.Control) == Keys.Control);

            if (zoomInput) {
                float f = this._CanvasScale + (e.Delta < 0 ? -0.1f : 0.1f);
                this.ScaleCanvas(f, e.X, e.Y);
            } /*else {
                if (!m_mouse_in_control) return;
                var nfi = this.FindNodeFromPoint(m_pt_in_canvas);
                if (this._HoverNode != null) {
                    this._HoverNode.OnMouseWheel(new MouseEventArgs(e.Button, e.Clicks,
                        (int)m_pt_in_canvas.X - this._HoverNode.Left,
                        (int)m_pt_in_canvas.Y - this._HoverNode.Top, e.Delta));
                    return;
                }
                int t = (int)DateTime.Now.Subtract(m_dt_vw).TotalMilliseconds;
                if (t <= 30) t = 40;
                else if (t <= 100) t = 20;
                else if (t <= 150) t = 10;
                else if (t <= 300) t = 4;
                else t = 2;
                this.MoveCanvas(this._CanvasOffsetX, m_real_canvas_y + (e.Delta < 0 ? -t : t), true);
                m_dt_vw = DateTime.Now;
            }*/
        }

        protected virtual void OnMouseHWheel(MouseEventArgs e) {
            if ((Control.ModifierKeys & Keys.Control) == Keys.Control) return;
            if (!m_mouse_in_control) return;
            if (this._HoverNode != null) {
                this._HoverNode.OnMouseWheel(new MouseEventArgs(e.Button, e.Clicks,
                    (int)m_pt_in_canvas.X - this._HoverNode.Left,
                    (int)m_pt_in_canvas.Y - this._HoverNode.Top, e.Delta));
                return;
            }
            int t = (int)DateTime.Now.Subtract(m_dt_hw).TotalMilliseconds;
            if (t <= 30) t = 40;
            else if (t <= 100) t = 20;
            else if (t <= 150) t = 10;
            else if (t <= 300) t = 4;
            else t = 2;
            this.MoveCanvas(m_real_canvas_x + (e.Delta > 0 ? -t : t), this._CanvasOffsetY, true);
            m_dt_hw = DateTime.Now;
        }
        //===========================for node other event==================================
        protected override void OnMouseClick(MouseEventArgs e) {
            base.OnMouseClick(e);
            if (this._ActiveNode != null && m_is_process_mouse_event) {
                if (!this.PointInRectangle(this._ActiveNode.Rectangle, m_pt_in_canvas.X, m_pt_in_canvas.Y)) return;

                PointF pointInCanvas = new PointF();
                pointInCanvas.X = ((e.X - this._CanvasOffsetX) / this._CanvasScale);
                pointInCanvas.Y = ((e.Y - this._CanvasOffsetY) / this._CanvasScale);
                NodeFindInfo nfi = this.FindNodeFromPoint(pointInCanvas);

                if (nfi.NodeOption != null)
                {
                    //System.Diagnostics.Debug.Assert(nfi.Node == this._ActiveNode);
                    //System.Diagnostics.Trace.WriteLine("Clearing active ctrl");

                    // If we hit an option, the option takes
                    // precedence so clear the active control.
                    this._ActiveNode.ClearActiveCtrl();
                }

                this._ActiveNode.OnMouseClick(new MouseEventArgs(e.Button, e.Clicks,
                    (int)m_pt_down_in_canvas.X - this._ActiveNode.Left,
                    (int)m_pt_down_in_canvas.Y - this._ActiveNode.Top, e.Delta));
            }
        }

        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e);
            if (this.CommentKeyDown(e)) return; //OpenCAGE: Escape stops placing a comment box
            if (e.KeyCode == Keys.Escape && e.Modifiers == Keys.None && this.CancelConnect()) { //OpenCAGE: and drops a link being drawn
                e.Handled = true;
                return;
            }
            if (this._ActiveNode != null) this._ActiveNode.OnKeyDown(e);
        }

        /// <summary>
        /// OpenCAGE: drop the link being drawn from a pin, if there is one (Escape does this). True when there was one.
        /// </summary>
        public bool CancelConnect() {
            if (m_ca != CanvasAction.ConnectOption) return false;
            m_ca = CanvasAction.None;
            m_connect_pan = m_connect_ending = false;
            this.Invalidate();
            return true;
        }

        protected override void OnKeyUp(KeyEventArgs e) {
            base.OnKeyUp(e);
            if (this._ActiveNode != null) this._ActiveNode.OnKeyUp(e);
            m_node_down = null;
        }

        protected override void OnKeyPress(KeyPressEventArgs e) {
            base.OnKeyPress(e);
            if (this._ActiveNode != null) this._ActiveNode.OnKeyPress(e);
        }

        #endregion

        protected override void OnDragEnter(DragEventArgs drgevent) {
            base.OnDragEnter(drgevent);
            if (this.DesignMode) return;
            if (drgevent.Data.GetDataPresent("STNodeType"))
                drgevent.Effect = DragDropEffects.Copy;
            else
                drgevent.Effect = DragDropEffects.None;

        }

        protected override void OnDragDrop(DragEventArgs drgevent) {
            base.OnDragDrop(drgevent);
            if (this.DesignMode) return;
            if (drgevent.Data.GetDataPresent("STNodeType")) {
                object data = drgevent.Data.GetData("STNodeType");
                if (!(data is Type)) return;
                var t = (Type)data;
                if (!t.IsSubclassOf(typeof(STNode))) return;
                STNode node = (STNode)Activator.CreateInstance((t));
                Point pt = new Point(drgevent.X, drgevent.Y);
                pt = this.PointToClient(pt);
                pt = this.ControlToCanvas(pt);
                node.Left = pt.X; node.Top = pt.Y;
                this.Nodes.Add(node);
            }
        }

        #region protected ----------------------------------------------------------------------------------------------------
        /// <summary>
        /// Occurs when the background grid lines are drawn.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        /// <param name="nWidth">Need to draw width</param>
        /// <param name="nHeight">Need to draw height</param>
        protected virtual void OnDrawGrid(DrawingTools dt, int nWidth, int nHeight) {
            Graphics g = dt.Graphics;
            //OpenCAGE: each pen's lines in one direction go in one path, drawn at once - hundreds of lines zoomed out, each its own
            //GDI+ call before. The same pixels: the lines of a direction never share one (the zoom keeps them 4px apart at least),
            //and the vertical ones are all down before any horizontal one crosses them, as they were.
            using (Pen p_2 = new Pen(Color.FromArgb(65, this._GridColor)))
            using (Pen p_1 = new Pen(Color.FromArgb(30, this._GridColor)))
            using (GraphicsPath strong = new GraphicsPath())
            using (GraphicsPath faint = new GraphicsPath()) {
                float nIncrement = (20 * this._CanvasScale);                      //The interval between the grids is drawn according to the scale
                int n = 5 - (int)(this._CanvasOffsetX / nIncrement);
                for (float f = this._CanvasOffsetX % nIncrement; f < nWidth; f += nIncrement) {
                    GraphicsPath path = n++ % 5 == 0 ? strong : faint;
                    path.StartFigure();
                    path.AddLine(f, 0, f, nHeight);
                }
                g.DrawPath(p_2, strong);
                g.DrawPath(p_1, faint);
                strong.Reset();
                faint.Reset();
                n = 5 - (int)(this._CanvasOffsetY / nIncrement);
                for (float f = this._CanvasOffsetY % nIncrement; f < nHeight; f += nIncrement) {
                    GraphicsPath path = n++ % 5 == 0 ? strong : faint;
                    path.StartFigure();
                    path.AddLine(0, f, nWidth, f);
                }
                g.DrawPath(p_2, strong);
                g.DrawPath(p_1, faint);
                //Two antennas at origin
                p_1.Color = Color.FromArgb(this._Nodes.Count == 0 ? 255 : 120, this._GridColor);
                g.DrawLine(p_1, this._CanvasOffsetX, 0, this._CanvasOffsetX, nHeight);
                g.DrawLine(p_1, 0, this._CanvasOffsetY, nWidth, this._CanvasOffsetY);
            }
        }
        /// <summary>
        /// Occurs when the Node is drawn.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        /// <param name="rect">Viewable canvas area size</param>
        protected virtual void OnDrawNode(DrawingTools dt, Rectangle rect) {
            m_lst_node_out.Clear(); //Clear the coordinates of the Node beyond the visual area
            m_lst_node_out_selected.Clear();
            bool asIcons = this.DrawsNodesAsIcons;
            float scale = this._CanvasScale;
            //Zoomed out, the selected, hovered and active rings are kept a couple of pixels wide on screen, or they vanish
            float ringWidth = asIcons ? Math.Max(2f, 2.5f / scale) : 2f;
            m_pen_border_active.Width = m_pen_border_hover.Width = m_pen_border_selected.Width = ringWidth;
            foreach (STNode n in this._Nodes) {
                if (!m_cull_to_clip || this.InPaintArea(NodePaintBounds(n), m_rect_clip_canvas, 0f)) {
                    if (this._ShowBorder) this.OnDrawNodeBorder(dt, n);
                    //OpenCAGE: zoomed out, a node the host gave an icon (of the plain kind, see CanDrawOutsideBody) is
                    //that icon on its colour; a repaint that misses its body needs only its dots
                    if (asIcons && n.IconId >= 0 && n.CanDrawOutsideBody) {
                        if (!this.InPaintArea(this.NodeBodyBounds(n, 1f), m_rect_clip_canvas, 0f)) n.DrawDots(dt);
                        else n.DrawAsIcon(dt, this.NodeIcon(n, scale), scale);
                    }
                    //OpenCAGE: a repaint that misses the node's body (the activity ticks along the lines into it) needs
                    //just its border and pins - far cheaper than all its text and fills
                    else if (m_cull_to_clip && n.CanDrawOutsideBody && !this.InPaintArea(this.NodeBodyBounds(n, 1f), m_rect_clip_canvas, 0f)) {
                        n.DrawOutsideBody(dt);
                    } else {
                        n.OnDrawNode(dt);                                       //Call Node to draw the main part of itself
                        if (!string.IsNullOrEmpty(n.Mark)) n.OnDrawMark(dt);    //Call Node to draw the Mark area by itself
                    }
                }
                if (!rect.IntersectsWith(n.Rectangle)) {
                    m_lst_node_out.Add(n.Location);                     //Determine whether this Node exceeds the visual area
                    //Selecting an entity selects every node for it, so this marks the ones being hunted for
                    if (n.IsSelected) m_lst_node_out_selected.Add(n.Location);
                }
            }
        }
        /// <summary>
        /// Occurs when the Node border is drawn.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        /// <param name="node">Target node</param>
        protected virtual void OnDrawNodeBorder(DrawingTools dt, STNode node) {
            
            if (mRoundedCornerRadius == -1)
                {
                    Image img_border = null;
                    if (m_nodes_being_dragged.Contains(node)) img_border = m_img_border_selected; // Multi-selection color for dragged nodes
                    else if (this._ActiveNode == node) img_border = m_img_border_active;
                    else if (node.IsSelected) img_border = m_img_border_selected;
                    else if (this._HoverNode == node) img_border = m_img_border_hover;
                    else img_border = m_img_border;
                    this.RenderBorder(dt.Graphics, node.Rectangle, img_border);
                    if (!string.IsNullOrEmpty(node.Mark)) this.RenderBorder(dt.Graphics, node.MarkRectangle, img_border);
                    if (img_border == m_img_border_hover) this.NoteHoverMark(this.HoverRingArea(node));
                }
                            else
                {
                    Rectangle borderRect = node.Rectangle;

                    Pen pen_border = null;
                    bool highlight = true;

                    if (m_nodes_being_dragged.Contains(node)) pen_border = m_pen_border_selected; // Multi-selection color for dragged nodes
                    else if (this._ActiveNode == node) pen_border = m_pen_border_active;
                    else if (node.IsSelected) pen_border = m_pen_border_selected;
                    else if (this._HoverNode == node) pen_border = m_pen_border_hover;
                    else
                    {
                        pen_border = m_pen_border;
                        highlight = false;
                    }

                if (highlight)
                {
                    //OpenCAGE: zoomed out the ring is wider (see OnDrawNode): out from the node by half of it, so the node doesn't cover it
                    int grow = Math.Max(2, (int)Math.Ceiling(pen_border.Width / 2f));
                    borderRect.Inflate(grow, grow);
                    RoundedCornerUtils.DrawRoundedRectangle(dt.Graphics, pen_border, borderRect, mRoundedCornerRadius + grow);
                    if (pen_border == m_pen_border_hover) this.NoteHoverMark(this.HoverRingArea(node));
                }
                else
                {
                    //borderRect.X += 2;
                    //borderRect.Y += 1;
                    RoundedCornerUtils.DrawRoundedRectangle(dt.Graphics, pen_border, borderRect, mRoundedCornerRadius);
                }
            }
        }
        /// <summary>
        /// Occurs when drawing a connected path.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        protected virtual void OnDrawConnectedLine(DrawingTools dt) {
            Graphics g = dt.Graphics;
            g.SmoothingMode = SmoothingMode.HighQuality;
            m_p_line_hover.Color = Color.FromArgb(50, 0, 0, 0);
            var t = typeof(object);
            float hitInflate = Math.Max(m_p_line_hover.Width * 0.5f, 2f);
            RectangleF visibleCanvas = this.GetVisibleCanvasBounds(50f);
            //OpenCAGE: the lines the provider lights up are gathered here and drawn over the rest below
            Func<STNodeOption, STNodeOption, ConnectionActivity> activityProvider = this.ConnectionActivityProvider;
            m_lst_activity.Clear();
            m_route_dots.Clear(); //OpenCAGE: the reroute points to draw over the lines (STNodeEditor.Reroutes.cs)
            this.SetActivityPenWidths();
            float activityPad = m_activity_glow_width * s_activity_glow_layers[0] / 2f + 2f / this._CanvasScale;
            RectangleF clip = m_rect_clip_canvas;
            clip.Inflate(activityPad, activityPad);
            foreach (STNode n in this._Nodes)
            {
                var allOutputOptions = n.OutputOptions.Cast<STNodeOption>()
                                        .Concat(n.TopOptions.Cast<STNodeOption>())
                                        .Concat(n.BottomOptions.Cast<STNodeOption>());

                foreach (STNodeOption op in allOutputOptions)
                {
                    if (op == STNodeOption.Empty) continue;
                    
                    Color usualColor;
                    if (op.DotColor != Color.Transparent)
                        usualColor = op.DotColor;
                    else
                    {
                        if (op.DataType == t)
                            usualColor = this._UnknownTypeColor;
                        else
                            usualColor = this._TypeColor.ContainsKey(op.DataType) ? this._TypeColor[op.DataType] : this._UnknownTypeColor;
                    }

                    bool isVertical = n.TopOptions.Contains(op) || n.BottomOptions.Contains(op);
                    bool isTop = n.TopOptions.Contains(op);

                    foreach (var v in op.ConnectedOption)
                    {
                        m_p_line.Color = usualColor;
                        if (this.ConnectionColorOverride != null)
                        {
                            Color overridden = this.ConnectionColorOverride(op, v);
                            if (!overridden.IsEmpty)
                                m_p_line.Color = overridden;
                        }

                        PointF startPt = new PointF(op.DotLeft + op.DotSize / 2f, op.DotTop + op.DotSize / 2f);
                        PointF endPt = new PointF(v.DotLeft + v.DotSize / 2f, v.DotTop + v.DotSize / 2f);
                        bool askedActivity = false;
                        ConnectionActivity activity = ConnectionActivity.None;

                        //OpenCAGE: a line with reroute points runs through them, a piece at a time, drawn from its feeding end
                        //(a top pin's line is met again from the bottom pin it feeds: that end leaves it be)
                        List<PointF> route = this.RouteOf(op, v);
                        if (route != null)
                        {
                            if (!Feeds(op)) continue;
                            m_route_dots.Add(new RouteDots() { Key = (op, v), Points = route, Colour = m_p_line.Color });
                            PointF pieceStart = startPt;
                            for (int piece = 0; piece <= route.Count; piece++)
                            {
                                PointF pieceEnd = piece < route.Count ? route[piece] : endPt;
                                PointF q0, q1, q2, q3;
                                this.GetRoutePieceBezierPoints(pieceStart, pieceEnd, isVertical, out q0, out q1, out q2, out q3);
                                DrawLinePiece(op, v, q0, q1, q2, q3, piece, ref askedActivity, ref activity);
                                pieceStart = pieceEnd;
                            }
                            continue;
                        }

                        // Check if this is a self-connection (both options belong to the same node)
                        bool isSelfConnection = op.Owner == v.Owner;
                        float curvature = isSelfConnection ? _Curvature * _SelfConnectionCurvatureMultiplier : _Curvature;

                        PointF p0, p1, p2, p3;
                        if (isVertical)
                            GetVerticalBezierPoints(startPt, endPt, curvature, isTop, out p0, out p1, out p2, out p3);
                        else
                            GetHorizontalBezierPoints(startPt, endPt, curvature, out p0, out p1, out p2, out p3);
                        DrawLinePiece(op, v, p0, p1, p2, p3, 0, ref askedActivity, ref activity);
                    }
                }
            }
            this.DrawConnectionActivity(g);
            m_p_line_hover.Color = this._HighLineColor;
            if (m_gp_hover != null)
            {
                try
                {
                    foreach (GraphicsPath piece in this.PiecesOfLine(m_gp_hover)) //OpenCAGE: every piece of a rerouted line
                        g.DrawPath(m_p_line_hover, piece);
                    this.NoteHoverMark(this.HoverLinkArea(m_gp_hover));
                }
                catch (Exception) { }
            }
            m_is_buildpath = false;

            //A line (or one piece of a rerouted one, from its feeding pin or the reroute point before it): drawn where this
            //paint repaints, its path kept for hit-testing while the paths are rebuilt, and gathered for the activity glow
            void DrawLinePiece(STNodeOption lineFrom, STNodeOption lineTo, PointF c0, PointF c1, PointF c2, PointF c3, int pieceIndex, ref bool asked, ref ConnectionActivity lineActivity)
            {
                RectangleF drawBounds = BoundsFromControlPoints(c0, c1, c2, c3, 0f);
                bool onScreen = drawBounds.IntersectsWith(visibleCanvas);
                bool inClip = onScreen && (!m_cull_to_clip || this.InPaintArea(drawBounds, clip, activityPad));

                if (inClip)
                {
                    g.DrawBezier(m_p_line_hover, c0, c1, c2, c3);
                    g.DrawBezier(m_p_line, c0, c1, c2, c3);
                }
                if (m_is_buildpath)
                {
                    ConnectionInfo ci = new ConnectionInfo() {
                        Output = lineFrom,
                        Input = lineTo,
                        P0 = c0, P1 = c1, P2 = c2, P3 = c3,
                        HitBounds = BoundsFromControlPoints(c0, c1, c2, c3, hitInflate),
                        Piece = pieceIndex
                    };
                    m_dic_gp_info.Add(CreateBezierPath(c0, c1, c2, c3), ci);
                }

                //OpenCAGE: every glowing line on screen counts towards ActivityBounds and InvalidateActivity,
                //drawn here or not, so a repaint of part of the canvas cannot shrink what the next animation
                //tick repaints
                if (activityProvider != null && onScreen)
                {
                    if (!asked)
                    {
                        asked = true;
                        try {
                            lineActivity = activityProvider(lineFrom, lineTo);
                        } catch (Exception) {
                            lineActivity = ConnectionActivity.None; //A host fault must not stop the canvas painting
                        }
                    }
                    if (lineActivity.Glow > 0f || lineActivity.Lit)
                    {
                        if (lineActivity.Glow > 0f && m_cull_to_clip)
                            this.AddActivityRects(c0, c1, c2, c3, activityPad);
                        if (inClip)
                        {
                            m_lst_activity.Add(new ActivityLine() {
                                P0 = c0, P1 = c1, P2 = c2, P3 = c3,
                                Activity = lineActivity,
                                UsualColor = m_p_line.Color
                            });
                        }
                    }
                }
            }
        }
        /// <summary>
        /// Occurs when drawing the Mark details.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        protected virtual void OnDrawMark(DrawingTools dt) {
            Graphics g = dt.Graphics;
            SizeF sz = g.MeasureString(m_find.Mark, this.Font);             //Confirm the required size of the text
            Rectangle rect = new Rectangle(m_pt_in_control.X + 15,
                m_pt_in_control.Y + 10,
                (int)sz.Width + 6,
                4 + (this.Font.Height + 4) * m_find.MarkLines.Length);      //sz.Height does not consider the line spacing of the text, so here the height is calculated by itself

            if (rect.Right > this.Width) rect.X = this.Width - rect.Width;
            if (rect.Bottom > this.Height) rect.Y = this.Height - rect.Height;
            if (rect.X < 0) rect.X = 0;
            if (rect.Y < 0) rect.Y = 0;

            dt.SolidBrush.Color = this._MarkBackColor;
            g.SmoothingMode = SmoothingMode.None;
            g.FillRectangle(dt.SolidBrush, rect);                             //Draw background area
            rect.Width--; rect.Height--;
            dt.Pen.Color = Color.FromArgb(255, this._MarkBackColor);
            g.DrawRectangle(dt.Pen, rect);
            dt.SolidBrush.Color = this._MarkForeColor;

            m_sf.LineAlignment = StringAlignment.Center;
            //g.SmoothingMode = SmoothingMode.HighQuality;
            rect.X += 2; rect.Width -= 3;
            rect.Height = this.Font.Height + 4;
            int nY = rect.Y + 2;
            for (int i = 0; i < m_find.MarkLines.Length; i++) {             //Draw text
                rect.Y = nY + i * (this.Font.Height + 4);
                g.DrawString(m_find.MarkLines[i], this.Font, dt.SolidBrush, rect, m_sf);
            }
        }
        /// <summary>
        /// OpenCAGE: zoomed out past NodeIconZoom, where a node's own text is too small to read, the name of the node under
        /// the mouse (and its subtitle under it, smaller): large and bold on a half see-through backing, just above the
        /// node - below it when there's no room above - and over any nodes there. Not while a link or a box is being drawn.
        /// Drawn in control coordinates, last, so a repaint of part of the view redraws its part of the name too.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        protected virtual void OnDrawHoveredNodeName(DrawingTools dt) {
            STNode node = this._HoverNode;
            if (node == null || node.Owner != this || !m_mouse_in_control) return;
            if (m_ca != CanvasAction.None && m_ca != CanvasAction.MoveNode) return;
            string name = node.Title, detail = node.SubTitle;
            if (string.IsNullOrWhiteSpace(name)) {
                name = detail;
                detail = null;
            }
            if (string.IsNullOrWhiteSpace(name)) return;
            if (string.IsNullOrWhiteSpace(detail)) detail = null;

            if (m_font_hover_from != this.Font) {
                if (m_font_hover_name != null) m_font_hover_name.Dispose();
                if (m_font_hover_detail != null) m_font_hover_detail.Dispose();
                m_font_hover_name = new Font(this.Font.FontFamily, this.Font.Size * 1.75f, FontStyle.Bold, this.Font.Unit);
                m_font_hover_detail = new Font(this.Font.FontFamily, this.Font.Size * 1.15f, FontStyle.Regular, this.Font.Unit);
                m_font_hover_from = this.Font;
            }

            const int padX = 8, padY = 4, gap = 6, margin = 4;
            Graphics g = dt.Graphics;
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap)) {
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.LineAlignment = StringAlignment.Center;
                sf.Alignment = StringAlignment.Center;

                SizeF nameSize = g.MeasureString(name, m_font_hover_name, PointF.Empty, sf);
                SizeF detailSize = detail == null ? SizeF.Empty : g.MeasureString(detail, m_font_hover_detail, PointF.Empty, sf);
                //A name wider than the view is cut short with "..."
                int textWidth = Math.Min((int)Math.Ceiling(Math.Max(nameSize.Width, detailSize.Width)), this.Width - 2 * (margin + padX));
                if (textWidth < 16) return;
                int nameHeight = (int)Math.Ceiling(nameSize.Height), detailHeight = (int)Math.Ceiling(detailSize.Height);

                Rectangle around = this.CanvasToControl(node.Rectangle);
                Rectangle box = new Rectangle(0, 0, textWidth + 2 * padX, nameHeight + detailHeight + 2 * padY);
                box.X = around.X + (around.Width - box.Width) / 2;
                box.Y = around.Y - gap - box.Height;
                if (box.Y < margin) box.Y = around.Bottom + gap;
                box.X = Math.Max(margin, Math.Min(box.X, this.Width - margin - box.Width));
                box.Y = Math.Max(margin, Math.Min(box.Y, this.Height - margin - box.Height));

                dt.SolidBrush.Color = Color.FromArgb(128, Color.Black);
                RoundedCornerUtils.FillRoundedRectangle(g, dt.SolidBrush, box, 4);
                dt.SolidBrush.Color = Color.White;
                g.DrawString(name, m_font_hover_name, dt.SolidBrush, new RectangleF(box.X + padX, box.Y + padY, textWidth, nameHeight), sf);
                if (detail != null) {
                    dt.SolidBrush.Color = Color.FromArgb(215, 215, 215);
                    g.DrawString(detail, m_font_hover_detail, dt.SolidBrush, new RectangleF(box.X + padX, box.Y + padY + nameHeight, textWidth, detailHeight), sf);
                }
            }
        }
        /// <summary>
        /// Occurs when the alignment guide line needs to be displayed when moving the Node.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        /// <param name="mi">Matching magnet information</param>
        protected virtual void OnDrawMagnet(DrawingTools dt, MagnetInfo mi) {
            if (this._ActiveNode == null) return;
            Graphics g = dt.Graphics;
            Pen pen = m_drawing_tools.Pen;
            SolidBrush brush = dt.SolidBrush;
            pen.Color = this._MagnetColor;
            brush.Color = Color.FromArgb(this._MagnetColor.A / 3, this._MagnetColor);
            g.SmoothingMode = SmoothingMode.None;
            int nL = this._ActiveNode.Left, nMX = this._ActiveNode.Left + this._ActiveNode.Width / 2, nR = this._ActiveNode.Right;
            int nT = this._ActiveNode.Top, nMY = this._ActiveNode.Top + this._ActiveNode.Height / 2, nB = this._ActiveNode.Bottom;
            if (mi.XMatched) g.DrawLine(pen, this.CanvasToControl(mi.X, true), 0, this.CanvasToControl(mi.X, true), this.Height);
            if (mi.YMatched) g.DrawLine(pen, 0, this.CanvasToControl(mi.Y, false), this.Width, this.CanvasToControl(mi.Y, false));
            g.TranslateTransform(this._CanvasOffsetX, this._CanvasOffsetY); //Move the coordinate system
            g.ScaleTransform(this._CanvasScale, this._CanvasScale);         //Scale the drawing surface
            if (mi.XMatched) {
                //g.DrawLine(pen, this.CanvasToControl(mi.X, true), 0, this.CanvasToControl(mi.X, true), this.Height);
                foreach (STNode n in this._Nodes) {
                    if (n.Left == mi.X || n.Right == mi.X || n.Left + n.Width / 2 == mi.X) {
                        //g.DrawRectangle(pen, n.Left, n.Top, n.Width - 1, n.Height - 1);
                        if (mRoundedCornerRadius == -1)
                        {
                            g.FillRectangle(brush, n.Rectangle);
                        }
                        else
                        {
                            RoundedCornerUtils.FillRoundedRectangle(g, brush, n.Rectangle, mRoundedCornerRadius);
                        }
                    }
                }
            }
            if (mi.YMatched) {
                //g.DrawLine(pen, 0, this.CanvasToControl(mi.Y, false), this.Width, this.CanvasToControl(mi.Y, false));
                foreach (STNode n in this._Nodes) {
                    if (n.Top == mi.Y || n.Bottom == mi.Y || n.Top + n.Height / 2 == mi.Y) {
                        //g.DrawRectangle(pen, n.Left, n.Top, n.Width - 1, n.Height - 1);
                        if (mRoundedCornerRadius == -1)
                        {
                            g.FillRectangle(brush, n.Rectangle);
                        }
                        else
                        {
                            RoundedCornerUtils.FillRoundedRectangle(g, brush, n.Rectangle, mRoundedCornerRadius);
                        }
                    }
                }
            }
            g.ResetTransform();
        }
        /// <summary>
        /// Draw selected rectangular area.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        /// <param name="rectf">Rectangular area located on the control</param>
        protected virtual void OnDrawSelectedRectangle(DrawingTools dt, RectangleF rectf) {
            Graphics g = dt.Graphics;
            SolidBrush brush = dt.SolidBrush;
            dt.Pen.Color = this._SelectedRectangleColor;
            g.DrawRectangle(dt.Pen, rectf.Left, rectf.Y, rectf.Width, rectf.Height);
            brush.Color = Color.FromArgb(this._SelectedRectangleColor.A / 3, this._SelectedRectangleColor);
            g.FillRectangle(brush, this.CanvasToControl(m_rect_select));
        }
        /// <summary>
        /// Draw the Node position prompt message beyond the visual area.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        /// <param name="sz">Tip box margin</param>
        /// <param name="lstPts">Node location information beyond the visual area</param>
        protected virtual void OnDrawNodeOutLocation(DrawingTools dt, Size sz, List<Point> lstPts) {
            Graphics g = dt.Graphics;
            SolidBrush brush = dt.SolidBrush;
            brush.Color = this._LocationBackColor;
            g.SmoothingMode = SmoothingMode.None;
            if (lstPts.Count == this._Nodes.Count && this._Nodes.Count != 0) {  //If the number of excesses is as much as the number of sets, all are exceeded. Draw an outer rectangle
                g.FillRectangle(brush, this.CanvasToControl(this._CanvasValidBounds));
            }
            g.FillRectangle(brush, 0, 0, 4, sz.Height);                       //Draw a four-sided background
            g.FillRectangle(brush, sz.Width - 4, 0, 4, sz.Height);
            g.FillRectangle(brush, 4, 0, sz.Width - 8, 4);
            g.FillRectangle(brush, 4, sz.Height - 4, sz.Width - 8, 4);
            brush.Color = this._LocationForeColor;
            foreach (var v in lstPts) {                                         //Draw points
                var pt = this.CanvasToControl(v);
                if (pt.X < 0) pt.X = 0;
                if (pt.Y < 0) pt.Y = 0;
                if (pt.X > sz.Width) pt.X = sz.Width - 4;
                if (pt.Y > sz.Height) pt.Y = sz.Height - 4;
                g.FillRectangle(brush, pt.X, pt.Y, 4, 4);
            }

            this.OnDrawSelectedNodeOutLocation(dt, sz);
        }

        /// <summary>
        /// Draw an arrow at the canvas edge for every selected node that is off screen, pointing the
        /// way you would have to pan to reach it.
        ///
        /// The plain dots mark every off-screen node equally, which is no help when hunting for the
        /// several nodes that share the selected entity - these are drawn over the top of them in the
        /// highlight colour so the ones that matter can be picked out at a glance.
        /// </summary>
        protected virtual void OnDrawSelectedNodeOutLocation(DrawingTools dt, Size sz) {
            if (m_lst_node_out_selected.Count == 0) return;

            const float tipLength = 11f;    //How far the arrow reaches in from the edge
            const float halfWidth = 6f;
            const float edgeInset = 3f;     //Sits the tip within the edge band rather than half off it

            Graphics g = dt.Graphics;
            SolidBrush brush = dt.SolidBrush;
            brush.Color = this._LocationSelectedColor;

            SmoothingMode previousMode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.HighQuality;

            foreach (var v in m_lst_node_out_selected) {
                Point target = this.CanvasToControl(v);

                //Pin the arrow to the edge the node lies beyond
                float x = target.X, y = target.Y;
                if (x < edgeInset) x = edgeInset;
                if (y < edgeInset) y = edgeInset;
                if (x > sz.Width - edgeInset) x = sz.Width - edgeInset;
                if (y > sz.Height - edgeInset) y = sz.Height - edgeInset;

                //Point it from the edge back out towards where the node actually is, so a node off a
                //corner gets a diagonal arrow rather than being forced to one side
                float dx = target.X - x;
                float dy = target.Y - y;
                float length = (float)Math.Sqrt((dx * dx) + (dy * dy));
                if (length < 0.0001f) continue; //On screen after all - nothing to point at
                dx /= length;
                dy /= length;

                //Tip sits on the edge with the body inside the canvas, so none of it is clipped away
                PointF tip = new PointF(x, y);
                PointF tail = new PointF(x - (dx * tipLength), y - (dy * tipLength));
                PointF perpendicular = new PointF(-dy * halfWidth, dx * halfWidth);
                PointF[] arrow = new PointF[]
                {
                    tip,
                    new PointF(tail.X + perpendicular.X, tail.Y + perpendicular.Y),
                    new PointF(tail.X - perpendicular.X, tail.Y - perpendicular.Y),
                };

                g.FillPolygon(brush, arrow);
            }

            g.SmoothingMode = previousMode;
        }
        /// <summary>
        /// Drawing prompt message.
        /// </summary>
        /// <param name="dt">Drawing tools</param>
        /// <param name="rect">Need to draw area</param>
        /// <param name="strText">Need to draw text</param>
        /// <param name="foreColor">Information foreground</param>
        /// <param name="backColor">Information background color</param>
        /// <param name="al">Information location</param>
        protected virtual void OnDrawAlert(DrawingTools dt, Rectangle rect, string strText, Color foreColor, Color backColor, AlertLocation al) {
            if (m_alpha_alert == 0) return;
            Graphics g = dt.Graphics;
            SolidBrush brush = dt.SolidBrush;

            g.SmoothingMode = SmoothingMode.None;
            brush.Color = backColor;
            dt.Pen.Color = brush.Color;
            g.FillRectangle(brush, rect);
            g.DrawRectangle(dt.Pen, rect.Left, rect.Top, rect.Width - 1, rect.Height - 1);

            brush.Color = foreColor;
            m_sf.Alignment = StringAlignment.Center;
            m_sf.LineAlignment = StringAlignment.Center;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawString(strText, this.Font, brush, rect, m_sf);
        }
        /// <summary>
        /// Rectangular area that needs to be drawn to get the prompt information.
        /// </summary>
        /// <param name="g">Drawing surface</param>
        /// <param name="strText">Need to draw text</param>
        /// <param name="al">Information location</param>
        /// <returns>Rectangular area</returns>
        protected virtual Rectangle GetAlertRectangle(Graphics g, string strText, AlertLocation al) {
            SizeF szf = g.MeasureString(m_str_alert, this.Font);
            Size sz = new Size((int)Math.Round(szf.Width + 10), (int)Math.Round(szf.Height + 4));
            Rectangle rect = new Rectangle(4, this.Height - sz.Height - 4, sz.Width, sz.Height);

            switch (al) {
                case AlertLocation.Left:
                    rect.Y = (this.Height - sz.Height) >> 1;
                    break;
                case AlertLocation.Top:
                    rect.Y = 4;
                    rect.X = (this.Width - sz.Width) >> 1;
                    break;
                case AlertLocation.Right:
                    rect.X = this.Width - sz.Width - 4;
                    rect.Y = (this.Height - sz.Height) >> 1;
                    break;
                case AlertLocation.Bottom:
                    rect.X = (this.Width - sz.Width) >> 1;
                    break;
                case AlertLocation.Center:
                    rect.X = (this.Width - sz.Width) >> 1;
                    rect.Y = (this.Height - sz.Height) >> 1;
                    break;
                case AlertLocation.LeftTop:
                    rect.X = rect.Y = 4;
                    break;
                case AlertLocation.RightTop:
                    rect.Y = 4;
                    rect.X = this.Width - sz.Width - 4;
                    break;
                case AlertLocation.RightBottom:
                    rect.X = this.Width - sz.Width - 4;
                    break;
            }
            return rect;
        }

        #endregion protected

        #region internal

        internal void BuildLinePath() {
            foreach (var v in m_dic_gp_info) v.Key.Dispose();
            m_dic_gp_info.Clear();
            m_is_buildpath = true;
            this.Invalidate();
        }

        internal void OnDrawAlert(Graphics g) {
            m_rect_alert = this.GetAlertRectangle(g, m_str_alert, m_al);
            Color clr_fore = Color.FromArgb((int)((float)m_alpha_alert / 255 * m_forecolor_alert.A), m_forecolor_alert);
            Color clr_back = Color.FromArgb((int)((float)m_alpha_alert / 255 * m_backcolor_alert.A), m_backcolor_alert);
            this.OnDrawAlert(m_drawing_tools, m_rect_alert, m_str_alert, clr_fore, clr_back, m_al);
        }

        internal void InternalAddSelectedNode(STNode node) {
            node.IsSelected = true;
            lock (m_hs_node_selected) m_hs_node_selected.Add(node);
        }

        internal void InternalRemoveSelectedNode(STNode node) {
            node.IsSelected = false;
            lock (m_hs_node_selected) m_hs_node_selected.Remove(node);
        }

        /// <summary>
        /// Sets the visual selection state of a node without raising the SelectedChanged event.
        /// This is used for multi-selection and dragging scenarios.
        /// </summary>
        /// <param name="node">The node to set selection for</param>
        /// <param name="selected">Whether the node should be visually selected</param>
        internal void SetVisualSelection(STNode node, bool selected) {
            if (selected)
            {
                node.IsSelected = true;
                lock (m_hs_node_selected) {
                    m_hs_node_selected.Add(node);
                }
            }
            else
            {
                node.IsSelected = false;
                lock (m_hs_node_selected) {
                    m_hs_node_selected.Remove(node);
                }
            }
            
            this.Invalidate();
        }

        #endregion internal

        #region private -----------------------------------------------------------------------------------------------------

        private void CanvasMoveTimer_Tick(object sender, EventArgs e) {
            bool bRedraw = false;
            if (m_real_canvas_x != this._CanvasOffsetX) {
                float nx = m_real_canvas_x - this._CanvasOffsetX;
                float n = Math.Abs(nx) / 10;
                float nTemp = Math.Abs(nx);
                if (nTemp <= 4) n = 1;
                else if (nTemp <= 12) n = 2;
                else if (nTemp <= 30) n = 3;
                if (nTemp < 1) this._CanvasOffsetX = m_real_canvas_x;
                else
                    this._CanvasOffsetX += nx > 0 ? n : -n;
                bRedraw = true;
            }
            if (m_real_canvas_y != this._CanvasOffsetY) {
                float ny = m_real_canvas_y - this._CanvasOffsetY;
                float n = Math.Abs(ny) / 10;
                float nTemp = Math.Abs(ny);
                if (nTemp <= 4) n = 1;
                else if (nTemp <= 12) n = 2;
                else if (nTemp <= 30) n = 3;
                if (nTemp < 1)
                    this._CanvasOffsetY = m_real_canvas_y;
                else
                    this._CanvasOffsetY += ny > 0 ? n : -n;
                bRedraw = true;
            }
            if (bRedraw) {
                m_pt_canvas_old.X = this._CanvasOffsetX;
                m_pt_canvas_old.Y = this._CanvasOffsetY;
                this.Invalidate();
            } else if (m_canvas_move_timer != null) {
                m_canvas_move_timer.Stop();
            }
        }

        private void StartCanvasMoveAnimation() {
            if (m_canvas_move_timer == null || m_canvas_move_timer.Enabled)
                return;
            m_canvas_move_timer.Start();
        }

        /* This was a thread per editor that looped forever, started when the control was created. Nothing ever
           stopped it, so every flowgraph page opened left one behind - and it held the editor, and every node on
           it, alive with it: a long session of opening composites ran to hundreds of threads. */
        private void StartAlertTimer() {
            if (this.IsDisposed) return;
            if (this.InvokeRequired) {
                try {
                    this.BeginInvoke(new MethodInvoker(this.StartAlertTimer));
                } catch (InvalidOperationException) {
                    //The handle went while this was on its way: there is nothing left to fade
                }
                return;
            }
            if (m_alert_timer == null) {
                m_alert_timer = new System.Windows.Forms.Timer { Interval = 50 };
                m_alert_timer.Tick += this.AlertTimer_Tick;
            }
            m_alert_timer.Start();
        }

        private void AlertTimer_Tick(object sender, EventArgs e) {
            int nTime = m_time_alert - (int)DateTime.Now.Subtract(m_dt_alert).TotalMilliseconds;
            if (nTime > 0)
                return; //Still showing in full
            if (nTime < -1000) {
                m_alert_timer.Stop();
                if (m_alpha_alert != 0) {
                    m_alpha_alert = 0;
                    this.Invalidate();
                }
                return;
            }
            m_alpha_alert = (int)(255 - (-nTime / 1000F) * 255);
            this.Invalidate(m_rect_alert);
        }

        private Image CreateBorderImage(Color clr) {
            Image img = new Bitmap(12, 12);
            using (Graphics g = Graphics.FromImage(img)) {
                g.SmoothingMode = SmoothingMode.HighQuality;
                using (GraphicsPath gp = new GraphicsPath()) {
                    gp.AddEllipse(new Rectangle(0, 0, 11, 11));
                    using (PathGradientBrush b = new PathGradientBrush(gp)) {
                        b.CenterColor = Color.FromArgb(200, clr);
                        b.SurroundColors = new Color[] { Color.FromArgb(10, clr) };
                        g.FillPath(b, gp);
                    }
                }
            }
            return img;
        }

        private void StartConnect(STNodeOption op) {
            m_pt_dot_down = new PointF(op.DotLeft + op.DotSize / 2f, op.DotTop + op.DotSize / 2f);
            m_ca = CanvasAction.ConnectOption;
            m_option_down = op;
            m_pt_connect_press = m_pt_down_in_control; //(called from the press on the pin)
        }

        private void MoveNode(Point pt) {
            int nX = (int)((pt.X - m_pt_down_in_control.X) / this._CanvasScale);
            int nY = (int)((pt.Y - m_pt_down_in_control.Y) / this._CanvasScale);
            lock (m_hs_node_selected) {
                foreach (STNode v in m_hs_node_selected) {
                    if (!v.IsSelected)
                        continue;
                    v.Left = m_dic_pt_selected[v].X + nX;
                    v.Top = m_dic_pt_selected[v].Y + nY;
                }
                if (this._ShowMagnet) {
                    MagnetInfo mi = this.CheckMagnet(this._ActiveNode); //magnet is what we should hijack to highlight related nodes
                    if (mi.XMatched) {
                        foreach (STNode v in m_hs_node_selected)
                        {
                            if (!v.IsSelected)
                                continue;
                            v.Left -= mi.OffsetX;
                        }
                    }
                    if (mi.YMatched) {
                        foreach (STNode v in m_hs_node_selected)
                        {
                            if (!v.IsSelected)
                                continue;
                            v.Top -= mi.OffsetY;
                        }
                    }
                }
            }
            this.MoveRoutesWithNodes(); //OpenCAGE
            this.Invalidate();
        }

        protected internal virtual void BuildBounds() {
            if (this._Nodes.Count == 0) {
                this._CanvasValidBounds = this.ControlToCanvas(this.DisplayRectangle);
                return;
            }
            int x = int.MaxValue;
            int y = int.MaxValue;
            int r = int.MinValue;
            int b = int.MinValue;
            foreach (STNode n in this._Nodes) {
                if (x > n.Left) x = n.Left;
                if (y > n.Top) y = n.Top;
                if (r < n.Right) r = n.Right;
                if (b < n.Bottom) b = n.Bottom;
            }
            this._CanvasValidBounds.X = x - 60;
            this._CanvasValidBounds.Y = y - 60;
            this._CanvasValidBounds.Width = r - x + 120;
            this._CanvasValidBounds.Height = b - y + 120;
        }

        private bool PointInRectangle(Rectangle rect, float x, float y) {
            if (x < rect.Left) return false;
            if (x > rect.Right) return false;
            if (y < rect.Top) return false;
            if (y > rect.Bottom) return false;
            return true;
        }

        private void BuildMagnetLocation() {
            m_lst_magnet_x.Clear();
            m_lst_magnet_y.Clear();
            foreach (STNode v in this._Nodes) {
                if (v.IsSelected) continue;
                m_lst_magnet_x.Add(v.Left);
                m_lst_magnet_x.Add(v.Left + v.Width / 2);
                m_lst_magnet_x.Add(v.Left + v.Width);
                m_lst_magnet_y.Add(v.Top);
                m_lst_magnet_y.Add(v.Top + v.Height / 2);
                m_lst_magnet_y.Add(v.Top + v.Height);
            }
        }

        private MagnetInfo CheckMagnet(STNode node) {
            m_mi.XMatched = m_mi.YMatched = false;
            m_lst_magnet_mx.Clear();
            m_lst_magnet_my.Clear();

            if (node == null) return m_mi;

            m_lst_magnet_mx.Add(node.Left + node.Width / 2);
            m_lst_magnet_mx.Add(node.Left);
            m_lst_magnet_mx.Add(node.Left + node.Width);
            m_lst_magnet_my.Add(node.Top + node.Height / 2);
            m_lst_magnet_my.Add(node.Top);
            m_lst_magnet_my.Add(node.Top + node.Height);

            bool bFlag = false;
            foreach (var mx in m_lst_magnet_mx) {
                foreach (var x in m_lst_magnet_x) {
                    if (Math.Abs(mx - x) <= 5) {
                        bFlag = true;
                        m_mi.X = x;
                        m_mi.OffsetX = mx - x;
                        m_mi.XMatched = true;
                        break;
                    }
                }
                if (bFlag) break;
            }
            bFlag = false;
            foreach (var my in m_lst_magnet_my) {
                foreach (var y in m_lst_magnet_y) {
                    if (Math.Abs(my - y) <= 5) {
                        bFlag = true;
                        m_mi.Y = y;
                        m_mi.OffsetY = my - y;
                        m_mi.YMatched = true;
                        break;
                    }
                }
                if (bFlag) break;
            }
            return m_mi;
        }

        //OpenCAGE: the activity pens are sized in canvas pixels like every other line, but never thinner on screen
        //than this, so a page zoomed right out still shows which links are firing. A picture of the canvas
        //(GetCanvasImage, drawn at its own scale whatever the zoom on screen) gets the widths at 100%.
        private void SetActivityPenWidths() {
            float scale = m_cull_to_clip && this._CanvasScale > 0f ? this._CanvasScale : 1f;
            m_activity_glow_width = Math.Max(9f, 6f / scale);
            m_p_activity_line.Width = Math.Max(2.5f, 2f / scale);
            m_p_activity_dash.Width = Math.Max(2f, 1.5f / scale);
        }

        /* OpenCAGE: draw the lines ConnectionActivityProvider lit up (gathered by OnDrawConnectedLine), over all the
           others: first every glow, so no glow washes over another active line, then the lines themselves - in their
           activity colour while they glow, fading to a dim shade of it once only lit (or back to their usual colour
           if not lit) - then dashes, a light tint of it, marching along the glowing ones the way the activity went. */
        private void DrawConnectionActivity(Graphics g) {
            if (m_lst_activity.Count == 0) return;
            //The glow is a few see-through strokes, widest and faintest first, so it fades out from the line
            for (int layer = 0; layer < s_activity_glow_layers.Length; layer += 2) {
                m_p_activity_glow.Width = m_activity_glow_width * s_activity_glow_layers[layer];
                for (int i = 0; i < m_lst_activity.Count; i++) {
                    ActivityLine l = m_lst_activity[i];
                    if (!(l.Activity.Glow > 0f)) continue;
                    float glow = Math.Min(l.Activity.Glow, 1f);
                    m_p_activity_glow.Color = Color.FromArgb((int)(s_activity_glow_layers[layer + 1] * glow), this.ActivityColourOf(l.Activity));
                    g.DrawBezier(m_p_activity_glow, l.P0, l.P1, l.P2, l.P3);
                }
            }
            for (int i = 0; i < m_lst_activity.Count; i++) {
                ActivityLine l = m_lst_activity[i];
                float glow = l.Activity.Glow > 0f ? Math.Min(l.Activity.Glow, 1f) : 0f;
                Color active = this.ActivityColourOf(l.Activity);
                //(the dim shade is three quarters of the way from the background: a cyan-blue data link stays apart
                //from the usual blue ones when only lit)
                m_p_activity_line.Color = LerpColour(l.Activity.Lit ? LerpColour(this.BackColor, active, 0.75f) : l.UsualColor, active, glow);
                g.DrawBezier(m_p_activity_line, l.P0, l.P1, l.P2, l.P3);
            }
            //The dash offset is in pen widths: measuring the phase against the 100% zoom width keeps the dashes
            //moving the same number of pattern lengths a second whatever their width
            float period = 0f;
            for (int i = 0; i < s_activity_dash_pattern.Length; i++) period += s_activity_dash_pattern[i];
            float offset = (this.ActivityPhase / 2f) % period;
            if (offset < 0f) offset += period;
            m_p_activity_dash.DashOffset = period - offset;
            for (int i = 0; i < m_lst_activity.Count; i++) {
                ActivityLine l = m_lst_activity[i];
                if (!(l.Activity.Glow > 0f)) continue;
                float glow = Math.Min(l.Activity.Glow, 1f);
                m_p_activity_dash.Color = Color.FromArgb((int)(255 * Math.Min(1f, glow * 2f)), LerpColour(this.ActivityColourOf(l.Activity), Color.White, 0.75f));
                if (l.Activity.Reverse)
                    g.DrawBezier(m_p_activity_dash, l.P3, l.P2, l.P1, l.P0);
                else
                    g.DrawBezier(m_p_activity_dash, l.P0, l.P1, l.P2, l.P3);
            }
        }

        private Color ActivityColourOf(ConnectionActivity activity) {
            return activity.Color.IsEmpty ? this._ActivityColor : activity.Color;
        }

        /* OpenCAGE: a glowing line's share of InvalidateActivity, in control coordinates: rectangles along it, each
           holding one short piece of the curve (the hull of that piece's own control points) padded for the glow, so
           a tick repaints the line and not the whole box around it. Pieces off screen are left out. */
        private void AddActivityRects(PointF p0, PointF p1, PointF p2, PointF p3, float padCanvas) {
            float s = this._CanvasScale, ox = this._CanvasOffsetX, oy = this._CanvasOffsetY;
            p0 = new PointF(p0.X * s + ox, p0.Y * s + oy);
            p1 = new PointF(p1.X * s + ox, p1.Y * s + oy);
            p2 = new PointF(p2.X * s + ox, p2.Y * s + oy);
            p3 = new PointF(p3.X * s + ox, p3.Y * s + oy);
            float hull = Distance(p0, p1) + Distance(p1, p2) + Distance(p2, p3);
            int pieces = Math.Max(1, Math.Min(64, (int)Math.Ceiling(hull / 32f)));
            float pad = padCanvas * s + 1f;
            Rectangle client = this.ClientRectangle;
            PointF a0 = p0, d0 = BezierDerivative(p0, p1, p2, p3, 0f);
            for (int i = 1; i <= pieces; i++) {
                float t = i / (float)pieces, third = 1f / (3f * pieces);
                PointF a1 = BezierPoint(p0, p1, p2, p3, t), d1 = BezierDerivative(p0, p1, p2, p3, t);
                RectangleF r = BoundsFromControlPoints(a0,
                    new PointF(a0.X + d0.X * third, a0.Y + d0.Y * third),
                    new PointF(a1.X - d1.X * third, a1.Y - d1.Y * third), a1, pad);
                Rectangle ri = Rectangle.FromLTRB((int)Math.Floor(r.Left), (int)Math.Floor(r.Top), (int)Math.Ceiling(r.Right) + 1, (int)Math.Ceiling(r.Bottom) + 1);
                ri.Intersect(client);
                if (ri.Width > 0 && ri.Height > 0) m_lst_activity_rects.Add(ri);
                a0 = a1; d0 = d1;
            }
        }

        private static float Distance(PointF a, PointF b) {
            float dx = b.X - a.X, dy = b.Y - a.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static PointF BezierPoint(PointF p0, PointF p1, PointF p2, PointF p3, float t) {
            float u = 1f - t, a = u * u * u, b = 3f * u * u * t, c = 3f * u * t * t, d = t * t * t;
            return new PointF(a * p0.X + b * p1.X + c * p2.X + d * p3.X, a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y);
        }

        private static PointF BezierDerivative(PointF p0, PointF p1, PointF p2, PointF p3, float t) {
            float u = 1f - t, a = 3f * u * u, b = 6f * u * t, c = 3f * t * t;
            return new PointF(a * (p1.X - p0.X) + b * (p2.X - p1.X) + c * (p3.X - p2.X), a * (p1.Y - p0.Y) + b * (p2.Y - p1.Y) + c * (p3.Y - p2.Y));
        }

        //OpenCAGE: ActivityBounds, and the bodies of the nodes the glowing lines reach (InvalidateActivity leaves them out)
        private void GatherActivityBounds() {
            Rectangle lines = Rectangle.Empty;
            for (int i = 0; i < m_lst_activity_rects.Count; i++)
                lines = i == 0 ? m_lst_activity_rects[0] : Rectangle.Union(lines, m_lst_activity_rects[i]);
            m_rect_activity = lines;
            if (lines.IsEmpty) return;
            //A node's body, with room for anti-aliasing and the pixel a repaint's culling pads by, so a tick never
            //reaches what makes it draw the whole node (the specks of line behind its rounded corners left out too)
            foreach (STNode n in this._Nodes) {
                if (!n.CoversWhatIsUnder) continue;
                RectangleF area = this.CanvasToControl(this.NodeBodyBounds(n, 2f));
                Rectangle body = Rectangle.FromLTRB((int)Math.Floor(area.Left), (int)Math.Floor(area.Top), (int)Math.Ceiling(area.Right), (int)Math.Ceiling(area.Bottom));
                if (body.IntersectsWith(lines)) m_lst_activity_bodies.Add(body);
            }
        }

        /* OpenCAGE: the part of a node that only its full drawing paints - its body (the proxy/alias outline on its
           edge reaching a canvas pixel past it) - padded by some screen pixels; further out it paints only its border
           and pins and the text beside them (a mark aside), so a repaint that misses this needs just those
           (OnDrawNodeBorder, STNode.DrawOutsideBody). Lines are drawn under nodes, so what InvalidateActivity leaves
           out of a glowing line's area here barely shows: the line's last pixels at a pin, under the border. */
        private RectangleF NodeBodyBounds(STNode n, float screenPixels) {
            RectangleF body = n.Rectangle;
            float reach = 1f + screenPixels / this._CanvasScale;
            body.Inflate(reach, reach);
            return body;
        }

        //OpenCAGE: the region Windows repaints, while it handles a WM_PAINT for more than one rectangle (see
        //m_paint_region). Anything that goes wrong just paints the clip rectangle as before.
        private bool CaptureUpdateRegion() {
            IntPtr rgn = IntPtr.Zero;
            try {
                rgn = CreateRectRgn(0, 0, 0, 0);
                if (rgn == IntPtr.Zero || GetUpdateRgn(this.Handle, rgn, false) != COMPLEXREGION) return false;
                m_paint_region = Region.FromHrgn(rgn);
                return true;
            } catch (Exception) {
                m_paint_region = null;
                return false;
            } finally {
                if (rgn != IntPtr.Zero) DeleteObject(rgn);
            }
        }

        //OpenCAGE: clip a paint to the captured region and return its rectangles (control coordinates), or null to
        //paint the clip rectangle as before - no region, or one that is not what this paint was asked for
        private RectangleF[] ClipToPaintRegion(Graphics g, Rectangle clip) {
            if (m_paint_region == null) return null;
            RectangleF[] rects;
            try {
                rects = m_paint_region.GetRegionScans(s_identity);
            } catch (Exception) {
                return null;
            }
            if (rects.Length < 2) return null;
            Rectangle bounds = clip;
            bounds.Inflate(1, 1);
            for (int i = 0; i < rects.Length; i++)
                if (!bounds.Contains(Rectangle.Round(rects[i]))) return null;
            g.SetClip(m_paint_region, CombineMode.Intersect);
            return rects;
        }

        //The region's rectangles in canvas coordinates, a pixel bigger all round (anti-aliased edges)
        private RectangleF[] PaintRectsToCanvas(RectangleF[] rects) {
            RectangleF[] canvas = new RectangleF[rects.Length];
            for (int i = 0; i < rects.Length; i++)
                canvas[i] = new RectangleF(
                    (rects[i].X - 1f - this._CanvasOffsetX) / this._CanvasScale,
                    (rects[i].Y - 1f - this._CanvasOffsetY) / this._CanvasScale,
                    (rects[i].Width + 2f) / this._CanvasScale,
                    (rects[i].Height + 2f) / this._CanvasScale);
            return canvas;
        }

        //OpenCAGE: whether a canvas area (padded by pad) crosses what this paint repaints: the clip (already padded)
        //and, when the paint is of several rectangles, one of them
        private bool InPaintArea(RectangleF area, RectangleF paddedClip, float pad) {
            if (!area.IntersectsWith(paddedClip)) return false;
            RectangleF[] rects = m_paint_region_canvas;
            if (rects == null) return true;
            area.Inflate(pad, pad);
            for (int i = 0; i < rects.Length; i++)
                if (rects[i].IntersectsWith(area)) return true;
            return false;
        }

        private static Color LerpColour(Color from, Color to, float t) {
            if (t <= 0f) return Color.FromArgb(255, from);
            if (t >= 1f) return Color.FromArgb(255, to);
            return Color.FromArgb(
                (int)(from.R + (to.R - from.R) * t),
                (int)(from.G + (to.G - from.G) * t),
                (int)(from.B + (to.B - from.B) * t));
        }

        //OpenCAGE: all a node can paint - its border, mark, pins and the delay text beside them (estimated as
        //STNode.Invalidate does, generously) - so a repaint of part of the canvas can leave out the nodes that miss it
        private static RectangleF NodePaintBounds(STNode n) {
            int left = 20, right = 20;
            for (int i = 0; i < n.InputOptions.Count; i++) {
                string text = n.InputOptions[i].LeftText;
                if (!string.IsNullOrEmpty(text)) left = Math.Max(left, text.Length * 12 + 25);
            }
            for (int i = 0; i < n.OutputOptions.Count; i++) {
                string text = n.OutputOptions[i].RightText;
                if (!string.IsNullOrEmpty(text)) right = Math.Max(right, text.Length * 12 + 25);
            }
            return RectangleF.FromLTRB(n.Left - left, n.Top - 40, n.Right + right, n.Bottom + 40);
        }

        private void DrawHorizontalBezier(Graphics g, Pen p, PointF ptStart, PointF ptEnd, float f) {
            float n = (Math.Abs(ptStart.X - ptEnd.X) * f);
            if (f != 0 && n < 30) n = 30;
            g.DrawBezier(p,
                ptStart.X, ptStart.Y,
                ptStart.X + n, ptStart.Y,
                ptEnd.X - n, ptEnd.Y,
                ptEnd.X, ptEnd.Y);
        }

        private void DrawVerticalBezier(Graphics g, Pen p, PointF ptStart, PointF ptEnd, float f, bool startPinIsOnTop) {
            float n = (Math.Abs(ptStart.Y - ptEnd.Y) * f);
            if (f != 0 && n < 30) n = 30;
            
            float startOffset = startPinIsOnTop ? -n : n;
            float endOffset = startPinIsOnTop ? n : -n;

            g.DrawBezier(p,
                ptStart.X, ptStart.Y,
                ptStart.X, ptStart.Y + startOffset,
                ptEnd.X, ptEnd.Y + endOffset,
                ptEnd.X, ptEnd.Y);
        }

        private static void GetHorizontalBezierPoints(PointF ptStart, PointF ptEnd, float f, out PointF p0, out PointF p1, out PointF p2, out PointF p3) {
            float n = (Math.Abs(ptStart.X - ptEnd.X) * f);
            if (f != 0 && n < 30) n = 30;
            p0 = ptStart;
            p1 = new PointF(ptStart.X + n, ptStart.Y);
            p2 = new PointF(ptEnd.X - n, ptEnd.Y);
            p3 = ptEnd;
        }

        private static void GetVerticalBezierPoints(PointF ptStart, PointF ptEnd, float f, bool startPinIsOnTop, out PointF p0, out PointF p1, out PointF p2, out PointF p3) {
            float n = (Math.Abs(ptStart.Y - ptEnd.Y) * f);
            if (f != 0 && n < 30) n = 30;
            float startOffset = startPinIsOnTop ? -n : n;
            float endOffset = startPinIsOnTop ? n : -n;
            p0 = ptStart;
            p1 = new PointF(ptStart.X, ptStart.Y + startOffset);
            p2 = new PointF(ptEnd.X, ptEnd.Y + endOffset);
            p3 = ptEnd;
        }

        private static RectangleF BoundsFromControlPoints(PointF p0, PointF p1, PointF p2, PointF p3, float inflate) {
            float minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
            float maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
            float minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
            float maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
            RectangleF r = RectangleF.FromLTRB(minX, minY, maxX, maxY);
            if (inflate != 0f) r.Inflate(inflate, inflate);
            return r;
        }

        private static GraphicsPath CreateBezierPath(PointF p0, PointF p1, PointF p2, PointF p3) {
            GraphicsPath gp = new GraphicsPath();
            gp.AddBezier(p0, p1, p2, p3);
            return gp;
        }

        private RectangleF GetVisibleCanvasBounds(float pad) {
            float x = -this._CanvasOffsetX / this._CanvasScale;
            float y = -this._CanvasOffsetY / this._CanvasScale;
            float w = this.Width / this._CanvasScale;
            float h = this.Height / this._CanvasScale;
            return new RectangleF(x - pad, y - pad, w + pad * 2f, h + pad * 2f);
        }

        /// <summary>
        /// Fast link hover: AABB reject, then sampled cubic-bezier distance (avoids GDI+ IsOutlineVisible).
        /// </summary>
        private GraphicsPath FindConnectionPathAt(PointF pt) {
            if (m_dic_gp_info.Count == 0) return null;

            float threshold = Math.Max(m_p_line_hover.Width * 0.5f, 2f);
            float thresholdSq = threshold * threshold;

            foreach (var v in m_dic_gp_info) {
                if (!v.Value.HitBounds.Contains(pt)) continue;
                if (DistanceSquaredToCubicBezier(pt, v.Value.P0, v.Value.P1, v.Value.P2, v.Value.P3) <= thresholdSq)
                    return v.Key;
            }
            return null;
        }

        private static float DistanceSquaredToCubicBezier(PointF pt, PointF p0, PointF p1, PointF p2, PointF p3) {
            float approxLen =
                Hypot(p1.X - p0.X, p1.Y - p0.Y) +
                Hypot(p2.X - p1.X, p2.Y - p1.Y) +
                Hypot(p3.X - p2.X, p3.Y - p2.Y);
            int samples = (int)(approxLen / 25f);
            if (samples < 8) samples = 8;
            else if (samples > 48) samples = 48;

            float minDistSq = float.MaxValue;
            PointF prev = p0;
            for (int i = 1; i <= samples; i++) {
                float t = i / (float)samples;
                PointF curr = EvalCubicBezier(p0, p1, p2, p3, t);
                float dsq = DistanceSquaredToSegment(pt, prev, curr);
                if (dsq < minDistSq) minDistSq = dsq;
                prev = curr;
            }
            return minDistSq;
        }

        private static PointF EvalCubicBezier(PointF p0, PointF p1, PointF p2, PointF p3, float t) {
            float u = 1f - t;
            float uu = u * u;
            float tt = t * t;
            float uuu = uu * u;
            float ttt = tt * t;
            float x = uuu * p0.X + 3f * uu * t * p1.X + 3f * u * tt * p2.X + ttt * p3.X;
            float y = uuu * p0.Y + 3f * uu * t * p1.Y + 3f * u * tt * p2.Y + ttt * p3.Y;
            return new PointF(x, y);
        }

        private static float DistanceSquaredToSegment(PointF p, PointF a, PointF b) {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            float lenSq = dx * dx + dy * dy;
            if (lenSq < 1e-6f) {
                float ox = p.X - a.X;
                float oy = p.Y - a.Y;
                return ox * ox + oy * oy;
            }
            float t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq;
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            float px = a.X + t * dx - p.X;
            float py = a.Y + t * dy - p.Y;
            return px * px + py * py;
        }

        private static float Hypot(float x, float y) {
            return (float)Math.Sqrt(x * x + y * y);
        }


        private void RenderBorder(Graphics g, Rectangle rect, Image img) {
            //Fill the four corners
            g.DrawImage(img, new Rectangle(rect.X - 5, rect.Y - 5, 5, 5),
                new Rectangle(0, 0, 5, 5), GraphicsUnit.Pixel);
            g.DrawImage(img, new Rectangle(rect.Right, rect.Y - 5, 5, 5),
                new Rectangle(img.Width - 5, 0, 5, 5), GraphicsUnit.Pixel);
            g.DrawImage(img, new Rectangle(rect.X - 5, rect.Bottom, 5, 5),
                new Rectangle(0, img.Height - 5, 5, 5), GraphicsUnit.Pixel);
            g.DrawImage(img, new Rectangle(rect.Right, rect.Bottom, 5, 5),
                new Rectangle(img.Width - 5, img.Height - 5, 5, 5), GraphicsUnit.Pixel);
            //four sides
            g.DrawImage(img, new Rectangle(rect.X - 5, rect.Y, 5, rect.Height),
                new Rectangle(0, 5, 5, img.Height - 10), GraphicsUnit.Pixel);
            g.DrawImage(img, new Rectangle(rect.X, rect.Y - 5, rect.Width, 5),
                new Rectangle(5, 0, img.Width - 10, 5), GraphicsUnit.Pixel);
            g.DrawImage(img, new Rectangle(rect.Right, rect.Y, 5, rect.Height),
                new Rectangle(img.Width - 5, 5, 5, img.Height - 10), GraphicsUnit.Pixel);
            g.DrawImage(img, new Rectangle(rect.X, rect.Bottom, rect.Width, 5),
                new Rectangle(5, img.Height - 5, img.Width - 10, 5), GraphicsUnit.Pixel);
        }

        #endregion private

        #region public --------------------------------------------------------------------------------------------------------
        /// <summary>
        /// Find by canvas coordinates.
        /// </summary>
        /// <param name="pt">Coordinates in the canvas</param>
        /// <returns>Data found</returns>
        public NodeFindInfo FindNodeFromPoint(PointF pt) {
            m_find.Node = null; m_find.NodeOption = null; m_find.Mark = null;
            for (int i = this._Nodes.Count - 1; i >= 0; i--) {
                var currentNode = this._Nodes[i];
                if (!string.IsNullOrEmpty(currentNode.Mark) && this.PointInRectangle(currentNode.MarkRectangle, pt.X, pt.Y)) {
                    m_find.Mark = currentNode.Mark;
                    m_find.MarkLines = currentNode.MarkLines;
                    return m_find;
                }
                
                // Check all pin types
                var allOptions = currentNode.InputOptions.Cast<STNodeOption>()
                                    .Concat(currentNode.OutputOptions.Cast<STNodeOption>())
                                    .Concat(currentNode.TopOptions.Cast<STNodeOption>())
                                    .Concat(currentNode.BottomOptions.Cast<STNodeOption>());

                foreach (STNodeOption v in allOptions) {
                    if (v == STNodeOption.Empty) continue;
                    if (this.PointInRectangle(v.HitRectangle, pt.X, pt.Y)) m_find.NodeOption = v;
                }
                
                if (this.PointInRectangle(currentNode.Rectangle, pt.X, pt.Y)) {
                    m_find.Node = currentNode;
                }

                if (m_find.NodeOption != null && m_find.Node != null)
                {
                    // If we hit a node and its option, the option takes
                    // precedence so clear the active control.
                    m_find.Node.ClearActiveCtrl();
                }

                if (m_find.NodeOption != null || m_find.Node != null) return m_find;
            }
            return m_find;
        }

        /// <summary>
        /// Returns the NodeFindInfo which was filled last time FindNodeFromPoint() was called.
        /// </summary>
        /// <returns></returns>
        public NodeFindInfo GetPreviousNodeFindInfo()
        {
            return m_find;
        }

        /// <summary>
        /// Get the selected Node collection.
        /// </summary>
        /// <returns>Node collection</returns>
        public STNode[] GetSelectedNode() {
            return m_hs_node_selected.ToArray();
        }
        /// <summary>
        /// Convert canvas coordinates to control coordinates.
        /// </summary>
        /// <param name="number">parameter</param>
        /// <param name="isX">Is it the X coordinate</param>
        /// <returns>Converted coordinates</returns>
        public float CanvasToControl(float number, bool isX) {
            return (number * this._CanvasScale) + (isX ? this._CanvasOffsetX : this._CanvasOffsetY);
        }
        /// <summary>
        /// Convert canvas coordinates to control coordinates.
        /// </summary>
        /// <param name="pt">coordinate</param>
        /// <returns>Converted coordinates</returns>
        public PointF CanvasToControl(PointF pt) {
            pt.X = (pt.X * this._CanvasScale) + this._CanvasOffsetX;
            pt.Y = (pt.Y * this._CanvasScale) + this._CanvasOffsetY;
            //pt.X += this._CanvasOffsetX;
            //pt.Y += this._CanvasOffsetY;
            return pt;
        }
        /// <summary>
        /// Convert canvas coordinates to control coordinates.
        /// </summary>
        /// <param name="pt">coordinate</param>
        /// <returns>Converted coordinates</returns>
        public Point CanvasToControl(Point pt) {
            pt.X = (int)(pt.X * this._CanvasScale + this._CanvasOffsetX);
            pt.Y = (int)(pt.Y * this._CanvasScale + this._CanvasOffsetY);
            //pt.X += (int)this._CanvasOffsetX;
            //pt.Y += (int)this._CanvasOffsetY;
            return pt;
        }
        /// <summary>
        /// Convert canvas coordinates to control coordinates.
        /// </summary>
        /// <param name="rect">Rectangular area</param>
        /// <returns>Converted rectangular area</returns>
        public Rectangle CanvasToControl(Rectangle rect) {
            rect.X = (int)((rect.X * this._CanvasScale) + this._CanvasOffsetX);
            rect.Y = (int)((rect.Y * this._CanvasScale) + this._CanvasOffsetY);
            rect.Width = (int)(rect.Width * this._CanvasScale);
            rect.Height = (int)(rect.Height * this._CanvasScale);
            //rect.X += (int)this._CanvasOffsetX;
            //rect.Y += (int)this._CanvasOffsetY;
            return rect;
        }
        /// <summary>
        /// Convert canvas coordinates to control coordinates.
        /// </summary>
        /// <param name="rect">Rectangular area</param>
        /// <returns>Converted rectangular area</returns>
        public RectangleF CanvasToControl(RectangleF rect) {
            rect.X = (rect.X * this._CanvasScale) + this._CanvasOffsetX;
            rect.Y = (rect.Y * this._CanvasScale) + this._CanvasOffsetY;
            rect.Width = (rect.Width * this._CanvasScale);
            rect.Height = (rect.Height * this._CanvasScale);
            //rect.X += this._CanvasOffsetX;
            //rect.Y += this._CanvasOffsetY;
            return rect;
        }
        /// <summary>
        /// Convert control coordinates to canvas coordinates.
        /// </summary>
        /// <param name="number">parameter</param>
        /// <param name="isX">Is it the X coordinate</param>
        /// <returns>Converted coordinates</returns>
        public float ControlToCanvas(float number, bool isX) {
            return (number - (isX ? this._CanvasOffsetX : this._CanvasOffsetY)) / this._CanvasScale;
        }
        /// <summary>
        /// Convert control coordinates to canvas coordinates.
        /// </summary>
        /// <param name="pt">coordinate</param>
        /// <returns>Converted coordinates</returns>
        public Point ControlToCanvas(Point pt) {
            pt.X = (int)((pt.X - this._CanvasOffsetX) / this._CanvasScale);
            pt.Y = (int)((pt.Y - this._CanvasOffsetY) / this._CanvasScale);
            return pt;
        }
        /// <summary>
        /// Convert control coordinates to canvas coordinates.
        /// </summary>
        /// <param name="pt">coordinate</param>
        /// <returns>Converted coordinates</returns>
        public PointF ControlToCanvas(PointF pt) {
            pt.X = ((pt.X - this._CanvasOffsetX) / this._CanvasScale);
            pt.Y = ((pt.Y - this._CanvasOffsetY) / this._CanvasScale);
            return pt;
        }
        /// <summary>
        /// Convert control coordinates to canvas coordinates.
        /// </summary>
        /// <param name="rect">Rectangular area</param>
        /// <returns>Converted area</returns>
        public Rectangle ControlToCanvas(Rectangle rect) {
            rect.X = (int)((rect.X - this._CanvasOffsetX) / this._CanvasScale);
            rect.Y = (int)((rect.Y - this._CanvasOffsetY) / this._CanvasScale);
            rect.Width = (int)(rect.Width / this._CanvasScale);
            rect.Height = (int)(rect.Height / this._CanvasScale);
            return rect;
        }
        /// <summary>
        /// Convert control coordinates to canvas coordinates.
        /// </summary>
        /// <param name="rect">Rectangular area</param>
        /// <returns>Converted area</returns>
        public RectangleF ControlToCanvas(RectangleF rect) {
            rect.X = ((rect.X - this._CanvasOffsetX) / this._CanvasScale);
            rect.Y = ((rect.Y - this._CanvasOffsetY) / this._CanvasScale);
            rect.Width = (rect.Width / this._CanvasScale);
            rect.Height = (rect.Height / this._CanvasScale);
            return rect;
        }
        /// <summary>
        /// Move the coordinates of the origin of the canvas to the specified coordinate position of the control.
        /// </summary>
        /// <param name="x">X coordinate</param>
        /// <param name="y">Y coordinate</param>
        /// <param name="bAnimation">Whether to start the animation effect during the movement</param>
        public void MoveCanvas(float x, float y, bool bAnimation) {
            if (bAnimation) {
                // Retarget mid-flight: only the destination changes; the timer keeps lerping.
                m_real_canvas_x = x;
                m_real_canvas_y = y;
                this.StartCanvasMoveAnimation();
            } else {
                m_real_canvas_x = this._CanvasOffsetX = x;
                m_real_canvas_y = this._CanvasOffsetY = y;
                if (m_canvas_move_timer != null)
                    m_canvas_move_timer.Stop();
                this.Invalidate(); // Redraw immediately if not animating
            }
            this.OnCanvasMoved(EventArgs.Empty);
        }
        /// <summary>
        /// Zoom canvas.
        /// Unable to zoom when there is no Node.
        /// </summary>
        /// <param name="f">scaling ratio</param>
        /// <param name="x">The coordinate of the zoom center X on the control</param>
        /// <param name="y">The coordinate of the zoom center Y on the control</param>
        public void ScaleCanvas(float f, float x, float y) {
            if (this._Nodes.Count == 0) {
                this._CanvasScale = 1F;
                return;
            }
            if (this._CanvasScale == f) return;

            const float min = 0.2f;
            const float max = 2.5f;

            if (f < min) f = min; else if (f > max) f = max;
            float x_c = this.ControlToCanvas(x, true);
            float y_c = this.ControlToCanvas(y, false);
            this._CanvasScale = f;
            this._CanvasOffsetX = m_real_canvas_x -= this.CanvasToControl(x_c, true) - x;
            this._CanvasOffsetY = m_real_canvas_y -= this.CanvasToControl(y_c, false) - y;
            this.OnCanvasZoomed(EventArgs.Empty);
            this.Invalidate();
        }

        /// <summary>
        /// Moves the canvas so that the given point in canvas coordinates is in the center of the view.
        /// </summary>
        /// <param name="canvasPoint">The point in canvas coordinates to center on.</param>
        /// <param name="bAnimation">Whether to animate the transition.</param>
        public void CenterCanvasOn(float x, float y, bool bAnimation) {
            float newX = (this.Width / 2f) - (x * this._CanvasScale);
            float newY = (this.Height / 2f) - (y * this._CanvasScale);
            this.MoveCanvas(newX, newY, bAnimation);
        }

        // Commented out GetConnectionInfo() below since it seems to be lazily populated and
        // generally not very trustworthy.

        /// <summary>
        /// Get the corresponding relationship of the currently connected Option.
        /// </summary>
        /// <returns>Connection information collection</returns>
        //public ConnectionInfo[] GetConnectionInfo() {
        //    return m_dic_gp_info.Values.ToArray();
        //}

        /// <summary>
        /// Determine whether there is a connection path between two Nodes.
        /// </summary>
        /// <param name="nodeStart">Starting Node</param>
        /// <param name="nodeFind">Target Node</param>
        /// <returns>Return true if there is a path, otherwise false</returns>
        public static bool CanFindNodePath(STNode nodeStart, STNode nodeFind) {
            HashSet<STNode> hs = new HashSet<STNode>();
            return STNodeEditor.CanFindNodePath(nodeStart, nodeFind, hs);
        }
        private static bool CanFindNodePath(STNode nodeStart, STNode nodeFind, HashSet<STNode> hs) {
            foreach (STNodeOption op_1 in nodeStart.OutputOptions) {
                foreach (STNodeOption op_2 in op_1.ConnectedOption) {
                    if (op_2.Owner == nodeFind) return true;
                    if (hs.Add(op_2.Owner)) {
                        if (STNodeEditor.CanFindNodePath(op_2.Owner, nodeFind)) return true;
                    }
                }
            }
            return false;
        }
        /// <summary>
        /// Get the image of the specified rectangular area in the canvas.
        /// </summary>
        /// <param name="rect">A specified rectangular area in the canvas</param>
        /// <returns>image</returns>
        public Image GetCanvasImage(Rectangle rect) { return this.GetCanvasImage(rect, 1f); }
        /// <summary>
        /// Get the image of the specified rectangular area in the canvas.
        /// </summary>
        /// <param name="rect">A specified rectangular area in the canvas</param>
        /// <param name="fScale">scaling ratio</param>
        /// <returns>image</returns>
        public Image GetCanvasImage(Rectangle rect, float fScale) {
            if (fScale < 0.5) fScale = 0.5f; else if (fScale > 3) fScale = 3;
            Image img = new Bitmap((int)(rect.Width * fScale), (int)(rect.Height * fScale));
            using (Graphics g = Graphics.FromImage(img)) {
                g.Clear(this.BackColor);
                g.ScaleTransform(fScale, fScale);
                m_drawing_tools.Graphics = g;

                if (this._ShowGrid) this.OnDrawGrid(m_drawing_tools, rect.Width, rect.Height);
                g.TranslateTransform(-rect.X, -rect.Y); //Move the coordinate system
                this.DrawComments(g); //OpenCAGE
                this.OnDrawNode(m_drawing_tools, rect);
                this.OnDrawConnectedLine(m_drawing_tools);
                this.DrawRouteDots(g); //OpenCAGE

                g.ResetTransform();

                if (this._ShowLocation) this.OnDrawNodeOutLocation(m_drawing_tools, img.Size, m_lst_node_out);
            }
            return img;
        }
        /// <summary>
        /// Save the class content in the canvas to the file.
        /// </summary>
        /// <param name="strFileName">file path</param>
        public void SaveCanvas(string strFileName) {
            using (FileStream fs = new FileStream(strFileName, FileMode.Create, FileAccess.Write)) {
                this.SaveCanvas(fs);
            }
        }
        /// <summary>
        /// Save the class content in the canvas to the data stream.
        /// </summary>
        /// <param name="s">Data stream object</param>
        public void SaveCanvas(Stream s) {
            Dictionary<STNodeOption, long> dic = new Dictionary<STNodeOption, long>();
            s.Write(new byte[] { (byte)'S', (byte)'T', (byte)'N', (byte)'D' }, 0, 4); //file head
            s.WriteByte(1);                                                           //ver
            using (GZipStream gs = new GZipStream(s, CompressionMode.Compress)) {
                gs.Write(BitConverter.GetBytes(this._CanvasOffsetX), 0, 4);
                gs.Write(BitConverter.GetBytes(this._CanvasOffsetY), 0, 4);
                gs.Write(BitConverter.GetBytes(this._CanvasScale), 0, 4);
                gs.Write(BitConverter.GetBytes(this._Nodes.Count), 0, 4);
                foreach (STNode node in this._Nodes) {
                    try {
                        byte[] byNode = node.GetSaveData();
                        gs.Write(BitConverter.GetBytes(byNode.Length), 0, 4);
                        gs.Write(byNode, 0, byNode.Length);
                        foreach (STNodeOption op in node.InputOptions) if (!dic.ContainsKey(op)) dic.Add(op, dic.Count);
                        foreach (STNodeOption op in node.OutputOptions) if (!dic.ContainsKey(op)) dic.Add(op, dic.Count);
                    } catch (Exception ex) {
                        throw new Exception("Error getting node data -" + node.Title, ex);
                    }
                }
                gs.Write(BitConverter.GetBytes(m_dic_gp_info.Count), 0, 4);
                foreach (var v in m_dic_gp_info.Values)
                    gs.Write(BitConverter.GetBytes(((dic[v.Output] << 32) | dic[v.Input])), 0, 8);
            }
        }
        /// <summary>
        /// Get the binary data of the content in the canvas.
        /// </summary>
        /// <returns>Binary data</returns>
        public byte[] GetCanvasData() {
            using (MemoryStream ms = new MemoryStream()) {
                this.SaveCanvas(ms);
                return ms.ToArray();
            }
        }
        /// <summary>
        /// Load assembly.
        /// </summary>
        /// <param name="strFiles">Assembly collection</param>
        /// <returns>The number of files of type STNode</returns>
        public int LoadAssembly(string[] strFiles) {
            int nCount = 0;
            foreach (var v in strFiles) {
                try {
                    if (this.LoadAssembly(v)) nCount++;
                } catch { }
            }
            return nCount;
        }
        /// <summary>
        /// Load assembly.
        /// </summary>
        /// <param name="strFile">Specify the file to be loaded</param>
        /// <returns>Whether the load is successful</returns>
        public bool LoadAssembly(string strFile) {
            bool bFound = false;
            Assembly asm = Assembly.LoadFrom(strFile);
            if (asm == null) return false;
            foreach (var t in asm.GetTypes()) {
                if (t.IsAbstract) continue;
                if (t == m_type_node || t.IsSubclassOf(m_type_node)) {
                    if (m_dic_type.ContainsKey(t.GUID.ToString())) continue;
                    m_dic_type.Add(t.GUID.ToString(), t);
                    bFound = true;
                }
            }
            return bFound;
        }
        /// <summary>
        /// Get the Node type loaded in the current editor.
        /// </summary>
        /// <returns>Type collection</returns>
        public Type[] GetTypes() {
            return m_dic_type.Values.ToArray();
        }
        /// <summary>
        /// Load data from file.
        /// Note: This method does not clear the data in the canvas, but data overlay.
        /// </summary>
        /// <param name="strFileName">file path</param>
        public void LoadCanvas(string strFileName) {
            using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(strFileName)))
                this.LoadCanvas(ms);
        }
        /// <summary>
        /// Load data from binary.
        /// Note: This method does not clear the data in the canvas, but data overlay.
        /// </summary>
        /// <param name="byData">Binary data</param>
        public void LoadCanvas(byte[] byData) {
            using (MemoryStream ms = new MemoryStream(byData))
                this.LoadCanvas(ms);
        }
        /// <summary>
        /// Load data from the data stream.
        /// Note: This method does not clear the data in the canvas, but data overlay.
        /// </summary>
        /// <param name="s">Data stream object</param>
        public void LoadCanvas(Stream s) {
            int nLen = 0;
            byte[] byLen = new byte[4];
            s.Read(byLen, 0, 4);
            if (BitConverter.ToInt32(byLen, 0) != BitConverter.ToInt32(new byte[] { (byte)'S', (byte)'T', (byte)'N', (byte)'D' }, 0))
                throw new InvalidDataException("Unrecognized file type.");
            if (s.ReadByte() != 1) throw new InvalidDataException("Unrecognized file version number.");
            using (GZipStream gs = new GZipStream(s, CompressionMode.Decompress)) {
                gs.Read(byLen, 0, 4);
                float x = BitConverter.ToSingle(byLen, 0);
                gs.Read(byLen, 0, 4);
                float y = BitConverter.ToSingle(byLen, 0);
                gs.Read(byLen, 0, 4);
                float scale = BitConverter.ToSingle(byLen, 0);
                gs.Read(byLen, 0, 4);
                int nCount = BitConverter.ToInt32(byLen, 0);
                Dictionary<long, STNodeOption> dic = new Dictionary<long, STNodeOption>();
                HashSet<STNodeOption> hs = new HashSet<STNodeOption>();
                byte[] byData = null;
                for (int i = 0; i < nCount; i++) {
                    gs.Read(byLen, 0, byLen.Length);
                    nLen = BitConverter.ToInt32(byLen, 0);
                    byData = new byte[nLen];
                    gs.Read(byData, 0, byData.Length);
                    STNode node = null;
                    try { node = this.GetNodeFromData(byData); } catch (Exception ex) {
                        throw new Exception("An error occurred while loading the node, the data may be corrupted\r\n" + ex.Message, ex);
                    }
                    try { this._Nodes.Add(node); } catch (Exception ex) {
                        throw new Exception("Error loading node -" + node.Title, ex);
                    }
                    foreach (STNodeOption op in node.InputOptions) if (hs.Add(op)) dic.Add(dic.Count, op);
                    foreach (STNodeOption op in node.OutputOptions) if (hs.Add(op)) dic.Add(dic.Count, op);
                }
                gs.Read(byLen, 0, 4);
                nCount = BitConverter.ToInt32(byLen, 0);
                byData = new byte[8];
                for (int i = 0; i < nCount; i++) {
                    gs.Read(byData, 0, byData.Length);
                    long id = BitConverter.ToInt64(byData, 0);
                    long op_out = id >> 32;
                    long op_in = (int)id;
                    dic[op_out].ConnectOption(dic[op_in]);
                }
                this.ScaleCanvas(scale, 0, 0);
                this.MoveCanvas(x, y, false);
            }
            this.BuildBounds();
            foreach (STNode node in this._Nodes) node.OnEditorLoadCompleted();
        }

        private STNode GetNodeFromData(byte[] byData) {
            int nIndex = 0;
            string strModel = Encoding.UTF8.GetString(byData, nIndex + 1, byData[nIndex]);
            nIndex += byData[nIndex] + 1;
            string strGUID = Encoding.UTF8.GetString(byData, nIndex + 1, byData[nIndex]);
            nIndex += byData[nIndex] + 1;

            int nLen = 0;

            Dictionary<string, byte[]> dic = new Dictionary<string, byte[]>();
            while (nIndex < byData.Length) {
                nLen = BitConverter.ToInt32(byData, nIndex);
                nIndex += 4;
                string strKey = Encoding.UTF8.GetString(byData, nIndex, nLen);
                nIndex += nLen;
                nLen = BitConverter.ToInt32(byData, nIndex);
                nIndex += 4;
                byte[] byValue = new byte[nLen];
                Array.Copy(byData, nIndex, byValue, 0, nLen);
                nIndex += nLen;
                dic.Add(strKey, byValue);
            }
            if (!m_dic_type.ContainsKey(strGUID))
            {
                throw new TypeLoadException(
                    "Cannot find the assembly where the type {" + strModel.Split('|')[1] + 
                    "} is located. Ensure that the assembly {" + strModel.Split('|')[0] + 
                    "} has been loaded correctly by the editor. You can load the assembly by calling LoadAssembly().");
            }
            Type t = m_dic_type[strGUID];
            STNode node = (STNode)Activator.CreateInstance(t);
            node.OnLoadNode(dic);
            return node;
        }
        /// <summary>
        /// Display prompt information in the canvas.
        /// </summary>
        /// <param name="strText">Information to be displayed</param>
        /// <param name="foreColor">Information foreground</param>
        /// <param name="backColor">Information background color</param>
        public void ShowAlert(string strText, Color foreColor, Color backColor) {
            this.ShowAlert(strText, foreColor, backColor, 1000, AlertLocation.RightBottom, true);
        }
        /// <summary>
        /// Display prompt information in the canvas.
        /// </summary>
        /// <param name="strText">Information to be displayed</param>
        /// <param name="foreColor">Information foreground</param>
        /// <param name="backColor">Information background color</param>
        /// <param name="al">Where to display the information</param>
        public void ShowAlert(string strText, Color foreColor, Color backColor, AlertLocation al) {
            this.ShowAlert(strText, foreColor, backColor, 1000, al, true);
        }
        /// <summary>
        /// Display prompt information in the canvas.
        /// </summary>
        /// <param name="strText">Information to be displayed</param>
        /// <param name="foreColor">Information foreground</param>
        /// <param name="backColor">Information background color</param>
        /// <param name="nTime">Message duration</param>
        /// <param name="al">Where to display the information</param>
        /// <param name="bRedraw">Whether to redraw immediately</param>
        public void ShowAlert(string strText, Color foreColor, Color backColor, int nTime, AlertLocation al, bool bRedraw) {
            m_str_alert = strText;
            m_forecolor_alert = foreColor;
            m_backcolor_alert = backColor;
            m_time_alert = nTime;
            m_dt_alert = DateTime.Now;
            m_alpha_alert = 255;
            m_al = al;
            this.StartAlertTimer();
            if (bRedraw) this.Invalidate();
        }
        /// <summary>
        /// Set the active node in the canvas.
        /// </summary>
        /// <param name="node">Need to be set as active node</param>
        /// <returns>Active node before setting</returns>
        public STNode SetActiveNode(STNode node) {
            if (node != null && !this._Nodes.Contains(node)) return this._ActiveNode;
            STNode ret = this._ActiveNode;
            if (this._ActiveNode != node) {         //Reset active selection node
                if (node != null) {
                    this._Nodes.MoveToEnd(node);
                    node.IsActive = true;
                    
                    // Don't duplicate selection logic - let the calling code handle selection
                    // The selection should already be set by the time SetActiveNode is called
                    
                    node.OnGotFocus(EventArgs.Empty);
                }
                if (this._ActiveNode != null) {
                    this._ActiveNode.IsActive /*= this._ActiveNode.IsSelected*/ = false;
                    this._ActiveNode.OnLostFocus(EventArgs.Empty);
                }
                this._ActiveNode = node;
                this.Invalidate();
                this.OnActiveChanged(EventArgs.Empty);
                //this.OnSelectedChanged(EventArgs.Empty);
            }
            return ret;
        }
        /// <summary>
        /// Add a selected node to the canvas
        /// </summary>
        /// <param name="node">The node that needs to be selected</param>
        /// <returns>Is it added successfully?</returns>
        public bool AddSelectedNode(STNode node) {
            if (!this._Nodes.Contains(node)) return false;
            bool b = !node.IsSelected;
            node.IsSelected = true;
            lock (m_hs_node_selected) return m_hs_node_selected.Add(node) || b;
        }
        /// <summary>
        /// Remove a selected node from the canvas.
        /// </summary>
        /// <param name="node">The node that needs to be removed</param>
        /// <returns>Is the removal successful?</returns>
        public bool RemoveSelectedNode(STNode node) {
            if (!this._Nodes.Contains(node)) return false;
            bool b = node.IsSelected;
            node.IsSelected = false;
            lock (m_hs_node_selected) return m_hs_node_selected.Remove(node) || b;
        }
        /// <summary>
        /// Clear all selected nodes.
        /// </summary>
        public void RemoveAllSelectedNodes()
        {
            List<STNode> nodes = new List<STNode>();
            foreach (STNode n in m_hs_node_selected)
                nodes.Add(n);
            foreach (STNode n in nodes)
                RemoveSelectedNode(n);
        }
        /// <summary>
        /// Add the default data type color to the editor
        /// </summary>
        /// <param name="t">type of data</param>
        /// <param name="clr">Corresponding color</param>
        /// <returns>Color after being set</returns>
        public Color SetTypeColor(Type t, Color clr) {
            return this.SetTypeColor(t, clr, false);
        }
        /// <summary>
        /// Add the default data type color to the editor
        /// </summary>
        /// <param name="t">type of data</param>
        /// <param name="clr">Corresponding color</param>
        /// <param name="bReplace">Whether to replace the color if it already exists</param>
        /// <returns>Color after being set</returns>
        public Color SetTypeColor(Type t, Color clr, bool bReplace) {
            if (this._TypeColor.ContainsKey(t)) {
                if (bReplace) this._TypeColor[t] = clr;
            } else {
                this._TypeColor.Add(t, clr);
            }
            return this._TypeColor[t];
        }

        /// <summary>
        /// Sets whether the SelectedChanged event should be raised for subsequent selection operations.
        /// This allows external code to control when expensive selection operations should occur.
        /// </summary>
        /// <param name="shouldRaise">Whether to raise the SelectedChanged event</param>
        public void SetSelectionEventRaising(bool shouldRaise) {
            m_external_event_raising_enabled = shouldRaise;
        }

        /// <summary>
        /// Gets whether the SelectedChanged event will be raised for selection operations.
        /// </summary>
        /// <returns>True if SelectedChanged events will be raised</returns>
        public bool GetSelectionEventRaising() {
            return m_external_event_raising_enabled;
        }

        #endregion public
    }
}


