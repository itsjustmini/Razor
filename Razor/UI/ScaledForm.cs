#region license
// Razor: An Ultima Online Assistant
// Copyright (c) 2022 Razor Development Community on GitHub <https://github.com/markdwags/Razor>
// 
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.
#endregion

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Assistant.UI
{
    /// <summary>
    /// Base of all Razor windows, fills the gaps in how WinForms scales windows for the monitor they are on
    /// </summary>
    public class ScaledForm : Form
    {
        private const int DesignDpi = 96;
        private const int WM_DPICHANGED = 0x02E0;
        private const int TCM_ADJUSTRECT = 0x1328;
        private const int CW_USEDEFAULT = unchecked((int) 0x80000000);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);

        private bool m_CreateOnPrimary;
        private Point? m_CreateLocation;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;

                if (!m_CreateOnPrimary || cp.X == CW_USEDEFAULT)
                    return cp;

                // This is called more than once while creating the window, only the first one has the real location
                if (m_CreateLocation == null)
                {
                    if (Screen.FromRectangle(new Rectangle(cp.X, cp.Y, Width, Height)).Primary)
                        return cp;

                    m_CreateLocation = new Point(cp.X, cp.Y);
                }

                cp.X = Screen.PrimaryScreen.WorkingArea.X;
                cp.Y = Screen.PrimaryScreen.WorkingArea.Y;

                return cp;
            }
        }

        protected override void SetVisibleCore(bool value)
        {
            if (value && !IsHandleCreated && !DesignMode)
                CreateForMonitor();

            base.SetVisibleCore(value);
        }

        /// <summary>
        /// WinForms scales a window when it moves to a monitor with another DPI, but not when it is created there.
        /// So create it on the primary monitor and move it before it is shown.
        /// </summary>
        private void CreateForMonitor()
        {
            m_CreateLocation = null;
            m_CreateOnPrimary = true;
            CreateHandle();
            m_CreateOnPrimary = false;

            if (m_CreateLocation == null)
                return;

            Size size = Size;
            Location = m_CreateLocation.Value;

            // Keep centered windows centered
            if (StartPosition != FormStartPosition.Manual)
                Location = new Point(Left - (Width - size.Width) / 2, Top - (Height - size.Height) / 2);
        }

        protected override void OnLoad(EventArgs e)
        {
            int dpi = DeviceDpi;

            base.OnLoad(e);

            // The window was centered with the size it had before moving to the monitor of its parent
            if (StartPosition == FormStartPosition.CenterParent && DeviceDpi != dpi)
                CenterToParent();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);

            if (!DesignMode)
                FitTabPages(this);
        }

        // The pages of a tab control only get their real size when they are selected. Without that their controls
        // can not be scaled correctly.
        private static void FitTabPages(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                if (control is TabPage page && parent is TabControl tabs)
                    page.Bounds = GetPageBounds(tabs);

                FitTabPages(control);
            }
        }

        // DisplayRectangle can still be the one from before the size or the font changed
        private static Rectangle GetPageBounds(TabControl tabs)
        {
            RECT rect = new RECT {Right = tabs.Width, Bottom = tabs.Height};
            SendMessage(tabs.Handle, TCM_ADJUSTRECT, IntPtr.Zero, ref rect);

            return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }

        private Action m_ScaleControls;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            // Only now the title bar has its new height too, and with that the inside of the window its final size
            if (m.Msg == WM_DPICHANGED && m_ScaleControls != null)
            {
                Action scale = m_ScaleControls;
                m_ScaleControls = null;
                scale();
            }
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            Size client = ClientSize;
            Dictionary<Control, Font> fonts = new Dictionary<Control, Font>();
            Dictionary<Control, Rectangle> bounds = new Dictionary<Control, Rectangle>();
            GetLayout(this, fonts, bounds);

            Size minimum = ScaleSize(MinimumSize, e.DeviceDpiNew, e.DeviceDpiOld);
            if (e.DeviceDpiNew < e.DeviceDpiOld)
                MinimumSize = minimum; // or the window can not shrink

            base.OnDpiChanged(e);

            if (e.Cancel || e.DeviceDpiOld == e.DeviceDpiNew)
                return;

            MinimumSize = minimum;

            int oldDpi = e.DeviceDpiOld, newDpi = e.DeviceDpiNew;

            m_ScaleControls = () =>
            {
                ScaleFonts(this, fonts, (float) newDpi / oldDpi);
                ScaleBounds(this, bounds, oldDpi, newDpi, ClientSize - ScaleSize(client, newDpi, oldDpi));
                ScaleColumns(this, oldDpi, newDpi);
                OnControlsScaled();
            };
        }

        /// <summary>
        /// All controls have been scaled for the monitor the window is on now
        /// </summary>
        protected virtual void OnControlsScaled()
        {
        }

        private static void GetLayout(Control parent, Dictionary<Control, Font> fonts,
            Dictionary<Control, Rectangle> bounds)
        {
            foreach (Control control in parent.Controls)
            {
                fonts[control] = control.Font;
                bounds[control] = control.Bounds;
                GetLayout(control, fonts, bounds);
            }
        }

        // WinForms only scales the font of the window. Controls that use it follow, the ones with their own font do not.
        private static void ScaleFonts(Control parent, Dictionary<Control, Font> oldFonts, float factor)
        {
            foreach (Control control in parent.Controls)
            {
                if (oldFonts.TryGetValue(control, out Font old) && control.Font.Equals(old))
                    control.Font = new Font(old.FontFamily, old.Size * factor, old.Style, old.Unit, old.GdiCharSet);

                ScaleFonts(control, oldFonts, factor);
            }
        }

        // WinForms scales these too, but anchored controls end up wrong. Most of all on tabs that are not selected.
        private static void ScaleBounds(Control parent, Dictionary<Control, Rectangle> oldBounds, int oldDpi, int newDpi,
            Size extra)
        {
            if (parent is TabControl tabs)
            {
                // The pages use a remembered size, which is only updated when the size of the tab control changes
                GetPageBounds(tabs);
                tabs.Width++;
                tabs.Width--;
            }

            foreach (Control control in parent.Controls)
            {
                if (!oldBounds.TryGetValue(control, out Rectangle old))
                    continue;

                if (control is TabPage)
                {
                    control.Bounds = GetPageBounds((TabControl) parent);
                }
                else if (control.Dock == DockStyle.None)
                {
                    // Setting the anchor again makes it use the new distances to the sides of the parent
                    AnchorStyles anchor = control.Anchor;
                    control.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                    Rectangle bounds = new Rectangle((Point) ScaleSize((Size) old.Location, newDpi, oldDpi),
                        ScaleSize(old.Size, newDpi, oldDpi));

                    // The parent did not become exactly as large as it should, tabs and borders scale differently
                    if ((anchor & AnchorStyles.Right) != 0)
                    {
                        if ((anchor & AnchorStyles.Left) != 0)
                            bounds.Width += extra.Width;
                        else
                            bounds.X += extra.Width;
                    }

                    if ((anchor & AnchorStyles.Bottom) != 0)
                    {
                        if ((anchor & AnchorStyles.Top) != 0)
                            bounds.Height += extra.Height;
                        else
                            bounds.Y += extra.Height;
                    }

                    control.Bounds = bounds;
                    control.Anchor = anchor;
                }

                ScaleBounds(control, oldBounds, oldDpi, newDpi, control.Size - ScaleSize(old.Size, newDpi, oldDpi));

                if (control.AutoSize)
                {
                    // Labels still measure their text for the old DPI
                    if (control is Label)
                        control.MinimumSize = ScaleSize(old.Size, newDpi, oldDpi);

                    UpdateAutoSize(control);
                }
            }
        }

        private static void UpdateAutoSize(Control control)
        {
            control.AutoSize = false;
            control.AutoSize = true;

            // Until then the size of things like the box of a check box is not known
            if (!control.IsHandleCreated)
            {
                control.HandleCreated -= AutoSize_HandleCreated;
                control.HandleCreated += AutoSize_HandleCreated;
            }
        }

        private static void AutoSize_HandleCreated(object sender, EventArgs e)
        {
            Control control = (Control) sender;
            control.HandleCreated -= AutoSize_HandleCreated;
            control.BeginInvoke(new Action(() => UpdateAutoSize(control)));
        }

        private static void ScaleColumns(Control parent, int oldDpi, int newDpi)
        {
            foreach (Control control in parent.Controls)
            {
                if (control is ListView list)
                {
                    foreach (ColumnHeader column in list.Columns)
                        column.Width = (int) Math.Round((double) column.Width * newDpi / oldDpi);
                }

                ScaleColumns(control, oldDpi, newDpi);
            }
        }

        /// <summary>
        /// Sizes are saved as they would be at 100%, the window can be on another monitor next time
        /// </summary>
        protected Size ToSavedSize(Size size)
        {
            return ScaleSize(size, DesignDpi, DeviceDpi);
        }

        protected Size FromSavedSize(int width, int height)
        {
            return ScaleSize(new Size(width, height), DeviceDpi, DesignDpi);
        }

        private static Size ScaleSize(Size size, int to, int from)
        {
            return new Size((int) Math.Round((double) size.Width * to / from),
                (int) Math.Round((double) size.Height * to / from));
        }
    }
}