using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dynamo.Graph.Nodes;

namespace DynamoMCP
{
    /// <summary>
    /// "Watch it build" mode (rules.json: "animate", "animation_speed"). Between edits it highlights the
    /// node being worked on (selection glow), glides the canvas to it with an eased pan, and pauses so the
    /// person can follow. Waits happen on the server thread, never on Dynamo's UI thread, so Dynamo keeps
    /// drawing. Everything here is cosmetic: any failure just skips the effect.
    /// </summary>
    internal sealed class Animator
    {
        private readonly Dyn _d;

        public Animator(Dyn d)
        {
            _d = d;
        }

        public bool On
        {
            get { try { return Rules.Current().Animate; } catch { return false; } }
        }

        private string Speed => (Rules.Current().AnimationSpeed ?? "normal").ToLowerInvariant();

        /// <summary>Pause after each step.</summary>
        private int StepMs => Speed == "slow" ? 700 : Speed == "fast" ? 140 : 350;

        /// <summary>Length of a camera glide.</summary>
        private int GlideMs => Speed == "slow" ? 650 : Speed == "fast" ? 240 : 420;

        // ------------------------------------------------------------ steps used by the tools

        /// <summary>A node was just added or changed: glow it, bring it into view, pause.</summary>
        public void ShowNode(NodeModel node)
        {
            if (!On || node == null) return;
            int glide = 0;
            Safe(() => _d.Ui(() =>
            {
                _d.Select(new[] { node });
                glide = GlideTo(new[] { node }, false) ? GlideMs : 0;
            }));
            SlideIn(node);
            Thread.Sleep(Math.Max(Math.Max(StepMs, glide + 60), EffectMs + 40));
        }

        public void ShowNode(string id)
        {
            if (!On || string.IsNullOrEmpty(id)) return;
            NodeModel n = null;
            Safe(() => n = _d.Ui(() => _d.Node(id)));
            ShowNode(n);
        }

        /// <summary>Before a wire is made: light up both ends (and keep the target in view).</summary>
        public void BeforeWire(NodeModel from, NodeModel to)
        {
            if (!On || from == null || to == null) return;
            int glide = 0;
            Safe(() => _d.Ui(() =>
            {
                _d.Select(new[] { from, to });
                glide = GlideTo(new[] { from, to }, false) ? GlideMs : 0;
            }));
            Thread.Sleep(Math.Max(StepMs / 2, glide + 40));
        }

        /// <summary>After a wire is made: draw it in from the output to the input, then let the person see it.</summary>
        public void AfterWire(NodeModel from, NodeModel to, int inPort)
        {
            if (!On) return;
            bool drawn = DrawWire(from, to, inPort);
            Thread.Sleep(drawn ? Math.Max(StepMs / 2, EffectMs + 40) : StepMs / 2);
        }

        /// <summary>End of a build: clear the glow and glide out to show the given nodes (or the whole graph).</summary>
        public void Finish(IEnumerable<NodeModel> focus)
        {
            if (!On) return;
            var list = focus?.Where(n => n != null).ToList() ?? new List<NodeModel>();
            Safe(() => _d.Ui(() =>
            {
                _d.Select(new NodeModel[0]);
                var all = list.Count > 0 ? list : _d.Nodes;
                if (all.Count > 0) GlideTo(all, true);
            }));
            Thread.Sleep(GlideMs + 80);
        }

        /// <summary>Remove the glow without moving the camera.</summary>
        public void ClearHighlight()
        {
            if (!On) return;
            Safe(() => _d.Ui(() => _d.Select(new NodeModel[0])));
        }

        private static void Safe(Action a)
        {
            try { a(); } catch { /* cosmetic only */ }
        }

        // ------------------------------------------------------------ node and wire effects

        /// <summary>Length of the slide-in and wire-draw effects.</summary>
        private int EffectMs => Speed == "slow" ? 520 : Speed == "fast" ? 200 : 340;

        /// <summary>
        /// Style 2: the new node slides in from the left (30 px) while fading in. Works on the node's view
        /// (Dynamo creates it a moment after the model), so it retries briefly. The node's own transforms are
        /// left alone: the slide uses a transform of ours that is removed again when it ends.
        /// </summary>
        private void SlideIn(NodeModel node)
        {
            if (node == null) return;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                bool done = false;
                Safe(() => _d.Ui(() =>
                {
                    var view = FindView(node, "NodeViewModel", "NodeModel");
                    if (view == null) return;
                    done = true;
                    var dur = new Duration(TimeSpan.FromMilliseconds(EffectMs));
                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    var original = view.RenderTransform;
                    var slide = new TranslateTransform(-30, 0);
                    var group = new TransformGroup();
                    if (original != null && !(original is MatrixTransform && ((MatrixTransform)original).Matrix.IsIdentity)) group.Children.Add(original);
                    group.Children.Add(slide);
                    view.RenderTransform = group;
                    var move = new DoubleAnimation(-30, 0, dur) { EasingFunction = ease };
                    move.Completed += (s, e) => { try { view.RenderTransform = original ?? Transform.Identity; } catch { } };
                    slide.BeginAnimation(TranslateTransform.XProperty, move);
                    var fade = new DoubleAnimation(0, 1, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
                    view.BeginAnimation(UIElement.OpacityProperty, fade);
                }));
                if (done) return;
                Thread.Sleep(30);
            }
        }

