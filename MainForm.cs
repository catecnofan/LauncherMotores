namespace LauncherMotores;

sealed class MainForm : Form
{
    readonly LauncherConfig _config;
    HardwareReport _hardware = new();
    readonly TextBox _gamePath = new() { Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
    readonly FrostBox _specs = new("Especificaciones del Sistema")
    {
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 0, 12, 0),
        Scrollable = false,
        BodyText = "Leyendo la PC...",
    };
    readonly Label _gameState = new() { AutoSize = true, MaximumSize = new Size(990, 0), Font = new Font("Segoe UI", 10f) };
    readonly Label _compare = new() { AutoSize = true, MaximumSize = new Size(990, 0), Font = new Font("Segoe UI", 9f) };
    readonly FrostCombo _console = new() { Width = 120 };
    readonly FrostCombo _image = new() { Width = 130 };
    readonly FrostCombo _frameGen = new() { Width = 140 };
    readonly FrostCombo _fps = new() { Width = 110 };
    readonly FrostCombo _rays = new() { Width = 140 };
    readonly FrostCombo _extra = new() { Width = 130 };
    readonly FrostCombo _windowMode = new() { Width = 170 };
    bool _filling;
    readonly Label _meter = new()
    {
        AutoSize = false,
        AutoEllipsis = false,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = new Font("Segoe UI Semibold", 11f, FontStyle.Bold),
        ForeColor = Color.White,
        BackColor = Color.Transparent,
        Margin = Padding.Empty,
        Text = "En espera",
    };
    readonly ThemeBar _progress = new()
    {
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 6, 8, 6),
    };
    readonly System.Windows.Forms.Timer _clock = new() { Interval = 500 };
    int _done;
    string _meterStage = "En espera";
    string _meterPhase = "";
    int _etaDone;
    long _etaAt;
    double _etaLeft;
    int _shadersSeen;
    int _shaderBaseline;
    int _pipelinesKnown = -1;
    int _pipelinesToMake = -1;
    int _pipelinesMade = -1;
    bool _sawPipelinePhase;
    readonly FrostBox _log = new("Registro")
    {
        Dock = DockStyle.Fill,
        Scrollable = true,
    };
    readonly List<string> _homeLog = [];
    readonly Dictionary<string, List<string>> _engineLogs = new(StringComparer.OrdinalIgnoreCase);
    readonly TextBox _tech = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
        Visible = false,
        Font = new Font("Consolas", 9f),
    };
    FlowLayoutPanel? _actionsPanel;
    RoundButton? _manualCompileButton;
    RoundButton? _cancelButton;
    RoundButton? _playButton;
    readonly Panel _configPark = new() { Visible = false };
    Form? _configPopup;
    Form? _manualCompilePopup;
    readonly Dictionary<string, FrostCard> _cards = new(StringComparer.OrdinalIgnoreCase);
    readonly string _logFile;
    readonly Image _fondo;
    readonly Image _boton;

    EngineEntry? _current;
    CancellationTokenSource? _job;
    long _jobStart;
    string _jobKind = "";
    int? _knownTotal;
    bool _shaderCountBusy;
    int _launchesInProgress;
    int _runningGames;

    public MainForm()
    {
        _config = ConfigStore.Load();
        _logFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LauncherMotores",
            "logs",
            "sesion.log");
        Directory.CreateDirectory(Path.GetDirectoryName(_logFile)!);

        _fondo = Image.FromFile(Path.Combine(AppContext.BaseDirectory, "Assets", "fondo.jpg"));
        _boton = Image.FromFile(Path.Combine(AppContext.BaseDirectory, "Assets", "boton.jpg"));
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "CTF_icon.ico");
        if (File.Exists(iconPath))
            Icon = new Icon(iconPath);
        Text = "CaTecnoFan GTA VI Launcher";
        Font = new Font("Segoe UI", 10f);
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        ForeColor = Color.White;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        ClientSize = _fondo.Size;
        StartPosition = FormStartPosition.CenterScreen;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 8, 10, 8),
            ColumnCount = 1,
            RowCount = 7,
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        root.Controls.Add(BuildGameRow(), 0, 0);
        root.Controls.Add(_gameState, 0, 1);
        root.Controls.Add(BuildCards(), 0, 2);
        root.Controls.Add(BuildActions(), 0, 3);
        root.Controls.Add(BuildBottom(), 0, 4);
        root.Controls.Add(_tech, 0, 5);
        var techButton = MakeButton("Log técnico", (_, _) => ToggleTech(root));
        var footer = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        footer.Controls.Add(techButton);
        var updateButton = MakeButton("Buscar actualizaciones", async (sender, _) =>
            await CheckForLauncherUpdateAsync((RoundButton)sender!));
        footer.Controls.Add(updateButton);
        root.Controls.Add(footer, 0, 6);

        var console = GameLaunch.SuggestedConsole(out var consoleReason);
        foreach (var engine in _config.Engines)
            EngineOptions.ApplyFresh(engine, console);
        _gamePath.Text = _config.GamePath;
        _ = LoadSpecsAsync();
        FormClosing += (_, _) =>
        {
            Persist();
            _configPopup?.Close();
            if (_job is null)
                return;
            try
            {
                _job.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            if (_current is not null)
                GameLaunch.StopCompileProcesses(_current);
        };
        if (string.IsNullOrWhiteSpace(_gamePath.Text))
        {
            var found = GameScan.DetectFolder();
            if (found is not null)
                _gamePath.Text = found;
        }

        RefreshGame();
        AppendUserLine(_homeLog, consoleReason, show: true);
        AppendUserLine(_homeLog, "Elegí un motor. Shaders, pipelines y Lanzar usan ese.", show: true);
        Tech(consoleReason);
        Tech("Elegí un motor. Shaders, pipelines y Lanzar usan ese.");
        var saved = _config.Engines.FirstOrDefault(engine =>
            engine.Id.Equals(_config.SelectedEngineId, StringComparison.OrdinalIgnoreCase) &&
            EngineInstaller.IsInstalled(engine));
        if (saved is not null)
            SelectEngine(saved);
        else
        {
            RefreshCards();
            _filling = true;
            Hide(_image);
            Hide(_frameGen);
            Hide(_fps);
            Hide(_rays);
            Hide(_extra);
            Hide(_windowMode);
            _filling = false;
            ShowEngineLog();
        }
        UpdatePipelinesButtonState();
        ApplyChrome(this);
        if (_current is not null)
            MarkSelection();
        _clock.Tick += (_, _) => PaintMeter();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.DrawImageUnscaled(_fondo, Point.Empty);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int composited = 0x02000000;
            var parameters = base.CreateParams;
            parameters.ExStyle |= composited;
            return parameters;
        }
    }

    async Task CheckForLauncherUpdateAsync(RoundButton button)
    {
        if (_job is not null)
        {
            Say("Esperá a que termine la descarga o la compilación.");
            return;
        }

        button.Enabled = false;
        try
        {
            var manager = LauncherUpdates.CreateManager();
            if (!manager.IsInstalled)
            {
                Say("Instalá el launcher con el instalador para activar las actualizaciones.");
                return;
            }

            Say("Buscando actualizaciones del launcher…");
            var update = await manager.CheckForUpdatesAsync();
            if (IsDisposed)
                return;
            if (update is null)
            {
                Say("El launcher está actualizado.");
                return;
            }

            var version = update.TargetFullRelease.Version;
            if (MessageBox.Show(this, $"La versión {version} está disponible. ¿Descargar y reiniciar el launcher?",
                "Actualizar launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
            {
                Say("Actualización pospuesta.");
                return;
            }

            Say($"Descargando la versión {version}…");
            await manager.DownloadUpdatesAsync(update);
            if (IsDisposed)
                return;
            if (_job is not null || _launchesInProgress > 0 || _runningGames > 0)
            {
                Say("Actualización descargada. Volvé a buscar actualizaciones cuando termine la tarea o se cierre el juego.");
                return;
            }

            manager.WaitExitThenApplyUpdates(update.TargetFullRelease);
            Close();
        }
        catch (Exception error)
        {
            if (!IsDisposed)
            {
                Tech(error.ToString());
                Say("No se pudo actualizar el launcher. Podés volver a intentarlo.");
            }
        }
        finally
        {
            if (!button.IsDisposed)
                button.Enabled = true;
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _fondo.Dispose();
        _boton.Dispose();
        base.OnFormClosed(e);
    }

    void ApplyChrome(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            if (control is FrostCard)
            {
                // Las cards se estilan en BuildCards; no pasar por StyleButton (Button).
            }
            else if (control is Button button)
                StyleButton(button);
            else if (control is Label label)
            {
                label.ForeColor = Color.White;
                label.BackColor = Color.Transparent;
            }
            else if (control is TextBox box)
            {
                box.BackColor = Color.FromArgb(18, 10, 32);
                box.ForeColor = Color.White;
                box.BorderStyle = BorderStyle.FixedSingle;
            }
            else if (control is FrostCombo frost)
            {
                frost.Wallpaper = _fondo;
                frost.Height = 28;
                frost.Margin = new Padding(0, 2, 8, 2);
            }
            else if (control is FrostBox frostBox)
                frostBox.Wallpaper = _fondo;
            else if (control is not ProgressBar and not ThemeBar and not FrostCard and not FrostCombo)
                control.BackColor = Color.Transparent;

            ApplyChrome(control);
        }
    }

    void StyleButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.UseVisualStyleBackColor = false;
        button.BackColor = Color.FromArgb(16, 8, 32);
        button.ForeColor = Color.White;
        button.Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold);
        button.FlatAppearance.BorderSize = 0;
        button.Height = 32;
        button.TextAlign = ContentAlignment.MiddleCenter;
        if (button is RoundButton round)
        {
            round.Face = _boton;
            round.Radius = 14;
        }
    }

    void MarkSelection()
    {
        foreach (var pair in _cards)
        {
            pair.Value.Chosen = _current is not null && pair.Key.Equals(_current.Id, StringComparison.OrdinalIgnoreCase);
            pair.Value.Invalidate();
        }
    }

    Control BuildGameRow()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(0, 2, 0, 0) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        grid.Controls.Add(new Label
        {
            Text = "Carpeta",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold),
            ForeColor = Color.White,
        }, 0, 0);
        _gamePath.Font = new Font("Segoe UI", 10f);
        grid.Controls.Add(_gamePath, 1, 0);
        var browse = MakeButton("Examinar", (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "Carpeta de GTA VI", UseDescriptionForTitle = true };
            if (Directory.Exists(_gamePath.Text))
                dialog.SelectedPath = _gamePath.Text;
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _gamePath.Text = dialog.SelectedPath;
                RefreshGame();
            }
        });
        browse.Dock = DockStyle.None;
        browse.AutoSize = true;
        browse.Anchor = AnchorStyles.None;
        browse.Margin = new Padding(4, 0, 4, 0);
        var detect = MakeButton("Detectar", (_, _) =>
        {
            var found = GameScan.DetectFolder();
            if (found is null)
            {
                Say("No encontré el juego en Games ni en Downloads.");
                Tech("Detección: no apareció el ejecutable del juego.");
                return;
            }

            _gamePath.Text = found;
            RefreshGame();
        });
        detect.Dock = DockStyle.None;
        detect.AutoSize = true;
        detect.Anchor = AnchorStyles.None;
        detect.Margin = new Padding(0);
        grid.Controls.Add(browse, 2, 0);
        grid.Controls.Add(detect, 3, 0);
        return grid;
    }

    Control BuildCards()
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Padding = new Padding(0, 6, 0, 0),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (var i = 0; i < _config.Engines.Count; i++)
        {
            var engine = _config.Engines[i];
            var card = new FrostCard
            {
                Text = CardText(engine),
                Wallpaper = _fondo,
                Dock = DockStyle.Fill,
                Height = 44,
                Margin = new Padding(0, 0, i % 2 == 0 ? 8 : 0, 8),
                Cursor = Cursors.Hand,
            };
            card.Click += async (_, _) => await UseEngineAsync(engine);
            _cards[engine.Id] = card;
            grid.Controls.Add(card, i % 2, i / 2);
        }

        return grid;
    }

    Control BuildActions()
    {
        // Combos viven aparcados; se muestran solo en el popup Configuración.
        foreach (var box in new FrostCombo[] { _console, _image, _frameGen, _fps, _rays, _extra, _windowMode })
        {
            box.SelectedIndexChanged += (_, _) => StoreOptions();
            _configPark.Controls.Add(box);
        }

        Controls.Add(_configPark);

        // Fila fija: Configuración + Compilación manual (popup) + Lanzar.
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = false,
        };
        _actionsPanel = panel;
        panel.Controls.Add(MakeButton("Configuración", (_, _) => OpenConfigPopup()));
        panel.Controls.Add(MakeButton("Conseguir DLSS", async (_, _) => await EnsureDlssAsync()));
        _manualCompileButton = MakeButton("Compilación manual", (_, _) => OpenManualCompilePopup());
        panel.Controls.Add(_manualCompileButton);
        _cancelButton = MakeButton("Cancelar", (_, _) => CancelCompile());
        panel.Controls.Add(_cancelButton);
        _playButton = MakeButton("Lanzar", async (_, _) => await PlayAsync());
        panel.Controls.Add(_playButton);
        UpdateActionButtons();
        _compare.AutoSize = false;
        _compare.Dock = DockStyle.Top;
        _compare.Height = 18;
        _compare.AutoEllipsis = true;
        _compare.Margin = new Padding(0, 2, 0, 0);
        var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
        stack.Controls.Add(panel, 0, 0);
        stack.Controls.Add(_compare, 0, 1);
        return stack;
    }

    void OpenConfigPopup()
    {
        if (_current is null)
        {
            Say("Elegí un motor.");
            return;
        }

        if (_configPopup is not null)
        {
            _configPopup.Activate();
            return;
        }

        ShowEngineOptions(_current);
        foreach (var box in new FrostCombo[] { _console, _image, _frameGen, _fps, _rays, _extra, _windowMode })
            box.Wallpaper = _fondo;

        var host = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(14, 14, 14, 8),
            BackColor = Color.FromArgb(28, 14, 36),
        };
        foreach (Control child in _configPark.Controls.Cast<Control>().ToArray())
            host.Controls.Add(child);

        var ok = MakeButton("OK", (_, _) =>
        {
            StoreOptions();
            Persist();
            _configPopup?.Close();
        });
        ok.Width = 100;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(14, 6, 14, 10),
            BackColor = Color.FromArgb(28, 14, 36),
        };
        buttons.Controls.Add(ok);

        var popup = new Form
        {
            Text = "Configuración · " + _current.Name,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            ShowInTaskbar = false,
            MinimizeBox = false,
            MaximizeBox = false,
            BackColor = Color.FromArgb(28, 14, 36),
            ForeColor = Color.White,
            ClientSize = new Size(560, 190),
            AcceptButton = ok,
        };
        popup.Controls.Add(host);
        popup.Controls.Add(buttons);
        popup.FormClosed += (_, _) =>
        {
            foreach (Control child in host.Controls.Cast<Control>().ToArray())
                _configPark.Controls.Add(child);
            _configPopup = null;
        };
        _configPopup = popup;
        popup.Show(this);
        // Por si el SO ignora CenterScreen al primer Show.
        popup.Location = new Point(
            Math.Max(0, Left + (Width - popup.Width) / 2),
            Math.Max(0, Top + (Height - popup.Height) / 2));
    }

    void OpenManualCompilePopup()
    {
        if (_current is null)
        {
            Say("Elegí un motor.");
            return;
        }

        if (_job is not null)
        {
            Say("Esperá a que termine la descarga o la compilación.");
            return;
        }

        if (_manualCompilePopup is not null)
        {
            _manualCompilePopup.Activate();
            return;
        }

        var kind = EngineOptions.Kind(_current);
        var darner = kind == EngineKind.Darner;
        var pipelinesOk = !darner && PipelinesButtonEnabled(_current);

        var host = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16, 16, 16, 8),
            BackColor = Color.FromArgb(28, 14, 36),
        };
        var hint = new Label
        {
            Text = darner
                ? "Darner usa un solo preload (shaders + pipelines)."
                : "Compilación manual · " + _current.Name,
            AutoSize = true,
            ForeColor = Color.FromArgb(220, 210, 230),
            Margin = new Padding(0, 0, 0, 12),
            MaximumSize = new Size(360, 0),
        };
        host.Controls.Add(hint);

        void ClosePopup()
        {
            _manualCompilePopup?.Close();
        }

        if (darner)
        {
            var all = MakeButton("Compilar todo", async (_, _) =>
            {
                ClosePopup();
                await CompileAsync("Todo", ["shaders", _gamePath.Text.Trim()]);
            });
            all.Width = 200;
            host.Controls.Add(all);
        }
        else
        {
            var shaders = MakeButton("Compilar shaders", async (_, _) =>
            {
                ClosePopup();
                await CompileAsync("Shaders", ["shaders", _gamePath.Text.Trim()]);
            });
            shaders.Width = 200;
            host.Controls.Add(shaders);

            var pipelines = MakeButton("Compilar pipelines", async (_, _) =>
            {
                ClosePopup();
                await CompileAsync("Pipelines", ["pipelines"]);
            });
            pipelines.Width = 200;
            pipelines.Enabled = pipelinesOk;
            if (!pipelinesOk)
                pipelines.Text = "Compilar pipelines (sin book)";
            host.Controls.Add(pipelines);
        }

        var cancel = MakeButton("Cerrar", (_, _) => ClosePopup());
        cancel.Width = 120;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(14, 6, 14, 10),
            BackColor = Color.FromArgb(28, 14, 36),
        };
        buttons.Controls.Add(cancel);

        var popup = new Form
        {
            Text = "Compilación manual · " + _current.Name,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            ShowInTaskbar = false,
            MinimizeBox = false,
            MaximizeBox = false,
            BackColor = Color.FromArgb(28, 14, 36),
            ForeColor = Color.White,
            ClientSize = new Size(400, darner ? 150 : 190),
        };
        popup.Controls.Add(host);
        popup.Controls.Add(buttons);
        popup.FormClosed += (_, _) => _manualCompilePopup = null;
        _manualCompilePopup = popup;
        popup.Show(this);
        popup.Location = new Point(
            Math.Max(0, Left + (Width - popup.Width) / 2),
            Math.Max(0, Top + (Height - popup.Height) / 2));
    }

    Control BuildBottom()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = Padding.Empty,
            Margin = Padding.Empty,
        };
        // Como la captura: barra larga fija a la izquierda + texto a la derecha (ancho fijo → la barra no se mueve).
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var meterRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        meterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        // Reserva fija para frases largas ("75% · 19.500 / 25.889 · quedan …"); la barra no cambia de largo.
        meterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 420));
        meterRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        _progress.Dock = DockStyle.Fill;
        _progress.Margin = new Padding(0, 8, 14, 8);
        _progress.MinimumSize = new Size(200, 16);
        _meter.AutoSize = false;
        _meter.AutoEllipsis = false;
        _meter.Dock = DockStyle.Fill;
        _meter.Margin = Padding.Empty;
        _meter.Padding = Padding.Empty;
        _meter.TextAlign = ContentAlignment.MiddleLeft;
        _meter.Font = new Font("Segoe UI Semibold", 12f, FontStyle.Bold);
        meterRow.Controls.Add(_progress, 0, 0);
        meterRow.Controls.Add(_meter, 1, 0);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = Padding.Empty,
            Margin = Padding.Empty,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 540));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _specs.Wallpaper = _fondo;
        _log.Wallpaper = _fondo;
        grid.Controls.Add(_specs, 0, 0);
        grid.Controls.Add(_log, 1, 0);

        root.Controls.Add(meterRow, 0, 0);
        root.Controls.Add(grid, 0, 1);
        return root;
    }

    static RoundButton MakeButton(string text, EventHandler onClick)
    {
        var button = new RoundButton { Text = text, AutoSize = true, Margin = new Padding(0, 2, 8, 2), Padding = new Padding(12, 4, 12, 4) };
        button.Click += onClick;
        return button;
    }

    string CardText(EngineEntry engine)
    {
        if (!EngineInstaller.IsInstalled(engine))
            return engine.Name + "\n(descarga pendiente)";
        var inUse = _current is not null && _current.Id.Equals(engine.Id, StringComparison.OrdinalIgnoreCase);
        return engine.Name + "\n" + (inUse ? "En uso" : "Motor libre");
    }

    void RefreshCards()
    {
        foreach (var engine in _config.Engines)
        {
            if (_cards.TryGetValue(engine.Id, out var card))
                card.Text = CardText(engine);
        }
    }

    static string? InstalledVersion(EngineEntry engine)
    {
        if (!EngineInstaller.IsInstalled(engine))
            return null;
        try
        {
            var exe = GameLaunch.FindEngineExe(engine);
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
            return string.IsNullOrWhiteSpace(info.FileVersion) ? null : info.FileVersion;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    void SelectEngine(EngineEntry engine)
    {
        _current = engine;
        foreach (var pair in _cards)
            pair.Value.Text = CardText(_config.Engines.First(item => item.Id.Equals(pair.Key, StringComparison.OrdinalIgnoreCase)));
        MarkSelection();

        _config.SelectedEngineId = engine.Id;
        RefreshCards();
        ShowEngineOptions(engine);
        UpdateActionButtons();
        ShowEngineLog();
        var fit = Compatibility(engine);
        _compare.Text = engine.Name + ". " + engine.Notes + " " + fit;
    }

    string Compatibility(EngineEntry engine)
    {
        var name = engine.Name + " " + engine.Id;
        var wantsNvidia = name.Contains("nvidia", StringComparison.OrdinalIgnoreCase);
        var wantsAmd = name.Contains("amd", StringComparison.OrdinalIgnoreCase);
        if (wantsNvidia && _hardware.GpuVendor == "amd")
            return "Este motor está armado para NVIDIA y la GPU detectada es AMD.";
        if (wantsAmd && _hardware.GpuVendor == "nvidia")
            return "Este motor está armado para AMD y la GPU detectada es NVIDIA.";
        return "";
    }

    void RefreshGame()
    {
        var report = GameScan.Inspect(_gamePath.Text.Trim());
        if (!Directory.Exists(report.Folder))
        {
            _gameState.Text = "GTA VI: falta elegir la carpeta.";
            return;
        }

        var missing = report.Files.Where(file => !file.Present).Select(file => file.Name).ToList();
        _gameState.Text = report.Executable is null
            ? "GTA VI: la carpeta no tiene el ejecutable."
            : "GTA VI: " + Path.GetFileName(report.Executable)
              + (missing.Count == 0 ? ". Archivos principales presentes." : ". Faltan " + string.Join(", ", missing) + ".");
    }

    void Persist()
    {
        StoreOptions();
        _config.GamePath = _gamePath.Text.Trim();
        _config.SelectedEngineId = _current?.Id ?? _config.SelectedEngineId;
        ConfigStore.Save(_config);
    }

    async Task UseEngineAsync(EngineEntry engine)
    {
        if (!EngineInstaller.IsInstalled(engine))
        {
            await DownloadAsync(engine);
            if (!EngineInstaller.IsInstalled(engine))
            {
                RefreshCards();
                return;
            }
        }

        SelectEngine(engine);
        Persist();
        Say(engine.Name + " en uso.");
    }

    async Task DownloadAsync(EngineEntry engine)
    {
        if (!BeginJob())
            return;
        try
        {
            Say("Descargando " + engine.Name + ".");
            var progress = new Progress<DownloadProgress>(value =>
            {
                if (value.Total is > 0)
                {
                    var percent = (int)Math.Clamp(value.Received * 100 / value.Total.Value, 0, 100);
                    _progress.Marquee = false;
                    _progress.Value = percent;
                    _meter.Text = percent + "% · " + FormatBytes(value.Received) + " / " + FormatBytes(value.Total.Value);
                }
                else
                {
                    _progress.Marquee = true;
                    _meter.Text = FormatBytes(value.Received);
                }
            });
            var folder = await EngineInstaller.DownloadAsync(engine, progress, _job!.Token);
            _progress.Value = 100;
            _meter.Text = "100%";
            Say(engine.Name + " descargado.");
            Tech(engine.Name + " en " + folder);
            Tech("Ejecutable: " + GameLaunch.FindEngineExe(engine));
            var seedCache = GameLaunch.CacheFor(engine, _config.CachePath);
            var seeded = GameLaunch.SeedPipelineBook(
                engine, seedCache, folder, new Progress<string>(line => Tech(line)));
            if (seeded > 0)
                Tech("Pipelines del CDN inyectadas en " + Path.Combine(seedCache, "pipelines"));
        }
        catch (OperationCanceledException)
        {
            Say("Descarga cancelada.");
        }
        catch (Exception ex)
        {
            Say("No se pudo descargar " + engine.Name + ".");
            Tech(ex.ToString());
        }
        finally
        {
            EndJob();
        }
    }

    async Task CompileAsync(string title, IReadOnlyList<string> arguments)
    {
        if (_current is null)
            return;
        if (title == "Pipelines" && !PipelinesButtonEnabled(_current))
        {
            var kind = EngineOptions.Kind(_current);
            Say(kind == EngineKind.Victory
                ? "En Victory, pipelines se habilita después del primer arranque del juego."
                : "En JAXE, pipelines se habilita cuando hay book (jugá una vez con este motor).");
            return;
        }

        Persist();
        if (!Directory.Exists(_config.GamePath))
        {
            Say("Elegí la carpeta de GTA VI.");
            return;
        }

        var cache = GameLaunch.CacheFor(_current, _config.CachePath);
        if (title == "Shaders" && GameLaunch.ShadersReady(_current, cache))
        {
            _progress.Marquee = false;
            _progress.Value = 100;
            _meter.Text = "100%";
            Say("Shaders ya listos. No se vuelven a traducir.");
            Tech("Stamp de shaders OK · caché " + cache);
            return;
        }

        if (title == "Pipelines" && GameLaunch.PipelinesReady(_current, cache))
        {
            _progress.Marquee = false;
            _progress.Value = 100;
            _meter.Text = "100%";
            Say("Pipelines ya calentadas. No se vuelven a compilar.");
            Tech("Stamp de pipelines OK · caché " + cache);
            return;
        }

        if (title == "Todo" && GameLaunch.DarnerReady(_current, cache))
        {
            _progress.Marquee = false;
            _progress.Value = 100;
            _meter.Text = "100%";
            Say("Darner ya precompilado. No se vuelve a correr preload.");
            Tech("Stamp Darner OK · caché " + cache);
            return;
        }

        if (!BeginJob())
            return;
        System.Windows.Forms.Timer? diskWatch = null;
        try
        {
            BeginMeter(title, cache);
            Say(CompileStartMessage(title));
            Tech(title + " · caché " + cache);
            var kind = EngineOptions.Kind(_current);
            if (kind is EngineKind.JaxeNvidia or EngineKind.JaxeAmd or EngineKind.Darner)
            {
                var startFiles = GameLaunch.CountShaderCacheFiles(cache);
                _shaderBaseline = startFiles;
                Tech("Shaders en caché al empezar: " + startFiles);
                diskWatch = new System.Windows.Forms.Timer { Interval = 750 };
                diskWatch.Tick += async (_, _) =>
                {
                    if (_job is null || _meterPhase != "shaders" || _shaderCountBusy)
                        return;
                    _shaderCountBusy = true;
                    try
                    {
                        // Fuera del UI: enumerar miles de shaders en el hilo de la barra la congela.
                        var files = await Task.Run(() => GameLaunch.CountShaderCacheFiles(cache));
                        if (_job is null || _meterPhase != "shaders")
                            return;
                        _shadersSeen = Math.Max(_shadersSeen, files);
                        var gained = Math.Max(0, files - startFiles);
                        if (gained <= 0)
                        {
                            _meterStage = files > 0
                                ? "Shaders en caché (" + Count(files) + ") · preparando…"
                                : "Compilando shaders… Puede tardar varios minutos";
                            PaintMeter();
                            return;
                        }

                        _done = gained;
                        EnsureShaderMeterTotal(cache, gained);
                        _meterStage = "Traduciendo shaders… Puede tardar varios minutos";
                        PaintMeter();
                    }
                    finally
                    {
                        _shaderCountBusy = false;
                    }
                };
                diskWatch.Start();
            }

            var progress = new Progress<string>(OnEngineLine);
            await GameLaunch.RunToolAsync(_current, _config.GamePath, cache, arguments, progress, _job!.Token);
            if (title == "Shaders")
                GameLaunch.MarkShadersReady(_current, cache);
            if (title == "Pipelines")
                GameLaunch.MarkPipelinesReady(_current, cache);
            if (title == "Todo" && kind == EngineKind.Darner)
                GameLaunch.MarkDarnerReady(_current, cache);
            if (kind is EngineKind.JaxeNvidia or EngineKind.JaxeAmd or EngineKind.Darner)
            {
                var endFiles = GameLaunch.CountShaderCacheFiles(cache);
                _shadersSeen = Math.Max(_shadersSeen, endFiles);
                Tech("Shaders en caché al terminar: " + endFiles);
            }

            FinishCompileMeter(title);
        }
        catch (OperationCanceledException)
        {
            if (_current is not null)
                GameLaunch.StopCompileProcesses(_current);
            Say(CompileCancelMessage(title));
        }
        catch (Exception ex)
        {
            Say(CompileFailMessage(title));
            Tech(ex.ToString());
        }
        finally
        {
            diskWatch?.Stop();
            diskWatch?.Dispose();
            if (_current is not null)
                GameLaunch.StopCompileProcesses(_current);
            EndJob();
        }
    }

    void CancelCompile()
    {
        if (_job is null || _current is null)
            return;
        try
        {
            _job.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        // Cada motor: mata su exe de compile (jaxe/victory/darner), no el juego.
        GameLaunch.StopCompileProcesses(_current);
        Tech("Cancelar · " + _current.Name + " (" + EngineOptions.Kind(_current) + ")");
    }

    void ShowEngineOptions(EngineEntry engine)
    {
        _filling = true;
        var kind = EngineOptions.Kind(engine);
        Fill(_console, ["Series S", "Series X"], engine.Console == "series-x" ? 1 : 0);
        switch (kind)
        {
            case EngineKind.JaxeNvidia:
                Fill(_image, ["DLSS 720", "DLSS 0.7", "DLAA"], engine.Image switch { "dlss07" => 1, "dlaa" => 2, _ => 0 });
                Fill(_frameGen, ["Frame gen", "Sin frame gen"], engine.FrameGen ? 0 : 1);
                Fill(_fps, ["30 fps", "40 fps", "60 fps", "120 fps"], engine.Fps switch { "30" => 0, "60" => 2, "120" => 3, _ => 1 });
                Fill(_rays, ["Sin ray tracing", "RT software", "RT hardware"], engine.Rays switch { "software" => 1, "hardware" => 2, _ => 0 });
                Fill(_extra, ["Reflex", "Sin Reflex"], engine.Reflex ? 0 : 1);
                Fill(_windowMode, ["Pantalla completa", "Ventana"], engine.Borderless ? 0 : 1);
                break;
            case EngineKind.JaxeAmd:
                Hide(_image);
                Hide(_frameGen);
                Fill(_fps, ["30 fps", "40 fps", "60 fps", "120 fps"], engine.Fps switch { "30" => 0, "60" => 2, "120" => 3, _ => 1 });
                Fill(_rays, ["Sin ray tracing", "RT software", "RT hardware"], engine.Rays switch { "software" => 1, "hardware" => 2, _ => 0 });
                Hide(_extra);
                Fill(_windowMode, ["Pantalla completa", "Ventana"], engine.Borderless ? 0 : 1);
                break;
            case EngineKind.Victory:
                Fill(_image, ["Nativo", "DLSS"], engine.Image == "dlss" ? 1 : 0);
                Hide(_frameGen);
                Fill(_fps, ["30 fps", "60 fps", "120 fps", "Sin tope"], engine.Fps switch { "60" => 1, "120" => 2, "uncapped" => 3, _ => 0 });
                Fill(_rays, ["Sin ray tracing", "Ray tracing"], engine.Rays == "off" ? 0 : 1);
                Fill(_extra, ["Panel F3", "Sin panel"], engine.Panel ? 0 : 1);
                Hide(_windowMode);
                break;
            case EngineKind.Darner:
                Fill(_image, ["DLSS Perf", "DLSS Quality", "DLSS Balanced", "DLAA", "Sin DLSS"],
                    engine.Image.Trim().ToLowerInvariant() switch
                    {
                        "quality" => 1,
                        "balanced" => 2,
                        "dlaa" => 3,
                        "off" or "native" => 4,
                        _ => 0,
                    });
                Hide(_frameGen);
                Fill(_fps, ["Sin tope", "30 fps", "60 fps", "120 fps"], engine.Fps switch { "30" => 1, "60" => 2, "120" => 3, _ => 0 });
                Hide(_rays);
                Hide(_extra);
                Hide(_windowMode);
                break;
            default:
                Hide(_image);
                Hide(_frameGen);
                Hide(_fps);
                Hide(_rays);
                Hide(_extra);
                Hide(_windowMode);
                break;
        }

        _filling = false;
    }

    static void Fill(FrostCombo box, string[] items, int index)
    {
        box.Visible = true;
        box.SetItems(items, index);
    }

    static void Hide(FrostCombo box)
    {
        box.Visible = false;
        box.ClearItems();
    }

    void StoreOptions()
    {
        if (_filling || _current is null || _console.SelectedIndex < 0)
            return;
        _current.OptionsSaved = true;
        _current.Console = _console.SelectedIndex == 1 ? "series-x" : "series-s";
        switch (EngineOptions.Kind(_current))
        {
            case EngineKind.JaxeNvidia:
                _current.Image = _image.SelectedIndex switch { 1 => "dlss07", 2 => "dlaa", _ => "dlss720" };
                _current.FrameGen = _frameGen.SelectedIndex == 0;
                _current.Fps = _fps.SelectedIndex switch { 0 => "30", 2 => "60", 3 => "120", _ => "40" };
                _current.Rays = _rays.SelectedIndex switch { 1 => "software", 2 => "hardware", _ => "off" };
                _current.Reflex = _extra.SelectedIndex == 0;
                _current.Borderless = _windowMode.SelectedIndex == 0;
                break;
            case EngineKind.JaxeAmd:
                _current.Fps = _fps.SelectedIndex switch { 0 => "30", 2 => "60", 3 => "120", _ => "40" };
                _current.Rays = _rays.SelectedIndex switch { 1 => "software", 2 => "hardware", _ => "off" };
                _current.Borderless = _windowMode.SelectedIndex == 0;
                break;
            case EngineKind.Victory:
                _current.Image = _image.SelectedIndex == 1 ? "dlss" : "native";
                _current.Fps = _fps.SelectedIndex switch { 1 => "60", 2 => "120", 3 => "uncapped", _ => "30" };
                _current.Rays = _rays.SelectedIndex == 1 ? "software" : "off";
                _current.Panel = _extra.SelectedIndex == 0;
                break;
            case EngineKind.Darner:
                _current.Image = _image.SelectedIndex switch
                {
                    1 => "quality",
                    2 => "balanced",
                    3 => "dlaa",
                    4 => "off",
                    _ => "performance",
                };
                _current.FrameGen = false;
                _current.Fps = _fps.SelectedIndex switch { 1 => "30", 2 => "60", 3 => "120", _ => "uncapped" };
                break;
        }

        UpdatePipelinesButtonState();
    }

    async Task EnsureDlssAsync()
    {
        if (_job is not null)
        {
            Say("Esperá a que termine la descarga o la compilación.");
            return;
        }

        if (!BeginJob())
            return;
        try
        {
            Say(GameLaunch.NvidiaSdkReady()
                ? "DLSS ya está. Verificando…"
                : "Coniguiendo archivos DLSS/Streamline…");
            await Task.Run(() => GameLaunch.EnsureNvidiaSdk(new Progress<string>(line =>
            {
                BeginInvoke(() => Tech(line));
            })));
            Say("DLSS listo. En Configuración elegí el modo y lanzá el motor.");
            Tech("Streamline: " + GameLaunch.StreamlineBin());
        }
        catch (Exception ex)
        {
            Say("No se pudieron conseguir los archivos DLSS.");
            Tech(ex.ToString());
        }
        finally
        {
            EndJob();
        }
    }

    async Task PlayAsync()
    {
        _launchesInProgress++;
        try
        {
            Persist();
            if (_current is null)
                return;
            if (_job is not null)
            {
                Say("Esperá a que termine la descarga o la compilación.");
                return;
            }
            if (!Directory.Exists(_config.GamePath))
                throw new InvalidOperationException("Elegí la carpeta de GTA VI.");

            var warn = MessageBox.Show(
                this,
                "Se compilarán los shaders y los pipelines. Puede tardar bastante…\n\n¿Continuar?",
                "Lanzar · " + _current.Name,
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Information);
            if (warn != DialogResult.OK)
                return;

            var cache = GameLaunch.CacheFor(_current, _config.CachePath);
            var tight = GameLaunch.LowMemoryWarning();
            if (tight != null)
                Say(tight);

            var kind = EngineOptions.Kind(_current);
            if (GameLaunch.WantsNvidiaDlss(_current) && !GameLaunch.NvidiaSdkReady())
            {
                Say("Faltan archivos DLSS. Conseguiéndolos…");
                try
                {
                    await Task.Run(() => GameLaunch.EnsureNvidiaSdk(new Progress<string>(line => Tech(line))));
                }
                catch (Exception ex)
                {
                    Tech(ex.ToString());
                    Say("No pude bajar DLSS. El juego puede abrir sin upscale NVIDIA.");
                }
            }

            if (kind is EngineKind.JaxeNvidia or EngineKind.JaxeAmd or EngineKind.Victory)
            {
                GameLaunch.SeedPipelineBook(
                    _current, cache, null, new Progress<string>(line => Tech(line)));
            }

            if (kind is EngineKind.JaxeNvidia or EngineKind.JaxeAmd)
            {
                // JAXE: shaders + warm del book (barra/logs), después play-nvidia -NoPrecompile.
                Say("Precompilando antes de abrir…");
                await CompileAsync("Shaders", ["shaders", _config.GamePath]);
                if (GameLaunch.HasPipelineBook(cache))
                    await CompileAsync("Pipelines", ["pipelines"]);
            }
            else if (kind == EngineKind.Victory)
            {
                // Victory: shaders si hace falta; warm completo del book (no --used).
                Say("Preparando Victory…");
                await CompileAsync("Shaders", ["shaders", _config.GamePath]);
                if (PipelinesButtonEnabled(_current))
                    await CompileAsync("Pipelines", ["pipelines"]);
            }
            else if (kind == EngineKind.Darner)
            {
                // Preset auto sin Y/n; preload con barra; play sin consola interactiva.
                Say("Preparando Darner…");
                try
                {
                    await Task.Run(() => GameLaunch.EnsureDarnerBaseSettings(
                        new Progress<string>(line => Tech(line))));
                }
                catch (Exception ex)
                {
                    Tech(ex.ToString());
                    Say("No pude aplicar el preset automático de Darner. Sigo igual.");
                }
                await CompileAsync("Todo", ["shaders", _config.GamePath]);
            }

            Say("Abriendo el juego…");
            Tech("Lanzando " + _current.Name + ": " + EngineOptions.Describe(_current) + ".");
            var process = GameLaunch.Start(_current, _config.GamePath, cache);
            var name = _current.Name;
            var engineId = _current.Id;
            if (kind == EngineKind.Victory)
            {
                MarkVictoryFirstRun(_current);
                UpdatePipelinesButtonState();
            }
            if (process.StartInfo.RedirectStandardOutput)
            {
                GameLaunch.Watch(process, new Progress<string>(line =>
                {
                    var text = line.TrimStart('\r');
                    if (text.Length > 0)
                        Tech(text);
                }));
            }

            _runningGames++;
            process.Exited += (_, _) => BeginInvoke(() =>
            {
                _runningGames--;
                UpdatePipelinesButtonState();
                var code = process.ExitCode;
                Tech(name + " terminó con código " + code + " (0x" + unchecked((uint)code).ToString("X8") + ").");
                SayFor(engineId, code == 0
                    ? "El juego se cerró."
                    : "El juego se cerró solo. El detalle está en el log técnico.");
                process.Dispose();
            });
            process.EnableRaisingEvents = true;
            Say("Juego abierto.");
            Tech("pid " + process.Id + " · caché " + cache);
        }
        catch (Exception ex)
        {
            Say("No se pudo abrir el juego.");
            Tech(ex.ToString());
        }
        finally
        {
            _launchesInProgress--;
        }
    }

    bool BeginJob()
    {
        if (_job is not null)
        {
            Say("Ya hay un trabajo en curso.");
            return false;
        }

        _job = new CancellationTokenSource();
        _progress.Value = 0;
        UpdateActionButtons();
        return true;
    }

    void EndJob()
    {
        _clock.Stop();
        _job?.Dispose();
        _job = null;
        _progress.Marquee = false;
        if (string.IsNullOrWhiteSpace(_meter.Text))
            _meter.Text = "En espera";
        UpdateActionButtons();
    }

    async Task LoadSpecsAsync()
    {
        var dpi = DeviceDpi;
        var report = await Task.Run(() => HardwareInfo.Detect(dpi));
        _hardware = report;
        _specs.BodyText = report.Text();
        if (_current is not null)
            _compare.Text = Compatibility(_current);
    }

    void ToggleTech(TableLayoutPanel root)
    {
        var show = !_tech.Visible;
        _tech.Visible = show;
        root.RowStyles[4] = new RowStyle(SizeType.Percent, show ? 55 : 100);
        root.RowStyles[5] = new RowStyle(show ? SizeType.Percent : SizeType.Absolute, show ? 45 : 0);
    }

    void BeginMeter(string kind, string cache)
    {
        _jobKind = kind;
        _jobStart = Environment.TickCount64;
        _done = 0;
        _etaDone = 0;
        _etaLeft = 0;
        _shadersSeen = 0;
        _shaderBaseline = 0;
        _pipelinesKnown = -1;
        _pipelinesToMake = -1;
        _pipelinesMade = -1;
        _sawPipelinePhase = false;
        // Totales de corridas anteriores solo como pista; el progreso es de ESTA corrida.
        _knownTotal = null;
        _shaderCountBusy = false;
        _shaderBaseline = GameLaunch.CountShaderCacheFiles(cache);
        _progress.Value = 0;
        _progress.Marquee = true;
        if (kind == "Pipelines")
            EnterMeterPhase("pipelines", "Calentando pipelines… Puede tardar varios minutos", cache, resetTotals: false);
        else
            EnterMeterPhase("shaders", "Comenzando compilación… Puede tardar varios minutos", cache, resetTotals: false);
        _clock.Start();
        PaintMeter();
    }

    void FinishCompileMeter(string title)
    {
        _progress.Marquee = false;
        var kind = _current is null ? EngineKind.Victory : EngineOptions.Kind(_current);
        var jaxeOrDarner = kind is EngineKind.JaxeNvidia or EngineKind.JaxeAmd or EngineKind.Darner;
        var cache = _current is null ? "" : GameLaunch.CacheFor(_current, _config.CachePath);
        var hasBook = jaxeOrDarner && GameLaunch.HasPipelineBook(cache);

        if ((title is "Todo" or "Pipelines") && jaxeOrDarner)
        {
            // jaxe.exe warm: sin book → "0 pipelines known, 0 to make". No inventa pipelines.
            if (!hasBook)
            {
                if (title == "Todo" && _shadersSeen > 0)
                {
                    _progress.Value = 100;
                    _meter.Text = "Shaders OK · 0 pipelines (sin book)";
                    Say("Shaders listos (" + Count(_shadersSeen) + "). Pipelines: 0. Jugá una vez con este motor y después Compilar pipelines.");
                    return;
                }

                _progress.Value = 0;
                _meter.Text = "Sin pipelines para calentar";
                Say("No hay book de pipelines (known-pipelines.bin). Jugá una vez con este motor y después Compilar pipelines.");
                return;
            }

            if (_pipelinesToMake == 0 || _pipelinesKnown == 0)
            {
                _progress.Value = 100;
                _meter.Text = _shadersSeen > 0 ? "Shaders OK · pipelines al día" : "Pipelines al día";
                Say(title == "Todo" && _shadersSeen > 0
                    ? "Shaders listos (" + Count(_shadersSeen) + "). Pipelines del book: nada pendiente."
                    : "Pipelines del book: nada pendiente.");
                return;
            }

            // Darner: "N made in" es el warm real; la librería (~4k) es un subconjunto, no incompleto.
            var made = _pipelinesMade > 0 ? _pipelinesMade : _done;
            var target = _pipelinesToMake > 0 ? _pipelinesToMake : _pipelinesKnown;
            if (target > 0 && made > 0 && made < target && _pipelinesMade < 0)
            {
                _progress.Value = Math.Clamp((int)Math.Round(made * 100.0 / target), 1, 99);
                _meter.Text = _progress.Value + "% · pipelines incompletas";
                Say("Compilación terminó, pero no se calentaron todas las pipelines (" +
                    Count(made) + " / " + Count(target) + ").");
                return;
            }

            if (_pipelinesMade > 0)
            {
                _progress.Value = 100;
                _meter.Text = "100%";
                Say(title == "Todo" && _shadersSeen > 0
                    ? "Shaders listos (" + Count(_shadersSeen) + "). Pipelines calentadas (" + Count(_pipelinesMade) + ")."
                    : "Pipelines calentadas (" + Count(_pipelinesMade) + ").");
                return;
            }
        }

        if (title == "Todo" && _shadersSeen <= 0)
        {
            _progress.Value = 0;
            _meter.Text = "Sin progreso real";
            Say("No se vieron shaders compilados. No marco esto como listo.");
            return;
        }

        _progress.Value = 100;
        _meter.Text = "100%";
        if (title == "Todo" && _shadersSeen > 0 && _pipelinesToMake > 0)
            Say("Shaders listos (" + Count(_shadersSeen) + "). Pipelines calentadas (" + Count(_pipelinesToMake) + ").");
        else if (title == "Todo" && _shadersSeen > 0 && !_sawPipelinePhase)
            Say("Shaders listos (" + Count(_shadersSeen) + "). No hubo fase de pipelines en la salida del motor.");
        else
            Say(CompileDoneMessage(title));
    }

    void EnterMeterPhase(string phase, string stage, string cache, bool resetTotals)
    {
        var switched = !string.Equals(_meterPhase, phase, StringComparison.Ordinal);
        _meterPhase = phase;
        _meterStage = stage;
        if (resetTotals && switched)
        {
            _done = 0;
            _etaDone = 0;
            _etaLeft = 0;
            _jobStart = Environment.TickCount64;
            _knownTotal = ReadTotal(cache, phase == "pipelines" ? "Pipelines" : "Shaders");
            _progress.Value = 0;
            _progress.Marquee = true;
        }

        if (_job is not null && (_done <= 0 || _knownTotal is not > 0))
            _meter.Text = _meterStage;
    }

    static int? ReadTotal(string cache, string kind)
    {
        var shaderSide = kind is "Shaders" or "Todo";
        foreach (var folder in new[] { cache, Directory.GetParent(cache)?.FullName })
        {
            if (string.IsNullOrEmpty(folder))
                continue;
            var file = Path.Combine(folder, shaderSide ? "shader-total.txt" : "pipeline-total.txt");
            if (File.Exists(file) && int.TryParse(File.ReadAllText(file).Trim(), out var total) && total > 0)
                return total;
        }

        return null;
    }

    static void SaveTotal(string cache, string kind, int total)
    {
        Directory.CreateDirectory(cache);
        File.WriteAllText(Path.Combine(cache, kind == "Shaders" ? "shader-total.txt" : "pipeline-total.txt"), total.ToString());
    }

    void OnEngineLine(string raw)
    {
        var line = raw.TrimStart('\r').Trim();
        if (line.Length == 0)
            return;

        var progress = IsCompileProgress(line);
        if (!progress)
            Tech(line);

        if (_current is null || _job is null)
            return;

        var cache = GameLaunch.CacheFor(_current, _config.CachePath);
        NoteCompileFacts(line);
        UpdateMeterStageFromLine(line, cache);

        if (_meterPhase == "shaders" && _jobKind is "Shaders" or "Todo")
            NoteShaders(line, cache);
        if (_meterPhase == "pipelines" && _jobKind is "Pipelines" or "Todo")
            NotePipelines(line, cache);
    }

    void NoteCompileFacts(string line)
    {
        var shaders = System.Text.RegularExpressions.Regex.Match(line, @"(\d+) shaders in the cache");
        if (shaders.Success)
            _shadersSeen = Math.Max(_shadersSeen, int.Parse(shaders.Groups[1].Value));

        var known = System.Text.RegularExpressions.Regex.Match(line, @"(\d+) pipelines known");
        if (known.Success)
        {
            _sawPipelinePhase = true;
            _pipelinesKnown = int.Parse(known.Groups[1].Value);
        }

        var make = System.Text.RegularExpressions.Regex.Match(line, @"(\d+) to make");
        if (make.Success)
        {
            _sawPipelinePhase = true;
            _pipelinesToMake = int.Parse(make.Groups[1].Value);
        }
    }

    void UpdateMeterStageFromLine(string line, string cache)
    {
        if (_current is null)
            return;

        var kind = EngineOptions.Kind(_current);
        if (kind is EngineKind.JaxeNvidia or EngineKind.JaxeAmd)
        {
            if (line.Contains("Precompiling shaders", StringComparison.OrdinalIgnoreCase) ||
                System.Text.RegularExpressions.Regex.IsMatch(line, @"\d+ shaders in the cache"))
            {
                EnterMeterPhase("shaders", "Traduciendo shaders… Puede tardar varios minutos", cache, resetTotals: _jobKind == "Todo");
                return;
            }

            if ((line.Contains("Precompiling", StringComparison.OrdinalIgnoreCase) &&
                 line.Contains("pipeline", StringComparison.OrdinalIgnoreCase)) ||
                line.Contains("pipelines known", StringComparison.OrdinalIgnoreCase) ||
                System.Text.RegularExpressions.Regex.IsMatch(line, @"\d+ to make") ||
                System.Text.RegularExpressions.Regex.IsMatch(line, @"\d+ of \d+"))
            {
                if (_jobKind is "Todo" or "Pipelines")
                {
                    _sawPipelinePhase = true;
                    EnterMeterPhase("pipelines", "Calentando pipelines… Puede tardar varios minutos", cache, resetTotals: _jobKind == "Todo");
                }
                return;
            }
        }

        if (kind == EngineKind.Darner)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(line, @"\d+ shaders in the cache") ||
                (line.Contains("preload", StringComparison.OrdinalIgnoreCase) &&
                 line.Contains("shader", StringComparison.OrdinalIgnoreCase)))
            {
                EnterMeterPhase("shaders", "Traduciendo shaders… Puede tardar varios minutos", cache, resetTotals: _jobKind == "Todo");
                return;
            }

            if (line.Contains("pipelines known", StringComparison.OrdinalIgnoreCase) ||
                System.Text.RegularExpressions.Regex.IsMatch(line, @"\d+ to make") ||
                System.Text.RegularExpressions.Regex.IsMatch(line, @"\d+ of \d+") ||
                (line.Contains("warm", StringComparison.OrdinalIgnoreCase) &&
                 line.Contains("pipeline", StringComparison.OrdinalIgnoreCase)))
            {
                _sawPipelinePhase = true;
                EnterMeterPhase("pipelines", "Calentando pipelines… Puede tardar varios minutos", cache, resetTotals: _jobKind == "Todo");
            }
        }
    }

    static bool IsCompileProgress(string line) =>
        System.Text.RegularExpressions.Regex.IsMatch(line, @"\d+ shaders in the cache") ||
        System.Text.RegularExpressions.Regex.IsMatch(line, @"\d+ of \d+") ||
        System.Text.RegularExpressions.Regex.IsMatch(line, @"\d+ to make") ||
        System.Text.RegularExpressions.Regex.IsMatch(line, @"\d+ pipelines known");

    void NoteShaders(string line, string cache)
    {
        var doneMatch = System.Text.RegularExpressions.Regex.Match(line, @"(\d+) shaders in the cache");
        if (!doneMatch.Success)
            return;
        var absolute = int.Parse(doneMatch.Groups[1].Value);
        _shadersSeen = Math.Max(_shadersSeen, absolute);
        // Progreso de esta corrida = lo que creció la caché desde el baseline.
        var gained = Math.Max(0, absolute - _shaderBaseline);
        var bad = System.Text.RegularExpressions.Regex.Match(line, @"(\d+) do not translate");
        if (bad.Success)
        {
            var remainingBad = int.Parse(bad.Groups[1].Value);
            var total = Math.Max(gained + remainingBad, absolute);
            _knownTotal = total;
            SaveTotal(cache, "Shaders", absolute);
        }

        if (gained <= 0)
        {
            _meterStage = "Shaders en caché (" + Count(absolute) + ") · sin trabajo nuevo";
            PaintMeter();
            return;
        }

        _done = gained;
        EnsureShaderMeterTotal(cache, gained);
        _meterStage = "Traduciendo shaders… Puede tardar varios minutos";
        PaintMeter();
    }

    // % + ETA visibles. Total: el del motor si vino; si no, shader-total.txt; si no, piso 25000 y crece.
    void EnsureShaderMeterTotal(string cache, int gained)
    {
        if (gained <= 0)
            return;
        var saved = ReadTotal(cache, "Shaders");
        var floor = saved is > 0 ? saved.Value : 25000;
        var need = Math.Max(floor, gained + Math.Max(2000, gained / 5));
        if (_knownTotal is not > 0 || _knownTotal.Value < need)
            _knownTotal = need;
    }

    void NotePipelines(string line, string cache)
    {
        var make = System.Text.RegularExpressions.Regex.Match(line, @"(\d+) to make");
        if (make.Success)
        {
            var total = int.Parse(make.Groups[1].Value);
            if (total == 0)
            {
                _done = 1;
                _knownTotal = 1;
                _pipelinesMade = 0;
                _meterStage = "100% · no hay pipelines nuevas";
                PaintMeter();
                return;
            }

            _knownTotal = total;
            _pipelinesToMake = total;
            SaveTotal(cache, "Pipelines", total);
        }

        // Warm terminó: "67689 made in 1672 s" — no confundir con la fase library.
        var made = System.Text.RegularExpressions.Regex.Match(line, @"^(\d+) made in ");
        if (made.Success)
        {
            var n = int.Parse(made.Groups[1].Value);
            _pipelinesMade = n;
            _done = Math.Max(1, n);
            if (_knownTotal is not > 0 || _knownTotal.Value < n)
                _knownTotal = Math.Max(n, 1);
            _pipelinesToMake = Math.Max(_pipelinesToMake, n);
            PaintMeter();
            return;
        }

        // "N of M" del warm. Ignorar "N of M in the library" (subconjunto de carga).
        if (line.Contains("library", StringComparison.OrdinalIgnoreCase))
            return;

        var pair = System.Text.RegularExpressions.Regex.Match(line, @"(\d+) of (\d+)");
        if (pair.Success)
        {
            var done = int.Parse(pair.Groups[1].Value);
            var total = int.Parse(pair.Groups[2].Value);
            if (total <= 0)
                return;
            _knownTotal = total;
            _pipelinesToMake = total;
            SaveTotal(cache, "Pipelines", total);
            _done = done;
            PaintMeter();
            return;
        }

        if (_knownTotal is > 0 && make.Success)
            PaintMeter();
    }

    void PaintMeter()
    {
        if (_job is null)
            return;
        if (_done <= 0 || _knownTotal is not > 0)
        {
            _progress.Marquee = true;
            _meter.Text = _meterStage;
            return;
        }

        var percent = _done >= _knownTotal.Value
            ? 100
            : (int)Math.Clamp(Math.Round(_done * 100.0 / _knownTotal.Value), 0, 99);
        if (percent == 0)
            percent = 1;
        var now = Environment.TickCount64;
        if (_done != _etaDone)
        {
            var elapsed = Math.Max(1, (now - _jobStart) / 1000.0);
            var estimate = (_knownTotal.Value - _done) * elapsed / Math.Max(1, _done);
            // Suavizar ETA: evita 80% → quedan 0s y al 81% saltar a 4s.
            if (_etaLeft <= 0 || _etaDone <= 0)
                _etaLeft = estimate;
            else
            {
                var remainingNow = Math.Max(0, _etaLeft - (now - _etaAt) / 1000.0);
                _etaLeft = remainingNow * 0.7 + estimate * 0.3;
            }

            _etaAt = now;
            _etaDone = _done;
        }

        var left = Math.Max(0, _etaLeft - (now - _etaAt) / 1000.0);
        _progress.Marquee = false;
        _progress.Value = percent;
        var label = _meterPhase == "pipelines" ? "pipelines" : "shaders";
        _meter.Text = percent + "%  ·  " + Count(_done) + " / " + Count(_knownTotal.Value) + " " + label + "  ·  quedan " + Remaining(left);
    }

    static string Remaining(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        if (span.TotalHours >= 1)
            return (int)span.TotalHours + " h " + span.Minutes.ToString("00") + " min";
        if (span.TotalMinutes >= 1)
            return ((int)span.TotalMinutes).ToString("00") + " min " + span.Seconds.ToString("00") + " s";
        return ((int)span.TotalSeconds).ToString("00") + " s";
    }

    static string Count(int value) => value.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("es-AR"));

    bool VictoryPipelinesEnabled(EngineEntry engine)
    {
        if (EngineOptions.Kind(engine) != EngineKind.Victory)
            return true;

        var cache = GameLaunch.CacheFor(engine, _config.CachePath);
        var flag = Path.Combine(cache, "first-run.ok");
        if (File.Exists(flag))
            return true;

        var early = Path.Combine(cache, "pipelines", "early-pipelines.txt");
        return File.Exists(early) && new FileInfo(early).Length > 0;
    }

    void MarkVictoryFirstRun(EngineEntry engine)
    {
        try
        {
            var cache = GameLaunch.CacheFor(engine, _config.CachePath);
            Directory.CreateDirectory(cache);
            File.WriteAllText(Path.Combine(cache, "first-run.ok"), DateTime.UtcNow.ToString("O"));
        }
        catch (Exception ex)
        {
            Tech("No pude guardar la marca de primer arranque de Victory.");
            Tech(ex.ToString());
        }
    }

    void UpdateActionButtons()
    {
        var busy = _job is not null;
        var hasMotor = _current is not null;

        if (_manualCompileButton is not null)
        {
            _manualCompileButton.Visible = hasMotor;
            _manualCompileButton.Enabled = hasMotor && !busy;
        }
        if (_cancelButton is not null)
        {
            _cancelButton.Visible = hasMotor;
            _cancelButton.Enabled = busy;
        }
        if (_playButton is not null)
            _playButton.Enabled = !busy;

        _actionsPanel?.PerformLayout();
    }

    bool PipelinesButtonEnabled(EngineEntry engine)
    {
        var kind = EngineOptions.Kind(engine);
        if (kind == EngineKind.Victory)
            return VictoryPipelinesEnabled(engine);
        if (kind is EngineKind.JaxeNvidia or EngineKind.JaxeAmd)
            return GameLaunch.HasPipelineBook(GameLaunch.CacheFor(engine, _config.CachePath));
        return true;
    }

    void UpdatePipelinesButtonState() => UpdateActionButtons();

    static string CompileStartMessage(string title) => title switch
    {
        "Shaders" => "Compilando shaders…",
        "Pipelines" => "Compilando pipelines…",
        "Todo" => "Compilando shaders y pipelines…",
        _ => "Compilando…",
    };

    static string CompileDoneMessage(string title) => title switch
    {
        "Shaders" => "Shaders listos.",
        "Pipelines" => "Pipelines listas.",
        "Todo" => "Compilación lista.",
        _ => "Listo.",
    };

    static string CompileCancelMessage(string title) => title switch
    {
        "Todo" => "Compilación cancelada. Lo ya hecho queda guardado.",
        _ => title + " cancelado. Lo ya hecho queda guardado.",
    };

    static string CompileFailMessage(string title) => title switch
    {
        "Shaders" => "No se pudieron compilar los shaders. Detalle en el log técnico.",
        "Pipelines" => "No se pudieron compilar las pipelines. Detalle en el log técnico.",
        "Todo" => "No se pudo completar la compilación. Detalle en el log técnico.",
        _ => "Falló la compilación. Detalle en el log técnico.",
    };

    void ShowEngineLog()
    {
        if (_current is null)
        {
            _log.Title = "Registro";
            _log.BodyText = string.Join(Environment.NewLine, _homeLog);
            return;
        }

        _log.Title = "Registro · " + _current.Name;
        if (!_engineLogs.TryGetValue(_current.Id, out var lines))
        {
            lines = [];
            _engineLogs[_current.Id] = lines;
        }

        _log.BodyText = string.Join(Environment.NewLine, lines);
    }

    void Say(string message)
    {
        Tech(message);
        if (_current is null)
        {
            AppendUserLine(_homeLog, message, show: true);
            return;
        }

        SayFor(_current.Id, message);
    }

    void SayFor(string engineId, string message)
    {
        if (!_engineLogs.TryGetValue(engineId, out var lines))
        {
            lines = [];
            _engineLogs[engineId] = lines;
        }

        var show = _current is not null &&
                   _current.Id.Equals(engineId, StringComparison.OrdinalIgnoreCase);
        AppendUserLine(lines, message, show);
    }

    void AppendUserLine(List<string> lines, string message, bool show)
    {
        var line = DateTime.Now.ToString("HH:mm") + "  " + message;
        lines.Add(line);
        if (show)
            _log.AppendLine(line);
    }

    void Tech(string message, bool echo = true)
    {
        var line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;
        if (echo)
            _tech.AppendText(line + Environment.NewLine);
        try
        {
            File.AppendAllText(_logFile, line + Environment.NewLine);
        }
        catch (IOException)
        {
        }
    }

    static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return size.ToString("0.0") + " " + units[unit];
    }
}

