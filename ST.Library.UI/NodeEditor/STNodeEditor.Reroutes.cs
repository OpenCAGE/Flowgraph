using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ST.Library.UI.NodeEditor
{
    /* OpenCAGE: reroute points - dots a connection's line is drawn through on its way between its two pins, so it can be led
       round whatever is in its way (Unreal's Blueprint reroute nodes, but only drawing: the connection is still the one link
       between the same two pins, so all that works on connections - hovering, deleting, the host's menus, Show Activity's
       glow - works on a rerouted line unchanged, a piece at a time). Double-click a line to put one where you clicked, drag
       one to move it, and Delete (or the host's menu, RemoveReroutePoint) takes it out again. They are kept by the line's
       feeding pin (a right or top one) and the pin it feeds, in canvas coordinates from the feeding end: they go when the
       connection goes (handed over in STNodeEditorOptionEventArgs.Route, for a host that puts it back), and move with the
       line's nodes when both are dragged together. Each change the user makes is raised as RerouteChanged. */
    public partial class STNodeEditor
    {
        /// <summary>
        /// Raised when the user adds, moves or removes a line's reroute points (not for SetReroutePoints, nor when the points
        /// go with a disconnection, nor when they move with dragged nodes - see STNodesMovedEventArgs.RouteMovements).
        /// </summary>
        public event STNodeEditorRerouteEventHandler RerouteChanged;

        /// <summary>Whether lines can be given reroute points by double-clicking them (on by default).</summary>
        public bool AllowReroutes { get; set; } = true;

        private const float RerouteRadius = 5f;

        //Every line's reroute points, by (its feeding pin, the pin it feeds)
        private readonly Dictionary<(STNodeOption, STNodeOption), List<PointF>> m_routes = new Dictionary<(STNodeOption, STNodeOption), List<PointF>>();
        //The point selected (the last pressed: Delete takes it out) and the one under the mouse - index -1 for none
        private (STNodeOption, STNodeOption) m_route_selected;
        private int m_route_selected_index = -1;
        private (STNodeOption, STNodeOption) m_route_hover;
        private int m_route_hover_index = -1;
        //A point being dragged: its line's points as the press found them
        private PointF[] m_route_press_before;
        //Nodes being dragged: the points of each line both of whose nodes go with them, as the drag began
        private readonly Dictionary<(STNodeOption, STNodeOption), PointF[]> m_routes_with_nodes = new Dictionary<(STNodeOption, STNodeOption), PointF[]>();
        //This paint's rerouted lines, for their dots to be drawn over all the lines
        private readonly List<RouteDots> m_route_dots = new List<RouteDots>();
        private readonly SolidBrush m_b_route = new SolidBrush(Color.White);
        private readonly Pen m_p_route = new Pen(Color.White, 1.5f);
        private readonly Pen m_p_route_edge = new Pen(Color.FromArgb(150, 0, 0, 0), 1f); //a dark edge: a dot stands out over a node of its colour

        private struct RouteDots
        {
            public (STNodeOption, STNodeOption) Key;
            public List<PointF> Points;
            public Color Colour;
        }

        /// <summary>Whether a line from this pin feeds the pin at its other end: a right pin feeds a left one, a top pin a bottom one.</summary>
        public static bool Feeds(STNodeOption option) {
            return option != null && (option.Location == PinLocation.Right || option.Location == PinLocation.Top);
        }

        //A line by its feeding pin and the pin it feeds, whichever end it is named from
        private static (STNodeOption, STNodeOption) RouteKey(STNodeOption a, STNodeOption b) {
            return Feeds(a) ? (a, b) : (b, a);
        }

        //A line's reroute points: null when it has none
        private List<PointF> RouteOf(STNodeOption a, STNodeOption b) {
            if (m_routes.Count == 0) return null;
            List<PointF> points;
            return m_routes.TryGetValue(RouteKey(a, b), out points) && points.Count != 0 ? points : null;
        }

        /// <summary>A line's reroute points (canvas coordinates, from its feeding end): empty when it has none.</summary>
        public PointF[] GetReroutePoints(STNodeOption a, STNodeOption b) {
            List<PointF> points = this.RouteOf(a, b);
            return points == null ? new PointF[0] : points.ToArray();
        }

        /// <summary>Whether a line has reroute points.</summary>
        public bool HasReroutePoints(STNodeOption a, STNodeOption b) {
            return this.RouteOf(a, b) != null;
        }

        /// <summary>
        /// Draw a connected line through these reroute points (canvas coordinates, from its feeding end), or straight from pin
        /// to pin with none - for a host building a page, or undoing. Raises nothing. False when the two are not connected.
        /// </summary>
        public bool SetReroutePoints(STNodeOption a, STNodeOption b, IEnumerable<PointF> points) {
            if (a == null || b == null || !a.ConnectedOption.Contains(b)) return false;
            this.PutRoute(RouteKey(a, b), points);
            return true;
        }

        /// <summary>The reroute point under the mouse (over a node too, as they are drawn - not over a pin), or null.</summary>
        public ReroutePoint GetReroutePointUnderMouse() {
            (STNodeOption, STNodeOption) key;
            int index;
            if (this.FindNodeFromPoint(m_pt_in_canvas).NodeOption != null || !this.FindReroutePointAt(m_pt_in_canvas, out key, out index)) return null;
            return new ReroutePoint() { From = key.Item1, To = key.Item2, Index = index };
        }

        /// <summary>
        /// Put a reroute point on a connected line, at a canvas point, in the piece of the line that passes nearest to it - as
        /// the user does (RerouteChanged is raised). False when the two are not connected.
        /// </summary>
        public bool AddReroutePoint(STNodeOption a, STNodeOption b, PointF at) {
            if (!this.AllowReroutes || a == null || b == null || !a.ConnectedOption.Contains(b)) return false;
            (STNodeOption, STNodeOption) key = RouteKey(a, b);
            this.InsertReroutePoint(key, this.NearestPiece(key, at), at);
            return true;
        }

        /// <summary>
        /// Take a reroute point out, as the user does (RerouteChanged is raised): this one, or else the one under the mouse,
        /// or else the one selected. False when there was none.
        /// </summary>
        public bool RemoveReroutePoint(ReroutePoint point = null) {
            (STNodeOption, STNodeOption) key;
            int index;
            if (point != null) {
                key = RouteKey(point.From, point.To);
                index = point.Index;
            } else if (this.FindNodeFromPoint(m_pt_in_canvas).NodeOption != null || !this.FindReroutePointAt(m_pt_in_canvas, out key, out index)) {
                key = m_route_selected;
                index = m_route_selected_index;
            }
            List<PointF> points = index < 0 || key.Item1 == null ? null : this.RouteOf(key.Item1, key.Item2);
            if (points == null || index >= points.Count) return false;

            PointF[] before = points.ToArray();
            List<PointF> after = before.ToList();
            after.RemoveAt(index);
            this.PutRoute(key, after);
            m_route_selected_index = m_route_hover_index = -1;
            this.OnRerouteChanged(new STNodeEditorRerouteEventArgs(RerouteChange.Removed, key.Item1, key.Item2, before, after.ToArray()));
            return true;
        }

        /// <summary>Take out all a line's reroute points, as the user does (RerouteChanged is raised). False when it had none.</summary>
        public bool ClearReroutePoints(STNodeOption a, STNodeOption b) {
            List<PointF> points = a == null || b == null ? null : this.RouteOf(a, b);
            if (points == null) return false;
            (STNodeOption, STNodeOption) key = RouteKey(a, b);
            PointF[] before = points.ToArray();
            this.PutRoute(key, null);
            this.OnRerouteChanged(new STNodeEditorRerouteEventArgs(RerouteChange.Cleared, key.Item1, key.Item2, before, new PointF[0]));
            return true;
        }

        protected virtual void OnRerouteChanged(STNodeEditorRerouteEventArgs e) {
            if (this.RerouteChanged != null) this.RerouteChanged(this, e);
        }

        //Points are kept to whole canvas units, as node positions are
        private static PointF SnapRoutePoint(PointF point) {
            return new PointF((float)Math.Round(point.X), (float)Math.Round(point.Y));
        }

        private void PutRoute((STNodeOption, STNodeOption) key, IEnumerable<PointF> points) {
            List<PointF> list = points == null ? new List<PointF>() : points.ToList();
            if (list.Count == 0)
                m_routes.Remove(key);
            else
                m_routes[key] = list;
            if (m_route_selected.Equals(key) && m_route_selected_index >= list.Count) m_route_selected_index = -1;
            if (m_route_hover.Equals(key) && m_route_hover_index >= list.Count) m_route_hover_index = -1;
            this.BuildLinePath();
        }

        private void InsertReroutePoint((STNodeOption, STNodeOption) key, int piece, PointF at) {
            PointF[] before = this.GetReroutePoints(key.Item1, key.Item2);
            List<PointF> after = before.ToList();
            piece = Math.Max(0, Math.Min(piece, after.Count));
            after.Insert(piece, SnapRoutePoint(at));
            this.PutRoute(key, after);
            m_route_selected = key;
            m_route_selected_index = piece;
            this.OnRerouteChanged(new STNodeEditorRerouteEventArgs(RerouteChange.Added, key.Item1, key.Item2, before, after.ToArray()));
        }

        //A disconnection: the line's points go with it, handed to whoever hears of it
        private void DropRoute(STNodeEditorOptionEventArgs e) {
            if (e == null || e.Status != ConnectionStatus.Disconnected || m_routes.Count == 0) return;
            (STNodeOption, STNodeOption) key = RouteKey(e.CurrentOption, e.TargetOption);
            List<PointF> points;
            if (!m_routes.TryGetValue(key, out points)) return;
            e.Route = points.ToArray();
            m_routes.Remove(key);
            m_routes_with_nodes.Remove(key);
            if (m_route_selected.Equals(key)) m_route_selected_index = -1;
            if (m_route_hover.Equals(key)) m_route_hover_index = -1;
        }

        //Where a pin's line starts or ends: the middle of its dot
        private static PointF PinPoint(STNodeOption option) {
            return new PointF(option.DotLeft + option.DotSize / 2f, option.DotTop + option.DotSize / 2f);
        }

        /* One piece of a rerouted line. Each piece leaves its start the way the line leaves its feeding pin, and comes into its
           end the way the line comes into the pin it feeds - rightwards, or upwards from a top pin - so the line runs on
           through every point in the one direction. */
        private void GetRoutePieceBezierPoints(PointF from, PointF to, bool vertical, out PointF p0, out PointF p1, out PointF p2, out PointF p3) {
            if (vertical)
                GetVerticalBezierPoints(from, to, _Curvature, true, out p0, out p1, out p2, out p3);
            else
                GetHorizontalBezierPoints(from, to, _Curvature, out p0, out p1, out p2, out p3);
        }

        //The piece of a line (0 up to its point count) that passes nearest to a canvas point
        private int NearestPiece((STNodeOption, STNodeOption) key, PointF at) {
            List<PointF> route = this.RouteOf(key.Item1, key.Item2);
            if (route == null) return 0;
            bool vertical = key.Item1.Location == PinLocation.Top;
            PointF from = PinPoint(key.Item1);
            int best = 0;
            float bestDistance = float.MaxValue;
            for (int i = 0; i <= route.Count; i++) {
                PointF to = i < route.Count ? route[i] : PinPoint(key.Item2);
                PointF p0, p1, p2, p3;
                this.GetRoutePieceBezierPoints(from, to, vertical, out p0, out p1, out p2, out p3);
                float distance = DistanceSquaredToCubicBezier(at, p0, p1, p2, p3);
                if (distance < bestDistance) {
                    bestDistance = distance;
                    best = i;
                }
                from = to;
            }
            return best;
        }

        //The reroute point at a canvas point, of a line drawn on this page (a few screen pixels' grace round the dot)
        private bool FindReroutePointAt(PointF at, out (STNodeOption, STNodeOption) key, out int index) {
            key = default((STNodeOption, STNodeOption));
            index = -1;
            if (m_routes.Count == 0) return false;
            float reach = Math.Max(RerouteRadius + 3f, 8f / this._CanvasScale);
            float best = reach * reach;
            foreach (KeyValuePair<(STNodeOption, STNodeOption), List<PointF>> route in m_routes) {
                if (route.Key.Item1.Owner?.Owner != this || route.Key.Item2.Owner?.Owner != this) continue;
                for (int i = 0; i < route.Value.Count; i++) {
                    float dx = route.Value[i].X - at.X, dy = route.Value[i].Y - at.Y;
                    float distance = dx * dx + dy * dy;
                    if (distance <= best) {
                        best = distance;
                        key = route.Key;
                        index = i;
                    }
                }
            }
            return index >= 0;
        }

        private bool ReroutePointAt(PointF at) {
            (STNodeOption, STNodeOption) key;
            int index;
            return this.FindReroutePointAt(at, out key, out index);
        }

        private void ForgetSelectedReroutePoint() {
            if (m_route_selected_index < 0) return;
            m_route_selected_index = -1;
            this.Invalidate();
        }

        /* A left press not on a pin: on a reroute point (over a node or not), it is selected (the nodes are let go, as a click
           on the canvas does) and the press may drag it. False, and nothing done, anywhere else. */
        private bool PressReroutePoint(PointF at) {
            (STNodeOption, STNodeOption) key;
            int index;
            if (!this.FindReroutePointAt(at, out key, out index)) return false;

            this.SetActiveNode(null);
            foreach (STNode n in m_hs_node_selected.ToArray())
                this.SetVisualSelection(n, false);
            this.OnMultiSelectionChanged(EventArgs.Empty);

            m_route_selected = key;
            m_route_selected_index = index;
            m_route_press_before = m_routes[key].ToArray();
            m_ca = CanvasAction.MoveReroute;
            this.Invalidate();
            return true;
        }

        private void DragReroutePoint(PointF at) {
            List<PointF> points;
            if (m_route_selected_index < 0 || !m_routes.TryGetValue(m_route_selected, out points) || m_route_selected_index >= points.Count) return;
            points[m_route_selected_index] = SnapRoutePoint(at);
            this.BuildLinePath();
        }

        private void ReleaseReroutePoint() {
            PointF[] before = m_route_press_before;
            m_route_press_before = null;
            List<PointF> points;
            if (before == null || m_route_selected_index < 0 || !m_routes.TryGetValue(m_route_selected, out points)) return;
            if (before.SequenceEqual(points)) return;
            this.OnRerouteChanged(new STNodeEditorRerouteEventArgs(RerouteChange.Moved, m_route_selected.Item1, m_route_selected.Item2, before, points.ToArray()));
        }

        //The mouse moved with no button down: the reroute point under it (none while over a pin). True when that changed.
        private bool HoverReroutePoint(bool notOverPin) {
            (STNodeOption, STNodeOption) key = default((STNodeOption, STNodeOption));
            int index = -1;
            if (notOverPin) this.FindReroutePointAt(m_pt_in_canvas, out key, out index);
            if (index == m_route_hover_index && (index < 0 || key.Equals(m_route_hover))) return false;
            m_route_hover = key;
            m_route_hover_index = index;
            return true;
        }

        //A press that may drag nodes: the lines both of whose nodes are selected carry their points along with them
        private void BeginRoutesWithNodes() {
            m_routes_with_nodes.Clear();
            foreach (KeyValuePair<(STNodeOption, STNodeOption), List<PointF>> route in m_routes) {
                STNode from = route.Key.Item1.Owner, to = route.Key.Item2.Owner;
                if (from != null && to != null && from.IsSelected && to.IsSelected && m_dic_pt_selected.ContainsKey(from) && m_dic_pt_selected.ContainsKey(to))
                    m_routes_with_nodes.Add(route.Key, route.Value.ToArray());
            }
        }

        private void MoveRoutesWithNodes() {
            if (m_routes_with_nodes.Count == 0) return;
            STNode moved = m_dic_pt_selected.Keys.FirstOrDefault(n => n.IsSelected);
            if (moved == null) return;
            float dx = moved.Left - m_dic_pt_selected[moved].X, dy = moved.Top - m_dic_pt_selected[moved].Y;
            foreach (KeyValuePair<(STNodeOption, STNodeOption), PointF[]> route in m_routes_with_nodes) {
                if (m_routes.ContainsKey(route.Key))
                    m_routes[route.Key] = route.Value.Select(p => new PointF(p.X + dx, p.Y + dy)).ToList();
            }
            this.BuildLinePath();
        }

        //The drag is over: the lines whose points moved with it
        private RouteMovement[] EndRoutesWithNodes() {
            List<RouteMovement> moved = new List<RouteMovement>();
            foreach (KeyValuePair<(STNodeOption, STNodeOption), PointF[]> route in m_routes_with_nodes) {
                List<PointF> points;
                if (!m_routes.TryGetValue(route.Key, out points) || route.Value.SequenceEqual(points)) continue;
                moved.Add(new RouteMovement() { From = route.Key.Item1, To = route.Key.Item2, Before = route.Value, After = points.ToArray() });
            }
            m_routes_with_nodes.Clear();
            return moved.ToArray();
        }

        //Double-clicking a line (not a node, nor a point already on it) puts a reroute point on it there
        protected override void OnMouseDoubleClick(MouseEventArgs e) {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left || !this.AllowReroutes) return;
            PointF at = new PointF((e.X - this._CanvasOffsetX) / this._CanvasScale, (e.Y - this._CanvasOffsetY) / this._CanvasScale);
            if (this.FindNodeFromPoint(at).Node != null || this.ReroutePointAt(at)) return;
            GraphicsPath gp = this.FindConnectionPathAt(at);
            ConnectionInfo ci;
            if (gp == null || !m_dic_gp_info.TryGetValue(gp, out ci) || ci.Output == null || ci.Input == null) return;
            (STNodeOption, STNodeOption) key = RouteKey(ci.Output, ci.Input);
            this.InsertReroutePoint(key, this.RouteOf(key.Item1, key.Item2) == null ? 0 : ci.Piece, at);
        }

        //Every piece of the line a hovered piece belongs to: just that one for a line with no reroute points
        private IEnumerable<GraphicsPath> PiecesOfLine(GraphicsPath piece) {
            ConnectionInfo ci;
            if (piece == null || !m_dic_gp_info.TryGetValue(piece, out ci) || ci.Output == null || this.RouteOf(ci.Output, ci.Input) == null) {
                if (piece != null) yield return piece;
                yield break;
            }
            foreach (KeyValuePair<GraphicsPath, ConnectionInfo> other in m_dic_gp_info) {
                if (other.Value.Output == ci.Output && other.Value.Input == ci.Input)
                    yield return other.Key;
            }
        }

        //The dots of this paint's rerouted lines, drawn over the nodes (so one dropped on a node is still seen, and can be taken
        //off it), in each line's colour; the selected one ringed in white, the one under the mouse in the hover colour
        private void DrawRouteDots(Graphics g) {
            if (m_route_dots.Count == 0) return;
            float scale = m_cull_to_clip && this._CanvasScale > 0f ? this._CanvasScale : 1f;
            float r = Math.Max(RerouteRadius, 3f / scale);
            float ring = r + Math.Max(2.5f, 2.5f / scale);
            m_p_route.Width = Math.Max(1.5f, 1.5f / scale);
            m_p_route_edge.Width = Math.Max(1f, 1f / scale);
            RectangleF visible = this.GetVisibleCanvasBounds(ring + 2f);
            SmoothingMode smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.HighQuality;
            foreach (RouteDots dots in m_route_dots) {
                for (int i = 0; i < dots.Points.Count; i++) {
                    PointF p = dots.Points[i];
                    if (m_cull_to_clip && !visible.Contains(p)) continue;
                    m_b_route.Color = dots.Colour;
                    g.FillEllipse(m_b_route, p.X - r, p.Y - r, r * 2f, r * 2f);
                    g.DrawEllipse(m_p_route_edge, p.X - r, p.Y - r, r * 2f, r * 2f);
                    bool selected = i == m_route_selected_index && dots.Key.Equals(m_route_selected);
                    bool hovered = i == m_route_hover_index && dots.Key.Equals(m_route_hover);
                    if (!selected && !hovered) continue;
                    m_p_route.Color = selected ? Color.White : this._HighLineColor;
                    g.DrawEllipse(m_p_route, p.X - ring, p.Y - ring, ring * 2f, ring * 2f);
                }
            }
            g.SmoothingMode = smoothing;
        }
    }
}
