using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Shapes = System.Windows.Shapes;

namespace MacWin.Juegos
{
    /// <summary>
    /// The library: a sidebar (sections and platforms), a big banner with the selected game and its Play
    /// button, and the grid of covers. Click selects, double click (or the button on the cover) plays.
    /// </summary>
    public partial class JuegosWindow : Window
    {
        static readonly CultureInfo es = new CultureInfo("es-ES");
        static string G(int c) => char.ConvertFromUtf32(c);
        static readonly string IcPlay = G(0xE768), IcStar = G(0xE734), IcStarFill = G(0xE735), IcFolder = G(0xE8B7), IcMore = G(0xE712),
            IcAll = G(0xE80A), IcRecent = G(0xE81C), IcGame = G(0xE7FC), IcSettings = G(0xE713), IcAdd = G(0xE710), IcHidden = G(0xED1A),
            IcPC = G(0xE7F8), IcSearch = G(0xE721), IcSort = G(0xE8CB), IcMin = G(0xE921), IcMax = G(0xE922), IcRestore = G(0xE923), IcClose = G(0xE8BB),
            IcRefresh = G(0xE72C), IcCheck = G(0xE73E);

        static readonly Brush SideBg = Theme.Br("#232325"), MainBg = Theme.Br("#18181A"), CardBg = Theme.Br("#2A2A2D"),
            Dim = Theme.TextDim, Faint = Theme.TextFaint, Good = Theme.Br("#32D74B"), Gold = Theme.Br("#FFD60A"), White = Brushes.White;

        readonly JuegosSettings settings = JuegosSettings.Load();
        List<Game> games = new List<Game>();
        HashSet<Game> running = new HashSet<Game>();
        Game selected;
        string section = "all";     // all, recent, fav, hidden, or a source
        string query = "";