sealed class ThemeBar : Control
{
    // Colores como en la captura de referencia (pista oscura + relleno cyan).
    static readonly Color Track = Color.FromArgb(255, 18, 10, 28);
    static readonly Color Fill = Color.FromArgb(255, 0, 229, 255);

    int _value;
    bool _marquee;
    int _phase;
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 30 };

    public ThemeBar()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Opaque,
            true);
        Height = 22;
        MinimumSize = new Size(120, 22);
        _anim.Tick += (_, _) =>
        {
            _phase = (_phase + 6) % Math.Max(1, Width * 2);
            Invalidate();
        };
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    [System.ComponentModel.Browsable(false)]
    public int Value
    {
        get => _value;
        set
        {
            var next = Math.Clamp(value, 0, 100);
            if (_value == next)
                return;
            _value = next;
            Invalidate();
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    [System.ComponentModel.Browsable(false)]
    public bool Marquee
    {
        get => _marquee;
        set
        {
            if (_marquee == value)
                return;
            _marquee = value;
            if (_marquee)
                _anim.Start();
            else
                _anim.Stop();
            Invalidate();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _anim.Stop();
            _anim.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
        using (var track = new SolidBrush(Track))
            g.FillRectangle(track, 0, 0, Width, Height);

        if (_marquee)
        {
            var chunk = Math.Max(56, Width / 3);
            var x = (_phase % Math.Max(1, Width + chunk)) - chunk;
            using var brush = new SolidBrush(Fill);
            g.FillRectangle(brush, x, 0, chunk, Height);
        }
        else if (_value > 0)
        {
            var w = Math.Max(4, (int)Math.Round(Width * (_value / 100.0)));
            using var brush = new SolidBrush(Fill);
            g.FillRectangle(brush, 0, 0, w, Height);
        }
    }
}

static class FrostGfx
{
    public static void PaintSharp(Graphics g, Image? wallpaper, Control control)
    {
        if (wallpaper is null || control.FindForm() is not Form form || control.Width <= 0 || control.Height <= 0)
        {
            g.Clear(Color.Black);
            return;
        }

        var at = form.PointToClient(control.PointToScreen(Point.Empty));
        g.DrawImage(
            wallpaper,
            new Rectangle(0, 0, control.Width, control.Height),
            new Rectangle(at.X, at.Y, control.Width, control.Height),
            GraphicsUnit.Pixel);
    }

    public static Bitmap? EnsureBlur(ref Bitmap? cache, ref Point cacheAt, ref Size cacheSize, Image? wallpaper, Control control, int radius = 5)
    {
        if (wallpaper is null || control.FindForm() is not Form form || control.Width <= 0 || control.Height <= 0)
            return null;

        var at = form.PointToClient(control.PointToScreen(Point.Empty));
        if (cache is not null && cacheAt == at && cacheSize == control.Size)
            return cache;

        cache?.Dispose();
        using var crop = new Bitmap(control.Width, control.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(crop))
        {
            g.DrawImage(
                wallpaper,
                new Rectangle(0, 0, control.Width, control.Height),
                new Rectangle(at.X, at.Y, control.Width, control.Height),
                GraphicsUnit.Pixel);
        }

        cache = Blur(crop, radius);
        cacheAt = at;
        cacheSize = control.Size;
        return cache;
    }

    public static System.Drawing.Drawing2D.GraphicsPath Shape(Rectangle bounds, int radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        var size = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        path.AddArc(bounds.X, bounds.Y, size, size, 180, 90);
        path.AddArc(bounds.Right - size, bounds.Y, size, size, 270, 90);
        path.AddArc(bounds.Right - size, bounds.Bottom - size, size, size, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - size, size, size, 90, 90);
        path.CloseFigure();
        return path;
    }

    static Bitmap Blur(Bitmap source, int radius)
    {
        var w = source.Width;
        var h = source.Height;
        var src = Pixels(source);
        var tmp = new byte[src.Length];
        for (var pass = 0; pass < 2; pass++)
        {
            Box(src, tmp, w, h, radius, true);
            Box(tmp, src, w, h, radius, false);
        }

        return FromPixels(src, w, h);
    }

    static byte[] Pixels(Bitmap bmp)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var raw = new byte[Math.Abs(data.Stride) * data.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, raw, 0, raw.Length);
            if (data.Stride == bmp.Width * 4)
                return raw;
            var tight = new byte[bmp.Width * bmp.Height * 4];
            for (var y = 0; y < bmp.Height; y++)
                Buffer.BlockCopy(raw, y * data.Stride, tight, y * bmp.Width * 4, bmp.Width * 4);
            return tight;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    static Bitmap FromPixels(byte[] pixels, int w, int h)
    {
        var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, w, h);
        var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            if (data.Stride == w * 4)
                System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            else
            {
                for (var y = 0; y < h; y++)
                    System.Runtime.InteropServices.Marshal.Copy(pixels, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        return bmp;
    }

    static void Box(byte[] src, byte[] dst, int w, int h, int radius, bool horizontal)
    {
        var span = radius * 2 + 1;
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var b = 0;
            var g = 0;
            var r = 0;
            var a = 0;
            for (var k = -radius; k <= radius; k++)
            {
                var xx = horizontal ? Math.Clamp(x + k, 0, w - 1) : x;
                var yy = horizontal ? y : Math.Clamp(y + k, 0, h - 1);
                var i = (yy * w + xx) * 4;
                b += src[i];
                g += src[i + 1];
                r += src[i + 2];
                a += src[i + 3];
            }

            var o = (y * w + x) * 4;
            dst[o] = (byte)(b / span);
            dst[o + 1] = (byte)(g / span);
            dst[o + 2] = (byte)(r / span);
            dst[o + 3] = (byte)(a / span);
        }
    }
}

sealed class FrostCombo : Control
{
    static readonly Color Border = Color.FromArgb(230, 168, 130, 235);
    public Image? Wallpaper;

    readonly List<string> _items = [];
    int _index = -1;
    Form? _popup;
    Bitmap? _blur;
    Point _blurAt;
    Size _blurSize;

    public event EventHandler? SelectedIndexChanged;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    [System.ComponentModel.Browsable(false)]
    public int SelectedIndex
    {
        get => _index;
        set
        {
            var next = _items.Count == 0 ? -1 : Math.Clamp(value, 0, _items.Count - 1);
            if (_index == next)
                return;
            _index = next;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public FrostCombo()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Opaque,
            true);
        Height = 28;
        Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold);
        ForeColor = Color.White;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public void SetItems(string[] items, int index)
    {
        _items.Clear();
        _items.AddRange(items);
        _index = items.Length == 0 ? -1 : Math.Clamp(index, 0, items.Length - 1);
        Invalidate();
    }

    public void ClearItems()
    {
        ClosePopup();
        _items.Clear();
        _index = -1;
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ClosePopup();
            _blur?.Dispose();
            _blur = null;
        }

        base.Dispose(disposing);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _blur?.Dispose();
        _blur = null;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
            TogglePopup();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        FrostGfx.PaintSharp(g, Wallpaper, this);

        var bounds = new Rectangle(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3));
        using var path = FrostGfx.Shape(bounds, Math.Min(14, bounds.Height / 2));
        g.SetClip(path);
        var frost = FrostGfx.EnsureBlur(ref _blur, ref _blurAt, ref _blurSize, Wallpaper, this, 4);
        if (frost is not null)
            g.DrawImageUnscaled(frost, 0, 0);
        using (var wash = new SolidBrush(Color.FromArgb(100, 10, 6, 24)))
            g.FillPath(wash, path);
        g.ResetClip();

        using (var glow = new Pen(Color.FromArgb(70, 168, 130, 235), 4f))
            g.DrawPath(glow, path);
        using var edge = new Pen(Border, 1.6f);
        g.DrawPath(edge, path);

        var label = _index >= 0 && _index < _items.Count ? _items[_index] : "";
        var textBounds = new Rectangle(bounds.X + 10, bounds.Y, Math.Max(1, bounds.Width - 28), bounds.Height);
        TextRenderer.DrawText(
            g,
            label,
            Font,
            textBounds,
            Color.White,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var cx = bounds.Right - 14;
        var cy = bounds.Top + bounds.Height / 2;
        using var arrow = new Pen(Color.White, 1.6f)
        {
            StartCap = System.Drawing.Drawing2D.LineCap.Round,
            EndCap = System.Drawing.Drawing2D.LineCap.Round,
        };
        g.DrawLines(arrow, [new Point(cx - 4, cy - 2), new Point(cx, cy + 3), new Point(cx + 4, cy - 2)]);
    }

    void TogglePopup()
    {
        if (_popup is not null)
        {
            ClosePopup();
            return;
        }

        if (_items.Count == 0 || !IsHandleCreated)
            return;

        var panel = new FrostDropPanel(_items, _index, Font)
        {
            Dock = DockStyle.Fill,
            Wallpaper = Wallpaper,
        };
        panel.ItemChosen += index =>
        {
            SelectedIndex = index;
            ClosePopup();
        };

        _popup = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            BackColor = Color.FromArgb(20, 10, 28),
            TopMost = true,
            Padding = Padding.Empty,
        };
        _popup.Controls.Add(panel);
        _popup.Deactivate += (_, _) => ClosePopup();

        var screen = PointToScreen(new Point(0, Height + 2));
        var height = panel.PreferredHeight;
        _popup.Location = screen;
        _popup.Size = new Size(Math.Max(Width, 120), height);
        using (var shape = FrostGfx.Shape(new Rectangle(0, 0, _popup.Width, _popup.Height), 14))
        {
            _popup.Region?.Dispose();
            _popup.Region = new Region(shape);
        }

        _popup.Show(FindForm());
    }

    void ClosePopup()
    {
        if (_popup is null)
            return;
        var popup = _popup;
        _popup = null;
        popup.Close();
        popup.Dispose();
    }
}