        /// <summary>
        /// Style 2: the new wire draws itself from the output port to the input port, using a dash that grows
        /// along the curve. The wire's own dash settings are put back when it ends.
        /// </summary>
        private bool DrawWire(NodeModel from, NodeModel to, int inPort)
        {
            if (from == null || to == null) return false;
            bool drawn = false;
            for (int attempt = 0; attempt < 6 && !drawn; attempt++)
            {
                Safe(() => _d.Ui(() =>
                {
                    object connector = null;
                    if (inPort >= 0 && inPort < to.InPorts.Count)
                        connector = to.InPorts[inPort].Connectors.FirstOrDefault(c => c.Start != null && c.Start.Owner == from);
                    if (connector == null) return;
                    var view = FindView(connector, "ConnectorViewModel", "ConnectorModel");
                    if (view == null) return;
                    var paths = Descendants(view).OfType<System.Windows.Shapes.Path>()
                        .Where(p => p.IsVisible && p.Data != null && p.StrokeThickness > 0).ToList();
                    if (paths.Count == 0) return;
                    // The wire may be drawn by more than one path (the line, a wider hit area, a highlight):
                    // animate every path about as long as the longest one; skip arrow heads and dots.
                    double max = paths.Max(p => Length(p.Data));
                    if (max < 4) return;
                    var dashProp = System.Windows.Shapes.Shape.StrokeDashArrayProperty;
                    foreach (var curve in paths.Where(p => Length(p.Data) >= max * 0.8))
                    {
                        double len = Length(curve.Data) / Math.Max(0.5, curve.StrokeThickness);
                        if (len < 2) continue;
                        drawn = true;
                        var c = curve;
                        // put the wire's own dash setting back afterwards (a binding, a local value, or nothing)
                        var binding = System.Windows.Data.BindingOperations.GetBindingBase(c, dashProp);
                        var local = c.ReadLocalValue(dashProp);
                        c.StrokeDashArray = new DoubleCollection { len, len };
                        var draw = new DoubleAnimation(len, 0, new Duration(TimeSpan.FromMilliseconds(EffectMs)))
                        {
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                            FillBehavior = FillBehavior.Stop
                        };
                        draw.Completed += (s2, e2) =>
                        {
                            try
                            {
                                if (binding != null) c.SetBinding(dashProp, binding);
                                else if (local == DependencyProperty.UnsetValue) c.ClearValue(dashProp);
                                else c.SetValue(dashProp, local);
                            }
                            catch { }
                        };
                        c.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, draw);
                    }
                }));
                if (!drawn) Thread.Sleep(30);
            }
            return drawn;
        }

        /// <summary>The on-screen element whose view model wraps this model (e.g. NodeViewModel.NodeModel == node).</summary>
        private FrameworkElement FindView(object model, string viewModelType, string modelProperty)
        {
            foreach (var fe in Descendants(_d.P.DynamoWindow).OfType<FrameworkElement>())
            {
                var dc = fe.DataContext;
                if (dc == null || dc.GetType().Name != viewModelType) continue;
                if (!ReferenceEquals(R.Get(dc, modelProperty), model)) continue;
                // the outermost element bound to it is the view itself
                var parent = VisualTreeHelper.GetParent(fe) as FrameworkElement;
                if (parent != null && ReferenceEquals(parent.DataContext, dc)) continue;
                return fe;
            }
            return null;
        }

        private static double Length(Geometry g)
        {
            try
            {
                double total = 0;
                var flat = g.GetFlattenedPathGeometry();
                foreach (var fig in flat.Figures)
                {
                    var last = fig.StartPoint;
                    foreach (var seg in fig.Segments)
                    {
                        var pts = seg is PolyLineSegment ? ((PolyLineSegment)seg).Points
                                : seg is LineSegment ? new PointCollection { ((LineSegment)seg).Point } : null;
                        if (pts == null) continue;
                        foreach (var p in pts) { total += (p - last).Length; last = p; }
                    }
                }
                return total;
            }
            catch { return 0; }
        }

        // ------------------------------------------------------------ camera

        private DispatcherTimer _timer;

