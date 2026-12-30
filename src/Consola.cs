using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using System.Windows.Threading;

namespace MacWin.Juegos
{
    /// <summary>
    /// Console mode: the same library in full screen, to use from the sofa with a controller (also with keyboard or
    /// mouse), with the values and settings of Monitor inside. Everything the user does arrives as a <see cref="Cmd"/>.
    /// It is drawn for a screen 1080 units high and scaled to the real one.
    /// </summary>
    public partial class JuegosWindow
    {
        const double StageHeight = 1080, Side = 80;
        static readonly Brush CBg = Theme.Br("#0F0F11"), CPanel = Theme.Br("#F51C1C1F"), CText = Theme.Br("#ECECEF"), CDim = Theme.Br("#B4B4BC"), CGreen = Theme.Br("#34C77B"), CInk = Theme.Br("#151517"), CRow = Theme.Br("#14FFFFFF");

        bool console;
        Grid cRoot, cStage;
        readonly ScaleTransform cScale = new ScaleTransform(1, 1);
        Mando mando;
        bool padHints;                 // the last thing used was a controller: show its buttons
        WindowChrome chrome;
        Rect windowed;
        bool wasMaximized;
        readonly DispatcherTimer cTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };

        // =================================================================== in and out

        void SetConsole(bool on)
        {
            if (on == console) return;
            console = on;
            settings.Console = on;
            settings.Save();
            if (on)
            {
                if (cRoot == null) BuildConsole();
                wasMaximized = WindowState == WindowState.Maximized;
                WindowState = WindowState.Normal;
                windowed = new Rect(Left, Top, Width, Height);
                chrome = WindowChrome.GetWindowChrome(this);
                WindowChrome.SetWindowChrome(this, null);
                ResizeMode = ResizeMode.NoResize;
                Content = cRoot;
                FitScreen();
                MarkMonitor();
                if (!App.ShotMode)
                {
                    mando.Start();
                    if (settings.MonitorAuto && MonitorLink.Read() == null) Task.Run(() => MonitorLink.Start(false));
                }
                cTimer.Start();
                cTab = "home";
                cIndex = 0;
                cQuery = "";
                ConsoleFill();
                ConsoleTick();
            }
            else
            {
                ClosePanel();
                HideLaunch();
                cTimer.Stop();
                mando.Stop();
                MonitorLink.Mark(Hwnd, false, false);
                Cursor = null;
                Content = root;
                ResizeMode = ResizeMode.CanResize;
                WindowChrome.SetWindowChrome(this, chrome);
                SetCorners(true);
                Left = windowed.Left; Top = windowed.Top; Width = windowed.Width; Height = windowed.Height;
                if (wasMaximized) WindowState = WindowState.Maximized;
                BuildNav();
                Fill();
            }
        }

        void SetCorners(bool round)
        {
            int corner = round ? 2 : 1, border = round ? 0x3A3A3A : unchecked((int)0xFFFFFFFE) /*none*/;
            Native.DwmSetWindowAttribute(Hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, 4);
            Native.DwmSetWindowAttribute(Hwnd, Native.DWMWA_BORDER_COLOR, ref border, 4);
        }

        /// <summary>Covers the whole monitor, taskbar included (games may change the resolution: it is checked again when coming back).</summary>
        void FitScreen()
        {
            if (!console || WindowState == WindowState.Minimized) return;
            SetCorners(false);
            if (App.ShotMode) { Left = -30000; Top = 0; Width = 1920; Height = 1080; return; }
            var m = Native.MonitorOf(Hwnd).rcMonitor;
            Native.GetWindowRect(Hwnd, out var r);
            if (r.Left != m.Left || r.Top != m.Top || r.Right != m.Right || r.Bottom != m.Bottom)
                Native.SetWindowPos(Hwnd, IntPtr.Zero, m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top, 0x0014 /*no z-order, no activate*/);
        }