sealed class FrostDropPanel : Control
{
    const int ItemHeight = 28;
    const int Pad = 6;

    readonly IReadOnlyList<string> _items;
    readonly int _current;
    int _hover = -1;

    public Image? Wallpaper;
    public Action<int>? ItemChosen;
    public int PreferredHeight => Math.Min(_items.Count * ItemHeight + Pad * 2, 220);

    public FrostDropPanel(IReadOnlyList<string> items, int current, Font font)
    {
        _items = items;
        _current = current;
        _hover = current;
        Font = font;
        Cursor = Cursors.Hand;
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Opaque,
            true);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = Hit(e.Location);
        if (index == _hover)
            return;
        _hover = index;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover < 0)
            return;
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var index = Hit(e.Location);
        if (index >= 0)
            ItemChosen?.Invoke(index);
    }

    int Hit(Point point)
    {
        var y = point.Y - Pad;
        if (y < 0)
            return -1;
        var index = y / ItemHeight;
        return index >= 0 && index < _items.Count ? index : -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;

        if (Wallpaper is not null && FindForm() is Form form)
        {
            var at = form.PointToClient(PointToScreen(Point.Empty));
            // El popup está en otra ventana: muestrear el fondo del launcher detrás.
            var owner = form.Owner;
            if (owner is not null)
            {
                var onOwner = owner.PointToClient(PointToScreen(Point.Empty));
                g.DrawImage(
                    Wallpaper,
                    new Rectangle(0, 0, Width, Height),
                    new Rectangle(onOwner.X, onOwner.Y, Width, Height),
                    GraphicsUnit.Pixel);
            }
            else
                g.Clear(Color.FromArgb(28, 14, 36));
        }
        else
            g.Clear(Color.FromArgb(28, 14, 36));

        var bounds = new Rectangle(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3));
        using var path = FrostGfx.Shape(bounds, 14);
        g.SetClip(path);
        using (var wash = new SolidBrush(Color.FromArgb(160, 12, 8, 28)))
            g.FillPath(wash, path);

        for (var i = 0; i < _items.Count; i++)
        {
            var row = new Rectangle(Pad, Pad + i * ItemHeight, Math.Max(1, Width - Pad * 2), ItemHeight);
            if (i == _hover || i == _current)
            {
                using var hi = new SolidBrush(i == _hover
                    ? Color.FromArgb(140, 200, 60, 150)
                    : Color.FromArgb(90, 160, 50, 120));
                using var rowPath = FrostGfx.Shape(Rectangle.Inflate(row, 0, -2), 10);
                g.FillPath(hi, rowPath);
            }

            TextRenderer.DrawText(
                g,
                _items[i],
                Font,
                Rectangle.Inflate(row, -8, 0),
                Color.White,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        g.ResetClip();
        using (var glow = new Pen(Color.FromArgb(80, 168, 130, 235), 4f))
            g.DrawPath(glow, path);
        using var edge = new Pen(Color.FromArgb(230, 168, 130, 235), 1.6f);
        g.DrawPath(edge, path);
    }
}