        readonly Grid root = new Grid();
        readonly StackPanel nav = new StackPanel();
        readonly TextBlock title = new TextBlock { FontFamily = Theme.UiFontDisplay, FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock count = new TextBlock { FontSize = 13, Foreground = Theme.TextFaint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 3, 0, 0) };
        readonly TextBox search = new TextBox { Width = 220, Height = 30, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(26, 0, 6, 0) };
        readonly TextBlock searchHint = new TextBlock { Text = "Buscar", Foreground = Theme.TextFaint, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(30, 0, 0, 0) };
        readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        readonly WrapPanel grid = new WrapPanel();
        readonly Grid hero = new Grid { Height = 330, Margin = new Thickness(28, 6, 28, 0) };
        readonly TextBlock gridLabel = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Dim, Margin = new Thickness(30, 26, 0, 12) };
        readonly StackPanel empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 90, 0, 0), Visibility = Visibility.Collapsed };
        readonly TextBlock status = new TextBlock { FontSize = 11.5, Foreground = Theme.TextFaint, Margin = new Thickness(18, 0, 12, 14), TextWrapping = TextWrapping.Wrap };
        TextBlock maxGlyph;

        readonly Dictionary<Game, Card> cards = new Dictionary<Game, Card>();
        List<Game> visible = new List<Game>();
        bool scanning;

        IntPtr Hwnd => new WindowInteropHelper(this).Handle;

        public JuegosWindow()
        {
            Theme.ApplyWindowDefaults(this);
            Title = "Juegos";
            Width = 1280; Height = 820; MinWidth = 820; MinHeight = 520;
            Background = MainBg;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 52,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false,
            });
            WindowStyle = WindowStyle.None;
            AllowDrop = true;

            BuildLayout();
            Content = root;

            SourceInitialized += (s, e) =>
            {
                int round = 2, dark = 1, border = 0x3A3A3A;
                Native.DwmSetWindowAttribute(Hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
                Native.DwmSetWindowAttribute(Hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4);
                Native.DwmSetWindowAttribute(Hwnd, Native.DWMWA_BORDER_COLOR, ref border, 4);
                ConsoleInit();
            };
            StateChanged += (s, e) =>
            {
                root.Margin = !console && WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
                if (maxGlyph != null) maxGlyph.Text = WindowState == WindowState.Maximized ? IcRestore : IcMax;
            };
            PreviewKeyDown += OnKey;
            PreviewTextInput += (s, e) =>
            {
                // typing anywhere searches
                if (console) { if (e.Text.Length > 0 && !char.IsControl(e.Text[0])) ConsoleTyped(e.Text); e.Handled = true; return; }
                if (!search.IsKeyboardFocused && !string.IsNullOrWhiteSpace(e.Text) && !char.IsControl(e.Text[0]))
                {
                    search.Focus();
                    search.Text += e.Text;
                    search.CaretIndex = search.Text.Length;
                    e.Handled = true;
                }
            };
            Drop += OnDrop;
            Closing += (s, e) => settings.Save();

            // play time: every 5 s, which games have a process running
            DateTime lastTick = DateTime.Now;
            runTimer.Tick += async (s, e) =>
            {
                var now = DateTime.Now;
                double minutes = Math.Min(1, (now - lastTick).TotalMinutes);   // after sleep, don't count the gap
                lastTick = now;
                var list = games.ToList();
                var run = await Task.Run(() => Runner.Running(list));
                if (ps4Playing != null && Runner.ProcessRunning(settings.Ps4Emulator)) run.Add(ps4Playing);
                else ps4Playing = null;
                foreach (var g in run) { g.Data.Minutes += minutes; g.Data.LastPlayed = now; }
                bool changed = !run.SetEquals(running);
                running = run;
                if (changed)
                {
                    settings.Save();
                    foreach (var kv in cards) kv.Value.SetRunning(running.Contains(kv.Key));
                    if (selected != null) ShowHero(selected, false);
                }
                else if (run.Count > 0 && now.Second < 5) settings.Save();
                ConsoleRunning(changed);
            };
            if (!App.ShotMode) { runTimer.Start(); StartReturn(); }

            Loaded += (s, e) => Rescan();
        }

        Game ps4Playing;
        readonly DispatcherTimer runTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };

        // =================================================================== layout

        void BuildLayout()
        {
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            root.ColumnDefinitions.Add(new ColumnDefinition());

            // ---- sidebar ----
            var side = new Grid { Background = SideBg };
            side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
            side.RowDefinitions.Add(new RowDefinition());
            side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var appTitle = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            appTitle.Children.Add(new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(7),
                Background = new LinearGradientBrush(Theme.Col("#46464C"), Theme.Col("#222226"), 90),
                Child = new TextBlock { Text = IcGame, FontFamily = Theme.IconFont, FontSize = 14, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
            appTitle.Children.Add(new TextBlock { Text = "Juegos", FontFamily = Theme.UiFontDisplay, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            side.Children.Add(appTitle);
            var navScroll = new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            nav.Margin = new Thickness(10, 6, 10, 10);
            Grid.SetRow(navScroll, 1);
            side.Children.Add(navScroll);

            var bottom = new StackPanel { Margin = new Thickness(10, 0, 10, 0) };
            bottom.Children.Add(status);
            bottom.Children.Add(SideButton(IcGame, "Modo consola", () => SetConsole(true)));
            bottom.Children.Add(SideButton(IcAdd, "Añadir juego", AddGame));
            Border gear = null;
            gear = SideButton(IcSettings, "Ajustes", () => SettingsMenu(gear));
            gear.Margin = new Thickness(0, 0, 0, 12);
            bottom.Children.Add(gear);
            Grid.SetRow(bottom, 2);
            side.Children.Add(bottom);
            root.Children.Add(side);

            var divider = new Border { Background = Theme.Br("#101012") };
            Grid.SetColumn(divider, 1);
            root.Children.Add(divider);

            // ---- main ----
            var main = new Grid();
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
            main.RowDefinitions.Add(new RowDefinition());
            Grid.SetColumn(main, 2);
            root.Children.Add(main);

            var bar = new DockPanel { LastChildFill = true, Margin = new Thickness(28, 0, 0, 0) };
            var caption = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            caption.Children.Add(CaptionButton(IcMin, "Minimizar", false, () => WindowState = WindowState.Minimized, out _));
            caption.Children.Add(CaptionButton(IcMax, "Maximizar", false, () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, out maxGlyph));
            caption.Children.Add(CaptionButton(IcClose, "Cerrar", true, Close, out _));
            DockPanel.SetDock(caption, Dock.Right);
            bar.Children.Add(caption);

            Border sortBtn = null;
            sortBtn = IconButton(IcSort, "Ordenar", () => SortMenu(sortBtn));
            sortBtn.Margin = new Thickness(6, 0, 12, 0);
            DockPanel.SetDock(sortBtn, Dock.Right);
            bar.Children.Add(sortBtn);

            var searchBox = new Grid { VerticalAlignment = VerticalAlignment.Center };
            search.Background = Theme.Br("#2A2A2D");
            search.BorderBrush = Theme.Br("#3A3A3C");
            searchBox.Children.Add(search);
            searchBox.Children.Add(new TextBlock { Text = IcSearch, FontFamily = Theme.IconFont, FontSize = 12, Foreground = Theme.TextFaint, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 1, 0, 0) });
            searchBox.Children.Add(searchHint);
            WindowChrome.SetIsHitTestVisibleInChrome(search, true);
            search.TextChanged += (s, e) => { query = search.Text.Trim(); searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Fill(); };
            DockPanel.SetDock(searchBox, Dock.Right);
            bar.Children.Add(searchBox);

            var head = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(title);
            head.Children.Add(count);
            bar.Children.Add(head);
            main.Children.Add(bar);

            var content = new StackPanel { Margin = new Thickness(0, 0, 0, 30) };
            content.Children.Add(hero);
            content.Children.Add(gridLabel);
            grid.Margin = new Thickness(28, 0, 10, 0);
            content.Children.Add(grid);
            content.Children.Add(empty);
            scroll.Content = content;
            Grid.SetRow(scroll, 1);
            main.Children.Add(scroll);
            scroll.SizeChanged += (s, e) => LayoutCards();
            BuildHero();
        }

        Border SideButton(string glyph, string text, Action click)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 14, Foreground = Dim, Width = 22, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = text, FontSize = 13, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var b = new Border { Height = 32, CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 0, 10, 0), Child = sp, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            b.MouseEnter += (s, e) => b.Background = Theme.Hover;
            b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonUp += (s, e) => { click(); e.Handled = true; };
            return b;
        }

        static Border IconButton(string glyph, string tip, Action click, double size = 14)
        {
            var b = new Border
            {
                Width = 32, Height = 30, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = size, Foreground = Theme.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            b.MouseEnter += (s, e) => b.Background = Theme.Hover;
            b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonUp += (s, e) => { click(); e.Handled = true; };
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            return b;
        }

        Border CaptionButton(string glyph, string tip, bool isClose, Action click, out TextBlock text)
        {
            text = new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 10, Foreground = Theme.Text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var t = text;
            var b = new Border { Width = 46, Height = 32, Background = Brushes.Transparent, Child = text, ToolTip = tip };
            b.MouseEnter += (s, e) => { b.Background = isClose ? Theme.Br("#C42B1C") : Theme.Br("#14FFFFFF"); if (isClose) t.Foreground = White; };
            b.MouseLeave += (s, e) => { b.Background = Brushes.Transparent; t.Foreground = Theme.Text; };
            b.MouseLeftButtonUp += (s, e) => { click(); e.Handled = true; };
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            return b;
        }

        // =================================================================== sidebar

        void BuildNav()
        {
            nav.Children.Clear();
            var shown = games.Where(g => !g.Data.Hidden).ToList();
            NavItem("all", IcAll, "Todos", shown.Count);
            NavItem("recent", IcRecent, "Recientes", shown.Count(g => g.Data.LastPlayed != null));
            NavItem("fav", IcStar, "Favoritos", shown.Count(g => g.Data.Favorite));
            var sources = new[] { "epic", "steam", "gog", "pc", "ps4", "manual" }.Where(src => shown.Any(g => g.Source == src)).ToList();
            if (sources.Count > 0)
            {
                nav.Children.Add(new TextBlock { Text = "Plataformas", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Faint, Margin = new Thickness(10, 18, 0, 6) });
                foreach (var src in sources) NavItem(src, SourceGlyph(src), Game.SourceName(src), shown.Count(g => g.Source == src), SourceColor(src));
            }
            int hidden = games.Count(g => g.Data.Hidden);
            if (hidden > 0)
            {
                nav.Children.Add(new Border { Height = 14 });
                NavItem("hidden", IcHidden, "Ocultos", hidden);
            }
        }

        void NavItem(string key, string glyph, string text, int n, Brush color = null)
        {
            bool on = section == key;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 14, Foreground = on ? White : (color ?? Theme.AccentIcon), VerticalAlignment = VerticalAlignment.Center });
            var t = new TextBlock { Text = text, FontSize = 13, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal };
            Grid.SetColumn(t, 1); g.Children.Add(t);
            var c = new TextBlock { Text = n.ToString(), FontSize = 11.5, Foreground = on ? Theme.Br("#CCFFFFFF") : Faint, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(c, 2); g.Children.Add(c);
            var b = new Border { Height = 32, CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 1, 0, 1), Child = g, Cursor = Cursors.Hand, Background = on ? Theme.SidebarSel : Brushes.Transparent };
            if (!on)
            {
                b.MouseEnter += (s, e) => b.Background = Theme.Hover;
                b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            }
            b.MouseLeftButtonUp += (s, e) => { section = key; BuildNav(); Fill(); scroll.ScrollToTop(); };
            nav.Children.Add(b);
        }

        static string SourceGlyph(string src)
        {
            switch (src)
            {
                case "ps4": return G(0xE7FC);
                case "manual": return G(0xE8F4);
                case "pc": return IcPC;
                default: return G(0xE719);   // store bag
            }
        }

        static Brush SourceColor(string src)
        {
            switch (src)
            {
                case "epic": return Theme.Br("#D9D9DE");
                case "steam": return Theme.Br("#66C0F4");
                case "gog": return Theme.Br("#B57BFF");
                case "ps4": return Theme.Br("#3D7BFF");
                case "manual": return Theme.Br("#FF9F0A");
                default: return Theme.Br("#32D74B");
            }
        }

        // =================================================================== the grid

        IEnumerable<Game> Sorted(IEnumerable<Game> l)
        {
            switch (settings.Sort)
            {
                case "name": return l.OrderBy(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase);
                case "time": return l.OrderByDescending(g => g.Data.Minutes).ThenBy(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase);
                default: return l.OrderByDescending(g => g.Data.LastPlayed ?? DateTime.MinValue).ThenBy(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase);
            }
        }

        void Fill()
        {
            ConsoleFill();
            IEnumerable<Game> l = games;
            l = section == "hidden" ? l.Where(g => g.Data.Hidden) : l.Where(g => !g.Data.Hidden);
            switch (section)
            {
                case "all": case "hidden": break;
                case "recent": l = l.Where(g => g.Data.LastPlayed != null).OrderByDescending(g => g.Data.LastPlayed); break;
                case "fav": l = l.Where(g => g.Data.Favorite); break;
                default: l = l.Where(g => g.Source == section); break;
            }
            if (query.Length > 0) l = l.Where(g => g.DisplayName.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
            visible = (section == "recent" ? l : Sorted(l)).ToList();

            title.Text = section == "all" ? "Biblioteca" : section == "recent" ? "Recientes" : section == "fav" ? "Favoritos" : section == "hidden" ? "Ocultos" : Game.SourceName(section);
            count.Text = visible.Count == 1 ? "1 juego" : visible.Count + " juegos";
            gridLabel.Text = query.Length > 0 ? "Resultados para «" + query + "»" : section == "all" ? (settings.Sort == "name" ? "Todos, por nombre" : settings.Sort == "time" ? "Todos, por tiempo jugado" : "Todos, por los últimos jugados") : "";
            gridLabel.Visibility = gridLabel.Text.Length > 0 && visible.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            grid.Children.Clear();
            foreach (var g in visible)
            {
                if (!cards.TryGetValue(g, out var c)) cards[g] = c = new Card(this, g);
                c.SetRunning(running.Contains(g));
                grid.Children.Add(c.Root);
            }
            LayoutCards();

            // nothing to show
            empty.Children.Clear();
            empty.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (visible.Count == 0)
            {
                string msg = scanning ? "Buscando juegos…" : query.Length > 0 ? "Ningún juego se llama así." : section == "fav" ? "Marca juegos con la estrella para tenerlos aquí." : section == "recent" ? "Aquí saldrán los juegos a los que juegues." : "No hay juegos todavía. Añade uno, o una carpeta de juegos en Ajustes.";
                empty.Children.Add(new TextBlock { Text = IcGame, FontFamily = Theme.IconFont, FontSize = 44, Foreground = Faint, HorizontalAlignment = HorizontalAlignment.Center });
                empty.Children.Add(new TextBlock { Text = msg, FontSize = 14, Foreground = Dim, Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            }

            // the banner shows the selected game, if it is in the list, or the first one
            if (selected == null || !visible.Contains(selected)) Select(visible.FirstOrDefault(), false);
            hero.Visibility = selected != null && query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        const double MinCard = 158, Gap = 20;

        /// <summary>Cards stretch so the rows fill the width.</summary>
        void LayoutCards()
        {
            double avail = scroll.ViewportWidth > 0 ? scroll.ViewportWidth : scroll.ActualWidth;
            avail -= grid.Margin.Left + grid.Margin.Right + 18;
            if (avail <= 0) return;
            int cols = Math.Max(1, (int)((avail + Gap) / (MinCard + Gap)));
            double w = Math.Floor((avail - Gap * (cols - 1)) / cols);
            colCount = cols;
            foreach (var c in cards.Values) c.SetWidth(Math.Min(w, 240));
        }

        int colCount = 1;

        void Select(Game g, bool scrollTo)
        {
            if (selected != null && cards.TryGetValue(selected, out var old)) old.SetSelected(false);
            selected = g;
            if (g != null && cards.TryGetValue(g, out var c))
            {
                c.SetSelected(true);
                if (scrollTo) c.Root.BringIntoView();
            }
            ShowHero(g, true);
        }

        // =================================================================== the banner

        readonly Image heroImg = new Image { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        readonly Border heroCoverWrap = new Border { Width = 150, Height = 225, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 44, 0) };
        readonly TextBlock heroName = new TextBlock { FontFamily = Theme.UiFontDisplay, FontSize = 36, FontWeight = FontWeights.Bold, Foreground = White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        readonly TextBlock heroMeta = new TextBlock { FontSize = 13.5, Foreground = Theme.Br("#D0FFFFFF"), Margin = new Thickness(0, 6, 0, 0) };
        readonly TextBlock heroSource = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = White };
        readonly Border heroChip = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 3, 8, 3), Background = Theme.Br("#33FFFFFF"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
        Border playBtn, favBtn;
        TextBlock playText, playGlyph, favGlyph;

        void BuildHero()
        {
            hero.SizeChanged += (s, e) => hero.Clip = new RectangleGeometry(new Rect(0, 0, hero.ActualWidth, hero.ActualHeight), 16, 16);
            hero.Background = CardBg;
            hero.Children.Add(heroImg);
            // darken the left and the bottom so the text reads on any picture
            hero.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Theme.Col("#E6101012"), 0), new GradientStop(Theme.Col("#99101012"), 0.45), new GradientStop(Theme.Col("#00101012"), 0.85) }, new Point(0, 0), new Point(1, 0)) });
            hero.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Theme.Col("#00101012"), 0.4), new GradientStop(Theme.Col("#CC101012"), 1) }, new Point(0, 0), new Point(0, 1)) });
            heroCoverWrap.Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.6, Direction = 270 };
            hero.Children.Add(heroCoverWrap);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(40, 0, 220, 34) };
            heroChip.Child = heroSource;
            text.Children.Add(heroChip);
            text.Children.Add(heroName);
            text.Children.Add(heroMeta);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 0) };
            var playContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            playGlyph = new TextBlock { Text = IcPlay, FontFamily = Theme.IconFont, FontSize = 15, Foreground = Brushes.Black, VerticalAlignment = VerticalAlignment.Center };
            playText = new TextBlock { Text = "Jugar", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black, Margin = new Thickness(10, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center };
            playContent.Children.Add(playGlyph);
            playContent.Children.Add(playText);
            playBtn = new Border { Height = 46, MinWidth = 150, Padding = new Thickness(26, 0, 30, 0), CornerRadius = new CornerRadius(23), Background = White, Child = playContent, Cursor = Cursors.Hand };
            playBtn.MouseEnter += (s, e) => playBtn.Background = Theme.Br("#E6E6EA");
            playBtn.MouseLeave += (s, e) => playBtn.Background = running.Contains(selected) ? Good : White;
            playBtn.MouseLeftButtonUp += (s, e) => { if (selected != null) Play(selected); e.Handled = true; };
            buttons.Children.Add(playBtn);

            favGlyph = new TextBlock { FontFamily = Theme.IconFont, FontSize = 16, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            favBtn = RoundButton(favGlyph, "Favorito", () => { if (selected != null) ToggleFavorite(selected); });
            buttons.Children.Add(favBtn);
            buttons.Children.Add(RoundButton(new TextBlock { Text = IcFolder, FontFamily = Theme.IconFont, FontSize = 16, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, "Abrir la carpeta", () => { if (selected != null) OpenFolder(selected); }));
            Border more = null;
            more = RoundButton(new TextBlock { Text = IcMore, FontFamily = Theme.IconFont, FontSize = 16, Foreground = White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, "Más", () => { if (selected != null) GameMenu(selected, more); });
            buttons.Children.Add(more);
            text.Children.Add(buttons);
            hero.Children.Add(text);
        }

        static Border RoundButton(UIElement child, string tip, Action click)
        {
            var b = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = Theme.Br("#40FFFFFF"), Margin = new Thickness(12, 0, 0, 0), Child = child, Cursor = Cursors.Hand, ToolTip = tip };
            b.MouseEnter += (s, e) => b.Background = Theme.Br("#60FFFFFF");
            b.MouseLeave += (s, e) => b.Background = Theme.Br("#40FFFFFF");
            b.MouseLeftButtonUp += (s, e) => { click(); e.Handled = true; };
            return b;
        }

        void ShowHero(Game g, bool animate)
        {
            if (g == null) { hero.Visibility = Visibility.Collapsed; return; }
            hero.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            heroName.Text = g.DisplayName;
            heroSource.Text = g.Label.ToUpperInvariant();
            heroChip.Background = Theme.Br("#40FFFFFF");
            heroMeta.Text = Meta(g);
            bool isRunning = running.Contains(g);
            playText.Text = isRunning ? "Jugando" : "Jugar";
            playGlyph.Text = isRunning ? IcCheck : IcPlay;
            playBtn.Background = isRunning ? Good : White;
            favGlyph.Text = g.Data.Favorite ? IcStarFill : IcStar;
            favGlyph.Foreground = g.Data.Favorite ? Gold : White;

            // the wide picture; without one, the cover blurred big behind, and the cover on the right
            string wide = g.Hero != null && File.Exists(g.Hero) ? g.Hero : null;
            string cover = CoverOf(g);
            heroImg.Effect = wide == null ? new BlurEffect { Radius = 60 } : null;
            heroImg.RenderTransform = wide == null ? new ScaleTransform(1.3, 1.3) : Transform.Identity;
            heroImg.RenderTransformOrigin = new Point(0.5, 0.5);
            heroImg.Source = null;
            heroCoverWrap.Child = null;
            heroCoverWrap.Visibility = wide == null && cover != null ? Visibility.Visible : Visibility.Collapsed;
            string src = wide ?? cover;
            if (src != null)
                Images.Load(src, wide != null ? 1600 : 300, img =>
                {
                    if (selected != g) return;
                    heroImg.Source = img;
                    if (animate) heroImg.BeginAnimation(OpacityProperty, new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(260)));
                });
            else heroImg.Source = null;
            // no picture at all: the made-up cover's colour fills the banner
            hero.Background = src == null ? TintOf(g) : CardBg;
            if (wide == null && cover != null)
            {
                heroCoverWrap.Width = g.SquareCover && g.Data.Cover == null ? 200 : 150;
                heroCoverWrap.Height = g.SquareCover && g.Data.Cover == null ? 200 : 225;
                Images.Load(cover, 400, img =>
                {
                    if (selected != g) return;
                    heroCoverWrap.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
                });
            }
        }

        /// <summary>The colour of a made-up cover: the game's own (Roblox, Minecraft…) or one from its name.</summary>
        static Brush TintOf(Game g)
        {
            string a = g.TintA, b = g.TintB;
            if (a == null)
            {
                var hues = new[] { ("#3A3D8F", "#1B1D45"), ("#8F3A5A", "#451B2B"), ("#2F7A6A", "#143A33"), ("#8F6A2F", "#45331B"), ("#5A3A8F", "#2B1B45"), ("#2F5F8F", "#142D45") };
                int h = 0; foreach (char ch in g.DisplayName) h = (h * 31 + ch) & 0x7FFFFFFF;   // stable between runs
                (a, b) = hues[h % hues.Length];
            }
            return new LinearGradientBrush(Theme.Col(a), Theme.Col(b), 70);
        }

        /// <summary>The program's icon, if it has a big one (a 16 px icon blown up looks like a stamp: better none).</summary>
        static ImageSource BigIcon(string file)
        {
            var img = ShellImages.Get(file, 256) as BitmapSource;
            if (img == null) return null;
            // how much of the 256 square the icon fills
            int w = img.PixelWidth, h = img.PixelHeight, stride = w * 4;
            var px = new byte[stride * h];
            try { new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0).CopyPixels(px, stride, 0); } catch { return img; }
            int solid = 0;
            for (int i = 3; i < px.Length; i += 4) if (px[i] > 40) solid++;
            return solid >= w * h * 0.15 ? img : null;
        }

        static string CoverOf(Game g)
        {
            if (g.Data.Cover != null && File.Exists(g.Data.Cover)) return g.Data.Cover;
            return g.Cover != null && File.Exists(g.Cover) ? g.Cover : null;
        }

        static string Meta(Game g)
        {
            var parts = new List<string>();
            double m = g.Data.Minutes;
            if (m >= 1) parts.Add(m < 60 ? Math.Round(m) + " min jugados" : (m / 60).ToString(m < 600 ? "0.#" : "0", es) + " h jugadas");
            if (g.Data.LastPlayed is DateTime d) parts.Add("Última vez " + When(d));
            if (parts.Count == 0) parts.Add(g.Data.Favorite ? "Favorito" : "Sin jugar todavía");
            return string.Join("  ·  ", parts);
        }

        static string When(DateTime d)
        {
            var days = (DateTime.Today - d.Date).Days;
            if (days == 0) return "hoy";
            if (days == 1) return "ayer";
            if (days < 7) return "el " + d.ToString("dddd", es);
            return "el " + d.ToString(d.Year == DateTime.Today.Year ? "d 'de' MMMM" : "d/M/yyyy", es);
        }

        // =================================================================== a cover in the grid

        class Card
        {
            public readonly Border Root;
            readonly JuegosWindow w;
            readonly Game g;
            readonly Grid art = new Grid();
            readonly Border ring = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(3), BorderBrush = Brushes.Transparent, Margin = new Thickness(-5), IsHitTestVisible = false };
            readonly Border overlay = new Border { CornerRadius = new CornerRadius(10), Background = Theme.Br("#59000000"), Opacity = 0 };
            readonly Border runningChip;
            readonly Border favStar;
            readonly TextBlock name = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 10, 2, 0) };
            readonly TextBlock sub = new TextBlock { FontSize = 11.5, Foreground = Theme.TextFaint, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 2, 2, 0) };
            readonly Grid coverBox = new Grid();
            readonly TranslateTransform lift = new TranslateTransform();
            double width = MinCard;

            public Card(JuegosWindow w, Game g)
            {
                this.w = w; this.g = g;
                coverBox.Children.Add(art);
                coverBox.Children.Add(overlay);
                coverBox.SizeChanged += (s, e) => coverBox.Clip = new RectangleGeometry(new Rect(0, 0, coverBox.ActualWidth, coverBox.ActualHeight), 10, 10);

                // the play button that shows on hover
                var play = new Border
                {
                    Width = 54, Height = 54, CornerRadius = new CornerRadius(27), Background = White, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = IcPlay, FontFamily = Theme.IconFont, FontSize = 20, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) },
                    Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.5 },
                    ToolTip = "Jugar",
                };
                play.MouseLeftButtonUp += (s, e) => { w.Select(g, false); w.Play(g); e.Handled = true; };
                overlay.Child = play;

                runningChip = new Border
                {
                    CornerRadius = new CornerRadius(6), Background = Good, Padding = new Thickness(7, 2, 8, 3), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
                    Child = new TextBlock { Text = "Jugando", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black },
                };
                coverBox.Children.Add(runningChip);
                favStar = new Border
                {
                    Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Theme.Br("#99000000"), Margin = new Thickness(7), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = IcStarFill, FontFamily = Theme.IconFont, FontSize = 12, Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
                coverBox.Children.Add(favStar);

                var outer = new Grid();
                outer.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = CardBg, Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.45, Direction = 270 } });
                outer.Children.Add(coverBox);
                outer.Children.Add(ring);

                var stack = new StackPanel();
                stack.Children.Add(outer);
                stack.Children.Add(name);
                stack.Children.Add(sub);
                Root = new Border { Child = stack, Margin = new Thickness(0, 0, Gap, 26), Background = Brushes.Transparent, RenderTransform = lift, Cursor = Cursors.Hand };
                Root.MouseEnter += (s, e) => Hover(true);
                Root.MouseLeave += (s, e) => Hover(false);
                Root.MouseLeftButtonDown += (s, e) =>
                {
                    if (e.ClickCount == 2) { w.Play(g); e.Handled = true; return; }
                    w.Select(g, false);
                };
                Root.MouseRightButtonUp += (s, e) => { w.Select(g, false); w.GameMenu(g, null); e.Handled = true; };
                Refresh();
            }

            void Hover(bool on)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(160)));
                lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(on ? -4 : 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            }

            public void SetWidth(double wdt)
            {
                width = wdt;
                Root.Width = wdt + Gap;
                coverBox.Width = wdt; coverBox.Height = Math.Round(wdt * 1.5);
                ((Grid)coverBox.Parent).Width = wdt;
                name.MaxWidth = sub.MaxWidth = wdt;
            }

            public void SetSelected(bool on) => ring.BorderBrush = on ? Theme.Accent : Brushes.Transparent;

            public void SetRunning(bool on)
            {
                runningChip.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                sub.Text = on ? "Jugando ahora" : g.Label + (g.Data.Minutes >= 60 ? "  ·  " + (g.Data.Minutes / 60).ToString("0", es) + " h" : "");
                sub.Foreground = on ? Good : Theme.TextFaint;
            }

            /// <summary>Puts the cover (or a made-up one: the game's icon on a colour) and the texts.</summary>
            public void Refresh()
            {
                name.Text = g.DisplayName;
                favStar.Visibility = g.Data.Favorite ? Visibility.Visible : Visibility.Collapsed;
                SetRunning(w.running.Contains(g));
                PaintCover(art, g);
            }
        }

        /// <summary>The cover, or a made-up one: the game's icon on a colour.</summary>
        static void PaintCover(Grid art, Game g)
        {
            art.Children.Clear();
            string cover = CoverOf(g);
            if (cover != null)
            {
                bool square = g.SquareCover && g.Data.Cover == null;
                if (square)
                {
                    // a square picture (PS4): blurred behind, whole in the middle
                    var back = new Image { Stretch = Stretch.UniformToFill, Effect = new BlurEffect { Radius = 30 }, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1.4, 1.4), Opacity = 0.8 };
                    var front = new Image { Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
                    art.Children.Add(back);
                    art.Children.Add(front);
                    Images.Load(cover, 360, img => { back.Source = img; front.Source = img; });
                }
                else
                {
                    var im = new Image { Stretch = Stretch.UniformToFill };
                    art.Children.Add(im);
                    Images.Load(cover, 360, img => { im.Source = img; im.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))); });
                }
                return;
            }
            // no picture: a colour from the name, the exe's icon and the name
            art.Children.Add(new Border { Background = TintOf(g) });
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14) };
            string exe = g.Data.Exe ?? g.Exe;
            // Minecraft (any launcher): the game's grass block, not the launcher's logo
            var icon = g.Id != null && g.Id.StartsWith("app:minecraft") ? Minecraft.Icon() : null;
            if (icon == null) icon = exe != null && File.Exists(exe) ? BigIcon(exe) : null;
            if (icon != null) sp.Children.Add(new Image { Source = icon, Width = 72, Height = 72, Margin = new Thickness(0, 0, 0, 14) });
            else sp.Children.Add(new TextBlock { Text = IcGame, FontFamily = Theme.IconFont, FontSize = 40, Foreground = Theme.Br("#99FFFFFF"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) });
            sp.Children.Add(new TextBlock { Text = g.DisplayName, FontFamily = Theme.UiFontDisplay, FontSize = 17, FontWeight = FontWeights.Bold, Foreground = White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            art.Children.Add(sp);
        }

        // =================================================================== scanning

        async void Rescan()
        {
            if (scanning) return;
            scanning = true;
            status.Text = "Buscando juegos…";
            Fill();
            try
            {
                var found = await Task.Run(() => App.Demo ? Demo.Games() : Scanner.ScanAll(settings));
                games = found;
                cards.Clear();
                if (settings.Ps4Emulator == null && games.Any(g => g.Source == "ps4"))
                    settings.Ps4Emulator = await Task.Run(() => Scanner.FindPs4Emulator());
            }
            catch (Exception e) { Scanner.Log(e); }
            scanning = false;
            settings.Save();
            selected = null;
            // start with the last game played
            var last = games.Where(g => !g.Data.Hidden && g.Data.LastPlayed != null).OrderByDescending(g => g.Data.LastPlayed).FirstOrDefault();
            BuildNav();
            Fill();
            if (last != null && visible.Contains(last)) Select(last, false);
            status.Text = "";
            if (!App.Demo) await FetchCovers();
            ShotReady = true;
        }

        public bool ShotReady;

        /// <summary>Downloads the missing pictures, a few at a time, and refreshes each card as they come.</summary>
        async Task FetchCovers()
        {
            var todo = games.ToList();
            int done = 0;
            var throttle = new System.Threading.SemaphoreSlim(4);
            var tasks = todo.Select(async g =>
            {
                await throttle.WaitAsync();
                try
                {
                    bool changed = await Task.Run(() => Covers.Fetch(g, settings));
                    if (changed)
                    {
                        if (cards.TryGetValue(g, out var c)) c.Refresh();
                        if (g == selected) ShowHero(g, false);
                        ConsoleRepaint(g);
                    }
                }
                catch (Exception e) { Scanner.Log(e); }
                finally { throttle.Release(); done++; }
            });
            await Task.WhenAll(tasks);
            settings.Save();
        }

        // =================================================================== actions

        /// <summary>Opens the game and notes it down. Returns what went wrong, or null.</summary>
        string StartGame(Game g)
        {
            string err = Runner.Launch(g, settings);
            if (err != null) return err;
            if (g.Source == "ps4") ps4Playing = g;
            g.Data.LastPlayed = DateTime.Now;
            settings.Save();
            return null;
        }

        void Play(Game g)
        {
            if (running.Contains(g)) { BringToFront(g); return; }
            string err = StartGame(g);
            if (err == "ps4")
            {
                if (!AskPs4Emulator()) return;
                err = StartGame(g);
            }
            if (err != null) { MacDialog.Alert("No se pudo abrir " + g.DisplayName, err, this); return; }
            if (selected == g)
            {
                playText.Text = "Abriendo…";
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                t.Tick += (s, e) => { t.Stop(); if (selected == g) ShowHero(g, false); };
                t.Start();
            }
            if (settings.MinimizeOnPlay)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                t.Tick += (s, e) => { t.Stop(); WindowState = WindowState.Minimized; };
                t.Start();
            }
            if (settings.Sort == "recent" || section == "recent") { BuildNav(); Fill(); }
        }

        /// <summary>The game is already open: bring its window up instead of starting it twice.</summary>
        void BringToFront(Game g)
        {
            string dir = (g.Dir ?? Path.GetDirectoryName(g.Data.Exe ?? g.Exe ?? "")).TrimEnd('\\') + "\\";
            foreach (var p in System.Diagnostics.Process.GetProcesses())
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero && p.MainModule.FileName.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) { Native.Activate(p.MainWindowHandle); return; }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }

        bool AskPs4Emulator()
        {
            if (!MacDialog.Confirm("Falta el emulador de PS4", "Los juegos de PS4 se abren con el emulador shadPS4. Si lo tienes, dime dónde está shadPS4.exe. Si no, se descarga gratis de shadps4.net.", "Buscar shadPS4.exe…", "Cancelar", null, this))
                return false;
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "¿Dónde está shadPS4.exe?", Filter = "Emulador (*.exe)|*.exe" };
            if (dlg.ShowDialog(this) != true) return false;
            settings.Ps4Emulator = dlg.FileName;
            settings.Save();
            return true;
        }

        void ToggleFavorite(Game g)
        {
            g.Data.Favorite = !g.Data.Favorite;
            settings.Save();
            if (cards.TryGetValue(g, out var c)) c.Refresh();
            ShowHero(g, false);
            BuildNav();
            if (section == "fav") Fill();
        }

        static void OpenFolder(Game g)
        {
            string dir = g.Dir ?? (g.Exe != null && File.Exists(g.Exe) ? Path.GetDirectoryName(g.Exe) : null);
            if (dir == null) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true }); } catch { }
        }

        void Changed(Game g)
        {
            settings.Save();
            if (cards.TryGetValue(g, out var c)) c.Refresh();
            ShowHero(g, false);
        }

        void GameMenu(Game g, FrameworkElement anchor)
        {
            var m = new ContextMenu();
            AddMenu(m, running.Contains(g) ? "Ir al juego" : "Jugar", () => Play(g));
            m.Items.Add(new Separator());
            AddMenu(m, g.Data.Favorite ? "Quitar de favoritos" : "Añadir a favoritos", () => ToggleFavorite(g));
            AddMenu(m, "Cambiar el nombre…", () =>
            {
                var n = MacDialog.Prompt("Cambiar el nombre", "Nombre del juego:", g.DisplayName, "Cambiar", this);
                if (n == null) return;
                n = n.Trim();
                g.Data.Name = n.Length == 0 || n == g.Name ? null : n;
                // a game without its own pictures: look again with the new name
                if (g.Source == "pc" || g.Source == "manual") { Covers.Forget(g); RefetchCovers(g); }
                Changed(g);
                Fill();
            });
            var cover = new MenuItem { Header = "Portada" };
            AddMenu(cover, "Elegir una imagen…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Portada de " + g.DisplayName, Filter = "Imágenes|*.jpg;*.jpeg;*.png;*.bmp;*.webp|Todos los archivos|*.*" };
                if (dlg.ShowDialog(this) != true) return;
                g.Data.Cover = dlg.FileName;
                Changed(g);
            });
            if (g.Source != "ps4" && g.SteamAppId == null)
                AddMenu(cover, "Buscar otra vez en internet", () => { g.Data.Cover = null; Covers.Forget(g); RefetchCovers(g); Changed(g); });
            if (g.Data.Cover != null) AddMenu(cover, "Quitar la imagen elegida", () => { g.Data.Cover = null; Changed(g); });
            m.Items.Add(cover);
            if (g.Source != "ps4")
            {
                AddMenu(m, "Cambiar el ejecutable…", () =>
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Ejecutable de " + g.DisplayName, Filter = "Programas (*.exe)|*.exe|Todos los archivos|*.*", InitialDirectory = g.Dir ?? "" };
                    if (dlg.ShowDialog(this) != true) return;
                    g.Data.Exe = dlg.FileName;
                    Changed(g);
                });
                if (g.Data.Exe != null) AddMenu(m, "Volver al ejecutable original", () => { g.Data.Exe = null; Changed(g); });
            }
            m.Items.Add(new Separator());
            AddMenu(m, "Abrir la carpeta del juego", () => OpenFolder(g));
            AddMenu(m, g.Data.Hidden ? "Mostrar en la biblioteca" : "Ocultar", () =>
            {
                g.Data.Hidden = !g.Data.Hidden;
                settings.Save();
                BuildNav();
                Fill();
            });
            if (g.Source == "manual")
                AddMenu(m, "Quitar de la biblioteca", () =>
                {
                    settings.Manual.RemoveAll(x => x.Id == g.Id);
                    settings.Games.Remove(g.Id);
                    settings.Save();
                    games.Remove(g);
                    cards.Remove(g);
                    if (selected == g) selected = null;
                    BuildNav();
                    Fill();
                });
            if (g.Data.Minutes >= 1)
            {
                m.Items.Add(new Separator());
                AddMenu(m, "Poner a cero el tiempo jugado", () => { g.Data.Minutes = 0; Changed(g); });
            }
            Open(m, anchor);
        }

        async void RefetchCovers(Game g)
        {
            bool changed = await Task.Run(() => Covers.Fetch(g, settings));
            settings.Save();
            if (cards.TryGetValue(g, out var c)) c.Refresh();
            if (selected == g) ShowHero(g, false);
        }

        void SortMenu(FrameworkElement anchor)
        {
            var m = new ContextMenu();
            foreach (var (key, label) in new[] { ("recent", "Últimos jugados"), ("name", "Nombre"), ("time", "Tiempo jugado") })
            {
                var mi = AddMenu(m, label, () => { settings.Sort = key; settings.Save(); Fill(); });
                mi.IsCheckable = true; mi.IsChecked = settings.Sort == key;
            }
            Open(m, anchor);
        }

        void SettingsMenu(FrameworkElement anchor)
        {
            var m = new ContextMenu();
            AddMenu(m, "Añadir un juego…", AddGame);
            m.Items.Add(new Separator());
            FolderMenu(m, "Carpetas de juegos", settings.Folders, "Cada carpeta dentro es un juego. Las carpetas Games y Juegos de cada disco se miran siempre.");
            FolderMenu(m, "Carpetas de PS4", settings.Ps4Folders, "Juegos de PS4 (con sce_sys y eboot.bin). La carpeta PS4 de cada disco se mira siempre.");
            AddMenu(m, settings.Ps4Emulator != null ? "Emulador de PS4: " + Path.GetFileName(settings.Ps4Emulator) + "…" : "Emulador de PS4…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "¿Dónde está shadPS4.exe?", Filter = "Emulador (*.exe)|*.exe" };
                if (settings.Ps4Emulator != null) dlg.InitialDirectory = Path.GetDirectoryName(settings.Ps4Emulator);
                if (dlg.ShowDialog(this) == true) { settings.Ps4Emulator = dlg.FileName; settings.Save(); }
            });
            m.Items.Add(new Separator());
            var online = AddMenu(m, "Buscar portadas en internet", () => { settings.OnlineCovers = !settings.OnlineCovers; settings.Save(); if (settings.OnlineCovers) _ = FetchCovers(); });
            online.IsCheckable = true; online.IsChecked = settings.OnlineCovers;
            var min = AddMenu(m, "Minimizar al jugar", () => { settings.MinimizeOnPlay = !settings.MinimizeOnPlay; settings.Save(); });
            min.IsCheckable = true; min.IsChecked = settings.MinimizeOnPlay;
            m.Items.Add(new Separator());
            AddMenu(m, "Volver a buscar juegos (F5)", Rescan);
            Open(m, anchor);
        }

        void FolderMenu(ContextMenu m, string header, List<string> list, string tip)
        {
            var sub = new MenuItem { Header = header, ToolTip = tip };
            foreach (var f in list.ToList())
            {
                var mi = AddMenu(sub, f, () =>
                {
                    if (!MacDialog.Confirm("Quitar la carpeta", "¿Dejar de buscar juegos en " + f + "? No se borra nada.", "Quitar", "Cancelar", null, this)) return;
                    list.Remove(f); settings.Save(); Rescan();
                });
                mi.ToolTip = "Clic para quitarla";
            }
            if (list.Count > 0) sub.Items.Add(new Separator());
            AddMenu(sub, "Añadir una carpeta…", () =>
            {
                var f = FolderPicker.Pick(Hwnd, header);
                if (f == null || list.Contains(f, StringComparer.OrdinalIgnoreCase)) return;
                list.Add(f); settings.Save(); Rescan();
            });
            m.Items.Add(sub);
        }

        void AddGame()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Añadir un juego", Filter = "Juegos (*.exe, accesos directos)|*.exe;*.lnk;*.url;*.bat|Todos los archivos|*.*" };
            if (dlg.ShowDialog(this) != true) return;
            AddFiles(new[] { dlg.FileName });
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddFiles(files.Where(f => Regex(f)).ToArray());
            bool Regex(string f) => new[] { ".exe", ".lnk", ".url", ".bat" }.Contains(Path.GetExtension(f).ToLowerInvariant());
        }

        void AddFiles(string[] files)
        {
            Game last = null;
            foreach (var f in files)
            {
                if (games.Any(g => string.Equals(g.Exe, f, StringComparison.OrdinalIgnoreCase))) continue;
                string name = Path.GetFileNameWithoutExtension(f);
                try
                {
                    if (f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(f);
                        if (!string.IsNullOrWhiteSpace(vi.ProductName) && vi.ProductName.Length < 60) name = vi.ProductName.Trim();
                    }
                }
                catch { }
                var mg = new ManualGame { Id = "manual:" + Guid.NewGuid().ToString("N").Substring(0, 12), Name = name, Path = f };
                settings.Manual.Add(mg);
                var g = Scanner.FromManual(mg);
                g.Data = settings.DataFor(g.Id);
                games.Add(g);
                last = g;
                RefetchCovers(g);
            }
            if (last == null) return;
            settings.Save();
            section = "all";
            search.Text = "";
            BuildNav();
            Fill();
            Select(last, true);
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F11) { SetConsole(!console); e.Handled = true; return; }
            if (console) { ConsoleKey(e); return; }
            if (e.Key == Key.F5) { Rescan(); e.Handled = true; return; }
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); search.SelectAll(); e.Handled = true; return; }
            if (e.Key == Key.Escape && search.Text.Length > 0) { search.Text = ""; Keyboard.Focus(this); e.Handled = true; return; }
            if (e.Key == Key.Enter && selected != null) { Play(selected); e.Handled = true; return; }
            if (search.IsKeyboardFocused && (e.Key == Key.Left || e.Key == Key.Right)) return;
            int i = selected != null ? visible.IndexOf(selected) : -1, step = 0;
            switch (e.Key)
            {
                case Key.Left: step = -1; break;
                case Key.Right: step = 1; break;
                case Key.Up: step = -colCount; break;
                case Key.Down: step = colCount; break;
                default: return;
            }
            if (visible.Count == 0) return;
            int j = Math.Max(0, Math.Min(visible.Count - 1, i + step));
            Select(visible[j], true);
            e.Handled = true;
        }

        void Open(ContextMenu m, FrameworkElement anchor)
        {
            if (anchor != null) { m.PlacementTarget = anchor; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; }
            m.IsOpen = true;
        }

        static MenuItem AddMenu(ItemsControl m, string header, Action a)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (s, e) => a();
            m.Items.Add(mi);
            return mi;
        }

        // =================================================================== picture for checking the design

        public void Shot(string file, string pick)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            int waited = 0;
            t.Tick += async (s, e) =>
            {
                waited += 500;
                if (!ShotReady && waited < 30000) return;
                if (waited < 2500) return;
                t.Stop();
                if (pick != null)
                {
                    var g = visible.FirstOrDefault(x => x.DisplayName.IndexOf(pick, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (g != null) Select(g, false);
                }
                if (App.ShotConsole != null) await ShotSteps(App.ShotConsole);
                var t2 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                t2.Tick += (s2, e2) =>
                {
                    t2.Stop();
                    scroll.ScrollToTop();
                    var view = (FrameworkElement)Content;
                    view.UpdateLayout();
                    int w = (int)view.ActualWidth, h = (int)view.ActualHeight;
                    var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen())
                    {
                        dc.DrawRectangle(MainBg, null, new Rect(0, 0, w, h));
                        dc.DrawRectangle(new VisualBrush(view), null, new Rect(0, 0, w, h));
                    }
                    bmp.Render(dv);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using (var f = File.Create(file)) enc.Save(f);
                    Application.Current.Shutdown();
                };
                t2.Start();
            };
            t.Start();
        }
    }

    // =====================================================================================
    // Pictures from disk, decoded off the UI thread and kept in memory
    // =====================================================================================

    public static class Images
    {
        static readonly Dictionary<string, BitmapSource> cache = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

        public static void Load(string path, int width, Action<BitmapSource> done)
        {
            string key = path + "|" + width;
            if (cache.TryGetValue(key, out var hit)) { done(hit); return; }
            var ui = Dispatcher.CurrentDispatcher;
            Task.Run(() =>
            {
                try
                {
                    var b = new BitmapImage();
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        b.BeginInit();
                        b.CacheOption = BitmapCacheOption.OnLoad;
                        b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                        b.DecodePixelWidth = width;
                        b.StreamSource = fs;
                        b.EndInit();
                    }
                    b.Freeze();
                    return (BitmapSource)b;
                }
                catch { return null; }
            }).ContinueWith(t =>
            {
                if (t.Result == null) return;
                cache[key] = t.Result;
                done(t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
