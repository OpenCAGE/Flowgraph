using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ST.Library.UI.NodeEditor
{
    /// <summary>OpenCAGE: a titled box drawn behind a page's nodes and lines, in canvas coordinates.</summary>
    public class STNodeComment
    {
        public Rectangle Bounds;
        public string Title = "";
        /// <summary>The box's colour, or Color.Empty for the editor's CommentColor.</summary>
        public Color Colour = Color.Empty;

        public STNodeComment Clone() => (STNodeComment)MemberwiseClone();
    }

    /// <summary>OpenCAGE: what the user did to a comment box by dragging it.</summary>
    public enum CommentChange
    {
        Moved,
        Resized,
    }

    /// <summary>OpenCAGE: a comment box the user dragged by its title (with what is inside it) or resized by an edge.</summary>
    public class STNodeCommentChangedEventArgs : EventArgs
    {
        public STNodeCommentChangedEventArgs(CommentChange change, STNodeComment comment, Rectangle before, Rectangle after) {
            this.Change = change;
            this.Comment = comment;
            this.Before = before;
            this.After = after;
        }

        public CommentChange Change { get; }
        public STNodeComment Comment { get; }
        public Rectangle Before { get; }
        public Rectangle After { get; }
        /// <summary>The nodes inside the box that moved with it, and the reroute points between them; null when none did.</summary>
        public STNodesMovedEventArgs NodesMoved { get; internal set; }
        /// <summary>The boxes inside the box that moved with it.</summary>
        public (STNodeComment Comment, Rectangle Before, Rectangle After)[] Inner { get; internal set; } = new (STNodeComment, Rectangle, Rectangle)[0];
    }

    /// <summary>OpenCAGE: a comment box, for an event about one.</summary>
    public class STNodeCommentEventArgs : EventArgs
    {
        public STNodeCommentEventArgs(STNodeComment comment) { this.Comment = comment; }
        public STNodeComment Comment { get; }
    }

    /// <summary>OpenCAGE: where the user put a new comment box (BeginCommentPlacement); the host makes the box.</summary>
    public class STNodeCommentPlacedEventArgs : EventArgs
    {
        public STNodeCommentPlacedEventArgs(Rectangle bounds) { this.Bounds = bounds; }
        public Rectangle Bounds { get; }
    }

    /* OpenCAGE: comment boxes, drawn behind the lines and nodes. The title bar drags a box with everything inside it, the edges
       resize it, and its inside is still the canvas (a press there starts a rubber band). BeginCommentPlacement places a new
       one; the host owns undo, the editor only raises what the user did. */
    public partial class STNodeEditor
    {
        /// <summary>The user placed a box (see BeginCommentPlacement). Raised from the mouse press: show any dialog after it.</summary>
        public event EventHandler<STNodeCommentPlacedEventArgs> CommentPlaced;
        /// <summary>The user dragged a box by its title, or resized it.</summary>
        public event EventHandler<STNodeCommentChangedEventArgs> CommentChanged;
        /// <summary>The user double-clicked a box's title. Raised from the mouse press: show any dialog after it.</summary>
        public event EventHandler<STNodeCommentEventArgs> CommentTitleDoubleClicked;

        /// <summary>The colour of a box with none of its own.</summary>
        public Color CommentColor { get; set; } = Color.FromArgb(104, 118, 138);

        /// <summary>The height of a box's title bar at 100% (zoomed out it grows, to stay readable).</summary>
        public const int CommentTitleHeight = 30;
        public const int CommentMinWidth = 120;
        public const int CommentMinHeight = 60;
        private const int CommentDefaultWidth = 400;
        private const int CommentDefaultHeight = 240;
        private const float CommentGripWidth = 6f; //screen pixels either side of an edge

        [Flags]
        private enum CommentGrip
        {
            None = 0,
            Left = 1,
            Top = 2,
            Right = 4,
            Bottom = 8,
            Title = 16,
        }

        private readonly List<STNodeComment> m_comments = new List<STNodeComment>();
        private STNodeComment m_comment_selected;
        //Placing a new box: from where to the mouse
        private bool m_comment_placing;
        private PointF m_comment_place_from;
        private bool m_comment_place_cancelled_by_right;
        //A box being dragged or resized, with what goes along with it
        private STNodeComment m_comment_drag;
        private CommentGrip m_comment_drag_grip;
        private Rectangle m_comment_drag_before;
        private readonly Dictionary<STNode, Point> m_comment_drag_nodes = new Dictionary<STNode, Point>();
        private readonly Dictionary<STNodeComment, Rectangle> m_comment_drag_inner = new Dictionary<STNodeComment, Rectangle>();
        private readonly Dictionary<(STNodeOption, STNodeOption), PointF[]> m_comment_drag_routes = new Dictionary<(STNodeOption, STNodeOption), PointF[]>();
        private Cursor m_comment_cursor; //the cursor the editor had before a grip's

        private readonly SolidBrush m_b_comment = new SolidBrush(Color.Gray);
        private readonly Pen m_p_comment = new Pen(Color.Gray, 1.5f);
        private Font m_f_comment;
        private float m_f_comment_size;

        /// <summary>The page's comment boxes, in the order they were added.</summary>
        public IReadOnlyList<STNodeComment> Comments => m_comments;

        /// <summary>Replace every box (a page being built, an undo). Raises nothing.</summary>
        public void SetComments(IEnumerable<STNodeComment> comments) {
            this.EndCommentGesture();
            m_comments.Clear();
            if (comments != null) m_comments.AddRange(comments.Where(o => o != null));
            if (!m_comments.Contains(m_comment_selected)) m_comment_selected = null;
            this.Invalidate();
        }

        /// <summary>Add a box (at an index in the list, or the end). Raises nothing.</summary>
        public void AddComment(STNodeComment comment, int index = -1) {
            if (comment == null || m_comments.Contains(comment)) return;
            if (index < 0 || index > m_comments.Count) m_comments.Add(comment);
            else m_comments.Insert(index, comment);
            this.Invalidate();
        }

        /// <summary>Take a box off the page (what is inside it stays). Raises nothing.</summary>
        public bool RemoveComment(STNodeComment comment) {
            if (comment == null || !m_comments.Remove(comment)) return false;
            if (m_comment_selected == comment) m_comment_selected = null;
            if (m_comment_drag == comment) this.EndCommentGesture();
            this.Invalidate();
            return true;
        }

        /// <summary>The box selected (by a press on its title), or null.</summary>
        public STNodeComment SelectedComment {
            get { return m_comment_selected; }
            set {
                if (value != null && !m_comments.Contains(value)) value = null;
                if (m_comment_selected == value) return;
                m_comment_selected = value;
                this.Invalidate();
            }
        }

        /// <summary>The innermost box at a canvas point, or null.</summary>
        public STNodeComment GetCommentAt(PointF point) {
            STNodeComment best = null;
            long bestArea = long.MaxValue;
            foreach (STNodeComment comment in m_comments) {
                if (!((RectangleF)comment.Bounds).Contains(point)) continue;
                long area = (long)comment.Bounds.Width * comment.Bounds.Height;
                if (area < bestArea) {
                    best = comment;
                    bestArea = area;
                }
            }
            return best;
        }

        /// <summary>The innermost box under the mouse, unless a node is (nodes are drawn over the boxes), or null.</summary>
        public STNodeComment GetCommentUnderMouse() {
            if (this.FindNodeFromPoint(m_pt_in_canvas).Node != null) return null;
            return this.GetCommentAt(m_pt_in_canvas);
        }

        /// <summary>The nodes wholly inside a box.</summary>
        public STNode[] GetNodesInComment(STNodeComment comment) {
            if (comment == null) return new STNode[0];
            return this._Nodes.ToArray().Where(n => n != null && comment.Bounds.Contains(n.Rectangle)).ToArray();
        }

        /// <summary>The other boxes wholly inside a box.</summary>
        public STNodeComment[] GetCommentsInComment(STNodeComment comment) {
            if (comment == null) return new STNodeComment[0];
            return m_comments.Where(o => o != comment && comment.Bounds.Contains(o.Bounds) && o.Bounds != comment.Bounds).ToArray();
        }

        /// <summary>Whether a box is being placed (BeginCommentPlacement).</summary>
        public bool IsPlacingComment => m_comment_placing;

        /// <summary>
        /// Start placing a box: a rectangle follows the mouse from this canvas point until a left click fixes it (CommentPlaced
        /// is raised with it), or Escape or a right click cancels it.
        /// </summary>
        public void BeginCommentPlacement(PointF from) {
            this.EndCommentGesture();
            m_comment_placing = true;
            m_comment_place_from = from;
            m_comment_place_cancelled_by_right = false;
            if (this.CanFocus) this.Focus();
            this.Invalidate();
        }

        /// <summary>Stop placing a box without making one. False when none was being placed.</summary>
        public bool CancelCommentPlacement() {
            if (!m_comment_placing) return false;
            m_comment_placing = false;
            this.Invalidate();
            return true;
        }

        /// <summary>Whether a right click just cancelled placing a box - once, so the host can keep its menu shut for that click.</summary>
        public bool TakeCommentPlacementRightCancel() {
            bool cancelled = m_comment_place_cancelled_by_right;
            m_comment_place_cancelled_by_right = false;
            return cancelled;
        }

        //The box placing would make, with the mouse at a canvas point: a click that hardly moved gets a box of the default size
        private Rectangle CommentPlacementBounds(PointF to) {
            float slack = 8f / this._CanvasScale;
            if (Math.Abs(to.X - m_comment_place_from.X) < slack && Math.Abs(to.Y - m_comment_place_from.Y) < slack)
                return new Rectangle((int)Math.Round(m_comment_place_from.X), (int)Math.Round(m_comment_place_from.Y), CommentDefaultWidth, CommentDefaultHeight);
            int left = (int)Math.Round(Math.Min(m_comment_place_from.X, to.X)), top = (int)Math.Round(Math.Min(m_comment_place_from.Y, to.Y));
            int right = (int)Math.Round(Math.Max(m_comment_place_from.X, to.X)), bottom = (int)Math.Round(Math.Max(m_comment_place_from.Y, to.Y));
            return new Rectangle(left, top, Math.Max(CommentMinWidth, right - left), Math.Max(CommentMinHeight, bottom - top));
        }

        //The title bar's height as drawn now: at least about 18 screen pixels however far out the canvas is zoomed
        private float CommentTitleHeightNow(STNodeComment comment) => this.CommentTitleHeightAt(comment, this._CanvasScale);

        private float CommentTitleHeightAt(STNodeComment comment, float scale) {
            float height = Math.Max(CommentTitleHeight, 18f / Math.Max(0.01f, scale));
            return Math.Min(height, Math.Max(CommentTitleHeight, comment.Bounds.Height * 0.5f));
        }

        private static long CommentArea(STNodeComment comment) => (long)comment.Bounds.Width * comment.Bounds.Height;

        //Which part of a box is at a canvas point: an edge or corner, the title bar, or None (inside it, or not on it)
        private CommentGrip CommentGripAt(STNodeComment comment, PointF p) {
            float grip = CommentGripWidth / Math.Max(0.01f, this._CanvasScale);
            RectangleF r = comment.Bounds;
            RectangleF outer = r;
            outer.Inflate(grip, grip);
            if (!outer.Contains(p)) return CommentGrip.None;
            CommentGrip found = CommentGrip.None;
            if (p.X <= r.Left + grip) found |= CommentGrip.Left;
            else if (p.X >= r.Right - grip) found |= CommentGrip.Right;
            if (p.Y <= r.Top + grip * 0.5f) found |= CommentGrip.Top;
            else if (p.Y >= r.Bottom - grip) found |= CommentGrip.Bottom;
            if (found == CommentGrip.None && p.Y < r.Top + this.CommentTitleHeightNow(comment)) found = CommentGrip.Title;
            return found;
        }

        //The part of a box at a canvas point, innermost box first
        private CommentGrip FindCommentGrip(PointF p, out STNodeComment comment) {
            comment = null;
            if (m_comments.Count == 0) return CommentGrip.None;
            foreach (STNodeComment candidate in m_comments.OrderBy(CommentArea)) {
                CommentGrip grip = this.CommentGripAt(candidate, p);
                if (grip != CommentGrip.None) {
                    comment = candidate;
                    return grip;
                }
            }
            return CommentGrip.None;
        }

        //Every press (from OnMouseDown, first): a left press lets the selected box go (a press on one selects it again), and
        //while a box is being placed, the press is for that. True when the press was used up.
        private bool PressCommentFirst(MouseEventArgs e) {
            if (e.Button == MouseButtons.Left && m_comment_selected != null) {
                m_comment_selected = null;
                this.Invalidate();
            }
            if (!m_comment_placing) return false;
            if (e.Button == MouseButtons.Middle) return false; //panning still works while placing
            m_comment_placing = false;
            m_is_process_mouse_event = false;
            m_internal_suppress_selected_changed = true;
            this.Invalidate();
            if (e.Button == MouseButtons.Left) {
                Rectangle bounds = this.CommentPlacementBounds(m_pt_down_in_canvas);
                this.CommentPlaced?.Invoke(this, new STNodeCommentPlacedEventArgs(bounds));
            } else if (e.Button == MouseButtons.Right) {
                m_comment_place_cancelled_by_right = true;
            }
            return true;
        }

        /* A left press on no pin, reroute point or node (from OnMouseDown): on a box's title it selects the box and may drag it
           with what is inside it, on an edge or corner it may resize it, and a second click on the title is a double-click on
           it (unless a line is there: double-clicking a line is for its reroute points). False, and nothing done, elsewhere. */
        private bool PressComment(MouseEventArgs e) {
            STNodeComment comment;
            CommentGrip grip = this.FindCommentGrip(m_pt_down_in_canvas, out comment);
            if (grip == CommentGrip.None) return false;
            if (e.Clicks >= 2 && grip == CommentGrip.Title) {
                if (this.FindConnectionPathAt(m_pt_down_in_canvas) != null) return false;
                m_comment_selected = comment;
                m_internal_suppress_selected_changed = true;
                m_is_process_mouse_event = false;
                this.Invalidate();
                this.CommentTitleDoubleClicked?.Invoke(this, new STNodeCommentEventArgs(comment));
                return true;
            }

            //As a press on a reroute point does: the nodes are let go
            this.SetActiveNode(null);
            foreach (STNode n in m_hs_node_selected.ToArray())
                this.SetVisualSelection(n, false);
            this.OnMultiSelectionChanged(EventArgs.Empty);
            m_internal_suppress_selected_changed = true;

            m_comment_selected = comment;
            m_comment_drag = comment;
            m_comment_drag_grip = grip;
            m_comment_drag_before = comment.Bounds;
            m_comment_drag_nodes.Clear();
            m_comment_drag_inner.Clear();
            m_comment_drag_routes.Clear();
            if (grip == CommentGrip.Title) {
                foreach (STNode n in this.GetNodesInComment(comment))
                    m_comment_drag_nodes[n] = n.Location;
                foreach (STNodeComment inner in this.GetCommentsInComment(comment))
                    m_comment_drag_inner[inner] = inner.Bounds;
                foreach (KeyValuePair<(STNodeOption, STNodeOption), List<PointF>> route in m_routes) {
                    STNode from = route.Key.Item1.Owner, to = route.Key.Item2.Owner;
                    if (from != null && to != null && m_comment_drag_nodes.ContainsKey(from) && m_comment_drag_nodes.ContainsKey(to))
                        m_comment_drag_routes[route.Key] = route.Value.ToArray();
                }
                m_ca = CanvasAction.MoveComment;
            } else {
                m_ca = CanvasAction.ResizeComment;
            }
            this.Invalidate();
            return true;
        }

        //The mouse moved with the left button down, a box pressed (from OnMouseMove, once it is a drag)
        private void DragComment() {
            STNodeComment comment = m_comment_drag;
            if (comment == null) return;
            int dx = (int)Math.Round(m_pt_in_canvas.X - m_pt_down_in_canvas.X);
            int dy = (int)Math.Round(m_pt_in_canvas.Y - m_pt_down_in_canvas.Y);
            Rectangle before = m_comment_drag_before;
            if (m_ca == CanvasAction.MoveComment) {
                comment.Bounds = new Rectangle(before.X + dx, before.Y + dy, before.Width, before.Height);
                foreach (KeyValuePair<STNode, Point> node in m_comment_drag_nodes) {
                    node.Key.Left = node.Value.X + dx;
                    node.Key.Top = node.Value.Y + dy;
                }
                foreach (KeyValuePair<STNodeComment, Rectangle> inner in m_comment_drag_inner)
                    inner.Key.Bounds = new Rectangle(inner.Value.X + dx, inner.Value.Y + dy, inner.Value.Width, inner.Value.Height);
                foreach (KeyValuePair<(STNodeOption, STNodeOption), PointF[]> route in m_comment_drag_routes) {
                    if (m_routes.ContainsKey(route.Key))
                        m_routes[route.Key] = route.Value.Select(p => new PointF(p.X + dx, p.Y + dy)).ToList();
                }
                if (m_comment_drag_routes.Count != 0) this.BuildLinePath();
            } else {
                int left = before.Left, top = before.Top, right = before.Right, bottom = before.Bottom;
                if ((m_comment_drag_grip & CommentGrip.Left) != 0) left = Math.Min(before.Left + dx, right - CommentMinWidth);
                if ((m_comment_drag_grip & CommentGrip.Right) != 0) right = Math.Max(before.Right + dx, left + CommentMinWidth);
                if ((m_comment_drag_grip & CommentGrip.Top) != 0) top = Math.Min(before.Top + dy, bottom - CommentMinHeight);
                if ((m_comment_drag_grip & CommentGrip.Bottom) != 0) bottom = Math.Max(before.Bottom + dy, top + CommentMinHeight);
                comment.Bounds = Rectangle.FromLTRB(left, top, right, bottom);
            }
            this.Invalidate();
        }

        //The left button came up on a pressed box (from OnMouseUp): what changed is raised
        private void ReleaseComment() {
            STNodeComment comment = m_comment_drag;
            CanvasAction action = m_ca;
            if (comment == null || comment.Bounds == m_comment_drag_before) {
                this.EndCommentGesture();
                return;
            }
            STNodeCommentChangedEventArgs args = new STNodeCommentChangedEventArgs(action == CanvasAction.MoveComment ? CommentChange.Moved : CommentChange.Resized, comment, m_comment_drag_before, comment.Bounds);
            if (action == CanvasAction.MoveComment) {
                List<NodeMovement> moves = new List<NodeMovement>();
                foreach (KeyValuePair<STNode, Point> node in m_comment_drag_nodes) {
                    if (node.Key.Location != node.Value)
                        moves.Add(new NodeMovement() { Node = node.Key, OldLocation = node.Value, NewLocation = node.Key.Location });
                }
                List<RouteMovement> routes = new List<RouteMovement>();
                foreach (KeyValuePair<(STNodeOption, STNodeOption), PointF[]> route in m_comment_drag_routes) {
                    List<PointF> points;
                    if (m_routes.TryGetValue(route.Key, out points) && !route.Value.SequenceEqual(points))
                        routes.Add(new RouteMovement() { From = route.Key.Item1, To = route.Key.Item2, Before = route.Value, After = points.ToArray() });
                }
                if (moves.Count != 0) args.NodesMoved = new STNodesMovedEventArgs(moves.ToArray()) { RouteMovements = routes.ToArray() };
                args.Inner = m_comment_drag_inner.Where(o => o.Key.Bounds != o.Value).Select(o => (o.Key, o.Value, o.Key.Bounds)).ToArray();
            }
            this.EndCommentGesture();
            this.CommentChanged?.Invoke(this, args);
        }

        private void EndCommentGesture() {
            m_comment_drag = null;
            m_comment_drag_nodes.Clear();
            m_comment_drag_inner.Clear();
            m_comment_drag_routes.Clear();
        }

        //The mouse moved with no gesture under way (from OnMouseMove): a box being placed follows it, and over a box's edge
        //or title the cursor says what a press there does. True when the move was used up.
        private bool HoverComment(bool overNothingElse) {
            if (m_comment_placing) {
                this.Invalidate();
                this.SetCommentCursor(Cursors.Cross);
                return true;
            }
            STNodeComment comment;
            CommentGrip grip = overNothingElse ? this.FindCommentGrip(m_pt_in_canvas, out comment) : CommentGrip.None;
            Cursor cursor = null;
            switch (grip) {
                case CommentGrip.Left: case CommentGrip.Right: cursor = Cursors.SizeWE; break;
                case CommentGrip.Top: case CommentGrip.Bottom: cursor = Cursors.SizeNS; break;
                case CommentGrip.Left | CommentGrip.Top: case CommentGrip.Right | CommentGrip.Bottom: cursor = Cursors.SizeNWSE; break;
                case CommentGrip.Right | CommentGrip.Top: case CommentGrip.Left | CommentGrip.Bottom: cursor = Cursors.SizeNESW; break;
                case CommentGrip.Title: cursor = Cursors.SizeAll; break;
            }
            this.SetCommentCursor(cursor);
            return false;
        }

        //A grip's cursor, or (null) the editor's own again
        private void SetCommentCursor(Cursor cursor) {
            if (cursor != null) {
                if (m_comment_cursor == null) m_comment_cursor = this.Cursor;
                if (this.Cursor != cursor) this.Cursor = cursor;
            } else if (m_comment_cursor != null) {
                this.Cursor = m_comment_cursor;
                m_comment_cursor = null;
            }
        }

        //Escape while placing a box (from OnKeyDown)
        private bool CommentKeyDown(KeyEventArgs e) {
            if (e.KeyCode != Keys.Escape || !m_comment_placing) return false;
            this.CancelCommentPlacement();
            this.SetCommentCursor(null);
            e.Handled = true;
            return true;
        }

        //The boxes, behind everything else (canvas coordinates): the biggest first, so one inside another is drawn over it
        private void DrawComments(Graphics g) {
            if (m_comments.Count == 0 && !m_comment_placing) return;
            float scale = m_cull_to_clip && this._CanvasScale > 0f ? this._CanvasScale : 1f; //a canvas picture is drawn at its own scale
            SmoothingMode smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            foreach (STNodeComment comment in m_comments.OrderByDescending(CommentArea)) {
                RectangleF area = comment.Bounds;
                if (m_cull_to_clip && !this.InPaintArea(RectangleF.Inflate(area, 4f / scale, 4f / scale), m_rect_clip_canvas, 0f)) continue;
                this.DrawComment(g, comment, scale);
            }
            if (m_comment_placing) {
                Rectangle placing = this.CommentPlacementBounds(m_pt_in_canvas);
                m_b_comment.Color = Color.FromArgb(40, this.CommentColor);
                g.FillRectangle(m_b_comment, placing);
                using (Pen dashed = new Pen(Color.FromArgb(230, Color.White), Math.Max(1.5f, 1.5f / scale)) { DashStyle = DashStyle.Dash })
                    g.DrawRectangle(dashed, placing);
            }
            g.SmoothingMode = smoothing;
        }

        private void DrawComment(Graphics g, STNodeComment comment, float scale) {
            Color colour = comment.Colour.IsEmpty ? this.CommentColor : comment.Colour;
            Rectangle r = comment.Bounds;
            float titleHeight = this.CommentTitleHeightAt(comment, scale);
            RectangleF title = new RectangleF(r.X, r.Y, r.Width, titleHeight);

            m_b_comment.Color = Color.FromArgb(46, colour);
            g.FillRectangle(m_b_comment, r);
            m_b_comment.Color = Color.FromArgb(170, colour);
            g.FillRectangle(m_b_comment, title);

            bool selected = comment == m_comment_selected;
            m_p_comment.Color = selected ? Color.FromArgb(240, Color.White) : Color.FromArgb(210, colour);
            m_p_comment.Width = selected ? Math.Max(2f, 2.5f / scale) : Math.Max(1.5f, 1.5f / scale);
            g.DrawRectangle(m_p_comment, r);

            if (string.IsNullOrEmpty(comment.Title)) return;
            float size = titleHeight * 0.52f;
            if (m_f_comment == null || Math.Abs(m_f_comment_size - size) > 0.01f) {
                m_f_comment?.Dispose();
                m_f_comment = new Font(this.Font.FontFamily, size, FontStyle.Bold, GraphicsUnit.Pixel);
                m_f_comment_size = size;
            }
            //Over the canvas the bar is its colour mixed with the back colour: dark text on a light bar
            Color back = this.BackColor;
            float a = 170f / 255f;
            int luminance = (int)(((colour.R * a + back.R * (1 - a)) * 299 + (colour.G * a + back.G * (1 - a)) * 587 + (colour.B * a + back.B * (1 - a)) * 114) / 1000);
            m_b_comment.Color = luminance > 150 ? Color.FromArgb(20, 20, 20) : Color.White;
            float pad = titleHeight * 0.3f;
            RectangleF text = new RectangleF(title.X + pad, title.Y, Math.Max(0f, title.Width - pad * 2f), title.Height);
            using (StringFormat format = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter }) {
                System.Drawing.Text.TextRenderingHint hint = g.TextRenderingHint;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.DrawString(comment.Title, m_f_comment, m_b_comment, text, format);
                g.TextRenderingHint = hint;
            }
        }
    }
}