sealed class FrostBox : Control
{
    public Image? Wallpaper;
    public int Radius = 16;
    public bool Scrollable;

    string _title;
    readonly Font _titleFont = new("Segoe UI Semibold", 9f, FontStyle.Bold);
    readonly Font _bodyFont = new("Segoe UI Semibold", 8.5f);
    readonly List<string> _lines = [];
    int _scroll;
    Bitmap? _blur;
    Point _blurAt;
    Size _blurSize;

    public FrostBox(string title)
    {
        _title = title;
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Opaque,
            true);
        ForeColor = Color.FromArgb(245, 245, 250);
        TabStop = false;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    [System.ComponentModel.Browsable(false)]
    public string Title
    {
        get => _title;
        set
        {
            if (_title == value)
                return;
            _title = value;
            Invalidate();
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    [System.ComponentModel.Browsable(false)]
    public string BodyText
    {
        get => string.Join(Environment.NewLine, _lines);
        set
        {
            _lines.Clear();
            if (!string.IsNullOrEmpty(value))
            {
                foreach (var line in value.Replace("\r", "").Split('\n'))
                    _lines.Add(line);
            }

            _scroll = 0;
            Invalidate();
        }
    }

    public void AppendLine(string line)
    {
        _lines.Add(line);
        if (Scrollable)
            _scroll = Math.Max(0, _lines.Count - VisibleLineCount());
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _blur?.Dispose();
            _blur = null;
            _titleFont.Dispose();
            _bodyFont.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _blur?.Dispose();
        _blur = null;
        if (Scrollable)
            _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _lines.Count - VisibleLineCount()));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Scrollable || _lines.Count == 0)
            return;
        var max = Math.Max(0, _lines.Count - VisibleLineCount());
        _scroll = Math.Clamp(_scroll - Math.Sign(e.Delta) * 2, 0, max);
        Invalidate();
    }

    int LineHeight() => TextRenderer.MeasureText("Ag", _bodyFont, new Size(32, 32), TextFormatFlags.NoPadding).Height + 1;

    int VisibleLineCount()
    {
        var glass = GlassBounds();
        var inner = Math.Max(1, glass.Height - 16);
        return Math.Max(1, inner / LineHeight());
    }

    Rectangle GlassBounds() =>
        new(1, 24, Math.Max(1, Width - 3), Math.Max(1, Height - 26));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        FrostGfx.PaintSharp(g, Wallpaper, this);

        TextRenderer.DrawText(
            g,
            _title,
            _titleFont,
            new Rectangle(4, 2, Math.Max(1, Width - 8), 20),
            Color.White,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var glass = GlassBounds();
        using var path = FrostGfx.Shape(glass, Math.Min(Radius, glass.Height / 2));
        g.SetClip(path);
        var frost = FrostGfx.EnsureBlur(ref _blur, ref _blurAt, ref _blurSize, Wallpaper, this, 6);
        if (frost is not null)
            g.DrawImageUnscaled(frost, 0, 0);
        using (var wash = new SolidBrush(Color.FromArgb(70, 8, 4, 20)))
            g.FillPath(wash, path);

        var textPad = new Rectangle(glass.X + 10, glass.Y + 6, Math.Max(1, glass.Width - 20), Math.Max(1, glass.Height - 12));
        if (Scrollable)
        {
            const TextFormatFlags wrap =
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak |
                TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            var y = textPad.Y;
            for (var i = _scroll; i < _lines.Count; i++)
            {
                var size = TextRenderer.MeasureText(_lines[i], _bodyFont, new Size(textPad.Width, 4096), wrap);
                var h = Math.Max(LineHeight(), size.Height);
                if (y + h > textPad.Bottom)
                    break;
                TextRenderer.DrawText(g, _lines[i], _bodyFont, new Rectangle(textPad.X, y, textPad.Width, h), ForeColor, wrap);
                y += h + 2;
            }
        }
        else
        {
            // Hardware: SIEMPRE todas las líneas (nunca break). Reparte el alto disponible.
            const TextFormatFlags oneLine =
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            var count = Math.Max(1, _lines.Count);
            var lineH = Math.Max(13, textPad.Height / count);
            var size = lineH >= 18 ? 8.5f : lineH >= 15 ? 8f : 7.5f;
            using var font = new Font(_bodyFont.FontFamily, size, _bodyFont.Style);
            for (var i = 0; i < _lines.Count; i++)
            {
                var y = textPad.Y + i * lineH;
                TextRenderer.DrawText(
                    g,
                    _lines[i],
                    font,
                    new Rectangle(textPad.X, y, textPad.Width, lineH),
                    ForeColor,
                    oneLine);
            }
        }

        g.ResetClip();
        using (var glow = new Pen(Color.FromArgb(55, 200, 210, 240), 3f))
            g.DrawPath(glow, path);
        using var edge = new Pen(Color.FromArgb(210, 200, 210, 235), 1.4f);
        g.DrawPath(edge, path);
    }
}

