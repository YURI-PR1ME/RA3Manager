using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CoronaPack
{
    // Leave the native drop-down, keyboard navigation and item selection intact.
    internal sealed class ChoiceBox : ComboBox
    {
        internal ChoiceBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            SetStyle(ControlStyles.ResizeRedraw |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            Cursor = Cursors.Hand;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            // Let Windows size the native list and selection field for the form's font.
            SetStyle(ControlStyles.UserPaint,false);
            base.OnHandleCreated(e);
            SetStyle(ControlStyles.UserPaint,true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var skin = Palette.Current;
            g.Clear(Enabled ? skin.Field : skin.FieldDisabled);
            int inset = Math.Max(3,Height/3);
            using (var pen = new Pen(Focused ? skin.Accent : skin.FieldBorder,Math.Max(1,Height/24f)))
                g.DrawRectangle(pen,0,0,Width-1,Height-1);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(inset,0,Width-inset*4,Height),
                Enabled ? skin.Ink : skin.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Enabled ? skin.Accent : skin.Muted,Math.Max(1.5f,Height/17f)))
            {
                float x = Width-inset*1.6f, y = Height/2f, dx = Height*.15f;
                g.DrawLines(pen,new[] { new PointF(x-dx,y-.45f*dx), new PointF(x,y+.45f*dx), new PointF(x+dx,y-.45f*dx) });
            }
        }

        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    }

    // A real check box keeps the standard keyboard and accessibility behaviour.
    internal sealed class Toggle : CheckBox
    {
        internal Toggle(string name)
        {
            AccessibleName = name;
            AutoSize = false;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var skin = Palette.Current;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var state = g.Save();
            g.ScaleTransform(Width / 56f, Height / 36f);
            Color track = Checked ? skin.ToggleOn : skin.Track;
            using (var p = new Pen(track, 24) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(p, 17, 18, 39, 18);
            using (var knob = new SolidBrush(skin.Knob))
                g.FillEllipse(knob, Checked ? 30 : 8, 9, 18, 18);
            if (Checked)
            {
                using (var p = new Pen(skin.Tick, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLines(p, new[] { new Point(35,18), new Point(38,21), new Point(43,15) });
            }
            g.Restore(state);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }

        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }

    internal sealed class SettingIcon : Control
    {
        readonly int kind;
        internal SettingIcon(int kind) { this.kind = kind; TabStop = false; DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var skin = Palette.Current;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(Width / 40f, Height / 40f);
            using (var fill = new SolidBrush(skin.Pale)) g.FillEllipse(fill, 1, 1, 38, 38);
            using (var p = new Pen(skin.Accent, 1.9f) {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (kind)
                {
                    case 0:
                        g.DrawArc(p, 10, 12, 20, 20, 158, 224);
                        g.DrawLine(p, 20, 23, 25, 17);
                        g.DrawLine(p, 16, 26, 24, 26);
                        break;
                    case 1:
                        g.DrawEllipse(p, 11, 11, 14, 14);
                        g.DrawLine(p, 23, 23, 29, 29);
                        g.DrawLine(p, 15, 18, 21, 18);
                        g.DrawLine(p, 18, 15, 18, 21);
                        break;
                    case 2:
                        g.DrawLine(p, 12, 28, 28, 12);
                        g.DrawLines(p, new[] { new Point(20,12), new Point(28,12), new Point(28,20) });
                        g.DrawLines(p, new[] { new Point(12,20), new Point(12,28), new Point(20,28) });
                        break;
                    case 4:
                        // AI adjutant: a small robot face.
                        g.DrawEllipse(p, 12, 12, 16, 16);
                        g.DrawLine(p, 20, 12, 20, 7);
                        g.DrawEllipse(p, 18, 4, 4, 4);
                        g.DrawLine(p, 15, 18, 17, 18);
                        g.DrawLine(p, 23, 18, 25, 18);
                        g.DrawLine(p, 17, 24, 23, 24);
                        break;
                    default:
                        g.DrawPolygon(p, new[] {
                            new Point(17,11), new Point(23,11), new Point(23,17), new Point(29,17),
                            new Point(29,23), new Point(23,23), new Point(23,29), new Point(17,29),
                            new Point(17,23), new Point(11,23), new Point(11,17), new Point(17,17) });
                        break;
                }
            }
        }
    }

    // Drag handle between the plugin list and the detail pane. The window keeps
    // the split position; this control only draws the grip and reports hover.
    internal sealed class SplitGrip : Control
    {
        bool hot,dragging;
        internal SplitGrip()
        {
            TabStop = false;
            Cursor = Cursors.SizeWE;
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }
        internal bool Dragging { get { return dragging; } set { if (dragging == value) return; dragging = value; Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var skin = Palette.Current;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = Width / 2f, half = Math.Max(12f, Math.Min(30f, Height / 14f));
            using (var p = new Pen(hot || dragging ? skin.Accent : skin.Edge, Math.Max(2f, Width / 8f)) {
                StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(p, x, Height / 2f - half, x, Height / 2f + half);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
    }
}