        /// <summary>Once, when the window handle exists.</summary>
        void ConsoleInit()
        {
            HwndSource.FromHwnd(Hwnd).AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == 0x007E /*WM_DISPLAYCHANGE*/ && console) Dispatcher.BeginInvoke(new Action(FitScreen));
                return IntPtr.Zero;
            });
            if (!App.ShotMode) MonitorLink.MarkGame(Hwnd, IntPtr.Zero);
            mando = new Mando(() => IsActive);
            mando.Pressed += c => { HideMouse(); if (!padHints) { padHints = true; Hints(); } Do(c); };
            mando.Changed += () => { padHints = mando.Connected; Hints(); };
            cTimer.Tick += (s, e) => ConsoleTick();
            Activated += (s, e) => { if (console) { FitScreen(); ConsoleTick(); } };
            if (App.ShotMode ? App.ShotConsole != null : settings.Console) { console = false; SetConsole(true); }
        }

        // =================================================================== layout

        readonly Image cBack1 = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 }, cBack2 = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        readonly Border cBackTint = new Border(), cShade = new Border { Background = Theme.Br("#C00F0F11"), Opacity = 0 };
        readonly StackPanel cTabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel cStats = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock cClock = new TextBlock { FontFamily = Theme.UiFontDisplay, FontSize = 28, FontWeight = FontWeights.SemiBold, Foreground = CText, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock cBattery = new TextBlock { FontSize = 20, Foreground = CDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
        readonly StackPanel cHints = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, Side - 14, 0) };

        // home
        readonly Grid cHome = new Grid();
        readonly TextBlock cName = new TextBlock { FontFamily = Theme.UiFontDisplay, FontSize = 72, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxHeight = 192, TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 84, MaxWidth = 1250, HorizontalAlignment = HorizontalAlignment.Left };
        readonly TextBlock cSource = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = CDim, Margin = new Thickness(3, 0, 0, 6) };
        readonly TextBlock cMeta = new TextBlock { FontSize = 24, Foreground = CText, Margin = new Thickness(3, 10, 0, 28) };
        readonly StackPanel cButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 34) };
        readonly Border cPlay = new Border { Height = 68, MinWidth = 220, CornerRadius = new CornerRadius(34), Padding = new Thickness(36, 0, 40, 0), Cursor = Cursors.Hand };
        readonly TextBlock cPlayText = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = CInk, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        readonly TextBlock cFavGlyph = new TextBlock { FontFamily = Theme.IconFont, FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel cRow = new StackPanel { Orientation = Orientation.Horizontal, RenderTransform = new TranslateTransform() };

        // library
        readonly Grid cLibrary = new Grid { Visibility = Visibility.Collapsed };
        readonly TextBlock cHeading = new TextBlock { FontFamily = Theme.UiFontDisplay, FontSize = 40, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Margin = new Thickness(Side, 6, Side, 14) };
        readonly Canvas cGridHost = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
        readonly WrapPanel cGrid = new WrapPanel { RenderTransform = new TranslateTransform() };
        readonly TextBlock cEmpty = new TextBlock { FontSize = 28, Foreground = CDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };

        // over everything
        readonly Grid cPanelLayer = new Grid { Visibility = Visibility.Collapsed };
        readonly Border cPanel = new Border { Width = 640, Background = CPanel, HorizontalAlignment = HorizontalAlignment.Right, RenderTransform = new TranslateTransform() };
        readonly TextBlock cPanelTitle = new TextBlock { FontFamily = Theme.UiFontDisplay, FontSize = 38, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
        readonly TextBlock cPanelText = new TextBlock { FontSize = 21, Foreground = CDim, TextWrapping = TextWrapping.Wrap, LineHeight = 30, Margin = new Thickness(0, 10, 0, 0) };
        readonly Border cPanelTop = new Border { Margin = new Thickness(0, 18, 0, 0) };
        readonly Canvas cListHost = new Canvas { ClipToBounds = true, Margin = new Thickness(0, 20, 0, 0) };
        readonly StackPanel cList = new StackPanel { RenderTransform = new TranslateTransform() };
        readonly Grid cLaunch = new Grid { Visibility = Visibility.Collapsed, Background = Theme.Br("#D90F0F11") };
        readonly TextBlock cLaunchText = new TextBlock { FontFamily = Theme.UiFontDisplay, FontSize = 48, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };

        void BuildConsole()
        {
            cRoot = new Grid { Background = CBg, ClipToBounds = true };
            TextOptions.SetTextFormattingMode(cRoot, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(cRoot, TextRenderingMode.Grayscale);
            RenderOptions.SetBitmapScalingMode(cRoot, BitmapScalingMode.HighQuality);
            cStage = new Grid { LayoutTransform = cScale, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Height = StageHeight };
            cRoot.Children.Add(cStage);
            cRoot.SizeChanged += (s, e) =>
            {
                if (cRoot.ActualHeight < 1) return;
                double k = cRoot.ActualHeight / StageHeight;
                cScale.ScaleX = cScale.ScaleY = k;
                cStage.Width = cRoot.ActualWidth / k;
                LayoutGrid();
            };

            // the picture of the game, darker where the text goes
            foreach (var im in new[] { cBack1, cBack2 }) { im.HorizontalAlignment = HorizontalAlignment.Center; im.VerticalAlignment = VerticalAlignment.Center; im.RenderTransformOrigin = new Point(0.5, 0.5); }
            var back = new Grid { ClipToBounds = true };
            back.Children.Add(cBackTint);
            back.Children.Add(cBack1);
            back.Children.Add(cBack2);
            cStage.Children.Add(back);
            GradientStopCollection Stops(params (string c, double at)[] l) => new GradientStopCollection(l.Select(x => new GradientStop(Theme.Col(x.c), x.at)));
            cStage.Children.Add(new Border { Background = new LinearGradientBrush(Stops(("#D90F0F11", 0), ("#800F0F11", 0.4), ("#000F0F11", 0.8)), new Point(0, 0), new Point(1, 0)) });
            cStage.Children.Add(new Border { Background = new LinearGradientBrush(Stops(("#B30F0F11", 0), ("#000F0F11", 0.2), ("#000F0F11", 0.35), ("#F20F0F11", 0.85), ("#FF0F0F11", 1)), new Point(0, 0), new Point(0, 1)) });
            cStage.Children.Add(cShade);

            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(112) });
            page.RowDefinitions.Add(new RowDefinition());
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(84) });
            cStage.Children.Add(page);

            var bar = new DockPanel { Margin = new Thickness(Side - 22, 0, Side, 0), LastChildFill = true };
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            cStats.Cursor = Cursors.Hand;
            cStats.Background = Brushes.Transparent;
            cStats.MouseLeftButtonUp += (s, e) => Do(Cmd.Perf);
            right.Children.Add(cStats);
            right.Children.Add(cBattery);
            right.Children.Add(cClock);
            DockPanel.SetDock(right, Dock.Right);
            bar.Children.Add(right);
            bar.Children.Add(cTabs);
            page.Children.Add(bar);

            // ---- home ----
            cHome.RowDefinitions.Add(new RowDefinition());
            cHome.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TileH * 1.1 + 24) });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Side, 0, Side, 0) };
            text.Children.Add(cSource);
            text.Children.Add(cName);
            text.Children.Add(cMeta);
            cPlay.Child = cPlayText;
            cPlay.MouseLeftButtonUp += (s, e) => { if (cGame != null) ConsolePlay(cGame); };
            cButtons.Children.Add(cPlay);
            Border Round(TextBlock glyph, Cmd c)
            {
                var b = new Border { Width = 68, Height = 68, CornerRadius = new CornerRadius(34), Background = Theme.Br("#33FFFFFF"), Margin = new Thickness(18, 0, 0, 0), Child = glyph, Cursor = Cursors.Hand };
                b.MouseEnter += (s, e) => b.Background = Theme.Br("#55FFFFFF");
                b.MouseLeave += (s, e) => b.Background = Theme.Br("#33FFFFFF");
                b.MouseLeftButtonUp += (s, e) => Do(c);
                return b;
            }
            cButtons.Children.Add(Round(cFavGlyph, Cmd.Fav));
            cButtons.Children.Add(Round(new TextBlock { Text = IcMore, FontFamily = Theme.IconFont, FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Cmd.Options));
            text.Children.Add(cButtons);
            cHome.Children.Add(text);
            var rowHost = new Canvas { Margin = new Thickness(Side, 12 + TileH * 0.05, 0, 0) };
            rowHost.Children.Add(cRow);
            Grid.SetRow(rowHost, 1);
            cHome.Children.Add(rowHost);
            cHome.Background = Brushes.Transparent;
            cHome.MouseWheel += (s, e) => { if (cPanelLayer.Visibility != Visibility.Visible) Focus(cIndex + (e.Delta < 0 ? 1 : -1)); };
            Grid.SetRow(cHome, 1);
            page.Children.Add(cHome);

            // ---- library ----
            cLibrary.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cLibrary.RowDefinitions.Add(new RowDefinition());
            cLibrary.Children.Add(cHeading);
            cGridHost.Children.Add(cGrid);
            cGridHost.MouseWheel += (s, e) => ScrollGrid(gridScroll - e.Delta * 1.6);
            Grid.SetRow(cGridHost, 1);
            cLibrary.Children.Add(cGridHost);
            Grid.SetRow(cEmpty, 1);
            cLibrary.Children.Add(cEmpty);
            Grid.SetRow(cLibrary, 1);
            page.Children.Add(cLibrary);
            cGridHost.SizeChanged += (s, e) => LayoutGrid();

            var foot = new Border { Child = cHints, Background = Theme.Br("#800F0F11") };
            Grid.SetRow(foot, 2);
            page.Children.Add(foot);

            // ---- the panel on the right ----
            var scrim = new Border { Background = Theme.Br("#99000000") };
            scrim.MouseLeftButtonUp += (s, e) => ClosePanel();
            cPanelLayer.Children.Add(scrim);
            var inside = new DockPanel { Margin = new Thickness(40, 52, 40, 40), LastChildFill = true };
            foreach (var el in new FrameworkElement[] { cPanelTitle, cPanelText, cPanelTop }) { DockPanel.SetDock(el, Dock.Top); inside.Children.Add(el); }
            cListHost.Children.Add(cList);
            cListHost.Background = Brushes.Transparent;
            cListHost.MouseWheel += (s, e) => ScrollList(listScroll - e.Delta);
            cListHost.SizeChanged += (s, e) => { cList.Width = cListHost.ActualWidth; ShowRow(); };
            inside.Children.Add(cListHost);
            cPanel.Child = inside;
            cPanelLayer.Children.Add(cPanel);
            // the footer stays visible: it says what each button does in the panel
            cPanelLayer.Margin = new Thickness(0, 0, 0, 84);
            cStage.Children.Add(cPanelLayer);

            var launch = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            launch.Children.Add(cLaunchText);
            launch.Children.Add(new TextBlock { Text = "Puede tardar un poco si antes se abre su tienda.", FontSize = 24, Foreground = CDim, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) });
            cLaunch.Children.Add(launch);
            cLaunch.MouseLeftButtonUp += (s, e) => HideLaunch();
            cStage.Children.Add(cLaunch);

            cRoot.PreviewMouseMove += (s, e) =>
            {
                // WPF also says "moved" when things move under a still mouse
                var p = e.GetPosition(cRoot);
                if ((p - lastMouse).Length < 3) return;
                bool first = lastMouse.X < 0;
                lastMouse = p;
                if (first) return;
                mouseUsed = true;
                Cursor = null;
            };
            backTimer.Tick += (s, e) => { backTimer.Stop(); ShowBack(); };
        }

        Point lastMouse = new Point(-1, -1);
        bool mouseUsed;
        void HideMouse() { mouseUsed = false; Cursor = Cursors.None; }

        static void Slide(TranslateTransform t, DependencyProperty p, double to, int ms = 220) =>
            t.BeginAnimation(p, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        // =================================================================== games

        const double TileW = 194, TileH = 291, TileGap = 29, CellH = TileH + 80;

        string cTab = "home", cQuery = "";
        int cIndex, cCols = 1;
        double gridScroll;
        List<Game> cGames = new List<Game>();
        List<Tile> tiles = new List<Tile>();
        Game cGame => cIndex >= 0 && cIndex < cGames.Count ? cGames[cIndex] : null;

        class Tile
        {
            public readonly Game Game;
            public readonly StackPanel Root = new StackPanel { Width = TileW, Margin = new Thickness(0, 0, TileGap, 0), Cursor = Cursors.Hand };
            readonly Grid art = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, TileW, TileH), 14, 14) };
            readonly Border ring = new Border { CornerRadius = new CornerRadius(19), BorderThickness = new Thickness(4), BorderBrush = Brushes.White, Margin = new Thickness(-7), Opacity = 0, IsHitTestVisible = false };
            readonly ScaleTransform zoom = new ScaleTransform(1, 1);
            readonly TextBlock name = new TextBlock { FontSize = 19, Foreground = CDim, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 23, 2, 0) };
            readonly Border chip = new Border { CornerRadius = new CornerRadius(8), Background = CGreen, Padding = new Thickness(10, 3, 10, 5), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = "Jugando", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = CInk } };

            public Tile(Game g, bool withName)
            {
                Game = g;
                var box = new Grid { Width = TileW, Height = TileH, RenderTransform = zoom, RenderTransformOrigin = new Point(0.5, 0.5) };
                box.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = CardBg });
                box.Children.Add(art);
                box.Children.Add(chip);
                box.Children.Add(ring);
                Root.Children.Add(box);
                if (withName) { Root.Height = CellH; Root.Children.Add(name); }
            }

            public void Paint(bool isRunning)
            {
                name.Text = (Game.Data.Favorite ? "★ " : "") + Game.DisplayName;
                chip.Visibility = isRunning ? Visibility.Visible : Visibility.Collapsed;
                PaintCover(art, Game);
            }

            public void Focus(bool on)
            {
                ring.Opacity = on ? 1 : 0;
                name.Foreground = on ? Brushes.White : CDim;
                Panel.SetZIndex(Root, on ? 1 : 0);
                var a = new DoubleAnimation(on ? 1.08 : 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                zoom.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                zoom.BeginAnimation(ScaleTransform.ScaleYProperty, a);
            }
        }

        static string TabName(string key) => key == "home" ? "Inicio" : key == "all" ? "Biblioteca" : key == "fav" ? "Favoritos" : Game.SourceName(key);

        List<string> TabKeys()
        {
            var shown = games.Where(g => !g.Data.Hidden).ToList();
            var l = new List<string> { "home", "all" };
            if (shown.Any(g => g.Data.Favorite) || cTab == "fav") l.Add("fav");
            l.AddRange(new[] { "epic", "steam", "gog", "pc", "ps4", "manual" }.Where(s => shown.Any(g => g.Source == s)));
            return l;
        }

        /// <summary>The games of the tab, keeping the selected one.</summary>
        void ConsoleFill()
        {
            if (!console) return;
            var keep = cGame;
            var shown = games.Where(g => !g.Data.Hidden).ToList();
            var keys = TabKeys();
            if (!keys.Contains(cTab)) cTab = "home";

            cTabs.Children.Clear();
            foreach (var k in keys)
            {
                bool on = k == cTab;
                var b = new Border { Height = 52, CornerRadius = new CornerRadius(26), Padding = new Thickness(22, 0, 22, 2), Background = on ? CText : Brushes.Transparent, Cursor = Cursors.Hand, Child = new TextBlock { Text = TabName(k), FontSize = 23, FontWeight = FontWeights.SemiBold, Foreground = on ? CInk : CDim, VerticalAlignment = VerticalAlignment.Center } };
                b.MouseLeftButtonUp += (s, e) => GoTab(k);
                cTabs.Children.Add(b);
            }

            bool home = cTab == "home";
            if (home)
                // what was played last, and the rest up to a dozen
                cGames = shown.OrderByDescending(g => g.Data.LastPlayed ?? DateTime.MinValue).ThenByDescending(g => g.Data.Favorite).ThenBy(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase).Take(12).ToList();
            else
            {
                var l = cTab == "all" ? shown : cTab == "fav" ? shown.Where(g => g.Data.Favorite) : shown.Where(g => g.Source == cTab);
                if (cQuery.Length > 0) l = l.Where(g => g.DisplayName.IndexOf(cQuery, StringComparison.CurrentCultureIgnoreCase) >= 0);
                cGames = Sorted(l).ToList();
            }
            cHome.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
            cLibrary.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
            cButtons.Visibility = cGames.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            cShade.BeginAnimation(OpacityProperty, new DoubleAnimation(home ? 0 : 1, TimeSpan.FromMilliseconds(250)));
            cHeading.Text = cQuery.Length > 0 ? "Buscar: " + cQuery : TabName(cTab) + "  ·  " + (cGames.Count == 1 ? "1 juego" : cGames.Count + " juegos");
            cEmpty.Text = cGames.Count > 0 ? "" : scanning ? "Buscando juegos…" : cQuery.Length > 0 ? "Ningún juego se llama así." : "Aquí no hay juegos todavía.";

            cRow.Children.Clear();
            cGrid.Children.Clear();
            tiles = new List<Tile>();
            for (int i = 0; i < cGames.Count; i++)
            {
                var t = new Tile(cGames[i], !home);
                int n = i;
                t.Paint(running.Contains(t.Game));
                // over the covers of the library the mouse selects; at home the row would run away from it
                if (!home) t.Root.MouseMove += (s, e) => { if (mouseUsed && n != cIndex) Focus(n, false); };
                t.Root.MouseLeftButtonUp += (s, e) => { if (n == cIndex) ConsolePlay(t.Game); else Focus(n); };
                t.Root.MouseRightButtonUp += (s, e) => { Focus(n, false); Do(Cmd.Options); };
                tiles.Add(t);
                (home ? (Panel)cRow : cGrid).Children.Add(t.Root);
            }
            LayoutGrid();
            int at = keep != null ? cGames.IndexOf(keep) : 0;
            Focus(at >= 0 ? at : Math.Min(cIndex, cGames.Count - 1));
            Hints();
        }

        void GoTab(string key)
        {
            if (key == cTab && cQuery.Length == 0) return;
            cTab = key;
            cQuery = "";
            cIndex = -1;    // each tab starts at its first game
            gridScroll = 0;
            ConsoleFill();
        }

        void LayoutGrid()
        {
            if (cStage == null || double.IsNaN(cStage.Width)) return;
            double w = cStage.Width - 2 * Side;
            cCols = Math.Max(1, (int)((w + TileGap) / (TileW + TileGap)));
            cGrid.Width = cCols * (TileW + TileGap);
            Canvas.SetLeft(cGrid, Side);
            Canvas.SetTop(cGrid, 26);
            if (cTab != "home") ShowTile();
        }

        void Focus(int i, bool scrollTo = true)
        {
            i = Math.Max(0, Math.Min(cGames.Count - 1, i));
            cIndex = i;
            for (int n = 0; n < tiles.Count; n++) tiles[n].Focus(n == i);
            if (cTab == "home")
            {
                // the row moves so the chosen one stays on the left, until the end of the row is in view
                double total = tiles.Count * (TileW + TileGap) - TileGap, room = (double.IsNaN(cStage.Width) ? 1920 : cStage.Width) - 2 * Side;
                Slide((TranslateTransform)cRow.RenderTransform, TranslateTransform.XProperty, -Math.Min(i * (TileW + TileGap), Math.Max(0, total - room)));
            }
            else if (scrollTo) ShowTile();
            ShowGame();
        }

        void ShowTile()
        {
            double top = cIndex / cCols * CellH, view = cGridHost.ActualHeight - 26;
            if (view <= 0) return;
            if (top < gridScroll) ScrollGrid(top);
            else if (top + CellH > gridScroll + view) ScrollGrid(top + CellH - view);
            else ScrollGrid(gridScroll);
        }

        void ScrollGrid(double to)
        {
            double rows = Math.Ceiling(cGames.Count / (double)cCols), view = cGridHost.ActualHeight - 26;
            gridScroll = Math.Max(0, Math.Min(to, rows * CellH - view));
            Slide((TranslateTransform)cGrid.RenderTransform, TranslateTransform.YProperty, -gridScroll);
        }

        void ShowGame()
        {
            var g = cGame;
            cName.Text = g != null ? g.DisplayName : scanning ? "Buscando juegos…" : "No hay juegos todavía";
            cSource.Text = g?.Label ?? "";
            cMeta.Text = g != null ? Meta(g) : scanning ? "" : "Añádelos desde el modo escritorio (F11).";
            bool on = g != null && running.Contains(g);
            cPlayText.Text = on ? "Volver al juego" : "Jugar";
            cPlay.Background = on ? CGreen : CText;
            cFavGlyph.Text = g != null && g.Data.Favorite ? IcStarFill : IcStar;
            cFavGlyph.Foreground = g != null && g.Data.Favorite ? Gold : White;
            Hints();
            // moving fast through the games doesn't load every picture
            backTimer.Stop();
            backTimer.Start();
        }

        /// <summary>A game changed (cover, name, running...): repaint it without moving anything.</summary>
        void ConsoleRepaint(Game g)
        {
            if (!console) return;
            foreach (var t in tiles.Where(t => t.Game == g)) t.Paint(running.Contains(g));
            if (cGame == g) { backOf = null; ShowGame(); }
        }

        readonly DispatcherTimer backTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
        Game backOf;

        void ShowBack()
        {
            var g = cGame;
            if (g == backOf) return;
            backOf = g;
            string wide = g?.Hero != null && File.Exists(g.Hero) ? g.Hero : null, src = wide ?? (g != null ? CoverOf(g) : null);
            cBackTint.Background = src == null && g != null ? TintOf(g) : CBg;
            // the picture that is out of sight takes the new one and fades in
            var (next, old) = cBack1.Opacity > cBack2.Opacity ? (cBack2, cBack1) : (cBack1, cBack2);
            void Fade(Image im, double to) => im.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(320)));
            if (src == null) { Fade(cBack1, 0); Fade(cBack2, 0); return; }
            Images.Load(src, wide != null ? 1600 : 300, img =>
            {
                if (backOf != g) return;
                next.Source = img;
                next.Effect = wide == null ? new BlurEffect { Radius = 80 } : null;
                next.RenderTransform = wide == null ? new ScaleTransform(1.25, 1.25) : Transform.Identity;
                Fade(next, 1);
                Fade(old, 0);
            });
        }

        // =================================================================== commands

        void Do(Cmd c)
        {
            if (!console) return;
            if (cLaunch.Visibility == Visibility.Visible) { if (c == Cmd.Back) HideLaunch(); return; }
            if (panelOpen) { PanelDo(c); return; }
            bool home = cTab == "home";
            var g = cGame;
            switch (c)
            {
                case Cmd.Left: if (cGames.Count > 0) Focus(cIndex - 1); break;
                case Cmd.Right: if (cGames.Count > 0) Focus(cIndex + 1); break;
                case Cmd.Up: if (!home && cIndex >= cCols) Focus(cIndex - cCols); break;
                // from a full row to a shorter last one: its last game
                case Cmd.Down: if (!home && cIndex / cCols < (cGames.Count - 1) / cCols) Focus(cIndex + cCols); break;
                case Cmd.Ok: if (g != null) ConsolePlay(g); break;
                case Cmd.Fav: if (g != null) { ToggleFavorite(g); ConsoleFill(); } break;
                case Cmd.Prev: case Cmd.Next:
                    var keys = TabKeys();
                    GoTab(keys[(keys.IndexOf(cTab) + (c == Cmd.Next ? 1 : keys.Count - 1)) % keys.Count]);
                    break;
                case Cmd.Back:
                    if (cQuery.Length > 0) { cQuery = ""; ConsoleFill(); }
                    else if (!home) GoTab("home");
                    else SystemPanel();
                    break;
                case Cmd.Options: if (g != null) GamePanel(g); break;
                case Cmd.System: SystemPanel(); break;
                case Cmd.Perf: PerfPanel(); break;
            }
        }

        void ConsoleKey(KeyEventArgs e)
        {
            HideMouse();
            if (padHints) { padHints = false; Hints(); }
            Cmd? c = null;
            switch (e.Key)
            {
                case Key.Up: c = Cmd.Up; break;
                case Key.Down: c = Cmd.Down; break;
                case Key.Left: c = Cmd.Left; break;
                case Key.Right: c = Cmd.Right; break;
                case Key.Enter: if (!e.IsRepeat) c = Cmd.Ok; break;
                case Key.Escape: c = Cmd.Back; break;
                case Key.Tab: c = Keyboard.Modifiers == ModifierKeys.Shift ? Cmd.Prev : Cmd.Next; break;
                case Key.PageUp: c = Cmd.Prev; break;
                case Key.PageDown: c = Cmd.Next; break;
                case Key.F1: c = Cmd.System; break;
                case Key.F2: c = Cmd.Options; break;
                case Key.F3: c = Cmd.Perf; break;
                case Key.F4: if (Keyboard.Modifiers == ModifierKeys.None) c = Cmd.Fav; break;
                case Key.F5: Rescan(); e.Handled = true; return;
                case Key.Back: if (cQuery.Length > 0 && !panelOpen) { cQuery = cQuery.Substring(0, cQuery.Length - 1); ConsoleFill(); } e.Handled = true; return;
                default: return;
            }
            e.Handled = true;
            if (c != null) Do(c.Value);
        }

        /// <summary>Typing searches, from anywhere.</summary>
        void ConsoleTyped(string s)
        {
            if (panelOpen || cLaunch.Visibility == Visibility.Visible || (cQuery.Length == 0 && string.IsNullOrWhiteSpace(s))) return;
            if (cTab == "home") GoTab("all");
            cQuery += s;
            ConsoleFill();
        }

        // =================================================================== playing

        Game launching;
        DateTime launchAt, seenAt;

        void ConsolePlay(Game g)
        {
            if (App.ShotMode) return;
            if (running.Contains(g)) { GoToGame(g); return; }
            string err = StartGame(g);
            if (err != null)
            {
                Message("No se pudo abrir " + g.DisplayName, err == "ps4" ? "Falta el emulador shadPS4. Dile a Juegos dónde está desde el modo escritorio: Ajustes, Emulador de PS4." : err);
                return;
            }
            launching = g;
            launchAt = DateTime.Now;
            seenAt = DateTime.MinValue;
            cLaunchText.Text = "Abriendo " + g.DisplayName + "…";
            cLaunch.Visibility = Visibility.Visible;
            cLaunch.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            runTimer.Interval = TimeSpan.FromSeconds(1.5);
            Hints();
        }

        void HideLaunch()
        {
            launching = null;
            cLaunch.Visibility = Visibility.Collapsed;
            runTimer.Interval = TimeSpan.FromSeconds(5);
            if (cRoot != null) Hints();
        }

        void GoToGame(Game g)
        {
            ClosePanel();
            if (g == seenGame && Native.IsWindow(seenWindow)) Native.Activate(seenWindow); else BringToFront(g);
            // some games don't say which window is theirs: getting out of the way also works
            if (Native.GetForegroundWindow() == Hwnd) WindowState = WindowState.Minimized;
        }

        /// <summary>After each look at the running games: the one opened from here has started, or any of them has changed.</summary>
        void ConsoleRunning(bool changed)
        {
            if (!console) return;
            if (launching != null && running.Contains(launching) && seenAt == DateTime.MinValue) seenAt = DateTime.Now;
            if (!changed) return;
            foreach (var t in tiles) t.Paint(running.Contains(t.Game));
            ShowGame();
            if (panelOpen) RenderPanel();
        }

        void LaunchTick()
        {
            if (launching == null) return;
            bool seen = seenAt != DateTime.MinValue;
            if (seen && !IsActive) HideLaunch();                                            // the game is in front
            else if (seen && (DateTime.Now - seenAt).TotalSeconds > 10) { var g = launching; HideLaunch(); GoToGame(g); }
            else if (!seen && (DateTime.Now - launchAt).TotalSeconds > 60) HideLaunch();    // it may be waiting for something in its store
        }

        // =================================================================== the panel: a list with everything

        class Row
        {
            public string Text, Color;
            public Func<string> Value;
            public Func<bool> On;           // a switch
            public Action Ok;
            public Action<int> Adjust;      // left and right change it
            public bool Header;
        }

        bool panelOpen;
        string panelKind;
        Func<List<Row>> panelRows;
        List<Row> rows = new List<Row>();
        readonly List<Border> rowViews = new List<Border>();
        readonly List<Action> live = new List<Action>();     // texts that follow the values
        int rowIndex;
        double listScroll;

        void OpenPanel(string kind, string title, string text, Func<List<Row>> build)
        {
            bool was = panelOpen;
            panelKind = kind;
            panelRows = build;
            panelOpen = true;
            rowIndex = 0;
            listScroll = 0;
            cPanelTitle.Text = title;
            cPanelText.Text = text ?? "";
            cPanelText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            cPanelLayer.Visibility = Visibility.Visible;
            if (!was)
            {
                var t = (TranslateTransform)cPanel.RenderTransform;
                t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(120, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                cPanelLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            }
            MarkMonitor();
            RenderPanel();
            Hints();
        }

        void ClosePanel()
        {
            if (!panelOpen) return;
            panelOpen = false;
            panelKind = null;
            cPanelLayer.Visibility = Visibility.Collapsed;
            MarkMonitor();
            Hints();
        }

        void RenderPanel()
        {
            live.Clear();
            cPanelTop.Child = panelKind == "perf" ? PerfTop() : null;
            cPanelTop.Visibility = cPanelTop.Child != null ? Visibility.Visible : Visibility.Collapsed;
            rows = panelRows();
            rowViews.Clear();
            cList.Children.Clear();
            rowIndex = Math.Max(0, Math.Min(rows.Count - 1, rowIndex));
            if (rows.Count > 0 && rows[rowIndex].Header) rowIndex = Math.Min(rows.Count - 1, rowIndex + 1);
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                int n = i;
                if (r.Header)
                {
                    var h = new Border { Height = 58, Child = new TextBlock { Text = r.Text, FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = r.Color != null ? Theme.Br(r.Color) : CDim, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(20, 0, 0, 8) } };
                    rowViews.Add(h);
                    cList.Children.Add(h);
                    continue;
                }
                bool on = i == rowIndex;
                Brush ink = on ? CInk : CText, soft = on ? Theme.Br("#5A5A62") : CDim;
                var line = new DockPanel { LastChildFill = true };
                if (r.On != null)
                {
                    bool v = r.On();
                    var knob = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Brushes.White, HorizontalAlignment = v ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(4, 0, 4, 0) };
                    var sw = new Border { Width = 58, Height = 32, CornerRadius = new CornerRadius(16), Background = v ? CGreen : Theme.Br(on ? "#A0A0A8" : "#4A4A50"), Child = knob, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
                    DockPanel.SetDock(sw, Dock.Right);
                    line.Children.Add(sw);
                }
                if (r.Value != null)
                {
                    var val = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    var t = new TextBlock { Text = r.Value(), FontSize = 21, Foreground = soft, VerticalAlignment = VerticalAlignment.Center };
                    live.Add(() => t.Text = r.Value());
                    TextBlock Arrow(int glyph, int d)
                    {
                        var a = new TextBlock { Text = G(glyph), FontFamily = Theme.IconFont, FontSize = 16, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(12, 12, 12, 12), Background = Brushes.Transparent };
                        a.MouseLeftButtonUp += (s, e) => { rowIndex = n; r.Adjust(d); RenderPanel(); e.Handled = true; };
                        return a;
                    }
                    if (r.Adjust != null) val.Children.Add(Arrow(0xE76B, -1));
                    val.Children.Add(t);
                    if (r.Adjust != null) val.Children.Add(Arrow(0xE76C, 1));
                    DockPanel.SetDock(val, Dock.Right);
                    line.Children.Add(val);
                }
                line.Children.Add(new TextBlock { Text = r.Text, FontSize = 24, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                var b = new Border { Height = 64, CornerRadius = new CornerRadius(12), Padding = new Thickness(20, 0, r.Adjust != null ? 8 : 20, 2), Margin = new Thickness(0, 0, 0, 6), Background = on ? CText : CRow, Child = line, Cursor = Cursors.Hand };
                b.MouseMove += (s, e) => { if (mouseUsed && rowIndex != n) { rowIndex = n; RenderPanel(); } };
                b.MouseLeftButtonUp += (s, e) => { rowIndex = n; PanelDo(Cmd.Ok); };
                rowViews.Add(b);
                cList.Children.Add(b);
            }
            if (!mouseUsed) ShowRow();
        }

        double RowTop(int i) => rows.Take(i).Sum(r => r.Header ? 58.0 : 70.0);

        void ShowRow()
        {
            if (rows.Count == 0 || cListHost.ActualHeight < 1) return;
            // with the heading above it, if it is the first of its group
            double top = rowIndex > 0 && rows[rowIndex - 1].Header ? RowTop(rowIndex - 1) : RowTop(rowIndex), bottom = RowTop(rowIndex + 1);
            ScrollList(top < listScroll ? top : bottom > listScroll + cListHost.ActualHeight ? bottom - cListHost.ActualHeight : listScroll);
        }

        void ScrollList(double to)
        {
            listScroll = Math.Max(0, Math.Min(to, RowTop(rows.Count) - cListHost.ActualHeight));
            Slide((TranslateTransform)cList.RenderTransform, TranslateTransform.YProperty, -listScroll, 140);
        }

        void PanelDo(Cmd c)
        {
            var r = rowIndex < rows.Count ? rows[rowIndex] : null;
            switch (c)
            {
                case Cmd.Up: case Cmd.Down:
                    int d = c == Cmd.Up ? -1 : 1, i = rowIndex + d;
                    while (i >= 0 && i < rows.Count && rows[i].Header) i += d;
                    if (i >= 0 && i < rows.Count) { rowIndex = i; RenderPanel(); }
                    break;
                case Cmd.Left: case Cmd.Right:
                    if (r?.Adjust != null) { r.Adjust(c == Cmd.Left ? -1 : 1); RenderPanel(); }
                    break;
                case Cmd.Ok:
                    if (r == null) break;
                    if (r.Ok != null) r.Ok(); else r.Adjust?.Invoke(1);
                    if (panelOpen) RenderPanel();
                    break;
                case Cmd.Back: ClosePanel(); break;
                case Cmd.Perf: if (panelKind == "perf") ClosePanel(); else PerfPanel(); break;
                case Cmd.System: if (panelKind == "system") ClosePanel(); else SystemPanel(); break;
                case Cmd.Options: if (panelKind == "game") ClosePanel(); else if (cGame != null) GamePanel(cGame); break;
            }
        }

        void Message(string title, string text) => OpenPanel("message", title, text, () => new List<Row> { new Row { Text = "Vale", Ok = ClosePanel } });

        /// <summary>Asks before something that can't be undone; "Cancelar" is the one chosen at first.</summary>
        void Ask(string title, string text, string yes, Action act) => OpenPanel("message", title, text, () => new List<Row>
        {
            new Row { Text = "Cancelar", Ok = ClosePanel },
            new Row { Text = yes, Ok = () => { ClosePanel(); if (!App.ShotMode) act(); } },
        });

        // ------------------------------------------------------------------- the game

        void GamePanel(Game g) => OpenPanel("game", g.DisplayName, g.Label + "  ·  " + Meta(g), () =>
        {
            bool on = running.Contains(g);
            var l = new List<Row> { new Row { Text = on ? "Volver al juego" : "Jugar", Ok = () => { ClosePanel(); ConsolePlay(g); } } };
            if (on) l.Add(new Row { Text = "Cerrar el juego", Ok = () => AskClose(g) });
            l.Add(new Row { Text = "Favorito", On = () => g.Data.Favorite, Ok = () => { ToggleFavorite(g); ConsoleFill(); } });
            l.Add(new Row { Text = "Ocultar de la biblioteca", Ok = () => { g.Data.Hidden = true; settings.Save(); ClosePanel(); ConsoleFill(); } });
            return l;
        });

        void AskClose(Game g) => Ask("¿Cerrar " + g.DisplayName + "?", "Se perderá lo que no hayas guardado.", "Cerrar el juego", async () =>
        {
            await Task.Run(() => Runner.Close(g, settings, false));
            await Task.Delay(6000);
            var list = games.ToList();
            bool still = g.Source == "ps4" ? Runner.ProcessRunning(settings.Ps4Emulator) : (await Task.Run(() => Runner.Running(list))).Contains(g);
            if (still && console && !panelOpen)
                Ask(g.DisplayName + " sigue abierto", "No ha respondido al pedirle que se cierre. Se puede cerrar a la fuerza.", "Forzar el cierre", () => Task.Run(() => Runner.Close(g, settings, true)));
        });

        // ------------------------------------------------------------------- the computer

        void SystemPanel() => OpenPanel("system", "Menú", null, () =>
        {
            var l = new List<Row>();
            foreach (var g in running.OrderByDescending(x => x == seenGame).Take(2))
            {
                l.Add(new Row { Text = "Volver a " + g.DisplayName, Ok = () => GoToGame(g) });
                l.Add(new Row { Text = "Cerrar " + g.DisplayName, Ok = () => AskClose(g) });
            }
            l.Add(new Row { Text = "Rendimiento", Ok = PerfPanel });
            l.Add(new Row { Text = "Buscar juegos otra vez", Ok = () => { ClosePanel(); Rescan(); } });
            l.Add(new Row { Text = "Ordenar", Value = () => settings.Sort == "name" ? "Nombre" : settings.Sort == "time" ? "Tiempo jugado" : "Últimos jugados", Adjust = d =>
            {
                var s = new[] { "recent", "name", "time" };
                settings.Sort = s[(Math.Max(0, Array.IndexOf(s, settings.Sort)) + d + 3) % 3];
                settings.Save();
                ConsoleFill();
            } });
            int hidden = games.Count(g => g.Data.Hidden);
            if (hidden > 0) l.Add(new Row { Text = "Volver a mostrar los ocultos", Value = () => hidden.ToString(), Ok = () => { foreach (var g in games) g.Data.Hidden = false; settings.Save(); ConsoleFill(); } });
            l.Add(new Row { Text = "Abrir al encender el equipo", On = () => Startup.On, Ok = () => { if (!App.ShotMode) Startup.On = !Startup.On; } });
            l.Add(new Row { Header = true, Text = "Salir" });
            l.Add(new Row { Text = "Modo escritorio", Value = () => padHints ? "" : "F11", Ok = () => SetConsole(false) });
            l.Add(new Row { Text = "Minimizar", Ok = () => { ClosePanel(); WindowState = WindowState.Minimized; } });
            l.Add(new Row { Text = "Cerrar Juegos", Ok = () => { if (!App.ShotMode) Close(); } });
            l.Add(new Row { Header = true, Text = "Equipo" });
            l.Add(new Row { Text = "Suspender", Ok = () => { ClosePanel(); if (!App.ShotMode) Task.Run(() => Native.SetSuspendState(false, false, false)); } });
            l.Add(new Row { Text = "Reiniciar", Ok = () => Ask("¿Reiniciar el equipo?", "Se cerrarán todos los programas.", "Reiniciar", () => Power("/r /t 0")) });
            l.Add(new Row { Text = "Apagar", Ok = () => Ask("¿Apagar el equipo?", "Se cerrarán todos los programas.", "Apagar", () => Power("/s /t 0")) });
            return l;
        });

        void Power(string args)
        {
            settings.Save();
            Process.Start(new ProcessStartInfo("shutdown.exe", args) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        }

        // =================================================================== Monitor

        Dictionary<string, double> values;     // null: Monitor is not open
        MonitorLink.Config mon = new MonitorLink.Config();
        DateTime monitorAsked = DateTime.MinValue;

        void MarkMonitor() => MonitorLink.Mark(Hwnd, true, panelKind == "perf");

        void ConsoleTick()
        {
            LaunchTick();
            if (WindowState == WindowState.Minimized) return;
            cClock.Text = DateTime.Now.ToString("H:mm");
            bool battery = Native.GetSystemPowerStatus(out var p) && p.BatteryLifePercent <= 100 && (p.BatteryFlag & 128) == 0;
            cBattery.Text = battery ? p.BatteryLifePercent + " %" + (p.ACLineStatus == 1 ? " cargando" : "") : "";
            if (battery && p.ACLineStatus == 1 && p.BatteryLifePercent >= 95) cBattery.Text = "";

            bool was = values != null;
            values = MonitorLink.Read();
            Stats();
            if (panelOpen && panelKind == "perf")
            {
                if (was != (values != null)) RenderPanel();
                else foreach (var a in live.ToList()) a();
            }
        }

        /// <summary>The values in the top bar: temperature and use of the graphics card and the processor.</summary>
        void Stats()
        {
            cStats.Children.Clear();
            if (values == null) return;
            foreach (var g in MonitorLink.Groups.Where(g => g.Label == "GPU" || g.Label == "CPU"))
            {
                string pre = g.Label == "GPU" ? "Gpu" : "Cpu";
                var parts = new[] { pre + "Temp", pre + "Uso" }.Where(values.ContainsKey).Select(k => MonitorLink.Format(k, values)).ToList();
                if (parts.Count == 0) continue;
                cStats.Children.Add(new TextBlock { Text = g.Label, FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Theme.Br(g.Color), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 10, 0) });
                cStats.Children.Add(new TextBlock { Text = string.Join("   ", parts), FontSize = 20, Foreground = CText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 30, 0) });
            }
        }

        void EditMonitor(Action<MonitorLink.Config> change)
        {
            // read again first: Monitor's own window or its shortcut may have changed it
            if (!App.ShotMode) mon = MonitorLink.Config.Load();
            change(mon);
            mon.Save();
        }

        void PerfPanel()
        {
            mon = MonitorLink.Config.Load();
            OpenPanel("perf", "Rendimiento", MonitorLink.Installed || values != null ? null : "Los datos los da mi app Monitor, que no está instalada en este equipo.", PerfRows);
        }

        List<Row> PerfRows()
        {
            var l = new List<Row>();
            if (!MonitorLink.Installed && values == null) { l.Add(new Row { Text = "Vale", Ok = ClosePanel }); return l; }
            if (values == null)
                l.Add(new Row { Text = (DateTime.Now - monitorAsked).TotalSeconds < 8 ? "Encendiendo Monitor…" : "Encender Monitor", Ok = () =>
                {
                    if (App.ShotMode) return;
                    monitorAsked = DateTime.Now;
                    Task.Run(() => MonitorLink.Start(true));
                } });
            l.Add(new Row { Text = "Ver los datos sobre el juego", On = () => mon.Visible, Ok = () => EditMonitor(m => m.Visible = !m.Visible) });
            l.Add(new Row { Text = "Encender Monitor con el modo consola", On = () => settings.MonitorAuto, Ok = () => { settings.MonitorAuto = !settings.MonitorAuto; settings.Save(); } });
            l.Add(new Row { Text = "Posición", Value = () => MonitorLink.Corners.First(x => x.key == mon.Corner).name, Adjust = d => EditMonitor(m =>
            {
                int n = MonitorLink.Corners.Length;
                m.Corner = MonitorLink.Corners[(Array.FindIndex(MonitorLink.Corners, x => x.key == m.Corner) + d + n) % n].key;
            }) });
            l.Add(new Row { Text = "Tamaño", Value = () => mon.Size.ToString("0", es), Adjust = d => EditMonitor(m => m.Size = Math.Max(10, Math.Min(40, Math.Round(m.Size) + d))) });
            l.Add(new Row { Text = "Fondo", Value = () => mon.Back.ToString("0", es) + " %", Adjust = d => EditMonitor(m => m.Back = Math.Max(0, Math.Min(100, Math.Round(m.Back) + d * 5))) });
            l.Add(new Row { Text = "Actualizar cada", Value = () => (mon.Interval / 1000.0).ToString("0.##", es) + " s", Adjust = d => EditMonitor(m =>
            {
                var steps = new[] { 500, 1000, 2000 };
                int at = Array.FindIndex(steps, x => x >= m.Interval);
                m.Interval = steps[Math.Max(0, Math.Min(2, (at < 0 ? 2 : at) + d))];
            }) });
            foreach (var g in MonitorLink.Groups)
            {
                l.Add(new Row { Header = true, Text = g.Name, Color = g.Color });
                foreach (var (key, name) in g.Metrics)
                    l.Add(new Row { Text = name, Value = () => MonitorLink.Format(key, values), On = () => mon.Metrics.Contains(key), Ok = () => EditMonitor(m => { if (!m.Metrics.Remove(key)) m.Metrics.Add(key); }) });
            }
            return l;
        }

        /// <summary>The four main values, big, with the use as a bar.</summary>
        UIElement PerfTop()
        {
            if (values == null) return null;
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-6, 0, -6, 0) };
            foreach (var (label, big, small, bar) in new[] { ("GPU", "GpuTemp", "GpuUso", "GpuUso"), ("CPU", "CpuTemp", "CpuUso", "CpuUso"), ("RAM", "RamPct", "RamGb", "RamPct"), ("FPS", "Fps", "UnoBajo", null) })
            {
                var color = Theme.Br(MonitorLink.Groups.First(g => g.Label == label).Color);
                var box = new StackPanel();
                var head = new DockPanel();
                var side = new TextBlock { FontSize = 20, Foreground = CDim };
                DockPanel.SetDock(side, Dock.Right);
                head.Children.Add(side);
                head.Children.Add(new TextBlock { Text = label, FontSize = 18, FontWeight = FontWeights.Bold, Foreground = color });
                box.Children.Add(head);
                var main = new TextBlock { FontFamily = Theme.UiFontDisplay, FontSize = 42, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 2, 0, 8) };
                box.Children.Add(main);
                var fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = color, HorizontalAlignment = HorizontalAlignment.Left };
                var track = new Grid { Height = 6, Visibility = bar != null ? Visibility.Visible : Visibility.Hidden };
                track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Theme.Br("#26FFFFFF") });
                track.Children.Add(fill);
                box.Children.Add(track);
                void Update()
                {
                    main.Text = MonitorLink.Format(big, values);
                    side.Text = small == "UnoBajo" ? (values != null && values.ContainsKey(small) ? "1 %: " + MonitorLink.Format(small, values) : "") : MonitorLink.Format(small, values);
                    if (bar != null) fill.Width = 228 * Math.Max(0, Math.Min(1, (values != null && values.TryGetValue(bar, out double v) ? v : 0) / 100));
                }
                Update();
                live.Add(Update);
                grid.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = CRow, Padding = new Thickness(20, 14, 20, 18), Margin = new Thickness(6), Child = box });
            }
            return grid;
        }

        // =================================================================== what each button does

        void Hints()
        {
            if (cRoot == null) return;
            cHints.Children.Clear();
            void Add(Cmd c, string text)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 14, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand };
                if (c == Cmd.Next && padHints) sp.Children.Add(ButtonIcon(Cmd.Prev));   // both shoulder buttons
                sp.Children.Add(ButtonIcon(c));
                sp.Children.Add(new TextBlock { Text = text, FontSize = 20, Foreground = CText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 2) });
                sp.MouseLeftButtonUp += (s, e) => Do(c);
                cHints.Children.Add(sp);
            }
            if (cLaunch.Visibility == Visibility.Visible) { Add(Cmd.Back, "Volver a la biblioteca"); return; }
            if (panelOpen)
            {
                Add(Cmd.Ok, "Elegir");
                Add(Cmd.Back, "Cerrar");
                return;
            }
            Add(Cmd.System, "Menú");
            Add(Cmd.Perf, "Rendimiento");
            if (cGame != null)
            {
                Add(Cmd.Options, "Opciones");
                Add(Cmd.Fav, cGame.Data.Favorite ? "Quitar favorito" : "Favorito");
            }
            Add(Cmd.Next, "Sección");
            if (cGame != null) Add(Cmd.Ok, running.Contains(cGame) ? "Volver al juego" : "Jugar");
        }

        bool shotSony;

        /// <summary>The button of a command as it looks on what is being used: Xbox, PlayStation or keyboard.</summary>
        UIElement ButtonIcon(Cmd c)
        {
            bool sony = shotSony || (mando != null && mando.PlayStation);
            TextBlock Text(string t, Brush color, double size, FontFamily font = null) => new TextBlock { Text = t, FontSize = size, FontWeight = FontWeights.Bold, FontFamily = font ?? Theme.UiFont, Foreground = color, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Border Box(UIElement child, double radius, double pad) => new Border { MinWidth = 38, Height = 38, CornerRadius = new CornerRadius(radius), Background = Theme.Br("#E6262629"), BorderBrush = Theme.Br("#4DFFFFFF"), BorderThickness = new Thickness(1.5), Padding = new Thickness(pad, 0, pad, 1), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Child = child };
            if (!padHints)
            {
                string k = c == Cmd.Ok ? "Intro" : c == Cmd.Back ? "Esc" : c == Cmd.System ? "F1" : c == Cmd.Options ? "F2" : c == Cmd.Perf ? "F3" : c == Cmd.Fav ? "F4" : "Tab";
                return Box(Text(k, Brushes.White, 17), 8, 10);
            }
            switch (c)
            {
                case Cmd.Prev: return Box(Text(sony ? "L1" : "LB", Brushes.White, 16), 10, 8);
                case Cmd.Next: return Box(Text(sony ? "R1" : "RB", Brushes.White, 16), 10, 8);
                case Cmd.System: return sony ? Box(Text(mando != null && mando.DualSense ? "Create" : "Share", Brushes.White, 15), 19, 12) : Box(Text(G(0xE7C4), Brushes.White, 17, Theme.IconFont), 19, 0);
                case Cmd.Options: return sony ? Box(Text("Options", Brushes.White, 15), 19, 12) : Box(Text(G(0xE700), Brushes.White, 17, Theme.IconFont), 19, 0);
            }
            if (!sony)
            {
                var (letter, color) = c == Cmd.Ok ? ("A", "#6CC644") : c == Cmd.Back ? ("B", "#F0564A") : c == Cmd.Perf ? ("X", "#4AA3F0") : ("Y", "#F7C331");
                return Box(Text(letter, Theme.Br(color), 20), 19, 0);
            }
            // the four shapes, drawn: the ones in the fonts come out in different sizes
            var (shape, tint) = c == Cmd.Ok ? ("M1,1 L15,15 M15,1 L1,15", "#8FB4F2") : c == Cmd.Back ? ("M8,0.5 A7.5,7.5 0 1 1 7.99,0.5 Z", "#F2777A") : c == Cmd.Perf ? ("M1.5,1.5 H14.5 V14.5 H1.5 Z", "#E39AD2") : ("M8,1 L15.5,14 H0.5 Z", "#5FD0AE");
            return Box(new System.Windows.Shapes.Path { Data = Geometry.Parse(shape), Stroke = Theme.Br(tint), StrokeThickness = 2.4, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, 19, 0);
        }

        // =================================================================== picture for checking the design

        /// <summary>Runs "Next,Right,Perf" step by step, as if they were pressed. "pad" and "ps" show the buttons of an Xbox or PlayStation controller, "=text" types.</summary>
        async Task ShotSteps(string steps)
        {
            foreach (var s in steps.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (s == "pad" || s == "ps") { padHints = true; shotSony = s == "ps"; Hints(); }
                else if (s[0] == '=') ConsoleTyped(s.Substring(1));
                else if (Enum.TryParse(s, out Cmd c)) Do(c);
                await Task.Delay(120);
            }
        }
    }
}