sealed class FrostCard : Control
{
    public Image? Wallpaper;
    public bool Chosen;
    public int Radius = 24;

    Bitmap? _blur;
    Point _blurAt;
    Size _blurSize;
    string _text = "";

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text
    {
        get => _text;
        set
        {
            var next = value ?? "";
            if (_text == next)
                return;
            _text = next;
            Invalidate();
        }
    }

    public FrostCard()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Opaque,
            true);
        ForeColor = Color.White;
        Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold);
        TabStop = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _blur?.Dispose();
            _blur = null;
        }

        base.Dispose(disposing);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _blur?.Dispose();
        _blur = null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        FrostGfx.PaintSharp(g, Wallpaper, this);

        var bounds = new Rectangle(2, 2, Math.Max(1, Width - 5), Math.Max(1, Height - 5));
        using var path = FrostGfx.Shape(bounds, Math.Min(Radius, bounds.Height / 2));

        g.SetClip(path);
        var frost = FrostGfx.EnsureBlur(ref _blur, ref _blurAt, ref _blurSize, Wallpaper, this);
        if (frost is not null)
            g.DrawImageUnscaled(frost, 0, 0);
        using (var wash = new SolidBrush(Chosen
            ? Color.FromArgb(110, 40, 10, 40)
            : Color.FromArgb(90, 12, 8, 28)))
            g.FillPath(wash, path);
        g.ResetClip();

        using var pen = new Pen(Chosen ? Color.FromArgb(255, 70, 170) : Color.FromArgb(140, 210, 255), Chosen ? 3f : 1.5f);
        g.DrawPath(pen, path);
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            bounds,
            Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }
}

sealed class RoundButton : Button
{
    public Image? Face;
    public int Radius = 14;

    public RoundButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.FromArgb(16, 8, 32);
        ForeColor = Color.White;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        using var path = Shape(new Rectangle(0, 0, Width, Height), Radius);
        Region?.Dispose();
        Region = new Region(path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var bounds = new Rectangle(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3));
        using var path = Shape(bounds, Radius);
        g.SetClip(path);
        if (Face is not null)
            g.DrawImage(Face, new Rectangle(0, 0, Width, Height));
        else
            g.Clear(BackColor);
        g.ResetClip();
        using var pen = new Pen(Color.FromArgb(140, 210, 255), 1.5f);
        g.DrawPath(pen, path);
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            bounds,
            ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }

    static System.Drawing.Drawing2D.GraphicsPath Shape(Rectangle bounds, int radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        var size = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        path.AddArc(bounds.X, bounds.Y, size, size, 180, 90);
        path.AddArc(bounds.Right - size, bounds.Y, size, size, 270, 90);
        path.AddArc(bounds.Right - size, bounds.Bottom - size, size, size, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - size, size, size, 90, 90);
        path.CloseFigure();
        return path;
    }
}
