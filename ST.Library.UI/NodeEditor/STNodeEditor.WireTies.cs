using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ST.Library.UI.NodeEditor
{
    /* OpenCAGE: wire ties - points several lines are tied together at, so links running the same way read as one cable. Hold T
       (TieKey) and drag a line across links to tie them where it crosses them. A tie is a reroute stop the lines share, each in a
       lane of its own, so ties along the same links draw a conduit. A line's ties sit among its own reroute points and go with it
       when it is disconnected (see GetLineRoute). User changes are raised as WireTieChanged. */
    public partial class STNodeEditor
    {
        /// <summary>Raised when the user ties links, unties them, moves a tie or straightens one (not for SetWireTies or PlaceWireTies).</summary>
        public event STNodeEditorWireTieEventHandler WireTieChanged;

        /// <summary>Whether links can be tied (on by default).</summary>
        public bool AllowWireTies { get; set; } = true;

        /// <summary>The key held while dragging a line across links to tie them (T by default; Keys.None for only <see cref="ArmTieLine"/>).</summary>
        public Keys TieKey { get; set; } = Keys.T;

        //Canvas distance between neighbouring lanes of a tie
        private const float TieLaneSpacing = 5f;
        private const float TieStrapWidth = 8f;
        private const float TieStrapPad = 4f;
        private const float TieHeadSize = 14f;
        //A tie stop in a route array is three points, the first and last marked by an X of negative infinity
        private const float TieMarkX = float.NegativeInfinity;

        private sealed class WireTie
        {
            public int Id;
            public PointF Position;
            public byte Axis; //0: lanes stacked down the tie (lines left to right); 1: across it (lines up or down)
            public readonly List<(STNodeOption, STNodeOption)> Members = new List<(STNodeOption, STNodeOption)>(); //in lane order
            //The lanes' links by entity and pin, those disconnected included: a link put back (undo) takes its old lane
            public readonly List<string> Lanes = new List<string>();
        }

        //A tie on a line: Slot is how many of the line's own reroute points come before it
        private sealed class TieStop
        {
            public WireTie Tie;
            public int Slot;
        }

        private struct TieMark
        {
            public int Id;
            public PointF Position;
            public int Rank;
            public byte Axis;
            public int Slot;
        }

        private struct TieCrossing
        {
            public (STNodeOption, STNodeOption) Key;
            public int Piece;
            public PointF Point;
            public float T; //along the tie line, 0 at its start
        }

        private readonly List<WireTie> m_ties = new List<WireTie>();
        //Ties whose last link was disconnected, kept for an undo that connects their links again
        private readonly Dictionary<int, WireTie> m_dead_ties = new Dictionary<int, WireTie>();
        //Each tied line's ties, in the order it passes through them
        private readonly Dictionary<(STNodeOption, STNodeOption), List<TieStop>> m_line_ties = new Dictionary<(STNodeOption, STNodeOption), List<TieStop>>();
        private int m_next_tie_id = 1;
        private WireTie m_tie_hover;
        private WireTie m_tie_selected;
        //A tie line being drawn, and the links it crosses so far
        private bool m_tie_line;
        private PointF m_tie_line_from, m_tie_line_to;
        private List<TieCrossing> m_tie_line_crossings = new List<TieCrossing>();
        //The next left press draws a tie line without the key (ArmTieLine)
        private bool m_tie_armed;
        private bool? m_tie_key_forced; //stands in for the key's state when set
        private bool m_tie_keys_hooked;
        //A tie being dragged
        private WireTie m_tie_drag;
        private PointF m_tie_drag_grab;
        private PointF m_tie_drag_start;
        private WireTieState[] m_tie_drag_before;

        private static readonly Font s_tie_count_font = new Font("Segoe UI", 7f, FontStyle.Bold, GraphicsUnit.Point);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        #region Public API

        /// <summary>Whether a point of a route array is part of a wire tie's marker (see GetLineRoute): never a place to draw through.</summary>
        public static bool IsWireTieMarker(PointF point) {
            return float.IsNegativeInfinity(point.X);
        }

        /// <summary>The page's wire ties, with each tied line's place in them - as SetWireTies takes them back.</summary>
        public WireTieState[] GetWireTies() {
            return m_ties.Where(this.TieOnPage).Select(this.StateOf).ToArray();
        }

        /// <summary>One of the page's wire ties, or null.</summary>
        public WireTieState GetWireTie(int id) {
            WireTie tie = this.TieById(id);
            return tie == null ? null : this.StateOf(tie);
        }

        /// <summary>The wire tie under the mouse (not over a pin), or null.</summary>
        public WireTieState GetWireTieUnderMouse() {
            if (this.FindNodeFromPoint(m_pt_in_canvas).NodeOption != null) return null;
            WireTie tie = this.FindWireTieAt(m_pt_in_canvas);
            return tie == null ? null : this.StateOf(tie);
        }

        /// <summary>
        /// Make the page's wire ties these (lines no longer connected are left out, and ties left with none) - for a host
        /// building a page, or undoing. Raises nothing.
        /// </summary>
        public void SetWireTies(IEnumerable<WireTieState> ties) {
            m_ties.Clear();
            m_dead_ties.Clear();
            m_line_ties.Clear();
            m_tie_hover = m_tie_selected = m_tie_drag = null;
            Dictionary<(STNodeOption, STNodeOption), List<(int order, TieStop stop)>> lines = new Dictionary<(STNodeOption, STNodeOption), List<(int order, TieStop stop)>>();
            foreach (WireTieState state in ties ?? new WireTieState[0]) {
                if (state == null || m_ties.Any(o => o.Id == state.Id)) continue;
                WireTie tie = new WireTie() { Id = state.Id, Position = state.Position, Axis = state.Axis };
                foreach (WireTieMemberState member in state.Members ?? new List<WireTieMemberState>()) {
                    if (member?.From == null || member.To == null || !member.From.ConnectedOption.Contains(member.To)) continue;
                    (STNodeOption, STNodeOption) key = RouteKey(member.From, member.To);
                    if (tie.Members.Contains(key)) continue;
                    tie.Members.Add(key);
                    List<(int order, TieStop stop)> stops;
                    if (!lines.TryGetValue(key, out stops)) lines.Add(key, stops = new List<(int order, TieStop stop)>());
                    stops.Add((member.Order, new TieStop() { Tie = tie, Slot = member.Slot }));
                }
                if (tie.Members.Count == 0) continue;
                RememberLanes(tie);
                m_ties.Add(tie);
            }
            foreach (KeyValuePair<(STNodeOption, STNodeOption), List<(int order, TieStop stop)>> line in lines) {
                m_line_ties[line.Key] = line.Value.OrderBy(o => o.order).Select(o => o.stop).ToList();
                this.ClampTieSlots(line.Key);
            }
            m_next_tie_id = m_ties.Count == 0 ? 1 : m_ties.Max(o => o.Id) + 1;
            this.BuildLinePath();
        }

        /// <summary>
        /// Tie every link a line from one canvas point to another crosses, at one point where it crosses them - as the user
        /// does (WireTieChanged is raised). Returns the new tie's id, or -1 when the line crossed no links.
        /// </summary>
        public int TieLinksAlong(PointF from, PointF to) {
            if (!this.AllowWireTies) return -1;
            List<TieCrossing> crossings = this.FindTieCrossings(from, to);
            if (crossings.Count == 0) return -1;

            WireTieState[] before = this.GetWireTies();
            int across = crossings.Count(o => o.Key.Item1.Location == PinLocation.Top);
            WireTie tie = new WireTie() {
                Id = m_next_tie_id++,
                Axis = (byte)(across * 2 > crossings.Count ? 1 : 0),
                Position = SnapRoutePoint(new PointF(crossings.Average(o => o.Point.X), crossings.Average(o => o.Point.Y))),
            };

            //Lanes in the order the line crossed the links, across the tie; links that also share the tie next to this one on
            //their lines keep that tie's order, so the two read as one cable between them
            List<TieCrossing> lanes = crossings.OrderBy(o => tie.Axis == 0 ? o.Point.Y : o.Point.X).ThenBy(o => o.T).ToList();
            this.AdoptNeighbourOrder(lanes, true);
            this.AdoptNeighbourOrder(lanes, false);

            foreach (TieCrossing crossing in lanes) {
                tie.Members.Add(crossing.Key);
                this.InsertTieStop(crossing.Key, crossing.Piece, tie);
            }
            RememberLanes(tie);
            m_ties.Add(tie);
            m_tie_selected = tie;
            m_route_selected_index = -1;
            this.BuildLinePath();
            this.OnWireTieChanged(new STNodeEditorWireTieEventArgs(WireTieChange.Tied, tie.Id, tie.Members.Count, before, this.GetWireTies()));
            return tie.Id;
        }

        /// <summary>
        /// Tie these connected links at a canvas point (by default the middle of their pin-to-pin lines), each in the piece of
        /// its line nearest the point, lanes in the order of the pins they come from - as the user does (WireTieChanged is
        /// raised). Returns the new tie's id, or -1 when none of them is a connected link on this page.
        /// </summary>
        public int TieLinks(IEnumerable<(STNodeOption, STNodeOption)> links, PointF? at = null) {
            if (!this.AllowWireTies || links == null) return -1;
            List<(STNodeOption, STNodeOption)> keys = links
                .Where(o => o.Item1 != null && o.Item2 != null && o.Item1.ConnectedOption.Contains(o.Item2))
                .Select(o => RouteKey(o.Item1, o.Item2))
                .Where(o => o.Item1.Owner?.Owner == this && o.Item2.Owner?.Owner == this)
                .Distinct().ToList();
            if (keys.Count == 0) return -1;

            WireTieState[] before = this.GetWireTies();
            PointF where = at ?? new PointF(keys.Average(o => (PinPoint(o.Item1).X + PinPoint(o.Item2).X) / 2f), keys.Average(o => (PinPoint(o.Item1).Y + PinPoint(o.Item2).Y) / 2f));
            WireTie tie = new WireTie() {
                Id = m_next_tie_id++,
                Axis = (byte)(keys.Count(o => o.Item1.Location == PinLocation.Top) * 2 > keys.Count ? 1 : 0),
                Position = SnapRoutePoint(where),
            };
            List<(int piece, (STNodeOption, STNodeOption) key)> placed = keys.Select(o => (this.NearestPiece(o, tie.Position), o)).ToList();
            foreach ((int piece, (STNodeOption, STNodeOption) key) in placed
                .OrderBy(o => tie.Axis == 0 ? PinPoint(o.key.Item1).Y : PinPoint(o.key.Item1).X)
                .ThenBy(o => tie.Axis == 0 ? PinPoint(o.key.Item2).Y : PinPoint(o.key.Item2).X)) {
                tie.Members.Add(key);
                this.InsertTieStop(key, piece, tie);
            }
            RememberLanes(tie);
            m_ties.Add(tie);
            this.BuildLinePath();
            this.OnWireTieChanged(new STNodeEditorWireTieEventArgs(WireTieChange.Tied, tie.Id, tie.Members.Count, before, this.GetWireTies()));
            return tie.Id;
        }

        /// <summary>Untie a wire tie: its links run on as if it had never been - as the user does (WireTieChanged is raised).</summary>
        public bool UntieWire(int id) {
            WireTie tie = this.TieById(id);
            if (tie == null) return false;
            WireTieState[] before = this.GetWireTies();
            int count = tie.Members.Count;
            this.RemoveTie(tie);
            this.BuildLinePath();
            this.OnWireTieChanged(new STNodeEditorWireTieEventArgs(WireTieChange.Untied, id, count, before, this.GetWireTies()));
            return true;
        }

        /// <summary>Take one link out of a wire tie (the tie goes when it was the last) - as the user does (WireTieChanged is raised).</summary>
        public bool UntieWireLink(int id, STNodeOption a, STNodeOption b) {
            WireTie tie = this.TieById(id);
            if (tie == null || a == null || b == null) return false;
            (STNodeOption, STNodeOption) key = RouteKey(a, b);
            if (!tie.Members.Contains(key)) return false;
            WireTieState[] before = this.GetWireTies();
            this.LeaveTie(key, tie, true);
            this.BuildLinePath();
            this.OnWireTieChanged(new STNodeEditorWireTieEventArgs(WireTieChange.UntiedLink, id, 1, before, this.GetWireTies()));
            return true;
        }

        /// <summary>Move a wire tie's middle to a canvas point - as the user's drag does (WireTieChanged is raised).</summary>
        public bool MoveWireTie(int id, PointF to) {
            WireTie tie = this.TieById(id);
            if (tie == null) return false;
            PointF snapped = SnapRoutePoint(to);
            if (snapped == tie.Position) return true;
            WireTieState[] before = this.GetWireTies();
            tie.Position = snapped;
            this.BuildLinePath();
            this.OnWireTieChanged(new STNodeEditorWireTieEventArgs(WireTieChange.Moved, id, tie.Members.Count, before, this.GetWireTies()));
            return true;
        }

        /// <summary>
        /// Put a wire tie back on its links' path - halfway between where they come from and where they go next (a pin, a
        /// reroute point or the next tie), by the median link, so ties along the same links keep their order - with its lanes
        /// in the order of those, so they don't cross: as the user does (WireTieChanged is raised).
        /// </summary>
        public bool StraightenWireTie(int id) {
            WireTie tie = this.TieById(id);
            if (tie == null) return false;
            WireTieState[] before = this.GetWireTies();
            this.StraightenTie(tie);
            this.ClearOfNodes(tie);
            this.BuildLinePath();
            this.OnWireTieChanged(new STNodeEditorWireTieEventArgs(WireTieChange.Straightened, id, tie.Members.Count, before, this.GetWireTies()));
            return true;
        }

        /// <summary>
        /// Put these wire ties (all of them for null) back on their links' path after their nodes have been laid out afresh: each
        /// link's ties evenly along its pin-to-pin line, in order, so ties along the same links keep their order; lanes in the
        /// order of the pins the links come from. Raises nothing. Returns how many moved.
        /// </summary>
        public int PlaceWireTies(IEnumerable<int> ids = null) {
            HashSet<int> only = ids == null ? null : new HashSet<int>(ids);
            List<WireTie> placing = m_ties.Where(o => only == null || only.Contains(o.Id)).ToList();
            Dictionary<WireTie, PointF> was = placing.ToDictionary(o => o, o => o.Position);
            foreach (WireTie tie in placing) this.PlaceTie(tie);
            foreach (WireTie tie in placing) this.ClearOfNodes(tie); //once all are placed: their neighbours bound each
            this.BuildLinePath();
            return placing.Count(o => o.Position != was[o]);
        }

        /// <summary>Have the next left press on the canvas draw a tie line, as holding the tie key does (Escape gives up).</summary>
        public void ArmTieLine() {
            if (!this.AllowWireTies) return;
            m_tie_armed = true;
            this.HookTieKeys();
            this.Cursor = Cursors.Cross;
        }

        /// <summary>Give up a tie line being drawn, or one armed with ArmTieLine.</summary>
        public void CancelTieLine() {
            bool was = m_tie_line || m_tie_armed;
            m_tie_armed = false;
            if (this.Cursor == Cursors.Cross) this.Cursor = Cursors.Default;
            if (m_tie_line) {
                m_tie_line = false;
                m_tie_line_crossings.Clear();
                if (m_ca == CanvasAction.MoveReroute) m_ca = CanvasAction.None;
            }
            if (was) this.Invalidate();
        }

        protected virtual void OnWireTieChanged(STNodeEditorWireTieEventArgs e) {
            if (this.WireTieChanged != null) this.WireTieChanged(this, e);
        }

        #endregion

        #region A line's stops

        private WireTie TieById(int id) {
            return m_ties.FirstOrDefault(o => o.Id == id);
        }

        //A tie whose lines are on this page
        private bool TieOnPage(WireTie tie) {
            return tie.Members.Count != 0 && tie.Members.All(o => o.Item1.Owner?.Owner == this && o.Item2.Owner?.Owner == this);
        }

        private WireTieState StateOf(WireTie tie) {
            WireTieState state = new WireTieState() { Id = tie.Id, Position = tie.Position, Axis = tie.Axis, Members = new List<WireTieMemberState>() };
            foreach ((STNodeOption, STNodeOption) key in tie.Members) {
                List<TieStop> stops;
                int order = m_line_ties.TryGetValue(key, out stops) ? stops.FindIndex(o => o.Tie == tie) : -1;
                state.Members.Add(new WireTieMemberState() { From = key.Item1, To = key.Item2, Slot = order < 0 ? 0 : stops[order].Slot, Order = Math.Max(order, 0) });
            }
            return state;
        }

        /* A line's stops in order, as codes: an own reroute point's index, or -(1 + the index of a tie among the line's ties).
           Each tie comes before the own point its Slot names. */
        private List<int> StopCodes((STNodeOption, STNodeOption) key) {
            List<PointF> own;
            int ownCount = m_routes.TryGetValue(key, out own) ? own.Count : 0;
            List<TieStop> ties;
            m_line_ties.TryGetValue(key, out ties);
            List<int> codes = new List<int>(ownCount + (ties?.Count ?? 0));
            int t = 0;
            for (int s = 0; s <= ownCount; s++) {
                while (ties != null && t < ties.Count && ties[t].Slot <= s) codes.Add(-1 - t++);
                if (s < ownCount) codes.Add(s);
            }
            while (ties != null && t < ties.Count) codes.Add(-1 - t++);
            return codes;
        }

        //Every point a line is drawn through, from its feeding end: its own reroute points and its lanes of its ties. Null for none.
        private List<PointF> StopsOf((STNodeOption, STNodeOption) key) {
            List<TieStop> ties;
            List<PointF> own;
            bool hasOwn = m_routes.TryGetValue(key, out own) && own.Count != 0;
            if (!m_line_ties.TryGetValue(key, out ties) || ties.Count == 0) return hasOwn ? own : null;
            List<PointF> stops = new List<PointF>();
            foreach (int code in this.StopCodes(key))
                stops.Add(code >= 0 ? own[code] : this.LanePoint(ties[-1 - code].Tie, key));
            return stops;
        }

        //Where a line passes through a tie: its lane, out from the tie's middle
        private PointF LanePoint(WireTie tie, (STNodeOption, STNodeOption) key) {
            int lane = tie.Members.IndexOf(key);
            float offset = (Math.Max(lane, 0) - (tie.Members.Count - 1) / 2f) * TieLaneSpacing;
            return tie.Axis == 0 ? new PointF(tie.Position.X, tie.Position.Y + offset) : new PointF(tie.Position.X + offset, tie.Position.Y);
        }

        //A line's route with its ties as markers (see GetLineRoute)
        private PointF[] EncodeRoute((STNodeOption, STNodeOption) key) {
            List<PointF> own;
            m_routes.TryGetValue(key, out own);
            List<TieStop> ties;
            if (!m_line_ties.TryGetValue(key, out ties) || ties.Count == 0) return own == null ? new PointF[0] : own.ToArray();
            List<PointF> route = new List<PointF>();
            foreach (int code in this.StopCodes(key)) {
                if (code >= 0) {
                    route.Add(own[code]);
                    continue;
                }
                WireTie tie = ties[-1 - code].Tie;
                route.Add(new PointF(TieMarkX, tie.Id));
                route.Add(tie.Position);
                route.Add(new PointF(TieMarkX, Math.Max(tie.Members.IndexOf(key), 0) * 2 + tie.Axis));
            }
            return route.ToArray();
        }

        //A route array split into the line's own points and its tie stops; false when it names no ties
        private static bool DecodeRoute(IEnumerable<PointF> points, out List<PointF> own, out List<TieMark> ties) {
            own = new List<PointF>();
            ties = new List<TieMark>();
            PointF[] all = points == null ? new PointF[0] : points.ToArray();
            for (int i = 0; i < all.Length; i++) {
                if (!IsWireTieMarker(all[i])) {
                    own.Add(all[i]);
                    continue;
                }
                if (i + 2 >= all.Length || IsWireTieMarker(all[i + 1]) || !IsWireTieMarker(all[i + 2])) break; //cut short: the rest is not trusted
                int packed = (int)all[i + 2].Y;
                ties.Add(new TieMark() { Id = (int)all[i].Y, Position = all[i + 1], Rank = packed / 2, Axis = (byte)(packed & 1), Slot = own.Count });
                i += 2;
            }
            return ties.Count != 0;
        }

        //A line's ties made these (from DecodeRoute): ties it has left are left, ties gone are made again where the marks say
        private void PutLineTies((STNodeOption, STNodeOption) key, List<TieMark> marks) {
            HashSet<int> keep = new HashSet<int>(marks.Select(o => o.Id));
            List<TieStop> old;
            if (m_line_ties.TryGetValue(key, out old)) {
                foreach (TieStop stop in old.ToList()) {
                    if (!keep.Contains(stop.Tie.Id)) this.LeaveTie(key, stop.Tie, true);
                }
            }
            List<TieStop> stops = new List<TieStop>();
            foreach (TieMark mark in marks) {
                if (stops.Any(o => o.Tie.Id == mark.Id)) continue;
                WireTie tie = this.TieById(mark.Id);
                if (tie == null) {
                    if (!m_dead_ties.TryGetValue(mark.Id, out tie)) tie = new WireTie() { Id = mark.Id };
                    m_dead_ties.Remove(mark.Id);
                    m_ties.Add(tie);
                }
                tie.Position = mark.Position;
                tie.Axis = mark.Axis;
                if (!tie.Members.Contains(key)) {
                    tie.Members.Insert(LaneFor(tie, key, mark.Rank), key);
                    NoteLane(tie, key);
                }
                stops.Add(new TieStop() { Tie = tie, Slot = mark.Slot });
            }
            if (stops.Count == 0)
                m_line_ties.Remove(key);
            else
                m_line_ties[key] = stops;
            m_next_tie_id = Math.Max(m_next_tie_id, m_ties.Count == 0 ? 1 : m_ties.Max(o => o.Id) + 1);
        }

        //A line's ties kept in its order and among its own points: no slot past its last point, none before the one ahead of it
        private void ClampTieSlots((STNodeOption, STNodeOption) key) {
            List<TieStop> stops;
            if (!m_line_ties.TryGetValue(key, out stops)) return;
            List<PointF> own;
            int ownCount = m_routes.TryGetValue(key, out own) ? own.Count : 0;
            int floor = 0;
            foreach (TieStop stop in stops) {
                stop.Slot = Math.Max(floor, Math.Min(stop.Slot, ownCount));
                floor = stop.Slot;
            }
        }

        //An own point taken out at an index: the ties after it come one point sooner
        private void ShiftTieSlots((STNodeOption, STNodeOption) key, int index, int delta) {
            List<TieStop> stops;
            if (!m_line_ties.TryGetValue(key, out stops)) return;
            foreach (TieStop stop in stops) {
                if (stop.Slot > index) stop.Slot += delta;
            }
            this.ClampTieSlots(key);
        }

        //How many of a line's own points come before a piece of it (the piece after stop piece - 1)
        private int OwnIndexAtPiece((STNodeOption, STNodeOption) key, int piece) {
            List<int> codes = this.StopCodes(key);
            int count = 0;
            for (int i = 0; i < Math.Min(piece, codes.Count); i++)
                if (codes[i] >= 0) count++;
            return count;
        }

        //An own point about to go in at a piece of a line, as its index-th: the ties after that piece come one point later
        private void MakeRoomForOwnPoint((STNodeOption, STNodeOption) key, int piece, int index) {
            List<TieStop> stops;
            if (!m_line_ties.TryGetValue(key, out stops)) return;
            List<int> codes = this.StopCodes(key);
            for (int i = 0; i < codes.Count; i++) {
                if (codes[i] >= 0) continue;
                TieStop stop = stops[-1 - codes[i]];
                if (i >= piece && stop.Slot >= index) stop.Slot++;
            }
        }

        //A tie put in a piece of a line
        private void InsertTieStop((STNodeOption, STNodeOption) key, int piece, WireTie tie) {
            List<int> codes = this.StopCodes(key);
            int slot = 0, at = 0;
            for (int i = 0; i < Math.Min(piece, codes.Count); i++) {
                if (codes[i] >= 0) slot++;
                else at++;
            }
            List<TieStop> stops;
            if (!m_line_ties.TryGetValue(key, out stops)) m_line_ties.Add(key, stops = new List<TieStop>());
            stops.Insert(Math.Min(at, stops.Count), new TieStop() { Tie = tie, Slot = slot });
        }

        //The ties either side of a piece of a line, when its stops there are ties
        private WireTie NeighbourTie((STNodeOption, STNodeOption) key, int piece, bool before) {
            List<TieStop> stops;
            if (!m_line_ties.TryGetValue(key, out stops)) return null;
            List<int> codes = this.StopCodes(key);
            int index = before ? piece - 1 : piece;
            if (index < 0 || index >= codes.Count || codes[index] >= 0) return null;
            return stops[-1 - codes[index]].Tie;
        }

        //Lanes of a new tie for links that share the tie before it (or after it): in that tie's order, in the lanes they have
        private void AdoptNeighbourOrder(List<TieCrossing> lanes, bool before) {
            foreach (IGrouping<WireTie, int> group in Enumerable.Range(0, lanes.Count)
                .Select(i => (i, tie: this.NeighbourTie(lanes[i].Key, lanes[i].Piece, before)))
                .Where(o => o.tie != null).GroupBy(o => o.tie, o => o.i).ToList()) {
                List<int> places = group.ToList();
                if (places.Count < 2) continue;
                List<TieCrossing> ordered = places.Select(i => lanes[i]).OrderBy(o => group.Key.Members.IndexOf(o.Key)).ToList();
                for (int i = 0; i < places.Count; i++) lanes[places[i]] = ordered[i];
            }
        }

        //A line out of a tie: untied (its lane forgotten), or disconnected (its lane kept, and the tie with it when it was the last)
        private void LeaveTie((STNodeOption, STNodeOption) key, WireTie tie, bool untied) {
            tie.Members.Remove(key);
            if (untied) tie.Lanes.Remove(LaneId(key));
            List<TieStop> stops;
            if (m_line_ties.TryGetValue(key, out stops)) {
                stops.RemoveAll(o => o.Tie == tie);
                if (stops.Count == 0) m_line_ties.Remove(key);
            }
            if (tie.Members.Count != 0) return;
            if (!untied) m_dead_ties[tie.Id] = tie;
            this.ForgetTie(tie);
        }

        //A line gone: out of all its ties
        private void LeaveAllTies((STNodeOption, STNodeOption) key) {
            List<TieStop> stops;
            if (!m_line_ties.TryGetValue(key, out stops)) return;
            foreach (TieStop stop in stops.ToList()) this.LeaveTie(key, stop.Tie, false);
            m_line_ties.Remove(key);
        }

        private void RemoveTie(WireTie tie) {
            foreach ((STNodeOption, STNodeOption) key in tie.Members.ToList()) this.LeaveTie(key, tie, true);
            this.ForgetTie(tie);
        }

        //A link by its ends' entities and pins: what a lane is remembered by when its line object goes
        private static string LaneId((STNodeOption, STNodeOption) key) {
            return End(key.Item1) + ">" + End(key.Item2);
            string End(STNodeOption pin) => (pin.Owner?.Entity == null ? 0u : pin.Owner.ShortGUID.AsUInt32) + "." + pin.ShortGUID.AsUInt32 + "." + (int)pin.Location;
        }

        private static void RememberLanes(WireTie tie) {
            tie.Lanes.Clear();
            tie.Lanes.AddRange(tie.Members.Select(LaneId));
        }

        //Where a line put back into a tie goes: among the lines there now, where its remembered lane was - else at its rank
        private static int LaneFor(WireTie tie, (STNodeOption, STNodeOption) key, int rank) {
            int remembered = tie.Lanes.IndexOf(LaneId(key));
            if (remembered < 0) return Math.Max(0, Math.Min(rank, tie.Members.Count));
            int before = 0;
            foreach ((STNodeOption, STNodeOption) member in tie.Members) {
                int lane = tie.Lanes.IndexOf(LaneId(member));
                if (lane >= 0 && lane < remembered) before++;
            }
            return before;
        }

        //A line just put in a tie is remembered after the lane of the line before it
        private static void NoteLane(WireTie tie, (STNodeOption, STNodeOption) key) {
            string id = LaneId(key);
            if (tie.Lanes.Contains(id)) return;
            int index = tie.Members.IndexOf(key);
            int after = index <= 0 ? -1 : tie.Lanes.IndexOf(LaneId(tie.Members[index - 1]));
            tie.Lanes.Insert(after + 1, id);
        }

        private void ForgetTie(WireTie tie) {
            m_ties.Remove(tie);
            if (m_tie_hover == tie) m_tie_hover = null;
            if (m_tie_selected == tie) m_tie_selected = null;
            if (m_tie_drag == tie) m_tie_drag = null;
            m_ties_with_nodes.Remove(tie);
        }

        //A tie halfway between each link's stops either side of it (pins, reroute points, other ties' lanes), lanes in the order
        //of those stops, so it lines up with its neighbours in a conduit without crossing their wires
        private void StraightenTie(WireTie tie) {
            List<((STNodeOption, STNodeOption) key, PointF prev, PointF next)> sides = new List<((STNodeOption, STNodeOption), PointF, PointF)>();
            foreach ((STNodeOption, STNodeOption) key in tie.Members) {
                if (key.Item1.Owner?.Owner != this || key.Item2.Owner?.Owner != this) continue;
                List<int> codes = this.StopCodes(key);
                List<TieStop> stops;
                m_line_ties.TryGetValue(key, out stops);
                int at = codes.FindIndex(c => c < 0 && stops[-1 - c].Tie == tie);
                if (at < 0) continue;
                sides.Add((key, at == 0 ? PinPoint(key.Item1) : this.StopPoint(key, codes[at - 1]), at == codes.Count - 1 ? PinPoint(key.Item2) : this.StopPoint(key, codes[at + 1])));
            }
            if (sides.Count == 0) return;
            tie.Position = SnapRoutePoint(new PointF(Median(sides.Select(o => (o.prev.X + o.next.X) / 2f)), Median(sides.Select(o => (o.prev.Y + o.next.Y) / 2f))));
            List<(STNodeOption, STNodeOption)> sorted = sides
                .OrderBy(o => tie.Axis == 0 ? o.prev.Y : o.prev.X)
                .ThenBy(o => tie.Axis == 0 ? o.next.Y : o.next.X)
                .Select(o => o.key).ToList();
            tie.Members.RemoveAll(sorted.Contains);
            tie.Members.InsertRange(0, sorted);
            RememberLanes(tie);
        }

        /* A tie placed for the user over a node is slid along its links (never across them) to the nearest spot clear of the
           nodes, staying between where they come from and where they go next, so it keeps its place in a conduit */
        private void ClearOfNodes(WireTie tie) {
            List<RectangleF> nodes = new List<RectangleF>();
            foreach (STNode node in this._Nodes) {
                if (node == null) continue;
                RectangleF r = node.Rectangle;
                r.Inflate(6f, 6f);
                nodes.Add(r);
            }
            bool Clear(PointF at) {
                PointF keep = tie.Position;
                tie.Position = at;
                RectangleF all = RectangleF.Union(TieStrap(tie), TieHead(tie));
                tie.Position = keep;
                return !nodes.Any(o => o.IntersectsWith(all));
            }
            if (Clear(tie.Position)) return;

            List<float> lows = new List<float>(), highs = new List<float>();
            foreach ((STNodeOption, STNodeOption) key in tie.Members) {
                if (key.Item1.Owner?.Owner != this || key.Item2.Owner?.Owner != this) continue;
                List<int> codes = this.StopCodes(key);
                List<TieStop> stops;
                m_line_ties.TryGetValue(key, out stops);
                int at = codes.FindIndex(c => c < 0 && stops[-1 - c].Tie == tie);
                if (at < 0) continue;
                PointF prev = at == 0 ? PinPoint(key.Item1) : this.StopPoint(key, codes[at - 1]);
                PointF next = at == codes.Count - 1 ? PinPoint(key.Item2) : this.StopPoint(key, codes[at + 1]);
                lows.Add(tie.Axis == 0 ? prev.X : prev.Y);
                highs.Add(tie.Axis == 0 ? next.X : next.Y);
            }
            if (lows.Count == 0) return;
            float low = Median(lows) + 20f, high = Median(highs) - 20f;
            float along = tie.Axis == 0 ? tie.Position.X : tie.Position.Y;
            for (float step = 10f; step <= 600f; step += 10f) {
                foreach (float sign in new[] { -1f, 1f }) {
                    float to = along + sign * step;
                    if (to < low || to > high) continue;
                    PointF candidate = tie.Axis == 0 ? new PointF(to, tie.Position.Y) : new PointF(tie.Position.X, to);
                    if (!Clear(candidate)) continue;
                    tie.Position = SnapRoutePoint(candidate);
                    return;
                }
            }
        }

        private static float Median(IEnumerable<float> values) {
            List<float> sorted = values.OrderBy(o => o).ToList();
            if (sorted.Count == 0) return 0f;
            int middle = sorted.Count / 2;
            return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2f;
        }

        //Where one of a line's stops is drawn (see StopCodes)
        private PointF StopPoint((STNodeOption, STNodeOption) key, int code) {
            return code >= 0 ? m_routes[key][code] : this.LanePoint(m_line_ties[key][-1 - code].Tie, key);
        }

        //Where a tie goes on its links' straight path: for each link, its share of the way from pin to pin by its place among
        //the link's ties - the median of those, so one link going far off doesn't pull the tie off the rest. Lanes go in the
        //order of the pins the links come from.
        private void PlaceTie(WireTie tie) {
            List<(STNodeOption, STNodeOption)> members = tie.Members.Where(o => o.Item1.Owner?.Owner == this && o.Item2.Owner?.Owner == this).ToList();
            if (members.Count == 0) return;
            List<PointF> shares = new List<PointF>();
            foreach ((STNodeOption, STNodeOption) key in members) {
                List<TieStop> stops;
                int place = m_line_ties.TryGetValue(key, out stops) ? Math.Max(0, stops.FindIndex(o => o.Tie == tie)) : 0;
                float share = (place + 1f) / ((stops?.Count ?? 1) + 1f);
                PointF from = PinPoint(key.Item1), to = PinPoint(key.Item2);
                shares.Add(new PointF(from.X + (to.X - from.X) * share, from.Y + (to.Y - from.Y) * share));
            }
            tie.Position = SnapRoutePoint(new PointF(Median(shares.Select(o => o.X)), Median(shares.Select(o => o.Y))));
            List<(STNodeOption, STNodeOption)> sorted = tie.Members
                .OrderBy(o => tie.Axis == 0 ? PinPoint(o.Item1).Y : PinPoint(o.Item1).X)
                .ThenBy(o => tie.Axis == 0 ? PinPoint(o.Item2).Y : PinPoint(o.Item2).X).ToList();
            tie.Members.Clear();
            tie.Members.AddRange(sorted);
            RememberLanes(tie);
        }

        #endregion

        #region Crossing links

        //Each line on the page a straight line between two canvas points crosses, where it first crosses it
        private List<TieCrossing> FindTieCrossings(PointF a, PointF b) {
            List<TieCrossing> found = new List<TieCrossing>();
            if (Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < 2f) return found;
            foreach (STNode node in this._Nodes) {
                if (node == null) continue;
                foreach (STNodeOption op in node.OutputOptions.Cast<STNodeOption>().Concat(node.TopOptions.Cast<STNodeOption>())) {
                    if (op == null || op == STNodeOption.Empty || !Feeds(op)) continue;
                    foreach (STNodeOption v in op.ConnectedOption) {
                        if (v?.Owner?.Owner != this) continue;
                        (STNodeOption, STNodeOption) key = (op, v);
                        TieCrossing best = new TieCrossing() { T = float.MaxValue };
                        int piece = 0;
                        foreach ((PointF p0, PointF p1, PointF p2, PointF p3) bezier in this.LinePieces(key)) {
                            PointF hit;
                            float t;
                            if (CrossesBezier(a, b, bezier.p0, bezier.p1, bezier.p2, bezier.p3, out hit, out t) && t < best.T)
                                best = new TieCrossing() { Key = key, Piece = piece, Point = hit, T = t };
                            piece++;
                        }
                        if (best.T != float.MaxValue) found.Add(best);
                    }
                }
            }
            return found;
        }

        //A line's pieces as drawn (see OnDrawConnectedLine)
        private IEnumerable<(PointF, PointF, PointF, PointF)> LinePieces((STNodeOption, STNodeOption) key) {
            STNodeOption op = key.Item1, v = key.Item2;
            bool vertical = op.Location == PinLocation.Top;
            PointF start = PinPoint(op), end = PinPoint(v);
            PointF p0, p1, p2, p3;
            List<PointF> stops = this.StopsOf(key);
            if (stops == null) {
                float curvature = op.Owner == v.Owner ? _Curvature * _SelfConnectionCurvatureMultiplier : _Curvature;
                if (vertical)
                    GetVerticalBezierPoints(start, end, curvature, true, out p0, out p1, out p2, out p3);
                else
                    GetHorizontalBezierPoints(start, end, curvature, out p0, out p1, out p2, out p3);
                yield return (p0, p1, p2, p3);
                yield break;
            }
            PointF from = start;
            for (int i = 0; i <= stops.Count; i++) {
                PointF to = i < stops.Count ? stops[i] : end;
                this.GetRoutePieceBezierPoints(from, to, vertical, out p0, out p1, out p2, out p3);
                yield return (p0, p1, p2, p3);
                from = to;
            }
        }

        //Where a segment first crosses a cubic bezier (flattened), and how far along the segment
        private static bool CrossesBezier(PointF a, PointF b, PointF p0, PointF p1, PointF p2, PointF p3, out PointF hit, out float t) {
            hit = PointF.Empty;
            t = float.MaxValue;
            RectangleF bounds = BoundsFromControlPoints(p0, p1, p2, p3, 1f);
            RectangleF segment = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            segment.Inflate(1f, 1f);
            if (!bounds.IntersectsWith(segment)) return false;
            float length = Hypot(p1.X - p0.X, p1.Y - p0.Y) + Hypot(p2.X - p1.X, p2.Y - p1.Y) + Hypot(p3.X - p2.X, p3.Y - p2.Y);
            int samples = Math.Max(12, Math.Min(64, (int)(length / 12f)));
            PointF prev = p0;
            for (int i = 1; i <= samples; i++) {
                PointF curr = EvalCubicBezier(p0, p1, p2, p3, i / (float)samples);
                float s, u;
                if (SegmentsCross(a, b, prev, curr, out s, out u) && s < t) {
                    t = s;
                    hit = new PointF(a.X + (b.X - a.X) * s, a.Y + (b.Y - a.Y) * s);
                }
                prev = curr;
            }
            return t != float.MaxValue;
        }

        private static bool SegmentsCross(PointF a, PointF b, PointF c, PointF d, out float s, out float u) {
            float rX = b.X - a.X, rY = b.Y - a.Y, qX = d.X - c.X, qY = d.Y - c.Y;
            float denominator = rX * qY - rY * qX;
            s = u = 0f;
            if (Math.Abs(denominator) < 1e-6f) return false;
            float acX = c.X - a.X, acY = c.Y - a.Y;
            s = (acX * qY - acY * qX) / denominator;
            u = (acX * rY - acY * rX) / denominator;
            return s >= 0f && s <= 1f && u >= 0f && u <= 1f;
        }

        #endregion

        #region Mouse

        private bool TieKeyHeld() {
            if (m_tie_key_forced.HasValue) return m_tie_key_forced.Value;
            if (this.TieKey == Keys.None) return false;
            try {
                return (GetAsyncKeyState((int)this.TieKey) & 0x8000) != 0;
            } catch (Exception) {
                return false;
            }
        }

        private bool WantsTieLine() {
            return this.AllowWireTies && (m_tie_armed || this.TieKeyHeld());
        }

        //Escape gives up a tie line: the editor's own key handling is the host's, so it is heard from the KeyDown event
        private void HookTieKeys() {
            if (m_tie_keys_hooked) return;
            m_tie_keys_hooked = true;
            this.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Escape && (m_tie_line || m_tie_armed)) {
                    this.CancelTieLine();
                    e.Handled = true;
                }
            };
        }

        private void BeginTieLine(PointF at) {
            m_tie_armed = false;
            if (this.Cursor == Cursors.Cross) this.Cursor = Cursors.Default;
            m_tie_line = true;
            m_tie_line_from = m_tie_line_to = at;
            m_tie_line_crossings.Clear();
            this.HookTieKeys();
            m_ca = CanvasAction.MoveReroute;
            this.Invalidate();
        }

        private void PressWireTie(WireTie tie, PointF at) {
            m_tie_selected = tie;
            m_route_selected_index = -1;
            m_tie_drag = tie;
            m_tie_drag_grab = new PointF(at.X - tie.Position.X, at.Y - tie.Position.Y);
            m_tie_drag_start = tie.Position;
            m_tie_drag_before = this.GetWireTies();
        }

        //A move with the left button down while drawing a tie line or dragging a tie: true when it was one of those
        private bool DragTieLineOrTie(PointF at) {
            if (m_tie_line) {
                m_tie_line_to = at;
                m_tie_line_crossings = this.FindTieCrossings(m_tie_line_from, m_tie_line_to);
                this.Invalidate();
                return true;
            }
            if (m_tie_drag != null) {
                m_tie_drag.Position = SnapRoutePoint(new PointF(at.X - m_tie_drag_grab.X, at.Y - m_tie_drag_grab.Y));
                this.BuildLinePath();
                return true;
            }
            return false;
        }

        //The button let go after either: the links crossed are tied, or the tie's move is raised
        private bool ReleaseTieLineOrTie() {
            if (m_tie_line) {
                m_tie_line = false;
                m_tie_line_crossings.Clear();
                if (m_has_dragged) this.TieLinksAlong(m_tie_line_from, m_tie_line_to);
                this.Invalidate();
                return true;
            }
            if (m_tie_drag != null) {
                WireTie tie = m_tie_drag;
                m_tie_drag = null;
                if (tie.Position != m_tie_drag_start && m_ties.Contains(tie))
                    this.OnWireTieChanged(new STNodeEditorWireTieEventArgs(WireTieChange.Moved, tie.Id, tie.Members.Count, m_tie_drag_before, this.GetWireTies()));
                m_tie_drag_before = null;
                return true;
            }
            return false;
        }

        //The wire tie under the mouse (none while over a pin). True when that changed.
        private bool HoverWireTie(bool notOverPin) {
            WireTie tie = notOverPin ? this.FindWireTieAt(m_pt_in_canvas) : null;
            if (tie == m_tie_hover) return false;
            m_tie_hover = tie;
            return true;
        }

        //The tie at a canvas point: its strap or its head, with a few screen pixels' grace
        private WireTie FindWireTieAt(PointF at) {
            if (m_ties.Count == 0) return null;
            float reach = Math.Max(3f, 4f / Math.Max(this._CanvasScale, 0.01f));
            for (int i = m_ties.Count - 1; i >= 0; i--) {
                WireTie tie = m_ties[i];
                if (!this.TieOnPage(tie)) continue;
                RectangleF strap = TieStrap(tie), head = TieHead(tie);
                strap.Inflate(reach, reach);
                head.Inflate(reach, reach);
                if (strap.Contains(at) || head.Contains(at)) return tie;
            }
            return null;
        }

        #endregion

        #region Drawing

        private static RectangleF TieStrap(WireTie tie) {
            float length = Math.Max(0, tie.Members.Count - 1) * TieLaneSpacing + TieStrapPad * 2f;
            return tie.Axis == 0
                ? new RectangleF(tie.Position.X - TieStrapWidth / 2f, tie.Position.Y - length / 2f, TieStrapWidth, length)
                : new RectangleF(tie.Position.X - length / 2f, tie.Position.Y - TieStrapWidth / 2f, length, TieStrapWidth);
        }

        //The tie's head, at the strap's top end (left end across): what is grabbed, with the count on it (wide enough for it)
        private static RectangleF TieHead(WireTie tie) {
            RectangleF strap = TieStrap(tie);
            float width = Math.Max(TieHeadSize, 6f + 6f * tie.Members.Count.ToString().Length);
            return tie.Axis == 0
                ? new RectangleF(tie.Position.X - width / 2f, strap.Top - TieHeadSize + 2f, width, TieHeadSize)
                : new RectangleF(strap.Left - width + 2f, tie.Position.Y - TieHeadSize / 2f, width, TieHeadSize);
        }

        private static GraphicsPath RoundedRect(RectangleF r, float radius) {
            GraphicsPath path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        //The ties over the lines and nodes (as reroute points are), and a tie line being drawn with the links it would tie
        private void DrawWireTies(Graphics g, float scale) {
            if (m_ties.Count == 0 && !m_tie_line) return;
            SmoothingMode smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.HighQuality;
            float edge = Math.Max(1f, 1f / scale);
            RectangleF visible = this.GetVisibleCanvasBounds(40f);
            using (SolidBrush strapFill = new SolidBrush(Color.FromArgb(240, 34, 36, 40)))
            using (SolidBrush headFill = new SolidBrush(Color.FromArgb(250, 62, 66, 74)))
            using (SolidBrush text = new SolidBrush(Color.White))
            using (Pen outline = new Pen(Color.FromArgb(225, 200, 202, 208), edge))
            using (Pen ring = new Pen(Color.White, Math.Max(1.5f, 1.5f / scale)))
            using (StringFormat centred = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
                foreach (WireTie tie in m_ties) {
                    if (!this.TieOnPage(tie)) continue;
                    RectangleF strap = TieStrap(tie), head = TieHead(tie);
                    RectangleF all = RectangleF.Union(strap, head);
                    if (m_cull_to_clip && !visible.IntersectsWith(all)) continue;
                    using (GraphicsPath strapPath = RoundedRect(strap, 3f)) {
                        g.FillPath(strapFill, strapPath);
                        g.DrawPath(outline, strapPath);
                    }
                    using (GraphicsPath headPath = RoundedRect(head, 3f)) {
                        g.FillPath(headFill, headPath);
                        g.DrawPath(outline, headPath);
                    }
                    if (tie.Members.Count > 1 && this._CanvasScale >= 0.45f)
                        g.DrawString(tie.Members.Count.ToString(), s_tie_count_font, text, new RectangleF(head.X, head.Y + 0.5f, head.Width, head.Height), centred);
                    if (tie == m_tie_selected || tie == m_tie_hover) {
                        ring.Color = tie == m_tie_selected ? Color.White : this._HighLineColor;
                        float grow = Math.Max(2.5f, 2.5f / scale);
                        all.Inflate(grow, grow);
                        using (GraphicsPath ringPath = RoundedRect(all, 5f)) g.DrawPath(ring, ringPath);
                    }
                }

                if (m_tie_line) {
                    using (Pen line = new Pen(this._HighLineColor, Math.Max(1.5f, 1.5f / scale)) { DashStyle = DashStyle.Dash }) {
                        g.DrawLine(line, m_tie_line_from, m_tie_line_to);
                        float r = Math.Max(4f, 4f / scale);
                        foreach (TieCrossing crossing in m_tie_line_crossings)
                            g.DrawEllipse(line, crossing.Point.X - r, crossing.Point.Y - r, r * 2f, r * 2f);
                    }
                }
            }
            g.SmoothingMode = smoothing;
            if ((m_tie_armed || m_tie_line) && m_cull_to_clip) this.DrawTieHint(g);
        }

        //What a tie line does, at the top left of the view while one is armed or being drawn
        private void DrawTieHint(Graphics g) {
            string hint;
            if (!m_tie_line)
                hint = "Tie Links: drag a line across the links to tie   (Esc cancels)";
            else if (m_tie_line_crossings.Count == 0)
                hint = "Drag across the links to tie   (Esc cancels)";
            else
                hint = "Release to tie " + m_tie_line_crossings.Count + (m_tie_line_crossings.Count == 1 ? " link" : " links") + "   (Esc cancels)";
            GraphicsState state = g.Save();
            g.ResetTransform();
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            SizeF size = g.MeasureString(hint, this.Font);
            RectangleF box = new RectangleF(8f, 8f, size.Width + 12f, size.Height + 6f);
            using (SolidBrush back = new SolidBrush(Color.FromArgb(200, 20, 20, 22)))
            using (SolidBrush text = new SolidBrush(Color.White)) {
                g.FillRectangle(back, box);
                g.DrawString(hint, this.Font, text, box.X + 6f, box.Y + 3f);
            }
            g.Restore(state);
        }

        #endregion
    }

    /// <summary>OpenCAGE: what the user did to the page's wire ties.</summary>
    public enum WireTieChange
    {
        Tied,
        Untied,
        UntiedLink,
        Moved,
        Straightened,
    }

    /// <summary>OpenCAGE: a wire tie as STNodeEditor.GetWireTies hands it out and SetWireTies takes it back.</summary>
    public sealed class WireTieState
    {
        /// <summary>Unique among the page's ties.</summary>
        public int Id;
        /// <summary>Its middle, in canvas coordinates.</summary>
        public PointF Position;
        /// <summary>0: its lanes are stacked down it (links running left to right); 1: across it (links running up or down).</summary>
        public byte Axis;
        /// <summary>The links tied, in lane order.</summary>
        public List<WireTieMemberState> Members = new List<WireTieMemberState>();
    }

    /// <summary>OpenCAGE: one link tied at a wire tie.</summary>
    public sealed class WireTieMemberState
    {
        /// <summary>The link's feeding pin (a right or top one).</summary>
        public STNodeOption From;
        /// <summary>The pin it feeds.</summary>
        public STNodeOption To;
        /// <summary>How many of the link's own reroute points come before the tie.</summary>
        public int Slot;
        /// <summary>The tie's place among the ties the link passes through, from its feeding end.</summary>
        public int Order;
    }

    /// <summary>OpenCAGE: the user changed the page's wire ties (STNodeEditor.WireTieChanged).</summary>
    public class STNodeEditorWireTieEventArgs : EventArgs
    {
        public STNodeEditorWireTieEventArgs(WireTieChange change, int tieId, int links, WireTieState[] before, WireTieState[] after) {
            this.Change = change;
            this.TieId = tieId;
            this.Links = links;
            this.Before = before;
            this.After = after;
        }

        public WireTieChange Change { get; }
        /// <summary>The tie changed.</summary>
        public int TieId { get; }
        /// <summary>How many links the change tied or untied (or the tie has, for a move).</summary>
        public int Links { get; }
        /// <summary>All the page's ties before the change.</summary>
        public WireTieState[] Before { get; }
        /// <summary>And after.</summary>
        public WireTieState[] After { get; }
    }

    public delegate void STNodeEditorWireTieEventHandler(object sender, STNodeEditorWireTieEventArgs e);
}