        /// <summary>
        /// Glide the canvas so the nodes are visible. fit = zoom to frame them; otherwise keep the zoom
        /// (nudged into a readable range) and only move when they're near or past the edge.
        /// Returns whether a glide started. Must run on the UI thread.
        /// </summary>
        private bool GlideTo(IList<NodeModel> nodes, bool fit)
        {
            var cam = FindCamera();
            if (cam == null) return false;
            double vw = cam.Viewport.ActualWidth, vh = cam.Viewport.ActualHeight;
            if (vw < 50 || vh < 50) return false;

            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var n in nodes)
            {
                double w = Size(n, "Width", 160), h = Size(n, "Height", 90);
                minX = Math.Min(minX, n.X); minY = Math.Min(minY, n.Y);
                maxX = Math.Max(maxX, n.X + w); maxY = Math.Max(maxY, n.Y + h);
            }
            double zoom = cam.Scale.ScaleX;
            double targetZoom = fit
                ? Clamp(Math.Min((vw - 120) / Math.Max(1, maxX - minX), (vh - 120) / Math.Max(1, maxY - minY)), 0.1, 1.0)
                : Clamp(zoom, 0.55, 1.6);

            if (!fit && Math.Abs(targetZoom - zoom) < 0.01)
            {
                // Already readable: stay put if the nodes sit comfortably inside the view.
                double sx0 = minX * zoom + cam.Move.X, sy0 = minY * zoom + cam.Move.Y;
                double sx1 = maxX * zoom + cam.Move.X, sy1 = maxY * zoom + cam.Move.Y;
                if (sx0 > vw * 0.12 && sy0 > vh * 0.12 && sx1 < vw * 0.88 && sy1 < vh * 0.88) return false;
            }

            double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
            double toX = vw / 2 - cx * targetZoom, toY = vh / 2 - cy * targetZoom;
            Animate(cam, toX, toY, targetZoom);
            return true;
        }

        private void Animate(Camera cam, double toX, double toY, double toZoom)
        {
            _timer?.Stop();
            double fromX = cam.Move.X, fromY = cam.Move.Y, fromZoom = cam.Scale.ScaleX;
            var started = DateTime.UtcNow;
            double duration = GlideMs;
            var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (s, e) =>
            {
                double t = Math.Min(1.0, (DateTime.UtcNow - started).TotalMilliseconds / duration);
                double k = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2; // ease in-out cubic
                Apply(cam, fromX + (toX - fromX) * k, fromY + (toY - fromY) * k, fromZoom + (toZoom - fromZoom) * k);
                if (t >= 1.0)
                {
                    timer.Stop();
                    Sync(cam);
                }
            };
            _timer = timer;
            timer.Start();
        }

        private static void Apply(Camera cam, double x, double y, double zoom)
        {
            cam.Move.X = x;
            cam.Move.Y = y;
            cam.Scale.ScaleX = zoom;
            cam.Scale.ScaleY = zoom;
        }

        /// <summary>Tell Dynamo's view model where the camera ended up, so zoom-dependent drawing and saved views agree.</summary>
        private void Sync(Camera cam)
        {
            try
            {
                var wvm = R.Get(_d.VM, "CurrentSpaceViewModel");
                double z = cam.Scale.ScaleX;
                // Only the zoom: Dynamo uses it to decide how much detail to draw. Offsets live in the transform.
                if (wvm != null && Math.Abs(((R.Get(wvm, "Zoom") as double?) ?? z) - z) > 0.001) R.Set(wvm, "Zoom", z);
                Apply(cam, cam.Move.X, cam.Move.Y, z);
            }
            catch { }
        }

        private static double Size(NodeModel n, string prop, double fallback)
        {
            var v = R.Get(n, prop) as double?;
            return v.HasValue && v.Value > 1 && !double.IsNaN(v.Value) ? v.Value : fallback;
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

        // ------------------------------------------------------------ finding the canvas transform

        private sealed class Camera
        {
            public FrameworkElement Viewport;   // Dynamo's ZoomBorder (the visible canvas area)
            public ScaleTransform Scale;
            public TranslateTransform Move;
        }

        /// <summary>
        /// The canvas lives in a "ZoomBorder" whose child carries a scale + translate transform; panning and
        /// zooming in Dynamo change exactly those, so moving them is what a mouse pan does.
        /// </summary>
        private Camera FindCamera()
        {
            foreach (var zb in Descendants(_d.P.DynamoWindow).OfType<FrameworkElement>().Where(e => e.GetType().Name == "ZoomBorder"))
            {
                if (!zb.IsVisible || zb.ActualWidth < 50) continue;
                var child = R.Get(zb, "Child") as UIElement;
                var group = child?.RenderTransform as TransformGroup;
                if (group == null) continue;
                var scale = group.Children.OfType<ScaleTransform>().FirstOrDefault();
                var move = group.Children.OfType<TranslateTransform>().FirstOrDefault();
                if (scale == null || move == null || scale.IsFrozen || move.IsFrozen) continue;
                return new Camera { Viewport = zb, Scale = scale, Move = move };
            }
            return null;
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            if (root == null) yield break;
            var stack = new Stack<DependencyObject>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                yield return cur;
                int n;
                try { n = VisualTreeHelper.GetChildrenCount(cur); } catch { continue; }
                for (int i = 0; i < n; i++) stack.Push(VisualTreeHelper.GetChild(cur, i));
            }
        }
    }
}
